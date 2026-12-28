using Dalamud.Game.ClientState.Objects.Enums;
using ActorMorpher.Appearance;
using System.Numerics;

namespace ActorMorpher.Actors;

public sealed record ActorSnapshot(
    LogicalActorKey LogicalKey,
    ActorRepresentationKey RepresentationKey,
    string Name,
    ObjectKind ObjectKind,
    uint BaseId,
    uint ModelCharaId,
    byte? Race,
    byte? Gender,
    byte? BodyType,
    byte ClassJob,
    byte Level,
    bool IsLocalPlayer,
    bool IsOwnMinion = false,
    AppearanceData? CurrentAppearance = null,
    bool IsAppearanceManaged = false)
{
    public Vector3 Position { get; init; }
    public ActorContinuityKey? ContinuityKey { get; init; }
    public NpcAttachmentKey? NpcAttachment { get; init; }
    public ulong MinionOwnerContentId { get; init; }
    internal NpcFollowerIdentity? NpcFollower { get; init; }
    internal ActorInstance? Instance { get; init; }
    internal long? GPoseMinionLinkVersion { get; init; }
    internal long EquipmentLoadRevision { get; init; }
    internal bool MinionSwitchPending { get; init; }
    internal bool OnlyScaleColorsManaged { get; init; }
    internal bool IsModelManaged => IsAppearanceManaged && !OnlyScaleColorsManaged;

    private bool HasLocalWeaponSource { get; init; }
    internal byte? LocalWeaponJob => ObjectKind == ObjectKind.Pc && (IsLocalPlayer || HasLocalWeaponSource) ? ClassJob : null;

    internal ActorSnapshot WithLocalWeaponJob(ulong localGameObjectId, ulong localContentId, byte classJob)
    {
        // GPose and cutscene copies can have their own object ID and a zero ClassJob.
        if (ObjectKind != ObjectKind.Pc || (!IsLocalPlayer
            && !(localGameObjectId != 0 && LogicalKey.GameObjectId == localGameObjectId)
            && !(LogicalKey.Continuity is { Source: 1, Id: not 0 } source && source.Id == localContentId)))
            return this;
        return IsLocalPlayer && ClassJob == classJob ? this : this with { HasLocalWeaponSource = true, ClassJob = classJob };
    }

    public ActorSnapshot WithVisibleHumanCustomize(byte race, byte gender, byte bodyType)
        => this with { Race = race, Gender = gender, BodyType = bodyType };
}
