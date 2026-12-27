namespace ActorMorpher;

public sealed partial class Plugin
{
    private readonly Dictionary<Guid, (EquipmentCopyData Data, OutfitData? Original)> equipmentCopyOperations = new();
    internal event Action<Guid, bool>? EquipmentOperationCompleted;

    internal bool StartActorEquipmentRestore(ActorSnapshot selected, Action<bool> completed)
        => bulkOutfitService.StartActorRestore([selected.LogicalKey], actor =>
        {
            var restored = !appearanceApplyService.IsPending(actor)
                && actorResolver.TryResolve(actor, selected.RepresentationKey, out var current)
                && actorRegistry.TryGet(actor, out var entry)
                && actorRegistry.CaptureCurrentAppearance(current) is { Category: ModelCategory.Human } rendered
                && appearanceMemory.TryCapture(current, out var game)
                && game.Category == ModelCategory.Human
                && RestoreActorEquipment(ResolveWeaponActor(current), entry, rendered, game);
            completed(restored);
            return restored;
        }, out _);

    private bool RestoreActorEquipment(ActorSnapshot actor, ActorEntry entry, AppearanceData rendered, AppearanceData game)
    {
        var key = actor.LogicalKey;
        appearancePersistence.Outfits.TryGet(key, out var state);
        if (!bulkOutfitService.TryResolveOriginalOutfit(actor, state?.Original, out var original))
            return false;

        // Apply only the armor to the existing draw. Both paths below share the same per-hand restore.
        var restorePlayer = actor.IsLocalPlayer;
        if (restorePlayer && state is null && actor.RepresentationKey.IsGPoseRepresentation)
            original = outfitMemory.WithFieldArmor(original);
        var attached = outfitMemory.TryPasteAttachedEquipment(actor, EquipmentCopyData.FromOutfit(original), restorePlayer);
        if (!(attached ?? outfitMemory.TryApply(actor, original, restorePlayer)))
            return false;
        if (game.Mainhand is { } main && (rendered.Mainhand != main || rendered.MainhandDyes != game.MainhandDyes)
            && !outfitMemory.TryApplyWeapon(actor, false, main, game.MainhandDyes, clearColors: true))
            return false;
        if (game.Offhand is { } off && (rendered.Offhand != off || rendered.OffhandDyes != game.OffhandDyes)
            && !outfitMemory.TryApplyWeapon(actor, true, off, game.OffhandDyes, clearColors: true))
            return false;

        var equipment = EquipmentCopyData.FromOutfit(original, game.Mainhand, game.Offhand,
            game.MainhandDyes, game.OffhandDyes);
        bulkOutfitService.ForgetOverride(key);
        appearancePersistence.RestoreEquipment(actor, equipment);
        pinnedOutfitStore.RestoreEquipment(entry, equipment, actor.LocalWeaponJob);
        if (appearancePersistence.GetRetainedAppearance(actor with { CurrentAppearance = equipment.ApplyTo(rendered) }) is { } updated)
            actorRegistry.RecordAppliedAppearance(key, actor.RepresentationKey, updated);
        return true;
    }

    public void PasteEquipmentToSource(EquipmentCopyData data)
        => bulkOutfitService.SetSourceOutfit(data.Outfit);

    public bool TryCopyEquipment(ActorSnapshot source, out EquipmentCopyData data, out string message)
    {
        data = null!;
        if (!actorResolver.TryResolve(source.LogicalKey, source.RepresentationKey, out var current)
            || !EquipmentCopyData.TryCreate(actorRegistry.CaptureCustomizeAppearance(current), out data))
        {
            message = "The selected actor's equipment is not available.";
            return false;
        }
        message = string.Empty;
        return true;
    }

