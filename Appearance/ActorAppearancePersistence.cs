namespace ActorMorpher.Appearance;

public sealed class ActorAppearancePersistence
{
    private readonly Func<ulong> getOwner;
    private readonly Func<ActorSnapshot, WeaponPinScope?>? getWeaponPinScope;
    private readonly Dictionary<ulong, CharacterState> characters = new();
    private sealed class CharacterState
    {
        public readonly Dictionary<ActorContinuityKey, LogicalActorKey> Identities = new();
        public readonly Dictionary<LogicalActorKey, RetainedModel> Models = new();
        public readonly Dictionary<LogicalActorKey, WeaponOverride> Weapons = new();
        public readonly Dictionary<ulong, LogicalActorKey> LivingActors = new();
        public readonly Dictionary<LogicalActorKey, OutfitData> ColorOutfits = new();
        public readonly Dictionary<(LogicalActorKey Actor, ActorRepresentationKey Representation), CustomizeCopyData> OriginalCustomize = new();
        public readonly Dictionary<LogicalActorKey, ModifiedActor> ModifiedActors = new();
    }

    private sealed record ModifiedActor(ActorEntry Entry, PinnedOutfitConfiguration Identity,
        AppearanceData? AppearanceBeforeClearingSharedPins = null, bool IsSupportActor = false);

    private sealed record RetainedModel(AppearanceData Appearance, byte? MainhandJob, byte? OffhandJob,
        bool IsLocalModelSearch = false);

    private readonly record struct WeaponOverride(ulong? Mainhand, ulong? Offhand,
        WeaponDyes MainhandDyes, WeaponDyes OffhandDyes, byte? MainhandJob, byte? OffhandJob);

    private static bool AllowsWeapon(CharacterState state, ActorSnapshot actor, bool offhand)
    {
        byte? job;
        if (state.Models.TryGetValue(actor.LogicalKey, out var model))
            job = offhand ? model.OffhandJob : model.MainhandJob;
        else
        {
            var selected = state.Weapons.GetValueOrDefault(actor.LogicalKey);
            job = offhand ? selected.OffhandJob : selected.MainhandJob;
        }
        return job is null || job == actor.ClassJob;
    }

    public ActorAppearancePersistence(Func<ulong>? getOwner = null)
        : this(getOwner, null) { }

    internal ActorAppearancePersistence(Func<ulong>? getOwner,
        Func<ActorSnapshot, WeaponPinScope?>? getWeaponPinScope)
    {
        this.getOwner = getOwner ?? (() => 0);
        this.getWeaponPinScope = getWeaponPinScope;
        Outfits = new(this.getOwner);
    }

    private CharacterState GetState(ulong owner)
    {
        if (!characters.TryGetValue(owner, out var state))
            characters.Add(owner, state = new());
        return state;
    }

    internal OutfitData? GetColorOutfit(LogicalActorKey actor)
        => GetState(getOwner()).ColorOutfits.GetValueOrDefault(actor);
    internal void SetColorOutfit(LogicalActorKey actor, OutfitData outfit)
        => GetState(getOwner()).ColorOutfits[actor] = outfit;
    public OutfitOverrideStore Outfits { get; }

    public LogicalActorKey Resolve(ActorContinuityKey identity, LogicalActorKey current)
    {
        var state = GetState(getOwner());
        if (current.Lifetime != 0 && state.LivingActors.TryGetValue(current.Lifetime, out var living))
        {
            BindIdentity(state, identity, living);
            return living;
        }
        if (identity.Source != 5 && state.Identities.TryGetValue(identity, out var retained))
        {
            if (current.Lifetime != 0)
                state.LivingActors[current.Lifetime] = retained;
            return retained;
        }
        return current;
    }

    public void BindIdentity(ActorContinuityKey identity, LogicalActorKey actor)
        => BindIdentity(GetState(getOwner()), identity, actor);

    private static void BindIdentity(CharacterState state, ActorContinuityKey identity, LogicalActorKey actor)
    {
        if (identity.Source != 5)
            state.Identities[identity] = actor;
        if (actor.Lifetime != 0)
            state.LivingActors[actor.Lifetime] = actor;
    }

    public void Register(ActorSnapshot actor)
        => Register(GetState(getOwner()), actor);

    private static void Register(CharacterState state, ActorSnapshot actor)
    {
        if (actor.ContinuityKey is { } identity)
            BindIdentity(state, identity, actor.LogicalKey);
    }

