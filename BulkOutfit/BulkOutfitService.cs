using ActorMorpher.Interop;
using Dalamud.Plugin.Services;

namespace ActorMorpher.BulkOutfit;

public sealed class BulkOutfitService : IDisposable
{
    private readonly IFramework? framework;
    private readonly IActorResolver resolver;
    private readonly IOutfitMemory memory;
    private readonly IClientContext context;
    private readonly OutfitOverrideStore store;
    private readonly IDiagnosticLog diagnostics;
    private readonly UnequipPlanBuilder unequipBuilder = new();
    private readonly IUnequipAppearanceProvider unequipProvider = new VerifiedUnequipAppearanceProvider();
    private readonly HashSet<LogicalActorKey> pendingReapply = new();
    private BulkOperation? operation;
    private OutfitData? operationOutfit;
    private bool operationUsesEmptySource;
    private Func<LogicalActorKey, bool>? operationActorRestore;
    private ActorRepresentationKey? operationTargetRepresentation;
    private uint lastTerritory;
    private bool disposed;

    public BulkOutfitService(
        IFramework framework,
        IActorResolver resolver,
        IOutfitMemory memory,
        IClientContext context,
        OutfitOverrideStore store,
        IDiagnosticLog diagnostics)
        : this(resolver, memory, context, store, diagnostics)
    {
        this.framework = framework;
        framework.Update += OnFrameworkUpdate;
    }

    public BulkOutfitService(
        IActorResolver resolver,
        IOutfitMemory memory,
        IClientContext context,
        OutfitOverrideStore store,
        IDiagnosticLog diagnostics)
    {
        this.resolver = resolver;
        this.memory = memory;
        ApplyOriginalOutfit = memory.TryApply;
        this.context = context;
        this.store = store;
        this.diagnostics = diagnostics;
    }

    public OutfitData? SourceOutfit { get; private set; } = OutfitData.Create(
        new ArmorAppearance[Enum.GetValues<OutfitSlot>().Length],
        new FacewearAppearance(true, 0), true, false);
    public BulkOperation? CurrentOperation => operation;
    public OutfitOverrideStore Store => store;
    public string LastStatus { get; private set; } = string.Empty;
    public event Action<LogicalActorKey, BulkOperationType, OutfitData?, bool>? ActorOperationCompleted;
    internal Func<LogicalActorKey, bool>? RestoreWithGameHeadSettings { get; set; }
    internal Func<ActorSnapshot, OutfitData, bool> ApplyOriginalOutfit { get; set; }

    internal bool TryResolveOperationActor(LogicalActorKey key, out ActorSnapshot actor)
        => operationTargetRepresentation is { } representation
            ? resolver.TryResolve(key, representation, out actor)
            : resolver.TryResolve(key, out actor);

    public bool TryCaptureOutfit(LogicalActorKey actorKey, out OutfitData outfit)
    {
        if (!disposed
            && resolver.TryResolve(actorKey, out var actor)
            && memory.TryCaptureRendered(actor, out outfit))
            return true;
        outfit = null!;
        return false;
    }

    public bool RefreshSource(LogicalActorKey actorKey, out string message, ActorRepresentationKey? representation = null)
    {
        if (disposed)
        {
            message = "Bulk Outfit services are shutting down.";
            return false;
        }
        var resolved = representation is { } selected
            ? resolver.TryResolve(actorKey, selected, out var actor)
            : resolver.TryResolve(actorKey, out actor);
        if (!resolved || !memory.TryCaptureRendered(actor, out var outfit))
        {
            SourceOutfit = null;
            message = representation is null
                ? "The current local player Human outfit is unavailable."
                : "The current target Human outfit is unavailable.";
            return false;
        }
        SourceOutfit = outfit;
        message = "Source outfit refreshed.";
        LastStatus = message;
        return true;
    }

    public void SetSourceOutfit(OutfitData outfit)
        => SourceOutfit = outfit;

