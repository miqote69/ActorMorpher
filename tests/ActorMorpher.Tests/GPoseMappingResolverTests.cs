using System;
using System.Collections.Generic;
using ActorMorpher.Actors;
using ActorMorpher.Appearance;
using ActorMorpher.BulkOutfit;
using ActorMorpher.GPose;
using ActorMorpher.Interop;
using Dalamud.Game.ClientState.Objects.Enums;
using FFXIVClientStructs.FFXIV.Client.Game.Character;
using Xunit;

namespace ActorMorpher.Tests;

public sealed class GPoseMappingResolverTests
{
    [Fact]
    public void ResolvesUniqueRepresentationByGameObjectId()
    {
        var source = Entry(1, 100, 10, 20, "Source");
        var copy = Entry(201, 100, 11, 20, "Source");

        var result = new GPoseMappingResolver().Resolve([source], [source, copy]);

        Assert.Single(result);
        Assert.Equal(source.Key, result[copy.Current.RepresentationKey]);
    }

    [Fact]
    public void SkipsAmbiguousNonNetworkedNpcCopies()
    {
        var source = Entry(1, 100, 0xE0000000, 20, "Same Name", ObjectKind.EventNpc);
        var copyA = Entry(201, 200, 0xE0000000, 20, "Same Name", ObjectKind.EventNpc);
        var copyB = Entry(202, 300, 0xE0000000, 20, "Same Name", ObjectKind.EventNpc);

        var result = new GPoseMappingResolver().Resolve([source], [source, copyA, copyB]);

        Assert.Empty(result);
    }

    [Fact]
    public unsafe void LocalPlayerIsTheControllersCopyEvenWhenAnotherPlayerOccupies201()
    {
        BattleChara player = default, pose = default;
        var source = Entry(0, 100, 10, 0, "Source", isLocalPlayer: true);
        var other = Entry(201, 900, 0xE0000000, 0, "Other");
        Assert.Empty(new GPoseMappingResolver().Resolve([source], [source, other]));
        var copy = Entry(203, 901, 0xE0000000, 0, "GPose Copy");
        ActorSnapshot[] snapshots = [At(source, &player), other.Current, At(copy, &pose)];
        NativeGPose.MapLocalActors(snapshots, (nint)(&player), (nint)(&pose), [], 1);
        Assert.Same(other.Current, snapshots[1]);
        Assert.Equal(source.Key, snapshots[2].LogicalKey);
        Assert.True(snapshots[2].RepresentationKey.IsGPoseRepresentation);
    }

    [Fact]
    public unsafe void LateLocalCompanionUsesFieldPinAndTheLiveCopiesEquipmentOnly()
    {
        BattleChara player = default, pose = default;
        Companion field = default, follower = default, child = default;
        var local = Entry(0, 100, 10, 0, "Player", isLocalPlayer: true);
        var normal = Entry(1, 101, 0xE0000000, 98, "Minfilia", ObjectKind.Companion);
        var minion = At(normal, &field) with { IsOwnMinion = true, MinionOwnerContentId = 777 };
        normal = normal with { IsOwnMinion = true, Representations = [minion] };
        var lyse = Entry(201, 901, 0xE0000000, 98, "Lyse", ObjectKind.Companion);
        var rider = At(lyse, &follower) with { NpcFollower = new(Guid.NewGuid(), Guid.NewGuid(), 201, 901, (ulong)(&follower)) };
        lyse = lyse with { Representations = [rider] };
        var pins = new PinnedOutfitStore(new Configuration(), () => { }, () => 777);
        var pinned = AppearanceData.Create(0, ModelCategory.Human, 0, AppearanceCompleteness.Complete,
            new byte[26], [70610, 0, 66202, 1694564669, 71673, 0, 0, 0, 0, 0], 1, 0, 0, true, 0, true);
        pins.PinCurrent([normal], _ => pinned);
        var other = Entry(3, 103, 0xE0000000, 98, "Other player's minion", ObjectKind.Companion);
        other = other with { Representations = [other.Current with { MinionOwnerContentId = 778 }] };
        ActorEntry[] before = [local, normal, lyse, other];
        Assert.Empty(new GPoseMappingResolver().Resolve(before, before));
        var discovery = new PinnedActorDiscovery();
        long nextScan = 500;
        Assert.Empty(discovery.GetCandidates(before, pins.IsPinned, 0, ref nextScan));

        // The field draw has gone. The controller and the child appear after the initial mapping.
        pose.ContentId = 0;
        pose.CompanionData.CompanionObject = &child;
        child.Owner = &pose;
        var parent = At(Entry(203, 903, 0xE0000000, 0, "Player"), &pose);
        var raw = At(Entry(204, 904, 0xE0000000, 98, "Minfilia", ObjectKind.Companion), &child);
        ActorSnapshot[] frame = [At(local, &player), minion, rider, parent, raw];
        NativeGPose.MapLocalActors(frame, (nint)(&player), (nint)(&pose), before, 1);
        Assert.Same(rider, frame[2]);
        Assert.False(pins.IsPinned(lyse));
        Assert.False(pins.IsPinned(other));
        Assert.Equal(normal.Key, frame[4].LogicalKey);
        Assert.Equal(777UL, frame[4].MinionOwnerContentId);
        var linked = normal with { Representations = [minion, frame[4]] };
        Assert.Empty(new GPoseMappingResolver().Resolve(before, [local, linked, lyse, other]));
        Assert.Empty(discovery.GetCandidates([linked, lyse], pins.IsPinned, 1, ref nextScan));
        var initial = pinned with { Equipment = [0, 74590, 0, 0, 0, 0, 0, 0, 0, 0] };
        var drawn = frame[4] with { CurrentAppearance = initial, EquipmentLoadRevision = 1 };
        linked = linked with { Representations = [minion, drawn] };
        Assert.Same(linked, Assert.Single(discovery.GetCandidates([linked, lyse], pins.IsPinned, 2, ref nextScan)));
        Assert.Same(drawn, RegistryActorResolver.SelectRepresentation(linked, true));
        Assert.Same(minion, RegistryActorResolver.SelectRepresentation(linked, false));
        var fresh = NativeGPose.ReadLocalCopy(raw with { CurrentAppearance = initial }, drawn);
        var rendered = ActorRegistry.DescribeRenderedAppearance(drawn, fresh);
        Assert.Same(initial, rendered);
        Assert.True(pins.TryGetAppearanceForCurrentJob(linked, out var desired));
        Assert.False(PinnedOutfitStore.AppearanceEquals(rendered!, desired));
        Assert.True(PinnedOutfitStore.CanMaintainWithOutfit(rendered!, desired));
        Assert.True(pins.TryGet(linked, out var outfit));
        Assert.Equal(70610UL, ActorRegistry.ToEquipmentModelValue(outfit.Equipment[0]));
        Assert.Empty(discovery.GetCandidates([linked, lyse], pins.IsPinned, 3, ref nextScan));
        Assert.Null(NativeGPose.ReadLocalCopy(raw with { Instance = raw.Instance!.Value with { Lifetime = 999 } }, drawn));
    }