    private static void RememberModifiedActor(CharacterState state, ActorSnapshot actor)
    {
        Register(state, actor);
        if (state.ModifiedActors.TryGetValue(actor.LogicalKey, out var previous))
            actor = actor with { CurrentAppearance = actor.CurrentAppearance ?? previous.Entry.Current.CurrentAppearance };
        var entry = new ActorEntry(actor.LogicalKey, actor.Name, actor.ObjectKind, actor.IsLocalPlayer, [actor], actor.IsOwnMinion);
        if (previous is null)
            ForgetModifiedPinTarget(state, entry);
        state.ModifiedActors[actor.LogicalKey] = new(entry, PinnedOutfitConfiguration.CreateAppearanceIdentity(entry),
            IsSupportActor: previous is { IsSupportActor: true } && previous.Entry.Current.Instance == actor.Instance);
    }

    private static void ForgetModifiedPinTarget(CharacterState state, ActorEntry entry)
    {
        foreach (var (key, previous) in state.ModifiedActors)
            if (previous.Identity.Matches(entry))
                state.ModifiedActors.Remove(key);
    }

    public void RecordModel(ActorSnapshot actor, AppearanceData appearance)
        => RecordModel(actor, appearance, modelSearchWeaponJob: null);

    internal void RecordPinAppearance(ActorSnapshot actor, AppearanceData appearance)
        => RecordModel(actor, appearance, modelSearchWeaponJob: null, equipmentEdited: true,
            pinWeaponJob: actor.ObjectKind == Dalamud.Game.ClientState.Objects.Enums.ObjectKind.Pc ? actor.ClassJob : null);

    internal void RecordModel(ActorSnapshot actor, AppearanceData appearance, byte? modelSearchWeaponJob,
        bool equipmentEdited = false, bool weaponsEdited = false, byte? pinWeaponJob = null)
    {
        var state = GetState(getOwner());
        var previous = state.Models.GetValueOrDefault(actor.LogicalKey);
        var isLocalModelSearch = modelSearchWeaponJob.HasValue || previous is { IsLocalModelSearch: true };
        var pin = appearance.PinnedWeaponScope;
        if (!isLocalModelSearch && pin is not null)
        {
            // A reapplied pin can carry the live weapons of a different job in its request.
            appearance = appearance.ForWeaponJob(actor.ClassJob);
            if (pin.AppliesTo(actor.ClassJob))
                pinWeaponJob = pin.ClassJob;
        }
        var weaponJob = modelSearchWeaponJob ?? (isLocalModelSearch ? null : pinWeaponJob);
        // Completion receives the original request. Its weapons belong to the
        // capture job, even when the next job is already visible in the registry.
        var freshPlayerCapture = !isLocalModelSearch && !equipmentEdited && pin is null;
        if (weaponsEdited || freshPlayerCapture)
            weaponJob = appearance.CapturedWeaponJob ?? actor.LocalWeaponJob
                ?? (previous?.MainhandJob is not null ? actor.ClassJob : null);
        appearance = appearance.WithoutWeaponRequest();
        state.Weapons.Remove(actor.LogicalKey);
        var retained = RetainModel(previous, appearance, weaponJob, isLocalModelSearch, equipmentEdited);
        state.Models[actor.LogicalKey] = retained;
        var visible = actor.LocalWeaponJob.HasValue
            ? ForCurrentWeaponJob(actor with { CurrentAppearance = null }, retained.Appearance).WithoutWeaponRequest()
            : appearance;
        RememberModifiedActor(state, actor with { CurrentAppearance = visible });
        if (EquipmentDisplayFormatting.CreateHumanOutfit(appearance) is { } outfit)
            state.ColorOutfits[actor.LogicalKey] = outfit;
        else
            state.ColorOutfits.Remove(actor.LogicalKey);
    }