    public bool TryPasteEquipment(ActorSnapshot target, EquipmentCopyData data,
        out Guid operationId, out string message)
    {
        operationId = Guid.Empty;
        if (!actorResolver.TryResolve(target.LogicalKey, target.RepresentationKey, out var current)
            || actorRegistry.CaptureCustomizeAppearance(current) is not { } appearance
            || !EquipmentCopyData.CanCopy(appearance))
        {
            message = "The selected actor's equipment is not available.";
            return false;
        }
        current = ResolveWeaponActor(current);
        var desired = data.ApplyTo(appearance).WithCapturedWeaponJob(current.LocalWeaponJob);
        OutfitData? original = null;
        if (appearancePersistence.Outfits.TryGet(current.LogicalKey, out var retainedOutfit))
            original = retainedOutfit.Original;
        else if (appearancePersistence.GetModel(current.LogicalKey) is null
            && !outfitMemory.TryCapture(current, out original))
        {
            message = "The selected actor's original equipment is not available.";
            return false;
        }
        if (!appearanceApplyService.TryApplyEquipmentPaste(current, desired,
                actor => outfitMemory.TryPasteAttachedEquipment(actor, data), out operationId, out message))
            return false;
        equipmentCopyOperations.Add(operationId, (data, original));
        restoreStatus = string.Empty;
        return true;
    }

    // Called before the general appearance completion handler so publication and
    // existing-pin updates happen once, before the equipment UI receives completion.
    private bool HandleEquipmentOperationCompleted(Guid operationId, LogicalActorKey actor,
        ActorRepresentationKey representation, AppearanceData applied, bool succeeded, bool maintenance)
    {
        if (!equipmentCopyOperations.Remove(operationId, out var request)) return false;
        var published = false;
        if (actorResolver.TryResolve(actor, representation, out var current)
            && CanPublishAppearanceCompletion(succeeded, representation, current))
        {
            current = ResolveWeaponActor(current);
            var appearance = CreatePublishedAppearance(applied).ForPublication(current.ClassJob);
            published = appearancePersistence.GetModel(actor) is null
                || actorRegistry.RecordAppliedAppearance(actor, representation, appearance);
            if (published)
            {
                if (applied.CapturedWeaponJob.HasValue)
                    current = current with { CurrentAppearance = appearance };
                RecordEquipmentCopy(appearancePersistence, current, request.Data, request.Original, applied.CapturedWeaponJob);
                drawObjectInjector.EnablePersistentAppearance(current);
            }
            if (published && !maintenance && !ShareNpcEquipment(current, request.Data)
                && actorRegistry.TryGet(actor, out var entry))
                pinnedOutfitStore.UpdateEquipment(entry, request.Data, applied.CapturedWeaponJob, current.LocalWeaponJob);
        }
        EquipmentOperationCompleted?.Invoke(operationId, published);
        return true;
    }

    internal static void RecordEquipmentCopy(ActorAppearancePersistence persistence, ActorSnapshot actor,
        EquipmentCopyData data, OutfitData? original, byte? capturedWeaponJob = null)
    {
        var outfit = data.Outfit;
        if (original is not null)
            persistence.Outfits.SetDesired(actor.LogicalKey, original, outfit);
        if (persistence.GetModel(actor.LogicalKey) is { } existingModel)
            persistence.RecordModel(actor, data.ApplyTo(existingModel).WithCapturedWeaponJob(capturedWeaponJob), modelSearchWeaponJob: null,
                equipmentEdited: true, weaponsEdited: data.IncludesWeapons);
        else
        {
            persistence.RecordOutfit(actor, outfit);
            if (data.IncludesWeapons && data.Mainhand is { } mainhand)
                persistence.RecordWeapon(actor, false, mainhand, data.MainhandDyes, capturedWeaponJob);
            if (data.IncludesWeapons && data.Offhand is { } offhand)
                persistence.RecordWeapon(actor, true, offhand, data.OffhandDyes, capturedWeaponJob);
        }
        persistence.SetColorOutfit(actor.LogicalKey, outfit);
    }
}
