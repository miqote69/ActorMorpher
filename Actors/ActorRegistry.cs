using Dalamud.Game.ClientState.Objects.Enums;
using Dalamud.Game.ClientState.Objects.Types;
using Dalamud.Plugin.Services;
using ActorMorpher.Localization;
using System.Numerics;
using System.Collections.Immutable;
using FFXIVClientStructs.FFXIV.Client.Game.Character;
using FFXIVClientStructs.FFXIV.Client.Graphics.Scene;
using NativeGameObject = FFXIVClientStructs.FFXIV.Client.Game.Object.GameObject;

namespace ActorMorpher.Actors;

public sealed unsafe class ActorRegistry : IDisposable
{
    private readonly IObjectTable objectTable;
    private readonly IClientState clientState;
    private readonly IFramework framework;
    private readonly IHumanModelClassifier humanModelClassifier;
    private readonly IDiagnosticLog diagnostics;
    private readonly Func<ActorSnapshot, AppearanceData?> getRetainedAppearance;
    private readonly ActorAppearancePersistence? persistence;
    private readonly NativeActorContinuity continuity;
    internal Func<nint, LogicalActorKey?>? ResolveCopyActor { get; set; }
    internal Func<nint, ushort, long>? GetEquipmentLoadRevision { get; set; }
    private readonly object syncRoot = new();
    private IReadOnlyList<ActorEntry> entries = Array.Empty<ActorEntry>();
    private long publicationVersion;
    private IReadOnlyDictionary<ActorRepresentationKey, LogicalActorKey> gposeMappings
        = new Dictionary<ActorRepresentationKey, LogicalActorKey>();
    private uint lastTerritoryId;

    public ActorRegistry(
        IObjectTable objectTable,
        IClientState clientState,
        IFramework framework,
        IHumanModelClassifier humanModelClassifier,
        IDiagnosticLog? diagnostics = null,
        Func<ActorSnapshot, AppearanceData?>? getRetainedAppearance = null,
        ActorAppearancePersistence? persistence = null,
        NativeActorContinuity? continuity = null)
    {
        this.objectTable = objectTable;
        this.clientState = clientState;
        this.framework = framework;
        this.humanModelClassifier = humanModelClassifier;
        this.diagnostics = diagnostics ?? NullDiagnosticLog.Instance;
        this.getRetainedAppearance = getRetainedAppearance ?? (_ => null);
        this.persistence = persistence;
        this.continuity = continuity ?? new NativeActorContinuity();
        framework.Update += OnFrameworkUpdate;
    }

    public IReadOnlyList<ActorEntry> Entries
    {
        get
        {
            lock (syncRoot)
                return entries;
        }
    }

    public void Dispose()
        => framework.Update -= OnFrameworkUpdate;

    public bool TryGet(LogicalActorKey key, out ActorEntry actor)
    {
        lock (syncRoot)
        {
            actor = entries.FirstOrDefault(candidate => candidate.Key == key)!;
            return actor is not null;
        }
    }

    internal AppearanceData? GetPublishedAppearance(ActorRepresentationKey representation)
    {
        lock (syncRoot)
            return GetPublishedAppearance(entries, representation);
    }

    internal Func<LogicalActorKey, OutfitData?>? GetColorOutfit { get; set; }
    internal Func<LogicalActorKey, OutfitData?>? GetRetainedOutfit { get; set; }
    internal Func<ActorSnapshot, bool, ulong?, WeaponDyes>? GetWeaponDyes { get; set; }
    internal Func<ushort, byte, FacewearAppearance>? ResolveFacewear { get; set; }

    internal bool CanResolvePublished(ActorSnapshot snapshot)
        => snapshot.NpcFollower is not { } follower || !framework.IsInFrameworkUpdateThread
            || continuity.ReadNpcFollower(follower.ObjectIndex, follower.GameObjectId, unchecked((nint)follower.Address)) == follower;

    internal AppearanceData? CaptureCurrentAppearance(ActorSnapshot expected)
        => CaptureCurrentAppearance(expected, false);

    internal AppearanceData? CaptureCustomizeAppearance(ActorSnapshot expected)
        => CaptureCurrentAppearance(expected, true);

    private AppearanceData? CaptureCurrentAppearance(ActorSnapshot expected, bool forCustomize)
    {
        var key = expected.RepresentationKey;
        var obj = objectTable[key.ObjectIndex];
        if (obj is null || obj.GameObjectId != key.GameObjectId || obj.EntityId != key.EntityId)
            return null;
        var fresh = CreateSnapshot(obj, clientState.TerritoryType, null, nint.Zero, expected.NpcFollower,
            expected: expected);
        var appearance = DescribeRenderedAppearance(expected, fresh);
        if (forCustomize && appearance is { Category: ModelCategory.Human })
            appearance = CaptureCustomizeEquipment(appearance,
                (Human*)((NativeGameObject*)obj.Address)->GetCharacterBase(), GetColorOutfit?.Invoke(expected.LogicalKey));
        return ApplyRetainedOutfit(appearance, GetRetainedOutfit?.Invoke(expected.LogicalKey));
    }