    private static RetainedModel RetainModel(RetainedModel? previous, AppearanceData appearance, byte? weaponJob,
        bool isLocalModelSearch, bool equipmentEdited)
    {
        if (appearance.Category != ModelCategory.Human)
            return new(appearance, null, null);
        if (weaponJob is { } job)
            return new(isLocalModelSearch ? appearance with { UsesGameHeadSettings = false } : appearance,
                job, job, isLocalModelSearch);
        if (previous?.MainhandJob is null && previous?.OffhandJob is null)
            return new(appearance, null, null);

        // The previous model still owns the weapons when the operation carries its equipment forward.
        var saved = previous.Appearance;
        return previous with
        {
            Appearance = appearance with
            {
                Mainhand = saved.Mainhand,
                Offhand = saved.Offhand,
                MainhandDyes = saved.MainhandDyes,
                OffhandDyes = saved.OffhandDyes,
                UsesGameHeadSettings = isLocalModelSearch
                    ? !equipmentEdited && saved.UsesGameHeadSettings : appearance.UsesGameHeadSettings,
            },
        };
    }

    public void RecordOutfit(ActorSnapshot actor, OutfitData outfit)
    {
        var state = GetState(getOwner());
        RememberModifiedActor(state, actor);
        if (state.Models.TryGetValue(actor.LogicalKey, out var model))
            state.Models[actor.LogicalKey] = model with { Appearance = WithOutfit(model.Appearance, outfit) };
    }

    public AppearanceData? GetModel(LogicalActorKey actor) => GetState(getOwner()).Models.GetValueOrDefault(actor)?.Appearance;

    internal static AppearanceData WithScaleColors(AppearanceData target, AppearanceData selected)
    {
        var colors = target.CustomizeColors.RemoveAll(static color => color.IsScale);
        if (target is { Category: ModelCategory.Human, Customize: [6, ..] })
            colors = colors.AddRange(selected.CustomizeColors.Where(static color => color.IsScale));
        return target with { CustomizeColors = colors };
    }

    // Scale colors affect the drawn material only. Never turn an observed outfit into a Create request.
    internal void RecordScaleColors(ActorSnapshot actor, AppearanceData selected)
    {
        var owner = getOwner();
        var state = GetState(owner);
        var key = actor.LogicalKey;
        if (state.Models.TryGetValue(key, out var model))
            state.Models[key] = model with { Appearance = WithScaleColors(model.Appearance, selected) };
        else if (!selected.CustomizeColors.Any(static color => color.IsScale)
            && !state.Weapons.ContainsKey(key) && !HasChangedOutfit(owner, key))
        {
            state.ModifiedActors.Remove(key);
            return;
        }
        RememberModifiedActor(state, actor with { CurrentAppearance = selected });
    }

    internal AppearanceData? GetScaleAppearance(ActorSnapshot actor)
    {
        if (actor.CurrentAppearance is not { Category: ModelCategory.Human, Customize: [6, ..] } current
            || !GetState(getOwner()).ModifiedActors.TryGetValue(actor.LogicalKey, out var modified)
            || modified.Entry.Current.CurrentAppearance is not { } saved
            || !saved.CustomizeColors.Any(static color => color.IsScale))
            return null;
        return WithScaleColors(current, saved);
    }

    internal CustomizeCopyData? GetOriginalCustomize(ActorSnapshot actor, ReadOnlySpan<byte> fieldCustomize)
    {
        var originals = GetState(getOwner()).OriginalCustomize;
        if (originals.TryGetValue((actor.LogicalKey, actor.RepresentationKey), out var saved))
            return saved;
        return actor.IsLocalPlayer && fieldCustomize.Length == 26
            ? new CustomizeCopyData([.. fieldCustomize], []) : null;
    }

    internal CustomizeEditState CreateCustomizeDraft(ActorSnapshot actor, AppearanceData rendered,
        ReadOnlySpan<byte> fieldCustomize = default)
        => new(actor, rendered.Customize, rendered.CustomizeColors, GetOriginalCustomize(actor, fieldCustomize),
            rendered.ExtendedHeight, rendered.ExtendedBust);

    internal void RememberOriginalCustomize(CustomizeEditState draft)
        => GetState(getOwner()).OriginalCustomize.TryAdd((draft.Actor, draft.Representation), draft.GetOriginal());

    internal CustomizeCopyData? RebaseOriginalCustomize(ActorSnapshot actor, CustomizeCopyData? original)
    {
        var originals = GetState(getOwner()).OriginalCustomize;
        var key = (actor.LogicalKey, actor.RepresentationKey);
        if (actor.IsLocalPlayer && originals.TryGetValue(key, out var saved))
            return saved;
        if (original is null)
            originals.Remove(key);
        else
            originals[key] = original;
        return original;
    }