    [Fact]
    public unsafe void FailedPinOnlySuppressesTheSameGPoseMinionUntilItIsRecreated()
    {
        BattleChara player = default, pose = default;
        Companion minion = default, child = default;
        pose.CompanionData.CompanionObject = &child;
        child.Owner = &pose;
        var local = At(Entry(0, 100, 10, 0, "Player", isLocalPlayer: true), &player);
        var parent = At(Entry(203, 903, 0xE0000000, 0, "Player"), &pose);
        var sourceAddress = (nint)(&player);
        var poseAddress = (nint)(&pose);
        var field = Entry(1, 101, 0xE0000000, 98, "Minfilia", ObjectKind.Companion);
        var source = At(field, &minion) with { IsOwnMinion = true, MinionOwnerContentId = 777 };
        field = field with { IsOwnMinion = true, Representations = [source] };
        var initial = AppearanceData.Create(797, ModelCategory.Monster, 0, AppearanceCompleteness.ModelOnly, [], []);
        var outfit = OutfitData.Create(new ArmorAppearance[10], FacewearAppearance.Unavailable, true, false);
        var raw = At(Entry(204, 904, 0xE0000000, 98, "Minfilia", ObjectKind.Companion), &child)
            with { CurrentAppearance = initial };
        ActorEntry WithCopy(ActorEntry previous, long version, ActorSnapshot copy)
        {
            ActorSnapshot[] frame = [local, source, parent, copy];
            NativeGPose.MapLocalActors(frame, sourceAddress, poseAddress, [previous], version);
            return field with { Representations = [source, frame[3]] };
        }
        static long? Link(ActorEntry entry) => PinnedActorDiscovery.GPoseMinion(entry)?.GPoseMinionLinkVersion;
        var first = WithCopy(field, 1, raw);
        var continuous = WithCopy(first, 2, raw);
        var modelFailure = new Plugin.PinObservation<AppearanceData>(initial, Link(first));
        var slotFailure = new Plugin.PinObservation<OutfitData>(outfit, Link(first));
        Assert.True(modelFailure.Matches(initial, Link(continuous), PinnedOutfitStore.AppearanceEquals));
        Assert.True(slotFailure.Matches(outfit, Link(continuous), OutfitDataValueComparer.AreEqual));
        var replacement = WithCopy(continuous, 3, raw with { Instance = raw.Instance!.Value with { Lifetime = 2 } });
        // With the copy absent in the previous frame, even reuse of all IDs and the address
        // must not let a late cancellation suppress the new appearance.
        var reused = WithCopy(field, 4, raw);
        foreach (var next in new[] { field, replacement, reused })
        {
            Assert.False(modelFailure.Matches(initial, Link(next), PinnedOutfitStore.AppearanceEquals));
            Assert.False(slotFailure.Matches(outfit, Link(next), OutfitDataValueComparer.AreEqual));
        }
        var discovery = new PinnedActorDiscovery();
        long scan = 500;
        Assert.Single(discovery.GetCandidates([first], _ => true, 1, ref scan));
        Assert.Empty(discovery.GetCandidates([continuous], _ => true, 2, ref scan));
        Assert.Single(discovery.GetCandidates([replacement], _ => true, 3, ref scan));
        Assert.Single(discovery.GetCandidates([reused], _ => true, 4, ref scan));
        var switching = WithCopy(reused, 5, raw with { MinionSwitchPending = true });
        Assert.Empty(discovery.GetCandidates([switching], _ => true, 500, ref scan));
    }

