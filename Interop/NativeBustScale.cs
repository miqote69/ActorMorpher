using System.Numerics;
using Dalamud.Plugin.Services;
using FFXIVClientStructs.FFXIV.Client.Game.Object;
using FFXIVClientStructs.FFXIV.Client.Graphics.Scene;

namespace ActorMorpher.Interop;

internal sealed unsafe class NativeBustScale(Func<AppearanceData, Vector3> calculate)
{
    // Human.UpdateDrawData writes the three contiguous RSP floats here. The next
    // float, at 0x74, belongs to the tail/ears and must not be overwritten.
    private const int BustOffset = 0x68;
    private readonly record struct Pending(ActorRepresentationKey Key, nint Owner, nint Model, Vector3 Scale);
    private readonly Dictionary<ushort, Pending> pending = new();

    internal void Apply(ActorRepresentationKey key, GameObject* owner, CharacterBase* model, AppearanceData appearance)
    {
        pending.Remove(key.ObjectIndex);
        if (appearance.ExtendedBust is null || appearance.Category != ModelCategory.Human
            || appearance.Customize[1] != 1 || model is null)
            return;

        var scale = calculate(appearance);
        // EnableDraw may have replaced the model returned by Create.
        var current = owner->GetCharacterBase();
        if (current != model || current->GetModelType() != CharacterBase.ModelType.Human) return;
        // Create can return before the skeleton has attached its deformer.
        if (!TryWrite((Human*)current, scale))
            pending[key.ObjectIndex] = new(key, (nint)owner, (nint)current, scale);
    }

    internal void FinishLoading(IObjectTable objects, uint territory)
    {
        foreach (var (index, item) in pending)
        {
            var obj = objects[index];
            if (obj is not null && obj.Address == item.Owner && obj.GameObjectId == item.Key.GameObjectId
                && obj.EntityId == item.Key.EntityId && item.Key.TerritoryId == territory)
            {
                var model = ((GameObject*)obj.Address)->GetCharacterBase();
                if ((nint)model == item.Model && model->GetModelType() == CharacterBase.ModelType.Human
                    && !TryWrite((Human*)model, item.Scale))
                    continue;
            }
            pending.Remove(index);
        }
    }

    internal static bool TryWrite(Human* human, Vector3 scale)
    {
        if (human->Customize.Sex != 1) return true;
        var deformer = (byte*)human->PostBoneDeformer;
        if (deformer is null) return false;
        *(Vector3*)(deformer + BustOffset) = scale;
        return true;
    }
}