    internal bool HasLocalModelSearchAppearance(LogicalActorKey actor)
        => GetState(getOwner()).Models.GetValueOrDefault(actor) is { IsLocalModelSearch: true };

    internal bool ReleaseModelSearchHeadSettings(LogicalActorKey actor, out AppearanceData appearance)
    {
        appearance = null!;
        var models = GetState(getOwner()).Models;
        if (!models.TryGetValue(actor, out var model) || !model.IsLocalModelSearch
            || model.Appearance.UsesGameHeadSettings)
            return false;

        appearance = model.Appearance with { UsesGameHeadSettings = true };
        models[actor] = model with { Appearance = appearance };
        return true;
    }

    internal AppearanceData ResolveCustomizeEquipment(ActorSnapshot actor, AppearanceData desired)
    {
        if (!desired.UsesRetainedPlayerEquipment
            || GetState(getOwner()).Models.GetValueOrDefault(actor.LogicalKey) is not { IsLocalModelSearch: true } model)
            return desired;

        var equipment = ForCurrentWeaponJob(actor with { CurrentAppearance = null }, model.Appearance);
        return desired with
        {
            Mainhand = equipment.Mainhand,
            Offhand = equipment.Offhand,
            MainhandDyes = equipment.MainhandDyes,
            OffhandDyes = equipment.OffhandDyes,
            UsesGameHeadSettings = equipment.UsesGameHeadSettings,
            UsesRetainedPlayerEquipment = false,
        };
    }

    internal OutfitData? GetRetainedOutfit(LogicalActorKey actor)
    {
        var owner = getOwner();
        return GetState(owner).Models.ContainsKey(actor) ? null
            : Outfits.TryGet(owner, actor, out var outfit) ? outfit.Desired : null;
    }

    internal bool HasWeaponOverride(LogicalActorKey actor) => GetState(getOwner()).Weapons.ContainsKey(actor);

    internal void RecordWeapon(ActorSnapshot actor, bool offhand, ulong weapon, WeaponDyes? dyes = null,
        byte? capturedWeaponJob = null)
    {
        var state = GetState(getOwner());
        RememberModifiedActor(state, actor);
        var job = capturedWeaponJob ?? actor.LocalWeaponJob;
        if (state.Models.TryGetValue(actor.LogicalKey, out var model))
        {
            var appearance = model.Appearance;
            state.Models[actor.LogicalKey] = offhand
                ? model with
                {
                    Appearance = appearance with { Offhand = weapon, OffhandDyes = dyes ?? appearance.OffhandDyes },
                    OffhandJob = job ?? (model.OffhandJob is null ? null : actor.ClassJob),
                }
                : model with
                {
                    Appearance = appearance with { Mainhand = weapon, MainhandDyes = dyes ?? appearance.MainhandDyes },
                    MainhandJob = job ?? (model.MainhandJob is null ? null : actor.ClassJob),
                };
            return;
        }
        var current = state.Weapons.GetValueOrDefault(actor.LogicalKey);
        state.Weapons[actor.LogicalKey] = offhand
            ? current with { Offhand = weapon, OffhandDyes = dyes ?? current.OffhandDyes, OffhandJob = job }
            : current with { Mainhand = weapon, MainhandDyes = dyes ?? current.MainhandDyes, MainhandJob = job };
    }

    internal WeaponDyes GetWeaponDyes(LogicalActorKey actor, bool offhand, ulong? rendered)
    {
        var state = GetState(getOwner());
        ulong? selected;
        WeaponDyes dyes;
        if (state.Models.TryGetValue(actor, out var model))
        {
            selected = offhand ? model.Appearance.Offhand : model.Appearance.Mainhand;
            dyes = offhand ? model.Appearance.OffhandDyes : model.Appearance.MainhandDyes;
        }
        else
        {
            var weapon = state.Weapons.GetValueOrDefault(actor);
            selected = offhand ? weapon.Offhand : weapon.Mainhand;
            dyes = offhand ? weapon.OffhandDyes : weapon.MainhandDyes;
        }
        return selected.HasValue && rendered.HasValue
            && (selected.Value & WeaponSelection.ModelMask) == (rendered.Value & WeaponSelection.ModelMask)
            ? dyes : default;
    }