    public void SetSourceEquipment(IEnumerable<ArmorAppearance> equipment)
    {
        SourceOutfit = OutfitData.Create(equipment,
            SourceOutfit?.Facewear ?? new FacewearAppearance(true, 0),
            true, SourceOutfit?.VisorToggled ?? false) with { VieraEarsHidden = SourceOutfit?.VieraEarsHidden };
    }

    public bool TryUnequipSourceSlot(OutfitSlot slot, out string message)
    {
        if (SourceOutfit is null)
        {
            message = "Refresh the source outfit before editing it.";
            return false;
        }
        if (!unequipProvider.TryGetNothing(slot, out var emptyAppearance))
        {
            message = $"The unequipped appearance for {slot} is unavailable.";
            return false;
        }

        SourceOutfit = SourceOutfit with
        {
            Equipment = SourceOutfit.Equipment.SetItem((int)slot, emptyAppearance),
        };
        message = $"Removed {slot} from the source outfit.";
        LastStatus = message;
        return true;
    }

    public void SetSourceColor(OutfitSlot slot, int channel, DyeColor? color)
    {
        if (SourceOutfit is null)
            return;
        var armor = SourceOutfit.Equipment[(int)slot];
        armor = channel == 0 ? armor with { Color1 = color } : armor with { Color2 = color };
        SourceOutfit = SourceOutfit with { Equipment = SourceOutfit.Equipment.SetItem((int)slot, armor) };
    }

    public void ClearSourceDye(OutfitSlot slot, int channel)
    {
        if (SourceOutfit is null)
            return;
        var armor = SourceOutfit.Equipment[(int)slot];
        armor = channel == 0 ? armor with { Stain1 = 0, Color1 = null }
            : armor with { Stain2 = 0, Color2 = null };
        SourceOutfit = SourceOutfit with { Equipment = SourceOutfit.Equipment.SetItem((int)slot, armor) };
    }

    public bool SelectEquipment(EquipmentChoiceKey choice, LogicalActorKey? actor, out string message)
    {
        if (actor is { } key)
        {
            if (!TryCaptureOutfit(key, out var current))
            {
                message = "Actor outfit is unavailable.";
                return false;
            }
            return StartPersistentApply(key, EquipmentChoice.Replace(current, choice), out message);
        }
        if (SourceOutfit is null)
        {
            message = "Refresh the source outfit before editing it.";
            return false;
        }
        SourceOutfit = EquipmentChoice.Replace(SourceOutfit, choice);
        message = "Source outfit updated.";
        return true;
    }

    public bool SelectHeadgearSetting(HeadgearSetting setting, bool value, LogicalActorKey? actor, out string message)
    {
        if (actor is { } key)
        {
            if (!TryCaptureOutfit(key, out var current))
            {
                message = "Actor outfit is unavailable.";
                return false;
            }
            return StartPersistentApply(key, HeadgearSettings.Change(current, setting, value), out message);
        }
        if (SourceOutfit is null)
        {
            message = "Source outfit is unavailable.";
            return false;
        }
        SourceOutfit = HeadgearSettings.Change(SourceOutfit, setting, value);
        message = "Source outfit updated.";
        return true;
    }

    public bool IsOutfitModified(LogicalActorKey actorKey)
    {
        if (disposed
            || !store.TryGet(actorKey, out var state)
            || !resolver.TryResolve(actorKey, out var actor)
            || !memory.TryCaptureRendered(actor, out var current))
            return false;

        return !OutfitDataValueComparer.AreEqual(current, state.Original);
    }

    public bool StartApply(IReadOnlyList<LogicalActorKey> targets, out string message)
    {
        return Start(
            BulkOperationType.ApplyOutfit,
            targets,
            SourceOutfit,
            out message,
            SourceOutfit is null);
    }

