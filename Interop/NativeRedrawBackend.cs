using Dalamud.Plugin.Services;
using FFXIVClientStructs.FFXIV.Client.Game.Character;
using FFXIVClientStructs.FFXIV.Client.Game.Object;

namespace ActorMorpher.Interop;

public sealed unsafe class NativeRedrawBackend(
    IObjectTable objectTable,
    NativeDrawObjectInjector drawObjectInjector) : IRedrawBackend
{
    public bool TryDisable(ActorSnapshot actor)
        => TryInvoke(actor, true);

    public bool TryEnable(ActorSnapshot actor, AppearanceData? appearance, Guid operationId)
        => TryInvoke(actor, false, appearance, operationId);

    internal bool TryEnableGameAppearance(ActorSnapshot actor, bool restorePlayer, OutfitData? restoredOutfit)
        => TryInvoke(actor, false, null, Guid.Empty, restorePlayer, restoredOutfit);

    internal static ulong[] RestoreEquipment(Character* field, OutfitData? restoredOutfit)
    {
        var equipment = restoredOutfit is null
            ? field->DrawData.EquipmentModelIds.ToArray().Select(static item => item.Value).ToArray()
            : restoredOutfit.Equipment.Select(ActorRegistry.ToEquipmentModelValue).ToArray();
        if (!(restoredOutfit?.HatVisible ?? !field->DrawData.IsHatHidden))
            equipment[0] = 0;
        return equipment;
    }

    private bool TryInvoke(
        ActorSnapshot expected,
        bool disable,
        AppearanceData? appearance = null,
        Guid operationId = default,
        bool restorePlayer = false,
        OutfitData? restoredOutfit = null)
    {
        var key = expected.RepresentationKey;
        var current = objectTable[key.ObjectIndex];
        if (current is null
            || current.Address == nint.Zero
            || current.GameObjectId != key.GameObjectId
            || current.EntityId != key.EntityId)
            return false;

        var gameObject = (GameObject*)current.Address;
        if (disable)
        {
            gameObject->RenderFlags |= VisibilityFlags.Model;
            gameObject->DisableDraw();
        }
        else
        {
            gameObject->RenderFlags &= ~VisibilityFlags.Model;
            if (appearance is null)
            {
                if (restorePlayer && objectTable.LocalPlayer is { Address: not 0 } player
                    && player.Customize is { Length: 26 } customize)
                    NativeDrawObjectInjector.InvokeLocalRestore(expected, (nint)gameObject, customize,
                        RestoreEquipment((Character*)player.Address, restoredOutfit), () => gameObject->EnableDraw());
                else
                    gameObject->EnableDraw();
                return true;
            }
            else
                return drawObjectInjector.Invoke(operationId, expected, appearance, gameObject);
        }
        return true;
    }
}