    internal WeaponDyes GetWeaponDyes(ActorSnapshot actor, bool offhand, ulong? rendered)
    {
        var dyes = GetWeaponDyes(actor.LogicalKey, offhand, rendered);
        if (dyes == default)
            return default;
        var state = GetState(getOwner());
        if (getWeaponPinScope?.Invoke(actor) is { } scope)
        {
            if (!scope.AppliesTo(actor.ClassJob))
                return default;
            // Preserve the pin's precedence for other players. A drawing copy
            // can lose its local flag while the original edit still belongs to us.
            if (actor.LocalWeaponJob is null && state.ModifiedActors.TryGetValue(actor.LogicalKey, out var edited)
                && edited.Entry.Current.LocalWeaponJob is null)
                return dyes;
        }
        return AllowsWeapon(state, actor, offhand) ? dyes : default;
    }

    internal WeaponDyes GetDrawWeaponDyes(ActorSnapshot actor, bool offhand, ulong? rendered)
    {
        if (actor.LocalWeaponJob is not { } job || AllowsWeapon(GetState(getOwner()), actor, offhand))
            return GetWeaponDyes(actor, offhand, rendered);

        // The other job owns the retained hand. Only the draw can use the
        // current pin's color here; registry comparisons still need the observed state.
        if (getWeaponPinScope?.Invoke(actor) is not { } pin || !pin.AppliesTo(job))
            return default;
        var model = (offhand ? pin.Weapons.Offhand : pin.Weapons.Mainhand) & WeaponSelection.ModelMask;
        if (model is null or 0 || model != (rendered & WeaponSelection.ModelMask))
            return default;
        return offhand ? pin.Weapons.OffhandDyes : pin.Weapons.MainhandDyes;
    }

    public AppearanceData? GetRetainedAppearance(ActorSnapshot snapshot)
        => GetModel(snapshot.LogicalKey) is { } model ? ForCurrentWeaponJob(snapshot, model).WithoutWeaponRequest() : null;

    private AppearanceData ForCurrentWeaponJob(ActorSnapshot actor, AppearanceData appearance)
    {
        if (getWeaponPinScope?.Invoke(actor) is { } scope)
            return (appearance with { PinnedWeaponScope = scope }).ForWeaponJob(actor.ClassJob, actor.CurrentAppearance);
        var state = GetState(getOwner());
        var useMainhand = AllowsWeapon(state, actor, false);
        var useOffhand = AllowsWeapon(state, actor, true);
        return useMainhand && useOffhand ? appearance : appearance with
        {
            Mainhand = useMainhand ? appearance.Mainhand : actor.CurrentAppearance?.Mainhand,
            Offhand = useOffhand ? appearance.Offhand : actor.CurrentAppearance?.Offhand,
            MainhandDyes = useMainhand ? appearance.MainhandDyes : actor.CurrentAppearance?.MainhandDyes ?? default,
            OffhandDyes = useOffhand ? appearance.OffhandDyes : actor.CurrentAppearance?.OffhandDyes ?? default,
        };
    }

    internal AppearanceData? GetCreateAppearance(ActorSnapshot actor, uint currentModelId, out bool outfitOnly)
    {
        var appearance = GetCreateAppearance(actor.LogicalKey, currentModelId, out outfitOnly);
        if (appearance is null)
            return null;
        if (appearance.UsesGameHeadSettings)
            appearance = appearance with { HatVisible = null, FacewearModelId = null, VisorToggled = null };
        return ForCurrentWeaponJob(actor with { CurrentAppearance = null }, appearance);
    }

    public AppearanceData? GetCreateAppearance(LogicalActorKey actor, uint currentModelId, out bool outfitOnly)
    {
        var owner = getOwner();
        var state = GetState(owner);
        outfitOnly = false;
        if (state.Models.TryGetValue(actor, out var model))
            return model.Appearance;
        var hasOutfit = Outfits.TryGet(owner, actor, out var outfit);
        var hasWeapons = state.Weapons.TryGetValue(actor, out var selectedWeapons);
        if (!hasOutfit && !hasWeapons)
            return null;
        outfitOnly = true;
        // The existing partial Create path keeps the game's model/customize and applies only populated fields.
        var appearance = AppearanceData.Create(currentModelId, ModelCategory.Human, 0,
            AppearanceCompleteness.ModelOnly, Array.Empty<byte>(), Array.Empty<ulong>(),
            mainhand: selectedWeapons.Mainhand, offhand: selectedWeapons.Offhand)
            with { MainhandDyes = selectedWeapons.MainhandDyes, OffhandDyes = selectedWeapons.OffhandDyes };
        return hasOutfit ? WithOutfit(appearance, outfit.Desired) : appearance;
    }