    public bool StartUnequip(IReadOnlyList<LogicalActorKey> targets, out string message)
    {
        if (targets.Count == 0)
        {
            message = "No eligible Human actors matched the filters.";
            return false;
        }
        return Start(BulkOperationType.UnequipAll, targets, null, out message);
    }

    public bool StartApplyToTarget(ActorSnapshot target, out string message)
        => Start(BulkOperationType.ApplyOutfit, [target.LogicalKey], SourceOutfit, out message,
            SourceOutfit is null, target.RepresentationKey);

    public bool StartRestore(out string message)
        => Start(BulkOperationType.Restore, store.States.Keys.ToArray(), null, out message);

    public bool StartRestore(IReadOnlyList<LogicalActorKey> targets, out string message)
        => Start(BulkOperationType.Restore, targets, null, out message);

    public bool StartRestore(LogicalActorKey actor, out string message)
        => Start(BulkOperationType.Restore, [actor], null, out message);

    internal bool StartActorRestore(IReadOnlyList<LogicalActorKey> targets,
        Func<LogicalActorKey, bool> restore, out string message)
    {
        if (!Start(BulkOperationType.Restore, targets, null, out message))
            return false;
        operationActorRestore = restore;
        return true;
    }

    internal bool RestoreOriginalOutfitNow(LogicalActorKey key)
    {
        if (!resolver.TryResolve(key, out var actor) || !memory.TryCaptureRendered(actor, out _)
            || !store.TryGet(key, out var state))
            return false;
        if (!TryApplyOriginalOutfit(actor, state.Original, out _))
            return false;
        store.CompleteRestore(key);
        return true;
    }

    private bool TryApplyOriginalOutfit(ActorSnapshot actor, OutfitData original, out OutfitData restored)
        => TryResolveOriginalOutfit(actor, original, out restored) && ApplyOriginalOutfit(actor, restored);

    internal bool TryResolveOriginalOutfit(ActorSnapshot actor, OutfitData? original, out OutfitData restored)
    {
        if (original is null)
            return memory.TryCapture(actor, out restored);
        restored = original;
        if (RestoreWithGameHeadSettings?.Invoke(actor.LogicalKey) is true)
        {
            if (!memory.TryCapture(actor, out var game))
                return false;
            restored = original with
            {
                HatVisible = game.HatVisible,
                Facewear = game.Facewear,
                VisorToggled = game.VisorToggled,
            };
        }
        return true;
    }

    public bool StartPersistentApply(LogicalActorKey actor, OutfitData outfit, out string message)
        => Start(BulkOperationType.ApplyOutfit, [actor], outfit, out message);

    internal bool TryApplyDye(ActorSnapshot actor, OutfitSlot slot, int channel, DyeColor? color,
        bool clearDye, out OutfitData desired, out bool confirmed)
    {
        desired = null!;
        confirmed = false;
        if (!memory.TryCaptureRendered(actor, out var current))
            return false;
        store.TryGet(actor.LogicalKey, out var previous);
        var original = previous?.Original ?? current;
        if (previous is null && actor.IsAppearanceManaged && !memory.TryCapture(actor, out original))
            return false;
        desired = current with { Equipment = current.Equipment.SetItem((int)slot,
            current.Equipment[(int)slot].WithDye(channel, color, clearDye)) };
        if (!memory.TryApplyDye(actor, slot, channel, desired, out confirmed))
            return false;
        store.SetDesired(actor.LogicalKey, original, desired);
        return true;
    }

    public void ForgetOverride(LogicalActorKey actor)
    {
        pendingReapply.Remove(actor);
        store.CompleteRestore(actor);
    }

    public void Cancel()
    {
        operation?.RequestCancel();
        LastStatus = "Cancellation requested.";
    }

    public void Reapply(LogicalActorKey key)
    {
        if (!store.TryGet(key, out _))
            return;
        pendingReapply.Add(key);
        TryStartPendingReapply();
    }

