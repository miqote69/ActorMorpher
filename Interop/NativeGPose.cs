using Dalamud.Game.ClientState.Objects.Enums;
using FFXIVClientStructs.FFXIV.Client.Game.Character;
using FFXIVClientStructs.FFXIV.Client.Game.Event;

namespace ActorMorpher.Interop;

internal static unsafe class NativeGPose
{
    // Game 2026.11.25: AddCharacterToGPose records the local player's copy here.
    // The controller can point at a different slot when other client actors exist.
    private const int LocalPlayerOffset = 0x3508;

    internal static nint LocalPlayerAddress()
    {
        var events = EventFramework.Instance();
        if (events == null)
            return 0;
        var controller = &events->EventSceneModule.EventGPoseController;
        return *(nint*)((byte*)controller + LocalPlayerOffset);
    }

    // Only dereference objects present in this frame's validated object table.
    internal static void MapLocalActors(ActorSnapshot[] snapshots, nint fieldPlayer, nint posePlayer,
        IReadOnlyList<ActorEntry> previous, long version)
    {
        if (fieldPlayer == 0 || posePlayer == 0 || posePlayer == fieldPlayer)
            return;
        var source = Array.Find(snapshots, s => s.ObjectKind == ObjectKind.Pc
            && s.Instance?.Object.Address == (ulong)fieldPlayer);
        var playerIndex = Array.FindIndex(snapshots, s => s.ObjectKind == ObjectKind.Pc
            && s.Instance?.Object.Address == (ulong)posePlayer);
        if (source is null || playerIndex < 0)
            return;
        snapshots[playerIndex] = AsLocalCopy(snapshots[playerIndex], source);

        var player = (BattleChara*)posePlayer;
        var companion = player->CompanionData.CompanionObject;
        if (companion == null)
            return;
        var address = (ulong)companion;
        var childIndex = Array.FindIndex(snapshots, s => s.ObjectKind == ObjectKind.Companion
            && s.Instance?.Object.Address == address && s.NpcFollower is null && !s.IsOwnMinion);
        if (childIndex < 0 || companion->Owner != player)
            return;
        var child = snapshots[childIndex];
        var minion = Array.Find(snapshots, s => s.IsOwnMinion && s.NpcFollower is null
            && s.BaseId == child.BaseId && s.MinionOwnerContentId != 0);
        if (minion is null)
            return;

        // A later GPose session can reuse the same address and IDs without an observed destructor.
        // Keep the first publication only while this child is continuously linked to the same minion.
        var last = previous.FirstOrDefault(actor => actor.IsOwnMinion && actor.Key == minion.LogicalKey)
            ?.Representations.FirstOrDefault(s => s.GPoseMinionLinkVersion.HasValue && s.Instance == child.Instance);
        snapshots[childIndex] = AsLocalCopy(child, minion) with
        {
            GPoseMinionLinkVersion = last?.GPoseMinionLinkVersion ?? version,
        };
    }

    internal static ActorSnapshot? ReadLocalCopy(ActorSnapshot fresh, ActorSnapshot expected)
    {
        // A fresh read uses the copy's physical key. A reused slot must not inherit the field key.
        if (expected.Instance is null || expected.Instance != fresh.Instance
            || expected.ObjectKind != fresh.ObjectKind || expected.BaseId != fresh.BaseId
            || expected.RepresentationKey.TerritoryId != fresh.RepresentationKey.TerritoryId)
            return null;
        return AsLocalCopy(fresh, expected) with { GPoseMinionLinkVersion = expected.GPoseMinionLinkVersion };
    }

    private static ActorSnapshot AsLocalCopy(ActorSnapshot copy, ActorSnapshot source)
        => copy with
        {
            LogicalKey = source.LogicalKey,
            RepresentationKey = copy.RepresentationKey with { IsGPoseRepresentation = true },
            ContinuityKey = null,
            IsLocalPlayer = source.IsLocalPlayer,
            IsOwnMinion = source.IsOwnMinion,
            MinionOwnerContentId = source.MinionOwnerContentId,
        };
}