    internal static AppearanceData? ApplyRetainedOutfit(AppearanceData? appearance, OutfitData? outfit)
    {
        if (appearance is not { Category: ModelCategory.Human, Equipment.Length: 10 } || outfit is null)
            return appearance;
        return appearance with
        {
            HatVisible = outfit.HatVisible,
            // Hiding removes the draw slot; the selected head belongs to the outfit override.
            Equipment = outfit.HatVisible ? appearance.Equipment
                : appearance.Equipment.SetItem(0, ToEquipmentModelValue(outfit.Equipment[0])),
            ColoredEquipment = !outfit.HatVisible && appearance.ColoredEquipment.Length == 10
                ? appearance.ColoredEquipment.SetItem(0, outfit.Equipment[0]) : appearance.ColoredEquipment,
        };
    }

    private ActorSnapshot RetainOutfitDescriptors(ActorSnapshot snapshot)
        => snapshot with
        {
            CurrentAppearance = ApplyRetainedOutfit(snapshot.CurrentAppearance,
                GetRetainedOutfit?.Invoke(snapshot.LogicalKey)),
        };

    internal static AppearanceData CaptureCustomizeEquipment(AppearanceData appearance, Human* human, OutfitData? ownedColors)
    {
        // A newly created Human already has its selected slot inputs while its loaded
        // EquipmentModels can still be zero. Carry those inputs into the next redraw.
        var equipment = CaptureRenderedEquipment((CharacterBase*)human);
        if (appearance.HatVisible == false)
            equipment[0] = ownedColors is not null
                ? ToEquipmentModelValue(ownedColors.Equipment[0]) : appearance.Equipment[0];
        var result = appearance with { Equipment = equipment.ToImmutableArray() };
        if (ownedColors is not null)
        {
            var armor = equipment.Select(value => new EquipmentModelId { Value = value })
                .Select(model => new ArmorAppearance(model.Id, model.Variant, model.Stain0, model.Stain1));
            var outfit = OutfitData.Create(armor, FacewearAppearance.Unavailable,
                appearance.HatVisible == true, appearance.VisorToggled == true);
            result = result with { ColoredEquipment = NativeOutfitMemory.WithColors(outfit, ownedColors).Equipment };
        }
        return result;
    }

    internal static AppearanceData? DescribeRenderedAppearance(ActorSnapshot expected, ActorSnapshot? fresh)
    {
        if (fresh is null || fresh.LogicalKey != expected.LogicalKey)
            return null;
        var raw = fresh.CurrentAppearance;
        if (expected.OnlyScaleColorsManaged && raw is not null && expected.CurrentAppearance is { } scales)
            return ActorAppearancePersistence.WithScaleColors(raw, scales);
        return raw is not null && expected.IsAppearanceManaged
            && expected.CurrentAppearance is { } managed && managed.Category == raw.Category
                // ModelCharaId and IsHatHidden belong to restored game backing, not
                // rendered readback. Use the same descriptors as managed publication;
                // equipment (including the head), weapons and other fields stay fresh.
                ? raw with
                {
                    ModelCharaId = managed.ModelCharaId,
                    CustomizeColors = managed.CustomizeColors,
                    ExtendedHeight = managed.ExtendedHeight,
                    ExtendedBust = managed.ExtendedBust,
                    ModelScale = managed.ExtendedHeight.HasValue ? managed.ModelScale : raw.ModelScale,
                    HatVisible = raw.Category == ModelCategory.Human && !managed.UsesGameHeadSettings
                        ? managed.HatVisible : raw.HatVisible,
                    UsesGameHeadSettings = managed.UsesGameHeadSettings,
                }
                : raw;
    }

    internal (long PublicationVersion, AppearanceData? Appearance) GetPublishedAppearanceState(
        ActorRepresentationKey representation)
    {
        lock (syncRoot)
            return (publicationVersion, GetPublishedAppearance(entries, representation));
    }