    public void ReapplyAll()
    {
        pendingReapply.UnionWith(store.States.Keys);
        TryStartPendingReapply();
    }

    public void ReapplyWithoutAppearanceOverrides(IReadOnlyCollection<LogicalActorKey> appearanceOverrides)
    {
        var excluded = appearanceOverrides.ToHashSet();
        pendingReapply.UnionWith(store.States.Keys.Where(key => !excluded.Contains(key)));
        TryStartPendingReapply();
    }

    public void Dispose()
    {
        if (disposed)
            return;
        disposed = true;
        if (framework is not null)
            framework.Update -= OnFrameworkUpdate;
        operation = null;
        operationOutfit = null;
        operationUsesEmptySource = false;
        operationActorRestore = null;
        operationTargetRepresentation = null;
        pendingReapply.Clear();
        SourceOutfit = null;
        store.Clear();
    }

    private bool Start(
        BulkOperationType type,
        IReadOnlyList<LogicalActorKey> targets,
        OutfitData? outfit,
        out string message,
        bool useEmptySource = false,
        ActorRepresentationKey? targetRepresentation = null)
    {
        if (disposed)
        {
            message = "Bulk Outfit services are shutting down.";
            return false;
        }
        if (operation is not null)
        {
            message = "Another Bulk Outfit operation is already running.";
            return false;
        }
        if (targets.Count == 0)
        {
            message = "There are no actors to process.";
            return false;
        }
        operation = new BulkOperation(type, targets.Distinct().ToArray());
        operationTargetRepresentation = targetRepresentation;
        operationOutfit = outfit;
        operationUsesEmptySource = useEmptySource;
        message = $"Started {type} for {operation.Targets.Count} actors.";
        LastStatus = message;
        var startedEventId = type switch
        {
            BulkOperationType.UnequipAll => DiagnosticEventIds.UnequipBatchStarted,
            BulkOperationType.Restore => DiagnosticEventIds.RestoreBatchStarted,
            _ => DiagnosticEventIds.BulkBatchStarted,
        };
        diagnostics.Write(new DiagnosticLogEntry
        {
            EventId = startedEventId,
            Category = DiagnosticCategory.BulkOutfit,
            Message = message,
            OperationId = $"bulk-{operation.OperationId:N}",
            Properties = new Dictionary<string, object?> { ["targetCount"] = operation.Targets.Count, ["type"] = type },
        });
        return true;
    }

    private void OnFrameworkUpdate(IFramework framework)
        => ProcessNextFrame();