    internal void ConfirmSupportActor(ActorInstance support)
    {
        if (!characters.TryGetValue(getOwner(), out var state)
            || !state.LivingActors.TryGetValue(support.Lifetime, out var key)
            || !state.ModifiedActors.TryGetValue(key, out var modified)
            || modified.IsSupportActor || modified.Entry.Current.Instance != support)
            return;

        state.ModifiedActors[key] = modified with { IsSupportActor = true };
    }

    internal IReadOnlyList<ActorEntry> GetAbsentModifiedActors(IReadOnlyList<ActorEntry> present,
        IReadOnlyList<ActorEntry> modifiedPresent)
    {
        var owner = getOwner();
        var state = GetState(owner);
        if (state.ModifiedActors.Count == 0)
            return [];
        var presentKeys = present.Select(static actor => actor.Key).ToHashSet();
        return state.ModifiedActors.Values
            .Where(actor => !actor.IsSupportActor && !presentKeys.Contains(actor.Entry.Key)
                && HasRetainedEdit(owner, state, actor.Entry)
                && !modifiedPresent.Any(actor.Identity.Matches))
            .Select(actor => actor.Entry)
            .ToArray();
    }

    private bool HasRetainedEdit(ulong owner, CharacterState state, ActorEntry actor)
        => state.Models.ContainsKey(actor.Key) || (actor.Current.CurrentAppearance is { } appearance
            && (state.Weapons.ContainsKey(actor.Key) || HasChangedOutfit(owner, actor.Key)
                || appearance.CustomizeColors.Any(static color => color.IsScale)));

    private bool HasChangedOutfit(ulong owner, LogicalActorKey actor)
        => Outfits.TryGet(owner, actor, out var outfit)
            && !OutfitDataValueComparer.AreEqual(outfit.Original, outfit.Desired);

    internal AppearanceData? CaptureAbsentPinAppearance(ActorEntry actor)
    {
        var owner = getOwner();
        var state = GetState(owner);
        return state.ModifiedActors[actor.Key].AppearanceBeforeClearingSharedPins
            ?? ComposeRetainedPinAppearance(owner, state, actor.Current);
    }

    internal void RememberSharedAppearanceForBulkPin(PinnedOutfitStore pins)
    {
        var owner = getOwner();
        var state = GetState(owner);
        foreach (var actor in state.ModifiedActors.Values.ToArray())
        {
            var appearance = actor.AppearanceBeforeClearingSharedPins
                ?? ComposeRetainedPinAppearance(owner, state, actor.Entry.Current);
            if (appearance is not null && pins.ApplyCurrentNpcSharingToRetainedPin(actor.Entry, appearance) is { } shared)
                state.ModifiedActors[actor.Entry.Key] = actor with { AppearanceBeforeClearingSharedPins = shared };
        }
    }

    private AppearanceData? ComposeRetainedPinAppearance(ulong owner, CharacterState state, ActorSnapshot actor)
    {
        // An absent actor has no live weapons to substitute for another job.
        var absent = actor.LocalWeaponJob.HasValue ? actor with { CurrentAppearance = null } : actor;
        if (GetRetainedAppearance(absent) is { } model)
            return model;
        var appearance = actor.CurrentAppearance;
        if (appearance is null)
            return null;
        if (Outfits.TryGet(owner, actor.LogicalKey, out var outfit) && appearance.Category == ModelCategory.Human)
            appearance = WithOutfit(appearance, outfit.Desired);
        if (state.Weapons.TryGetValue(actor.LogicalKey, out var weapons))
            appearance = appearance with
            {
                Mainhand = weapons.Mainhand ?? appearance.Mainhand,
                Offhand = weapons.Offhand ?? appearance.Offhand,
                MainhandDyes = weapons.Mainhand is null ? appearance.MainhandDyes : weapons.MainhandDyes,
                OffhandDyes = weapons.Offhand is null ? appearance.OffhandDyes : weapons.OffhandDyes,
            };
        return actor.LocalWeaponJob.HasValue ? ForCurrentWeaponJob(absent, appearance).WithoutWeaponRequest() : appearance;
    }