    internal bool RecordAppliedAppearance(
        LogicalActorKey actor,
        ActorRepresentationKey representation,
        AppearanceData appearance, bool scalesOnly = false)
    {
        lock (syncRoot)
        {
            var found = false;
            entries = entries.Select(entry =>
            {
                if (entry.Key != actor)
                    return entry;

                var representations = entry.Representations.Select(snapshot =>
                {
                    if (snapshot.RepresentationKey == representation)
                        found = true;
                    else if (!scalesOnly || !snapshot.IsAppearanceManaged || snapshot.CurrentAppearance is null)
                        return snapshot;
                    if (!scalesOnly) return ApplyManagedAppearance(snapshot, appearance);
                    var updated = snapshot.RepresentationKey == representation ? appearance
                        : ActorAppearancePersistence.WithScaleColors(snapshot.CurrentAppearance!, appearance);
                    var hasModel = persistence?.GetModel(actor) is not null;
                    var hasScales = updated.CustomizeColors.Any(static color => color.IsScale);
                    return snapshot with
                    {
                        CurrentAppearance = updated,
                        IsAppearanceManaged = hasScales || hasModel,
                        OnlyScaleColorsManaged = hasScales && !hasModel,
                    };
                }).ToArray();
                return found ? entry with { Representations = representations } : entry;
            }).ToArray();
            if (found)
                publicationVersion++;
            return found;
        }
    }

    internal bool ClearManagedAppearance(LogicalActorKey actor)
    {
        lock (syncRoot)
        {
            var found = false;
            entries = entries.Select(entry =>
            {
                if (entry.Key != actor)
                    return entry;
                var representations = entry.Representations.Select(snapshot =>
                {
                    if (!snapshot.IsAppearanceManaged)
                        return snapshot;
                    found = true;
                    return snapshot with { IsAppearanceManaged = false, OnlyScaleColorsManaged = false };
                }).ToArray();
                return found ? entry with { Representations = representations } : entry;
            }).ToArray();
            if (found)
                publicationVersion++;
            return found;
        }
    }

    internal static AppearanceData? GetPublishedAppearance(
        IEnumerable<ActorEntry> publishedEntries,
        ActorRepresentationKey representation)
    {
        foreach (var snapshot in publishedEntries.SelectMany(static actor => actor.Representations))
        {
            if (snapshot.RepresentationKey == representation)
                return snapshot.CurrentAppearance;
        }

        return null;
    }

    public bool TryGetGPoseLocalPlayer(LogicalActorKey logicalKey, out ActorSnapshot snapshot)
    {
        snapshot = null!;
        if (!clientState.IsGPosing || logicalKey.ObjectKind != ObjectKind.Pc)
            return false;

        var address = NativeGPose.LocalPlayerAddress();
        if (address == 0)
            return false;
        var candidate = objectTable.ClientObjects.FirstOrDefault(obj => obj.Address == address
            && obj.ObjectKind == ObjectKind.Pc && obj.IsValid());
        if (candidate is null)
            return false;

        var created = CreateSnapshot(candidate, clientState.TerritoryType, null, nint.Zero);
        if (created is null)
            return false;

        var mapped = created with
        {
            LogicalKey = logicalKey,
            RepresentationKey = created.RepresentationKey with { IsGPoseRepresentation = true },
            ContinuityKey = null,
            IsLocalPlayer = true,
        };
        IReadOnlyDictionary<(LogicalActorKey, ActorRepresentationKey), AppearanceData> retainedAppearances;
        lock (syncRoot)
        {
            retainedAppearances = entries
                .SelectMany(static entry => entry.Representations)
                .Where(static representation => representation.IsModelManaged
                    && representation.CurrentAppearance is not null)
                .ToDictionary(
                    static representation => (representation.LogicalKey, representation.RepresentationKey),
                    static representation => representation.CurrentAppearance!);
        }
        snapshot = RetainOutfitDescriptors(RetainManagedAppearance(mapped, retainedAppearances, getRetainedAppearance, persistence));
        return true;
    }

    public void SetGPoseMappings(IReadOnlyDictionary<ActorRepresentationKey, LogicalActorKey> mappings)
    {
        lock (syncRoot)
            gposeMappings = new Dictionary<ActorRepresentationKey, LogicalActorKey>(mappings);
    }

    public void ClearGPoseMappings()
        => SetGPoseMappings(new Dictionary<ActorRepresentationKey, LogicalActorKey>());

    private void OnFrameworkUpdate(IFramework _)
        => Refresh();