    public void ProcessNextFrame()
    {
        if (lastTerritory == 0)
        {
            lastTerritory = context.TerritoryId;
            return;
        }
        if (lastTerritory != context.TerritoryId || !context.IsLoggedIn)
        {
            if (operation is not null)
                FinishOperation(true);
            pendingReapply.Clear();
            lastTerritory = context.TerritoryId;
            return;
        }
        lastTerritory = context.TerritoryId;
        if (operation is null)
            return;
        if (operation.CancelRequested || operation.CurrentIndex >= operation.Targets.Count)
        {
            FinishOperation(operation.CancelRequested);
            return;
        }

        var activeOperation = operation;
        var key = activeOperation.Targets[activeOperation.CurrentIndex];
        if (operationActorRestore is { } restoreActor)
        {
            // The caller owns the restore scope, including whether a model redraw is needed.
            bool succeeded;
            try
            {
                succeeded = restoreActor(key);
            }
            catch (Exception exception)
            {
                diagnostics.Write(new DiagnosticLogEntry
                {
                    Level = DiagnosticLogLevel.Error,
                    EventId = DiagnosticEventIds.BulkActorFailed,
                    Category = DiagnosticCategory.BulkOutfit,
                    Message = "Actor restore threw an exception.",
                    Exception = DiagnosticExceptionInfo.FromException(exception),
                });
                succeeded = false;
            }
            if (succeeded)
                activeOperation.RecordSuccess();
            else
                activeOperation.RecordFailure();
            return;
        }
        store.TryGet(key, out var storeBeforeOperation);
        try
        {
            if (!TryResolveOperationActor(key, out var actor) || !memory.TryCaptureRendered(actor, out var current))
            {
                activeOperation.RecordSkip();
                WriteActorLog(DiagnosticEventIds.OutfitSkipped, "Actor outfit could not be captured.", key, "Skipped");
                NotifyActorOperationCompleted(key, activeOperation.Type, null, false);
                return;
            }
            var original = storeBeforeOperation?.Original ?? current;
            if (activeOperation.Type != BulkOperationType.Restore
                && storeBeforeOperation is null
                && actor.IsAppearanceManaged
                && !memory.TryCapture(actor, out original))
            {
                activeOperation.RecordSkip();
                WriteActorLog(DiagnosticEventIds.OutfitSkipped, "Original game outfit could not be captured.", key, "Skipped");
                NotifyActorOperationCompleted(key, activeOperation.Type, null, false);
                return;
            }
            ProcessActor(activeOperation, key, actor, current, original);
        }
        catch (Exception exception)
        {
            store.RestoreState(key, storeBeforeOperation);
            if (activeOperation.CurrentIndex < activeOperation.Targets.Count
                && activeOperation.Targets[activeOperation.CurrentIndex] == key)
                activeOperation.RecordFailure();
            diagnostics.Write(new DiagnosticLogEntry
            {
                Level = DiagnosticLogLevel.Error,
                EventId = DiagnosticEventIds.BulkActorFailed,
                Category = DiagnosticCategory.BulkOutfit,
                Message = "Bulk Outfit actor processing threw an exception.",
                OperationId = $"bulk-{activeOperation.OperationId:N}",
                ActorKey = DiagnosticActorKeys.Format(diagnostics, key),
                Outcome = "Failed",
                Exception = DiagnosticExceptionInfo.FromException(exception),
            });
            NotifyActorOperationCompleted(key, activeOperation.Type, operationOutfit, false);
        }
    }

    private void ProcessActor(BulkOperation activeOperation, LogicalActorKey key, ActorSnapshot actor, OutfitData current, OutfitData original)
    {
        WriteActorLog(DiagnosticEventIds.OutfitSnapshotCaptured, "Actor outfit snapshot captured.", key, "Captured");

        if (activeOperation.Type == BulkOperationType.Restore)
        {
            if (!store.TryGet(key, out var state))
            {
                activeOperation.RecordSkip();
                NotifyActorOperationCompleted(key, activeOperation.Type, null, false);
                return;
            }
            if (TryApplyOriginalOutfit(actor, state.Original, out var restored))
            {
                store.CompleteRestore(key);
                activeOperation.RecordSuccess();
                WriteActorLog(DiagnosticEventIds.OutfitApplied, "Original actor outfit restored.", key, "Restored");
                NotifyActorOperationCompleted(key, activeOperation.Type, restored, true);
            }
            else
            {
                activeOperation.RecordFailure();
                WriteActorLog(DiagnosticEventIds.BulkActorFailed, "Outfit restore failed.", key, "Failed");
                NotifyActorOperationCompleted(key, activeOperation.Type, state.Original, false);
            }
            return;
        }

        OutfitData? desired = operationOutfit;
        if ((activeOperation.Type == BulkOperationType.UnequipAll || operationUsesEmptySource)
            && !unequipBuilder.TryCreate(current, unequipProvider, out desired, out _))
        {
            activeOperation.RecordFailure();
            NotifyActorOperationCompleted(key, activeOperation.Type, null, false);
            return;
        }
        if (desired is null && store.TryGet(key, out var stored))
            desired = stored.Desired;
        if (desired is null)
        {
            activeOperation.RecordSkip();
            NotifyActorOperationCompleted(key, activeOperation.Type, null, false);
            return;
        }
        store.TryGet(key, out var previous);
        desired = desired.WithCurrentEarVisibility(current);
        store.SetDesired(key, original, desired);
        if (memory.TryApply(actor, desired))
        {
            activeOperation.RecordSuccess();
            WriteActorLog(DiagnosticEventIds.OutfitApplied, "Desired actor outfit applied.", key, "Success");
            NotifyActorOperationCompleted(key, activeOperation.Type, desired, true);
        }
        else
        {
            store.RestoreState(key, previous);
            activeOperation.RecordFailure();
            WriteActorLog(DiagnosticEventIds.BulkActorFailed, "Outfit apply failed.", key, "Failed");
            NotifyActorOperationCompleted(key, activeOperation.Type, desired, false);
        }
    }