    [Fact]
    public unsafe void CompanionMustBelongToThisPosePlayerAndMatchTheFieldRow()
    {
        BattleChara player = default, pose = default, other = default;
        Companion field = default, child = default;
        var pc = At(Entry(0, 100, 10, 0, "Player", isLocalPlayer: true), &player);
        var parent = At(Entry(201, 901, 0xE0000000, 0, "Player"), &pose);
        var minion = At(Entry(1, 101, 0xE0000000, 98, "Minion", ObjectKind.Companion), &field)
            with { IsOwnMinion = true, MinionOwnerContentId = 777 };
        var copy = At(Entry(202, 902, 0xE0000000, 98, "Minion", ObjectKind.Companion), &child);
        pose.CompanionData.CompanionObject = &child;
        child.Owner = &other;
        var fieldAddress = (nint)(&player);
        var poseAddress = (nint)(&pose);
        ActorSnapshot Map(ActorSnapshot candidate)
        {
            ActorSnapshot[] frame = [pc, minion, parent, candidate];
            NativeGPose.MapLocalActors(frame, fieldAddress, poseAddress, [], 1);
            return frame[3];
        }
        Assert.Same(copy, Map(copy));
        child.Owner = &pose;
        Assert.False(Map(copy with { BaseId = 145 }).RepresentationKey.IsGPoseRepresentation);
        Assert.True(Map(copy).RepresentationKey.IsGPoseRepresentation);
        pose.CompanionData.CompanionObject = null;
        Assert.Same(copy, Map(copy));
    }

    private static unsafe ActorSnapshot At(ActorEntry entry, void* address)
        => entry.Current with
        {
            Instance = new(new(entry.Key.OriginalObjectIndex, entry.GameObjectId, (ulong)address), 1, entry.EntityId),
        };

    [Fact]
    public void DoesNotUseGPosePlayerSlotForNonPlayerObjects()
    {
        var source = Entry(1, 100, 10, 20, "Source", isLocalPlayer: true);
        var copy = Entry(201, 900, 0xE0000000, 20, "Copy", ObjectKind.EventNpc);

        var result = new GPoseMappingResolver().Resolve([source], [source, copy]);

        Assert.Empty(result);
    }

    [Fact]
    public void ResolvesUniquePlayerCopiesByStableAppearanceWhenModelsDiffer()
    {
        var first = Entry(1, 100, 10, 0, "First", modelCharaId: 10, race: 1, gender: 0);
        var second = Entry(2, 200, 20, 0, "Second", modelCharaId: 20, race: 2, gender: 1);
        var firstCopy = Entry(201, 900, 0xE0000000, 0, "First", modelCharaId: 99, race: 1, gender: 0);
        var secondCopy = Entry(202, 901, 0xE0000000, 0, "Second", modelCharaId: 98, race: 2, gender: 1);

        var result = new GPoseMappingResolver().Resolve(
            [first, second],
            [first, second, firstCopy, secondCopy]);

        Assert.Equal(first.Key, result[firstCopy.Current.RepresentationKey]);
        Assert.Equal(second.Key, result[secondCopy.Current.RepresentationKey]);
    }

    private static ActorEntry Entry(
        ushort index,
        ulong gameObjectId,
        uint entityId,
        uint baseId,
        string name,
        ObjectKind kind = ObjectKind.Pc,
        bool isLocalPlayer = false,
        uint modelCharaId = 0,
        byte race = 1,
        byte gender = 0)
    {
        var logical = new LogicalActorKey(index, gameObjectId, entityId, baseId, kind, 30);
        var representation = new ActorRepresentationKey(index, gameObjectId, entityId, false);
        var snapshot = new ActorSnapshot(
            logical,
            representation,
            name,
            kind,
            baseId,
            modelCharaId,
            race,
            gender,
            1,
            0,
            0,
            isLocalPlayer);
        return new ActorEntry(logical, name, kind, isLocalPlayer, new List<ActorSnapshot> { snapshot });
    }
}