    private void Refresh()
    {
        var territoryId = clientState.TerritoryType;
        if (lastTerritoryId != 0 && lastTerritoryId != territoryId)
        {
            ClearGPoseMappings();
            diagnostics.Write(new DiagnosticLogEntry
            {
                EventId = DiagnosticEventIds.ActorRegistryChanged,
                Category = DiagnosticCategory.ActorRegistry,
                Message = "Actor registry territory changed.",
                Properties = new Dictionary<string, object?> { ["previousTerritoryId"] = lastTerritoryId, ["territoryId"] = territoryId },
            });
        }
        lastTerritoryId = territoryId;
        var localPlayer = objectTable.LocalPlayer;
        var localPlayerId = localPlayer?.GameObjectId;
        var localPlayerChildObjectAddress = localPlayer is null || localPlayer.Address == nint.Zero
            ? nint.Zero
            : (nint)(((Character*)localPlayer.Address)->ChildObject);
        var npcAttachments = NativeNpcAttachment.Read(objectTable);
        var minionOwners = NativeMinionOwner.Read(objectTable);
        var roles = continuity.ReadActorRoles();
        var snapshots = objectTable
            .Where(static obj => obj is not null
                && obj.Address != nint.Zero
                && obj.IsValid()
                && IsSupportedObjectKind(obj.ObjectKind))
            .Select(obj =>
            {
                var role = ActorRoleAssignment.FindMatch(roles, obj);
                if (role is { BlocksEditing: true } internalActor)
                {
                    if (internalActor.Role == ActorRole.Support && persistence is not null)
                    {
                        var life = continuity.Read((NativeGameObject*)obj.Address, territoryId, null).Lifetime;
                        persistence.ConfirmSupportActor(new(internalActor.Object, life, obj.EntityId));
                    }
                    return null;
                }

                var snapshot = CreateSnapshot(obj, territoryId, localPlayerId, localPlayerChildObjectAddress,
                    role?.Follower, role?.DisplayName);
                if (snapshot is { ObjectKind: ObjectKind.Companion }
                    && minionOwners.TryGetValue(obj.Address, out var ownerContentId))
                    snapshot = snapshot with { MinionOwnerContentId = ownerContentId };
                return snapshot is not null && npcAttachments.TryGetValue(obj.Address, out var attachment)
                    ? snapshot with { NpcAttachment = attachment } : snapshot;
            })
            .Where(static snapshot => snapshot is not null)
            .Select(static snapshot => snapshot!)
            .ToArray();

        IReadOnlyDictionary<ActorRepresentationKey, LogicalActorKey> mappings;
        IReadOnlyDictionary<(LogicalActorKey, ActorRepresentationKey), AppearanceData> retainedAppearances;
        IReadOnlyList<ActorEntry> previousEntries;
        long nextVersion;
        lock (syncRoot)
        {
            previousEntries = entries;
            nextVersion = publicationVersion + 1;
            mappings = gposeMappings;
            retainedAppearances = entries
                .SelectMany(static entry => entry.Representations)
                .Where(static snapshot => snapshot.IsModelManaged && snapshot.CurrentAppearance is not null)
                .ToDictionary(static snapshot => (snapshot.LogicalKey, snapshot.RepresentationKey), static snapshot => snapshot.CurrentAppearance!);
        }

        TryWriteFirstAppliedSnapshotDiagnostics(previousEntries, snapshots);

        var isGPosing = clientState.IsGPosing;
        if (isGPosing && localPlayer is not null)
            NativeGPose.MapLocalActors(snapshots, localPlayer.Address, NativeGPose.LocalPlayerAddress(),
                previousEntries, nextVersion);

        var mappedSnapshots = snapshots.Select(snapshot =>
        {
            if (!isGPosing || snapshot.IsLocalPlayer || snapshot.IsOwnMinion || snapshot.NpcFollower is not null
                || !mappings.TryGetValue(snapshot.RepresentationKey, out var logicalKey))
                return RetainOutfitDescriptors(RetainManagedAppearance(snapshot, retainedAppearances, getRetainedAppearance, persistence));

            var mapped = snapshot with
            {
                LogicalKey = logicalKey,
                RepresentationKey = snapshot.RepresentationKey with { IsGPoseRepresentation = true },
            };
            return RetainOutfitDescriptors(RetainManagedAppearance(mapped, retainedAppearances, getRetainedAppearance, persistence));
        });

        var next = OrderForDisplay(
            mappedSnapshots
                .GroupBy(static snapshot => snapshot.LogicalKey)
                .Select(static group => new ActorEntry(
                    group.Key,
                    group.First().Name,
                    group.First().ObjectKind,
                    group.Any(static representation => representation.IsLocalPlayer),
                    group.OrderBy(static representation => representation.RepresentationKey.IsGPoseRepresentation).ToArray(),
                    group.Any(static representation => representation.IsOwnMinion))),
            GameTextComparison.GetComparer(clientState.ClientLanguage));

        int previousCount;
        lock (syncRoot)
        {
            previousCount = entries.Count;
            entries = next;
            publicationVersion++;
        }
        if (previousCount != next.Count)
            diagnostics.Write(new DiagnosticLogEntry
            {
                EventId = DiagnosticEventIds.ActorRegistryChanged,
                Category = DiagnosticCategory.ActorRegistry,
                Message = "Logical actor count changed.",
                Properties = new Dictionary<string, object?> { ["previousCount"] = previousCount, ["currentCount"] = next.Count },
            });
    }