    private void NotifyActorOperationCompleted(
        LogicalActorKey actor,
        BulkOperationType type,
        OutfitData? desired,
        bool succeeded)
    {
        try
        {
            ActorOperationCompleted?.Invoke(actor, type, desired, succeeded);
        }
        catch (Exception exception)
        {
            diagnostics.Write(new DiagnosticLogEntry
            {
                Level = DiagnosticLogLevel.Error,
                EventId = DiagnosticEventIds.HandledException,
                Category = DiagnosticCategory.BulkOutfit,
                Message = "Bulk Outfit completion subscriber failed.",
                ActorKey = DiagnosticActorKeys.Format(diagnostics, actor),
                Exception = DiagnosticExceptionInfo.FromException(exception),
            });
        }
    }

    private void FinishOperation(bool cancelled)
    {
        if (operation is null)
            return;
        var completedOperation = operation;
        if (cancelled && operationActorRestore is null)
        {
            for (var index = completedOperation.CurrentIndex; index < completedOperation.Targets.Count; ++index)
                NotifyActorOperationCompleted(
                    completedOperation.Targets[index],
                    completedOperation.Type,
                    operationOutfit,
                    false);
        }
        LastStatus = $"{operation.Type}: {operation.Succeeded} succeeded, {operation.Skipped} skipped, {operation.Failed} failed.";
        diagnostics.Write(new DiagnosticLogEntry
        {
            EventId = cancelled ? DiagnosticEventIds.BulkBatchCancelled : DiagnosticEventIds.BulkBatchCompleted,
            Category = DiagnosticCategory.BulkOutfit,
            Message = LastStatus,
            OperationId = $"bulk-{operation.OperationId:N}",
            Outcome = cancelled ? "Cancelled" : operation.Failed > 0 ? "Failed" : "Success",
            Properties = new Dictionary<string, object?>
            {
                ["succeeded"] = operation.Succeeded,
                ["skipped"] = operation.Skipped,
                ["failed"] = operation.Failed,
            },
        });
        operation = null;
        operationOutfit = null;
        operationUsesEmptySource = false;
        operationActorRestore = null;
        operationTargetRepresentation = null;
        if (cancelled)
            pendingReapply.Clear();
        else
            TryStartPendingReapply();
    }

    private void TryStartPendingReapply()
    {
        if (disposed || operation is not null || pendingReapply.Count == 0)
            return;
        var targets = pendingReapply.Where(key => store.TryGet(key, out _)).ToArray();
        pendingReapply.Clear();
        if (targets.Length > 0)
            Start(BulkOperationType.ApplyOutfit, targets, null, out _);
    }

    private void WriteActorLog(string eventId, string message, LogicalActorKey actor, string outcome)
        => diagnostics.Write(new DiagnosticLogEntry
        {
            EventId = eventId,
            Category = DiagnosticCategory.BulkOutfit,
            Message = message,
            OperationId = operation is { } current ? $"bulk-{current.OperationId:N}" : null,
            ActorKey = DiagnosticActorKeys.Format(diagnostics, actor),
            Outcome = outcome,
        });
}