    internal void RestoreEquipment(ActorSnapshot actor, EquipmentCopyData equipment)
    {
        var state = GetState(getOwner());
        var key = actor.LogicalKey;
        state.ModifiedActors.TryGetValue(key, out var modified);
        var previousJob = modified?.Entry.Kind == Dalamud.Game.ClientState.Objects.Enums.ObjectKind.Pc
            ? modified.Entry.Current.ClassJob : (byte?)null;
        var sameJob = previousJob is null || previousJob == actor.ClassJob;
        if (!sameJob && state.Models.TryGetValue(key, out var previousModel))
        {
            // Unscoped player weapons still belong to the snapshot's job, not the new one.
            state.Models[key] = previousModel with
            {
                MainhandJob = previousModel.MainhandJob ?? previousJob,
                OffhandJob = previousModel.OffhandJob ?? previousJob,
            };
        }
        var main = AllowsWeapon(state, actor, false);
        var off = AllowsWeapon(state, actor, true);
        AppearanceData ReplaceEquipment(AppearanceData saved, bool replaceHands = true) => equipment.ApplyTo(saved) with
        {
            Mainhand = replaceHands && main ? equipment.Mainhand : saved.Mainhand,
            Offhand = replaceHands && off ? equipment.Offhand : saved.Offhand,
            MainhandDyes = replaceHands && main ? equipment.MainhandDyes : saved.MainhandDyes,
            OffhandDyes = replaceHands && off ? equipment.OffhandDyes : saved.OffhandDyes,
            UsesGameHeadSettings = saved.UsesGameHeadSettings,
        };

        if (state.Models.TryGetValue(key, out var model))
        {
            state.Models[key] = model with { Appearance = ReplaceEquipment(model.Appearance) };
            state.ColorOutfits[key] = equipment.Outfit;
        }
        else
        {
            state.ColorOutfits.Remove(key);
            if (state.Weapons.TryGetValue(key, out var weapons))
            {
                if (main) weapons = weapons with { Mainhand = null, MainhandDyes = default, MainhandJob = null };
                if (off) weapons = weapons with { Offhand = null, OffhandDyes = default, OffhandJob = null };
                if (weapons.Mainhand is null && weapons.Offhand is null)
                    state.Weapons.Remove(key);
                else
                    state.Weapons[key] = weapons;
            }
        }
        if (!state.Models.ContainsKey(key) && !state.Weapons.ContainsKey(key)
            && modified?.Entry.Current.CurrentAppearance?.CustomizeColors.Any(static color => color.IsScale) != true)
            state.ModifiedActors.Remove(key);
        else if (modified is not null)
        {
            // Absent actors without a retained model use this snapshot when pinned again.
            var entry = modified.Entry;
            if (entry.Current.CurrentAppearance is { } saved)
            {
                var updated = ReplaceEquipment(saved, sameJob);
                entry = entry with { Representations = [entry.Current with { CurrentAppearance = updated }] };
            }
            state.ModifiedActors[key] = modified with
            {
                Entry = entry,
                AppearanceBeforeClearingSharedPins = modified.AppearanceBeforeClearingSharedPins is { } cached
                    ? ReplaceEquipment(cached, sameJob) : null,
            };
        }
    }

    public void Restore(LogicalActorKey actor) => Restore(actor, null);

    internal void Restore(LogicalActorKey actor, ActorEntry? pinTarget)
    {
        var owner = getOwner();
        var state = GetState(owner);
        state.Models.Remove(actor);
        state.Weapons.Remove(actor);
        state.ColorOutfits.Remove(actor);
        state.ModifiedActors.Remove(actor);
        if (pinTarget is not null)
            ForgetModifiedPinTarget(state, pinTarget);
        foreach (var key in state.OriginalCustomize.Keys.Where(key => key.Actor == actor).ToArray())
            state.OriginalCustomize.Remove(key);
        Outfits.CompleteRestore(owner, actor);
    }

    private static AppearanceData WithOutfit(AppearanceData model, OutfitData outfit)
        => model.WithOutfit(outfit.Equipment.Select(ActorRegistry.ToEquipmentModelValue),
            outfit.VisorToggled, outfit.Facewear.IsAvailable ? outfit.Facewear.ModelId : model.FacewearModelId,
            outfit.HatVisible) with
        {
            ColoredEquipment = outfit.Equipment,
            VieraEarsHidden = outfit.VieraEarsHidden ?? model.VieraEarsHidden,
            UsesGameHeadSettings = false,
        };
}