    private ActorSnapshot? CreateSnapshot(
        IGameObject obj,
        uint territoryId,
        ulong? localPlayerId,
        nint localPlayerChildObjectAddress,
        NpcFollowerIdentity? currentFollower = null,
        string? displayName = null,
        ActorSnapshot? expected = null)
    {
        if (obj.Address == nint.Zero)
            return null;

        var native = (Character*)obj.Address;
        var objectIndex = checked((ushort)obj.ObjectIndex);
        var modelCharaId = checked((uint)native->ModelContainer.ModelCharaId);
        var isHuman = humanModelClassifier.IsHuman(modelCharaId);
        var name = string.IsNullOrWhiteSpace(displayName) ? obj.Name.ToString() : displayName;
        if (string.IsNullOrWhiteSpace(name))
            name = $"{obj.ObjectKind} {obj.BaseId}";

        var representation = new ActorRepresentationKey(
            objectIndex,
            obj.GameObjectId,
            obj.EntityId,
            false,
            territoryId);
        var logical = new LogicalActorKey(
            objectIndex,
            obj.GameObjectId,
            obj.EntityId,
            obj.BaseId,
            obj.ObjectKind,
            territoryId);

        var follower = currentFollower is { } candidate
            && candidate.Matches(obj.ObjectKind, objectIndex, obj.GameObjectId, obj.Address)
            ? currentFollower : null;
        var observedIdentity = continuity.Read((NativeGameObject*)native, territoryId, follower?.SpawnId,
            out var minionSwitchPending);
        var identity = observedIdentity.Key;
        logical = logical with { Continuity = identity, Lifetime = observedIdentity.Lifetime };
        var copyActor = follower is null ? ResolveCopyActor?.Invoke(obj.Address) : null;
        logical = copyActor ?? persistence?.Resolve(identity, logical) ?? logical;
        var snapshot = new ActorSnapshot(
            logical,
            representation,
            name,
            obj.ObjectKind,
            obj.BaseId,
            modelCharaId,
            isHuman ? native->DrawData.CustomizeData.Race : null,
            isHuman ? native->DrawData.CustomizeData.Sex : null,
            isHuman ? native->DrawData.CustomizeData.BodyType : null,
            native->CharacterData.ClassJob,
            native->CharacterData.Level,
            obj.GameObjectId == localPlayerId,
            IsOwnMinion(obj.ObjectKind, obj.Address, localPlayerChildObjectAddress))
        {
            Position = obj.Position,
            ContinuityKey = copyActor is null ? identity : null,
            NpcFollower = follower,
            MinionSwitchPending = minionSwitchPending,
            Instance = new(new(objectIndex, representation.GameObjectId, unchecked((ulong)native)),
                observedIdentity.Lifetime, representation.EntityId),
            EquipmentLoadRevision = obj.ObjectKind is ObjectKind.Companion or ObjectKind.EventNpc or ObjectKind.BattleNpc
                ? GetEquipmentLoadRevision?.Invoke(obj.Address, objectIndex) ?? 0 : 0,
        };

        if (expected is { RepresentationKey.IsGPoseRepresentation: true }
            && (expected.IsLocalPlayer || expected.IsOwnMinion))
        {
            if (NativeGPose.ReadLocalCopy(snapshot, expected) is not { } copy)
                return null;
            snapshot = copy;
        }

        var characterBase = ((NativeGameObject*)native)->GetCharacterBase();
        if (characterBase is null)
            return snapshot;

        var category = characterBase->GetModelType() switch
        {
            CharacterBase.ModelType.Human => ModelCategory.Human,
            CharacterBase.ModelType.DemiHuman => ModelCategory.Demihuman,
            CharacterBase.ModelType.Monster => ModelCategory.Monster,
            _ => ModelCategory.Other,
        };
        var customize = Array.Empty<byte>();
        var equipment = Array.Empty<ulong>();
        ulong? mainhand = null;
        ulong? offhand = null;
        bool? visorToggled = null;
        ushort? facewearModelId = null;
        bool? hatVisible = null;

        if (category == ModelCategory.Human)
        {
            var human = (Human*)characterBase;
            customize = human->Customize.Data.ToArray();
            var outfit = NativeOutfitMemory.CaptureEquipped(native, human, ResolveFacewear,
                GetColorOutfit?.Invoke(snapshot.LogicalKey));
            equipment = outfit.Equipment.Select(ToEquipmentModelValue).ToArray();
            mainhand = NativeAppearanceMemory.CaptureRenderedWeapon(native, DrawDataContainer.WeaponSlot.MainHand);
            offhand = NativeAppearanceMemory.CaptureRenderedWeapon(native, DrawDataContainer.WeaponSlot.OffHand);
            visorToggled = outfit.VisorToggled;
            facewearModelId = outfit.Facewear.IsAvailable ? outfit.Facewear.ModelId : null;
            hatVisible = outfit.HatVisible;
        }
        else if (category == ModelCategory.Demihuman)
        {
            equipment = CaptureRenderedEquipment(characterBase);
        }

        var currentAppearance = ApplyCategoryContract(AppearanceData.Create(
            modelCharaId,
            category,
            0,
            category switch
            {
                ModelCategory.Human or ModelCategory.Demihuman => AppearanceCompleteness.Complete,
                ModelCategory.Monster => AppearanceCompleteness.ModelOnly,
                _ => AppearanceCompleteness.Unsupported,
            },
            customize,
            equipment,
            NativeModelScale.CaptureRendered(native),
            mainhand,
            offhand,
            visorToggled,
            facewearModelId,
            hatVisible) with { VieraEarsHidden = category == ModelCategory.Human ? characterBase->HideVieraEars : null });
        if (category == ModelCategory.Human && GetColorOutfit?.Invoke(snapshot.LogicalKey) is { } colors
            && EquipmentDisplayFormatting.CreateHumanOutfit(currentAppearance) is { } renderedOutfit)
            currentAppearance = currentAppearance with
            {
                ColoredEquipment = NativeOutfitMemory.WithColors(renderedOutfit, colors).Equipment,
            };
        if (category == ModelCategory.Human && GetWeaponDyes is { } getWeaponDyes)
            currentAppearance = currentAppearance with
            {
                MainhandDyes = getWeaponDyes(snapshot, false, mainhand),
                OffhandDyes = getWeaponDyes(snapshot, true, offhand),
            };
        snapshot = snapshot with { CurrentAppearance = currentAppearance };
        if (category != ModelCategory.Human)
            return snapshot;

        var visibleCustomize = ((Human*)characterBase)->Customize;
        return snapshot.WithVisibleHumanCustomize(
            visibleCustomize.Race,
            visibleCustomize.Sex,
            visibleCustomize.BodyType);
    }

    internal static bool IsCompleteCurrentAppearance(AppearanceData? current)
    {
        if (current is null)
            return false;

        return current.Category switch
        {
            ModelCategory.Human => current.Completeness == AppearanceCompleteness.Complete
                && current.Customize.Length == 26
                && current.Equipment.Length == 10
                && current.ModelScale is not null
                && current.Mainhand is not null
                && current.Offhand is not null
                && current.VisorToggled is not null
                && current.HatVisible is not null,
            ModelCategory.Demihuman => current.Completeness == AppearanceCompleteness.Complete
                && current.Customize.IsEmpty
                && current.Equipment.Length == 10
                && current.ModelScale is not null
                && current.Mainhand is null
                && current.Offhand is null
                && current.VisorToggled is null
                && current.FacewearModelId is null
                && current.HatVisible is null,
            ModelCategory.Monster => current.Completeness == AppearanceCompleteness.ModelOnly
                && current.Customize.IsEmpty
                && current.Equipment.IsEmpty
                && current.ModelScale is not null
                && current.Mainhand is null
                && current.Offhand is null
                && current.VisorToggled is null
                && current.FacewearModelId is null
                && current.HatVisible is null,
            _ => false,
        };
    }

    internal static ActorSnapshot ApplyManagedAppearance(
        ActorSnapshot snapshot,
        AppearanceData appearance)
    {
        var isHuman = appearance.Category == ModelCategory.Human && appearance.Customize.Length >= 3;
        return snapshot with
        {
            ModelCharaId = appearance.ModelCharaId,
            Race = isHuman ? appearance.Customize[0] : null,
            Gender = isHuman ? appearance.Customize[1] : null,
            BodyType = isHuman ? appearance.Customize[2] : null,
            CurrentAppearance = appearance,
            IsAppearanceManaged = true,
            OnlyScaleColorsManaged = false,
        };
    }

    internal static ActorSnapshot RetainManagedAppearance(
        ActorSnapshot snapshot,
        IReadOnlyDictionary<(LogicalActorKey, ActorRepresentationKey), AppearanceData> retainedAppearances,
        Func<ActorSnapshot, AppearanceData?> getTransitionAppearance, ActorAppearancePersistence? persistence = null)
    {
        if (retainedAppearances.TryGetValue((snapshot.LogicalKey, snapshot.RepresentationKey), out var retained))
            return MergeManagedAppearance(snapshot, retained);

        var current = snapshot.CurrentAppearance;
        var model = getTransitionAppearance(snapshot);
        var transitioned = model ?? persistence?.GetScaleAppearance(snapshot);
        return transitioned is null
            || current is null
            || !IsCompleteCurrentAppearance(current)
            || current.Category != transitioned.Category
                ? snapshot
                : model is null
                    ? snapshot with { CurrentAppearance = transitioned, IsAppearanceManaged = true, OnlyScaleColorsManaged = true }
                    : ApplyManagedAppearance(snapshot, transitioned);
    }

    internal static ActorSnapshot MergeManagedAppearance(
        ActorSnapshot snapshot,
        AppearanceData retained)
    {
        if (snapshot.CurrentAppearance is not { } current
            || !IsCompleteCurrentAppearance(current)
            || current.Category != retained.Category)
            return snapshot;

        var merged = current with
        {
            ModelCharaId = retained.ModelCharaId,
            CustomizeColors = retained.CustomizeColors,
            // The rendered scale already contains the height correction. Never compound it on the next edit.
            ExtendedHeight = retained.ExtendedHeight,
            ExtendedBust = retained.ExtendedBust,
            ModelScale = retained.ExtendedHeight.HasValue ? retained.ModelScale : current.ModelScale,
            HatVisible = current.Category == ModelCategory.Human && !retained.UsesGameHeadSettings
                ? retained.HatVisible
                : current.HatVisible,
            UsesGameHeadSettings = retained.UsesGameHeadSettings,
        };
        return ApplyManagedAppearance(snapshot, merged);
    }

    internal static IReadOnlyList<(
        LogicalActorKey Actor,
        ActorRepresentationKey Representation,
        AppearanceData Desired,
        ActorSnapshot? Raw)> SelectFirstAppliedDiagnosticCandidates(
        IEnumerable<ActorEntry> publishedEntries,
        IReadOnlyList<ActorSnapshot> rawSnapshots)
    {
        var rawByRepresentation = rawSnapshots.ToDictionary(static snapshot => snapshot.RepresentationKey);
        return publishedEntries
            .SelectMany(entry => entry.Representations
                .Where(static snapshot => snapshot.IsAppearanceManaged
                    && snapshot.CurrentAppearance is { SourceRowId: not 0 })
                .Select(snapshot => (
                    Actor: entry.Key,
                    Representation: snapshot.RepresentationKey,
                    Desired: snapshot.CurrentAppearance!,
                    Raw: rawByRepresentation.GetValueOrDefault(snapshot.RepresentationKey))))
            .ToArray();
    }

    private void WriteFirstAppliedSnapshotDiagnostics(
        IReadOnlyList<(
            LogicalActorKey Actor,
            ActorRepresentationKey Representation,
            AppearanceData Desired,
            ActorSnapshot? Raw)> candidates)
    {
        foreach (var candidate in candidates)
        {
            try
            {
                var rawAppearance = candidate.Raw?.CurrentAppearance;
                var observation = CreateFirstAppliedDiagnosticObservation(
                    candidate.Desired,
                    candidate.Raw,
                    out var effective);
                var properties = new Dictionary<string, object?>(
                    NativeDrawObjectInjector.BuildHumanDiagnosticProperties(candidate.Desired, observation))
                {
                    ["sourceRowId"] = candidate.Desired.SourceRowId,
                    ["rawModelCharaId"] = rawAppearance?.ModelCharaId,
                    ["effectiveModelCharaId"] = effective?.ModelCharaId,
                    ["rawSourceRowId"] = rawAppearance?.SourceRowId,
                };
                diagnostics.Write(new DiagnosticLogEntry
                {
                    EventId = DiagnosticEventIds.MorphSnapshotCaptured,
                    Category = DiagnosticCategory.Snapshot,
                    Message = candidate.Raw is null
                        ? "First post-Apply raw ActorRegistry snapshot was unavailable."
                        : "First post-Apply raw ActorRegistry snapshot captured before managed merge.",
                    ActorKey = DiagnosticActorKeys.Format(diagnostics, candidate.Actor),
                    RepresentationKey = candidate.Representation.ToString(),
                    Phase = "FirstRegistrySnapshotAfterApply",
                    Outcome = properties["payloadComparison"]?.ToString(),
                    Properties = properties,
                });
            }
            catch (Exception exception)
            {
                try
                {
                    diagnostics.Error(
                        DiagnosticEventIds.HandledException,
                        DiagnosticCategory.Snapshot,
                        "First post-Apply ActorRegistry diagnostic observation failed without changing publication.",
                        exception,
                        new Dictionary<string, object?>
                        {
                            ["sourceRowId"] = candidate.Desired.SourceRowId,
                            ["representationKey"] = candidate.Representation.ToString(),
                        });
                }
                catch
                {
                    // Diagnostics must not change ActorRegistry publication.
                }
            }
        }
    }

    internal static NativeDrawObjectInjector.HumanDiagnosticObservation CreateFirstAppliedDiagnosticObservation(
        AppearanceData desired,
        ActorSnapshot? raw,
        out AppearanceData? effective)
    {
        var rawAppearance = raw?.CurrentAppearance;
        effective = raw is null
            ? null
            : MergeManagedAppearance(raw, desired).CurrentAppearance;
        var rawIsHuman = rawAppearance?.Category == ModelCategory.Human;
        return new NativeDrawObjectInjector.HumanDiagnosticObservation(
            rawAppearance?.ModelCharaId,
            rawAppearance is null ? "Unavailable" : "RawActorRegistrySnapshot",
            rawAppearance?.Category,
            rawIsHuman ? rawAppearance!.Customize : null,
            rawIsHuman ? rawAppearance!.Equipment : null,
            rawIsHuman ? rawAppearance!.ModelScale : null,
            rawIsHuman ? rawAppearance!.Mainhand : null,
            rawIsHuman ? rawAppearance!.Offhand : null,
            rawIsHuman ? rawAppearance!.FacewearModelId : null,
            rawIsHuman ? rawAppearance!.HatVisible : null,
            effective?.HatVisible,
            null,
            rawIsHuman ? rawAppearance!.VisorToggled : null,
            "NotApplicable",
            rawIsHuman ? "Available" : "Unavailable",
            raw is null
                ? "RawSnapshotUnavailable"
                : rawIsHuman
                    ? null
                    : "RawSnapshotNonHuman",
            "NotApplicableAtRegistrySnapshot");
    }

    private void TryWriteFirstAppliedSnapshotDiagnostics(
        IReadOnlyList<ActorEntry> publishedEntries,
        IReadOnlyList<ActorSnapshot> rawSnapshots)
    {
        try
        {
            WriteFirstAppliedSnapshotDiagnostics(
                SelectFirstAppliedDiagnosticCandidates(publishedEntries, rawSnapshots));
        }
        catch (Exception exception)
        {
            try
            {
                diagnostics.Error(
                    DiagnosticEventIds.HandledException,
                    DiagnosticCategory.Snapshot,
                    "Post-Apply ActorRegistry diagnostic selection failed without changing publication.",
                    exception);
            }
            catch
            {
                // Diagnostics must not change ActorRegistry publication.
            }
        }
    }

    internal static AppearanceData ApplyCategoryContract(AppearanceData current)
        => current.Category switch
        {
            ModelCategory.Human => current,
            ModelCategory.Demihuman => current with
            {
                Customize = [],
                Mainhand = null,
                Offhand = null,
                VisorToggled = null,
                FacewearModelId = null,
                HatVisible = null,
            },
            ModelCategory.Monster or ModelCategory.Other => current with
            {
                Customize = [],
                Equipment = [],
                Mainhand = null,
                Offhand = null,
                VisorToggled = null,
                FacewearModelId = null,
                HatVisible = null,
            },
            _ => current,
        };

    private static ulong[] CaptureRenderedEquipment(CharacterBase* characterBase)
    {
        const int equipmentSlotCount = 10;
        var equipment = new ulong[equipmentSlotCount];
        for (var index = 0; index < equipmentSlotCount; ++index)
        {
            var model = default(EquipmentModelId);
            characterBase->GetEquipmentSlotModel(&model, (uint)index);
            equipment[index] = model.Value;
        }
        return equipment;
    }

    internal static ulong ToEquipmentModelValue(ArmorAppearance source)
        => new EquipmentModelId
        {
            Id = source.Set,
            Variant = source.Variant,
            Stain0 = source.Stain1,
            Stain1 = source.Stain2,
        }.Value;

    public static bool IsOwnMinion(ObjectKind kind, nint address, nint localPlayerChildObjectAddress)
        => kind == ObjectKind.Companion
        && localPlayerChildObjectAddress != nint.Zero
        && address == localPlayerChildObjectAddress;

    public static IReadOnlyList<ActorEntry> OrderForDisplay(
        IEnumerable<ActorEntry> actors,
        IComparer<string> nameComparer)
        => actors
            .OrderBy(static actor => actor.IsLocalPlayer ? 0 : actor.IsOwnMinion ? 1 : 2)
            .ThenBy(static actor => actor.Kind)
            .ThenBy(static actor => actor.Name, nameComparer)
            .ToArray();

    public static IReadOnlyList<ActorEntry> OrderByDistanceForDisplay(
        IEnumerable<ActorEntry> actors,
        Vector3 localPlayerPosition)
        => actors.OrderBy(actor => Vector3.DistanceSquared(actor.Current.Position, localPlayerPosition)).ToArray();

    public static bool IsSupportedObjectKind(ObjectKind kind)
        => kind is ObjectKind.Pc or ObjectKind.EventNpc or ObjectKind.BattleNpc or ObjectKind.Companion;
}
