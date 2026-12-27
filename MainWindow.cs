using Dalamud.Interface.Windowing;
using Dalamud.Interface;
using Dalamud.Bindings.ImGui;
using System.Numerics;
using ActorMorpher.Localization;
using ActorMorpher.Preview;

namespace ActorMorpher;

public sealed partial class MainWindow : Window, IDisposable
{
    private readonly Plugin plugin;
    private IReadOnlyList<ModelSearchEntry>? filteredModelSource;
    private ModelSearchEntry[] filteredModels = [];
    private (Dalamud.Game.ClientLanguage Language, int Category, string Name, string Id,
        int Race, uint Tribe, int Gender, bool Adult, bool Young)? modelFilterKey;
    private string actorFilter = string.Empty;
    private int selectedActorType;
    private int selectedActorSort;
    private int selectedActorRace;
    private int selectedActorGender;
    private int selectedActorOutfitState;
    private readonly Dictionary<LogicalActorKey, bool> actorModifiedForDraw = new();
    private readonly Dictionary<LogicalActorKey, bool> actorPinnedForDraw = new();
    private string modelNameFilter = string.Empty;
    private string modelIdFilter = string.Empty;
    private int selectedCategory;
    private int selectedRace;
    private uint selectedTribe;
    private int selectedGender;
    private bool includeAdultHumans = true;
    private bool includeYoungNpc = true;
    private LogicalActorKey? selectedActorKey;
    private ModelSearchEntry? selectedModel;
    private string applyStatus = string.Empty;
    private bool? applySucceeded;
    private bool awaitingApplyTerminal;
    private Guid? awaitingApplyOperationId;
    private string bulkNameFilter = string.Empty;
    private int bulkActorType;
    private int bulkRace;
    private int bulkGender;
    private int bulkAge;
    private bool bulkExclusionEnabled;
    private string bulkExcludeNameFilter = string.Empty;
    private int bulkExcludeActorType;
    private int bulkExcludeRace;
    private int bulkExcludeGender;
    private int bulkExcludeAge;
    private bool bulkIncludeYourself;
    private string bulkActionStatus = string.Empty;
    private int bulkSourceKind;
    private int bulkSourcePlate;
    private string bulkSourceStatus = string.Empty;
    private string pinActionStatus = string.Empty;
    private string diagnosticMarker = string.Empty;
    private bool diagnosticSettingsDirty;
    private int equipmentPickerSlot;
    private LogicalActorKey? equipmentPickerActor;
    private EquipmentChoiceKey equipmentPickerCurrent;
    private EquipmentChoice? equipmentPickerCurrentDisplay;
    private bool equipmentManualExpanded;
    private EquipmentPickerFilter equipmentFilter;
    private Vector3 actorDyeDraft;
    private int actorMetallicDraft;
    private bool actorOriginalColorDraft;
    private string equipmentSearch = string.Empty;
    private string equipmentNumber = string.Empty;
    private int equipmentVariant = 1;
    private EquipmentChoice[] equipmentResults = [];
    private string equipmentPickerStatus = string.Empty;
    private bool equipmentPickerOpen;
    private bool equipmentPickerFocusRequested;
    private uint equipmentPickerJob;
    private Dalamud.Game.ClientLanguage equipmentPickerLanguage;
    private (ImFontPtr Font, float FontSize, float Width) japaneseNotesLayout;
    private string? wrappedJapaneseNotes;

    private static readonly uint[] HumanRaces =
    [
        0, 1, 2, 3, 4, 5, 6, 7, 8,
    ];

    private static readonly byte[] HumanGenders =
    [
        byte.MaxValue, 0, 1,
    ];

    public MainWindow(Plugin plugin)
        : base($"{Plugin.DisplayName} v{Plugin.DisplayVersion}###ActorMorpherMain")
    {
        this.plugin = plugin;
        plugin.CustomizeOperationCompleted += OnCustomizeOperationCompleted;
        plugin.EquipmentOperationCompleted += OnEquipmentOperationCompleted;
        Flags |= ImGuiWindowFlags.NoScrollbar | ImGuiWindowFlags.NoScrollWithMouse;
        var configuration = plugin.Configuration;
        bulkNameFilter = configuration.BulkNameFilter;
        bulkActorType = configuration.BulkActorType;
        bulkRace = configuration.BulkRace;
        bulkGender = configuration.BulkGender;
        bulkAge = configuration.BulkAge;
        bulkExclusionEnabled = configuration.BulkExclusionEnabled;
        bulkExcludeNameFilter = configuration.BulkExcludeNameFilter;
        bulkExcludeActorType = configuration.BulkExcludeActorType;
        bulkExcludeRace = configuration.BulkExcludeRace;
        bulkExcludeGender = configuration.BulkExcludeGender;
        bulkExcludeAge = configuration.BulkExcludeAge;
        bulkIncludeYourself = configuration.BulkIncludeYourself;
        SizeConstraints = new WindowSizeConstraints
        {
            MinimumSize = new Vector2(680, 420),
            MaximumSize = new Vector2(1200, 10000),
        };
    }

    public void Dispose()
    {
        plugin.CustomizeOperationCompleted -= OnCustomizeOperationCompleted;
        plugin.EquipmentOperationCompleted -= OnEquipmentOperationCompleted;
        plugin.SetModelPreviewActive(false);
    }

    public override void Draw()
    {
        // The parent holds the fixed tab bar; each tab scrolls its own content.
        ImGui.SetScrollY(0);
        var modelSearchVisible = false;
        if (ImGui.BeginTabBar("##actor-morpher-tabs"))
        {
            if (ImGui.BeginTabItem($"{T(TextKey.Actors)}###actors"))
            {
                if (ImGui.BeginChild("##actors-tab-content", Vector2.Zero, false,
                    ImGuiWindowFlags.NoScrollbar | ImGuiWindowFlags.NoScrollWithMouse))
                    DrawActorsTab();
                ImGui.EndChild();
                ImGui.EndTabItem();
            }

            if (ImGui.BeginTabItem($"{T(TextKey.ModelSearch)}###model-search"))
            {
                modelSearchVisible = true;
                if (ImGui.BeginChild("##model-search-tab-content", Vector2.Zero, false,
                    ImGuiWindowFlags.NoScrollbar | ImGuiWindowFlags.NoScrollWithMouse))
                    DrawModelSearchTab();
                ImGui.EndChild();
                ImGui.EndTabItem();
            }

            if (ImGui.BeginTabItem($"{T(TextKey.BulkOutfit)}###bulk-outfit"))
            {
                if (ImGui.BeginChild("##bulk-outfit-tab-content", Vector2.Zero, false))
                    DrawBulkOutfitTab();
                ImGui.EndChild();
                ImGui.EndTabItem();
            }

            if (ImGui.BeginTabItem($"{T(TextKey.Diagnostics)}###diagnostics"))
            {
                if (ImGui.BeginChild("##diagnostics-tab-content", Vector2.Zero, false))
                    DrawDiagnosticsTab();
                ImGui.EndChild();
                ImGui.EndTabItem();
            }

            if (ImGui.BeginTabItem($"{T(TextKey.Settings)}###settings"))
            {
                if (ImGui.BeginChild("##settings-tab-content", Vector2.Zero, false))
                    DrawSettingsTab();
                ImGui.EndChild();
                ImGui.EndTabItem();
            }

            if (ImGui.BeginTabItem($"{T(TextKey.ReleaseNotes)}###release-notes"))
            {
                if (ImGui.BeginChild("##release-notes-tab-content", Vector2.Zero, false))
                    DrawReleaseNotes();
                ImGui.EndChild();
                ImGui.EndTabItem();
            }

            ImGui.EndTabBar();
        }
        var previewActive = modelSearchVisible && plugin.Configuration.Enable3DPreview;
        plugin.SetModelPreviewActive(previewActive);
        DrawSelectedActorMarker();
    }

    private void DrawReleaseNotes()
    {
        ImGui.TextUnformatted(ReleaseNotesContent.Title);
        ImGui.Separator();
        var language = plugin.Localizer.EffectiveLanguage;
        var notes = ReleaseNotesContent.GetText(language);
        if (language != UiLanguage.Japanese)
        {
            ImGui.TextWrapped(notes);
            return;
        }

        var layout = (Font: ImGui.GetFont(), FontSize: ImGui.GetFontSize(), Width: ImGui.GetContentRegionAvail().X);
        if (wrappedJapaneseNotes is null || japaneseNotesLayout != layout)
        {
            wrappedJapaneseNotes = ReleaseNotesContent.WrapJapanese(notes, layout.Width,
                static line => ImGui.CalcTextSize(line).X);
            japaneseNotesLayout = layout;
        }
        ImGui.PushTextWrapPos(-1);
        ImGui.TextUnformatted(wrappedJapaneseNotes);
        ImGui.PopTextWrapPos();
    }

    private void DrawSettingsTab()
    {
        var language = (int)plugin.Configuration.UiLanguage;
        var languages = new[] { T(TextKey.Automatic), T(TextKey.English), T(TextKey.Japanese), T(TextKey.German), T(TextKey.French) };
        ImGui.SetNextItemWidth(220.0f);
        if (ImGui.Combo($"{T(TextKey.UiLanguage)}###ui-language", ref language, languages, languages.Length))
        {
            plugin.Configuration.UiLanguage = (UiLanguage)language;
            plugin.Save();
        }
        ImGui.TextDisabled(T(TextKey.GameDataLanguage, plugin.GameLanguage));
        var enablePreview = plugin.Configuration.Enable3DPreview;
        if (ImGui.Checkbox($"{T(TextKey.Enable3DPreview)}###enable-3d-preview", ref enablePreview))
        {
            plugin.Configuration.Enable3DPreview = enablePreview;
            if (!enablePreview)
                plugin.SelectPreviewModel(null);
            plugin.Save();
        }
    }

    private void DrawDiagnosticsTab()
    {
        var diagnostics = plugin.Diagnostics;
        var configuration = plugin.Configuration;
        var modes = new[] { T(TextKey.Off), T(TextKey.ErrorsOnly), T(TextKey.FullTroubleshooting) };
        var selectedMode = (int)diagnostics.Log.Mode;
        ImGui.SetNextItemWidth(220.0f);
        if (ImGui.Combo($"{T(TextKey.DiagnosticFileLogging)}###diagnostic-mode", ref selectedMode, modes, modes.Length))
            diagnostics.SetPersistentMode((FileDiagnosticMode)selectedMode);

        if (diagnostics.Log.Mode == FileDiagnosticMode.Off)
        {
            ImGui.TextWrapped(T(TextKey.NoDiagnosticFiles));
            ImGui.TextDisabled(T(TextKey.CriticalErrorsStandardLog));
        }

        var settingsChanged = false;
        var includeNames = configuration.IncludeActorNamesInDiagnostics;
        if (ImGui.Checkbox($"{T(TextKey.IncludeActorNames)}###diagnostic-names", ref includeNames))
        {
            configuration.IncludeActorNamesInDiagnostics = includeNames;
            settingsChanged = true;
        }
        var includeAddresses = configuration.IncludeRawAddressesInDiagnostics;
        if (ImGui.Checkbox($"{T(TextKey.IncludeRawAddresses)}###diagnostic-addresses", ref includeAddresses))
        {
            configuration.IncludeRawAddressesInDiagnostics = includeAddresses;
            settingsChanged = true;
        }
        var mirror = configuration.MirrorDiagnosticsBesidePluginAssembly;
        if (ImGui.Checkbox($"{T(TextKey.MirrorLogs)}###diagnostic-mirror", ref mirror))
        {
            configuration.MirrorDiagnosticsBesidePluginAssembly = mirror;
            settingsChanged = true;
        }
        var retentionDays = configuration.DiagnosticRetentionDays;
        if (ImGui.InputInt($"{T(TextKey.RetentionDays)}###retention-days", ref retentionDays))
        {
            configuration.DiagnosticRetentionDays = retentionDays;
            settingsChanged = true;
        }
        var maximumSessions = configuration.DiagnosticMaximumSessions;
        if (ImGui.InputInt($"{T(TextKey.MaximumSessions)}###maximum-sessions", ref maximumSessions))
        {
            configuration.DiagnosticMaximumSessions = maximumSessions;
            settingsChanged = true;
        }
        var maximumFileSize = configuration.DiagnosticMaximumFileSizeMb;
        if (ImGui.InputInt($"{T(TextKey.MaximumFileSize)}###maximum-file-size", ref maximumFileSize))
        {
            configuration.DiagnosticMaximumFileSizeMb = maximumFileSize;
            settingsChanged = true;
        }
        var maximumTotalSize = configuration.DiagnosticMaximumTotalSizeMb;
        if (ImGui.InputInt($"{T(TextKey.MaximumTotalSize)}###maximum-total-size", ref maximumTotalSize))
        {
            configuration.DiagnosticMaximumTotalSizeMb = maximumTotalSize;
            settingsChanged = true;
        }
        diagnosticSettingsDirty |= settingsChanged;
        var canApplySettings = diagnosticSettingsDirty;
        if (!canApplySettings)
            ImGui.BeginDisabled();
        if (ImGui.Button($"{T(TextKey.ApplyDiagnosticSettings)}###apply-diagnostics"))
            diagnosticSettingsDirty = !diagnostics.ApplySettings();
        if (!canApplySettings)
            ImGui.EndDisabled();

        ImGui.Separator();
        var status = diagnostics.Log.Status;
        DrawDiagnosticStatus(T(TextKey.SessionId), diagnostics.SessionId);
        DrawDiagnosticStatus(T(TextKey.CurrentMode), diagnostics.Log.Mode.ToString());
        DrawDiagnosticStatus(T(TextKey.CurrentLogFile), status.CurrentLogFile ?? T(TextKey.None));
        DrawDiagnosticStatus(T(TextKey.StandardLogDirectory), status.StandardLogDirectory ?? T(TextKey.None));
        DrawDiagnosticStatus(T(TextKey.MirrorLogDirectory), status.MirrorLogDirectory ?? T(TextKey.None));
        DrawDiagnosticStatus(T(TextKey.QueuedEvents), status.QueuedEvents.ToString());
        DrawDiagnosticStatus(T(TextKey.DroppedEvents), status.DroppedEvents.ToString());
        DrawDiagnosticStatus(T(TextKey.CurrentFileSize), status.CurrentFileSize.ToString());
        DrawDiagnosticStatus(T(TextKey.LastFileLoggingError), status.LastFileLoggingError ?? T(TextKey.None));
        DrawDiagnosticStatus(T(TextKey.TroubleshootingCapture), diagnostics.CaptureActive ? T(TextKey.Active) : T(TextKey.Inactive));

        ImGui.Separator();
        var enabled = diagnostics.Log.IsEnabled;
        if (!enabled)
            ImGui.BeginDisabled();
        if (ImGui.Button($"{T(TextKey.OpenLogFolder)}###open-log-folder"))
            diagnostics.OpenLogFolder();
        ImGui.SameLine();
        if (ImGui.Button($"{T(TextKey.CopyLogPath)}###copy-log-path") && status.CurrentLogFile is not null)
            ImGui.SetClipboardText(status.CurrentLogFile);
        if (!enabled)
            ImGui.EndDisabled();

        ImGui.SetNextItemWidth(360.0f);
        ImGui.InputTextWithHint("##diagnostic-marker", T(TextKey.OptionalMarkerNote), ref diagnosticMarker, 200);
        if (!enabled)
            ImGui.BeginDisabled();
        if (ImGui.Button($"{T(TextKey.AddDiagnosticMarker)}###add-marker"))
        {
            diagnostics.AddMarker(diagnosticMarker);
            diagnosticMarker = string.Empty;
        }
        if (!enabled)
            ImGui.EndDisabled();

        if (!diagnostics.CaptureActive)
        {
            if (ImGui.Button($"{T(TextKey.BeginTroubleshootingCapture)}###begin-capture"))
                diagnostics.BeginCapture();
        }
        else if (ImGui.Button($"{T(TextKey.EndTroubleshootingCapture)}###end-capture"))
        {
            diagnostics.EndCapture();
        }

        ImGui.SameLine();
        if (!enabled)
            ImGui.BeginDisabled();
        if (ImGui.Button($"{T(TextKey.CreateDiagnosticSnapshot)}###create-snapshot"))
            diagnostics.CreateSnapshot();
        ImGui.SameLine();
        if (ImGui.Button($"{T(TextKey.ClearOldLogs)}###clear-logs"))
            diagnostics.ClearOldLogs();
        if (!enabled)
            ImGui.EndDisabled();

        if (diagnostics.LastSnapshotDirectory is { } snapshotDirectory)
            ImGui.TextWrapped(T(TextKey.LatestSnapshot, snapshotDirectory));
    }

    private static void DrawDiagnosticStatus(string label, string value)
    {
        ImGui.TextDisabled(label);
        ImGui.SameLine(190.0f);
        ImGui.TextWrapped(value);
    }

    private void DrawBulkOutfitTab()
    {
        if (ImGui.CollapsingHeader($"{T(TextKey.BulkSourceEquipment)}###bulk-source-equipment", ImGuiTreeNodeFlags.DefaultOpen))
        {
            DrawBulkSourceChooser();
            DrawBulkEquipmentCopyActions();
            if (plugin.IsPlateImportPending)
                ImGui.BeginDisabled();
            DrawOutfitDisplay("source-outfit", plugin.SourceOutfit, true);
            if (plugin.IsPlateImportPending)
                ImGui.EndDisabled();
        }

        ImGui.Spacing();
        var filtersChanged = false;
        var columns = ImGui.GetContentRegionAvail().X >= ImGui.GetFontSize() * 52 ? 2 : 1;
        ImGui.PushStyleVar(ImGuiStyleVar.CellPadding, new Vector2(ImGui.GetFontSize() * 0.4f, ImGui.GetFontSize() * 0.4f));
        if (ImGui.BeginTable("##bulk-filter-sections", columns, ImGuiTableFlags.SizingStretchSame))
        {
            ImGui.TableNextColumn();
            var targetPanel = BeginBulkPanel("##bulk-target-panel");
            if (targetPanel)
            {
                ImGui.TextColored(new Vector4(0.68f, 0.87f, 0.79f, 1), T(TextKey.BulkTargetHeading));
                ImGui.TextWrapped(T(TextKey.BulkTargetHint));
                ImGui.Spacing();
                filtersChanged |= ImGui.Checkbox($"{T(TextKey.IncludeYourself)}###bulk-include-yourself", ref bulkIncludeYourself);
                ImGui.Separator();
                filtersChanged |= DrawBulkFilterControls("target", ref bulkActorType, ref bulkRace, ref bulkGender, ref bulkAge, ref bulkNameFilter);
            }
            EndBulkPanel(targetPanel);
            ImGui.TableNextColumn();
            var excludePanel = BeginBulkPanel("##bulk-exclude-panel");
            if (excludePanel)
            {
                ImGui.TextColored(new Vector4(0.94f, 0.70f, 0.74f, 1), T(TextKey.BulkExcludeHeading));
                ImGui.TextWrapped(T(TextKey.BulkExcludeHint));
                ImGui.Spacing();
                filtersChanged |= ImGui.Checkbox($"{T(TextKey.EnableExclusionFilters)}###bulk-exclusion-enabled", ref bulkExclusionEnabled);
                ImGui.Separator();
                if (bulkExclusionEnabled)
                    filtersChanged |= DrawBulkFilterControls("exclude", ref bulkExcludeActorType, ref bulkExcludeRace, ref bulkExcludeGender, ref bulkExcludeAge, ref bulkExcludeNameFilter);
                else
                    ImGui.TextWrapped(T(TextKey.BulkExclusionOff));
            }
            EndBulkPanel(excludePanel);
            ImGui.EndTable();
        }
        ImGui.PopStyleVar();
        if (filtersChanged)
            SaveBulkOutfitFilterSettings();

        var gender = HumanGenders[bulkGender];
        var excludeGender = HumanGenders[bulkExcludeGender];
        var preview = plugin.GetBulkOutfitPreview(new BulkOutfitSettings(
            new BulkOutfitFilter(
                (ActorTargetType)bulkActorType,
                HumanRaces[bulkRace],
                gender == byte.MaxValue ? null : gender,
                (BulkOutfitAge)bulkAge,
                bulkNameFilter),
            bulkExclusionEnabled
                ? new BulkOutfitFilter(
                    (ActorTargetType)bulkExcludeActorType,
                    HumanRaces[bulkExcludeRace],
                    excludeGender == byte.MaxValue ? null : excludeGender,
                    (BulkOutfitAge)bulkExcludeAge,
                    bulkExcludeNameFilter)
                : null,
            bulkIncludeYourself));

        ImGui.Spacing();
        var resultPanel = BeginBulkPanel("##bulk-result-panel");
        if (resultPanel)
        {
        ImGui.TextColored(new Vector4(0.68f, 0.87f, 0.79f, 1), T(TextKey.EligibleHumanActors, preview.EligibleHumanActors));
        ImGui.Separator();
        ImGui.TextWrapped($"{T(TextKey.BulkTargetHeading)}: {BulkFilterSummary(bulkActorType, bulkRace, bulkGender, bulkAge, bulkNameFilter)} / {T(bulkIncludeYourself ? TextKey.IncludeYourself : TextKey.BulkSelfExcluded)}");
        ImGui.TextWrapped($"{T(TextKey.BulkExcludeHeading)}: {(bulkExclusionEnabled ? BulkFilterSummary(bulkExcludeActorType, bulkExcludeRace, bulkExcludeGender, bulkExcludeAge, bulkExcludeNameFilter) : T(TextKey.BulkNoExclusion))}");
        if (ImGui.CollapsingHeader($"{T(TextKey.BulkFilterBreakdown)}###bulk-filter-breakdown"))
        {
            ImGui.TextUnformatted(T(TextKey.MatchingActors, preview.MatchingLogicalActors));
            ImGui.TextUnformatted(T(TextKey.ExcludedActors, preview.ExcludedLogicalActors));
            ImGui.TextUnformatted(T(TextKey.SkippedNonHumanActors, preview.SkippedNonHumanActors));
            ImGui.TextUnformatted(T(TextKey.UnavailableActors, preview.UnavailableActors));
        }

        ImGui.Spacing();
        var operationRunning = plugin.CurrentBulkOperation is not null;
        var canApply = !operationRunning
            && preview.EligibleHumanActors > 0;
        if (!canApply)
            ImGui.BeginDisabled();
        ImGui.PushStyleColor(ImGuiCol.Button, new Vector4(0.12f, 0.45f, 0.25f, 1.0f));
        if (ImGui.Button($"{T(TextKey.BulkApplyCount, preview.EligibleHumanActors)}###bulk-apply"))
            plugin.StartBulkOutfit(preview, out bulkActionStatus);
        ImGui.PopStyleColor();
        if (!canApply)
            ImGui.EndDisabled();
        ContinueBulkActionRow(T(TextKey.ApplyToTarget));
        if (operationRunning)
            ImGui.BeginDisabled();
        if (ImGui.Button($"{T(TextKey.ApplyToTarget)}###bulk-apply-target"))
            plugin.StartOutfitToTarget(out bulkActionStatus);
        if (operationRunning)
            ImGui.EndDisabled();
        ContinueBulkActionRow(T(TextKey.UnequipAll));
        var canUnequip = !operationRunning && preview.EligibleHumanActors > 0;
        if (!canUnequip)
            ImGui.BeginDisabled();
        ImGui.PushStyleColor(ImGuiCol.Button, new Vector4(0.65f, 0.28f, 0.08f, 1.0f));
        if (ImGui.Button($"{T(TextKey.UnequipAll)}###bulk-unequip"))
            plugin.StartUnequipAll(preview, out bulkActionStatus);
        ImGui.PopStyleColor();
        if (!canUnequip)
            ImGui.EndDisabled();
        ContinueBulkActionRow(T(TextKey.RestoreModifiedActors));
        if (ImGui.Button($"{T(TextKey.RestoreModifiedActors)}###bulk-restore"))
            plugin.StartRestoreModifiedActors(out bulkActionStatus);
        ContinueBulkActionRow(T(TextKey.CancelPendingOperation));
        if (!operationRunning)
            ImGui.BeginDisabled();
        if (ImGui.Button($"{T(TextKey.CancelPendingOperation)}###bulk-cancel"))
            plugin.CancelBulkOperation();
        if (!operationRunning)
            ImGui.EndDisabled();

        if (plugin.CurrentBulkOperation is { } operation)
        {
            ImGui.TextUnformatted(T(TextKey.Processing, operation.CurrentIndex, operation.Targets.Count));
            ImGui.TextUnformatted($"{T(TextKey.Succeeded)}: {operation.Succeeded}  {T(TextKey.Skipped)}: {operation.Skipped}  {T(TextKey.Failed)}: {operation.Failed}");
        }
        if (!string.IsNullOrWhiteSpace(bulkActionStatus))
            ImGui.TextWrapped(bulkActionStatus);
        if (!string.IsNullOrWhiteSpace(plugin.BulkOutfitStatus))
            ImGui.TextWrapped(plugin.BulkOutfitStatus);
        }
        EndBulkPanel(resultPanel);
    }

    private static bool BeginBulkPanel(string id)
    {
        var unit = ImGui.GetFontSize();
        ImGui.PushStyleColor(ImGuiCol.TableBorderStrong, new Vector4(0.36f, 0.37f, 0.42f, 1));
        ImGui.PushStyleColor(ImGuiCol.FrameBg, new Vector4(0.22f, 0.23f, 0.27f, 1));
        ImGui.PushStyleVar(ImGuiStyleVar.CellPadding, new Vector2(unit, unit));
        ImGui.PushStyleVar(ImGuiStyleVar.ItemSpacing, new Vector2(unit * 0.6f, unit * 0.6f));
        ImGui.PushStyleVar(ImGuiStyleVar.FramePadding, new Vector2(unit * 0.5f, unit * 0.35f));
        var visible = ImGui.BeginTable(id, 1, ImGuiTableFlags.BordersOuter | ImGuiTableFlags.SizingStretchSame);
        if (visible)
        {
            ImGui.TableNextColumn();
            ImGui.TableSetBgColor(ImGuiTableBgTarget.CellBg,
                ImGui.GetColorU32(new Vector4(0.13f, 0.14f, 0.17f, 0.97f)));
        }
        return visible;
    }

    private static void EndBulkPanel(bool visible)
    {
        if (visible)
            ImGui.EndTable();
        ImGui.PopStyleVar(3);
        ImGui.PopStyleColor(2);
    }

    private bool DrawBulkFilterControls(
        string id,
        ref int actorType,
        ref int race,
        ref int gender,
        ref int age,
        ref string name)
    {
        var changed = false;
        ImGui.PushStyleVar(ImGuiStyleVar.CellPadding, new Vector2(ImGui.GetFontSize() * 0.3f, ImGui.GetFontSize() * 0.3f));
        if (ImGui.BeginTable($"##bulk-{id}-fields", 2, ImGuiTableFlags.SizingStretchSame))
        {
            ImGui.TableNextColumn();
            ImGui.TextUnformatted(T(TextKey.ActorType));
            ImGui.SetNextItemWidth(-1.0f);
            var actorTypeNames = BulkActorTypeNames();
            changed |= ImGui.Combo($"###bulk-{id}-actor-type", ref actorType, actorTypeNames, actorTypeNames.Length);
            ImGui.TableNextColumn();
            ImGui.TextUnformatted(T(TextKey.Race));
            ImGui.SetNextItemWidth(-1.0f);
            if (ImGui.BeginCombo($"###bulk-{id}-race", GetRaceFilterName(race)))
            {
                for (var i = 0; i < HumanRaces.Length; ++i)
                {
                    if (ImGui.Selectable($"{GetRaceFilterName(i)}###bulk-{id}-race-{i}", race == i) && race != i)
                    {
                        race = i;
                        changed = true;
                    }
                }
                ImGui.EndCombo();
            }
            ImGui.TableNextColumn();
            ImGui.TextUnformatted(T(TextKey.Gender));
            ImGui.SetNextItemWidth(-1.0f);
            if (ImGui.BeginCombo($"###bulk-{id}-gender", GetGenderFilterName(gender)))
            {
                for (var i = 0; i < HumanGenders.Length; ++i)
                {
                    if (ImGui.Selectable($"{GetGenderFilterName(i)}###bulk-{id}-gender-{i}", gender == i) && gender != i)
                    {
                        gender = i;
                        changed = true;
                    }
                }
                ImGui.EndCombo();
            }
            ImGui.TableNextColumn();
            ImGui.TextUnformatted(T(TextKey.Age));
            ImGui.SetNextItemWidth(-1.0f);
            var ageNames = BulkAgeNames();
            changed |= ImGui.Combo($"###bulk-{id}-age", ref age, ageNames, ageNames.Length);
            ImGui.EndTable();
        }
        ImGui.PopStyleVar();
        ImGui.TextUnformatted(T(TextKey.Name));
        ImGui.SetNextItemWidth(-1.0f);
        changed |= ImGui.InputTextWithHint($"###bulk-{id}-name", T(TextKey.FilterByName), ref name, 128);
        DrawBulkConditionChips(BulkFilterConditions(actorType, race, gender, age, name));
        return changed;
    }

    private List<string> BulkFilterConditions(int actorType, int race, int gender, int age, string name)
    {
        var conditions = new List<string>();
        if (actorType != 0) conditions.Add(BulkActorTypeNames()[actorType]);
        if (race != 0) conditions.Add(GetRaceFilterName(race));
        if (gender != 0) conditions.Add(GetGenderFilterName(gender));
        if (age != 0) conditions.Add(BulkAgeNames()[age]);
        if (!string.IsNullOrWhiteSpace(name)) conditions.Add($"{T(TextKey.Name)}: \"{name}\"");
        return conditions;
    }

    private string BulkFilterSummary(int actorType, int race, int gender, int age, string name)
    {
        var conditions = BulkFilterConditions(actorType, race, gender, age, name);
        return conditions.Count == 0 ? T(TextKey.BulkAllMatching) : string.Join(" · ", conditions);
    }

    private static void DrawBulkConditionChips(List<string> conditions)
    {
        var first = true;
        foreach (var condition in conditions)
        {
            var padding = ImGui.GetStyle().FramePadding;
            if (!first)
            {
                ImGui.SameLine();
                if (ImGui.GetContentRegionAvail().X < ImGui.CalcTextSize(condition).X + padding.X * 2)
                    ImGui.NewLine();
            }
            var width = Math.Max(1.0f, ImGui.GetContentRegionAvail().X - padding.X * 2);
            var size = ImGui.CalcTextSize(condition, false, width) + padding * 2;
            var position = ImGui.GetCursorScreenPos();
            ImGui.GetWindowDrawList().AddRectFilled(position, position + size,
                ImGui.GetColorU32(ImGuiCol.FrameBg), ImGui.GetStyle().FrameRounding);
            ImGui.SetCursorScreenPos(position + padding);
            ImGui.PushTextWrapPos(ImGui.GetCursorPosX() + width);
            ImGui.TextUnformatted(condition);
            ImGui.PopTextWrapPos();
            ImGui.SetCursorScreenPos(position);
            ImGui.Dummy(size);
            first = false;
        }
    }

    private void DrawBulkSourceChooser()
    {
        if (plugin.TakePlateImportMessage() is { } completed)
            bulkSourceStatus = completed;
        var pending = plugin.IsPlateImportPending;
        if (pending)
            ImGui.BeginDisabled();
        ImGui.TextUnformatted(T(TextKey.BulkSourceChoose));
        var sources = new[] { T(TextKey.BulkSourceSelf), T(TextKey.BulkSourceTarget), T(TextKey.BulkSourcePlate) };
        ImGui.SetNextItemWidth(Math.Min(ImGui.GetContentRegionAvail().X, ImGui.GetFontSize() * 18));
        if (ImGui.BeginCombo("##bulk-source-kind", sources[bulkSourceKind]))
        {
            for (var index = 0; index < sources.Length; ++index)
                if (ImGui.Selectable(sources[index], index == bulkSourceKind))
                {
                    bulkSourceKind = index;
                    bulkSourceStatus = string.Empty;
                }
            ImGui.EndCombo();
        }
        if (bulkSourceKind == 2)
        {
            var plateWidth = ImGui.GetFontSize() * 12;
            ImGui.SameLine();
            if (ImGui.GetContentRegionAvail().X < plateWidth)
                ImGui.NewLine();
            ImGui.SetNextItemWidth(Math.Min(ImGui.GetContentRegionAvail().X, plateWidth));
            if (ImGui.BeginCombo("##bulk-source-plate", T(TextKey.BulkPlateNumber, bulkSourcePlate + 1)))
            {
                for (var index = 0; index < GlamourPlateSource.PlateCount; ++index)
                {
                    if (ImGui.Selectable(T(TextKey.BulkPlateNumber, index + 1), index == bulkSourcePlate))
                    {
                        bulkSourcePlate = index;
                        bulkSourceStatus = string.Empty;
                    }
                    if (index == bulkSourcePlate)
                        ImGui.SetItemDefaultFocus();
                }
                ImGui.EndCombo();
            }
        }
        ContinueBulkActionRow(T(TextKey.BulkSourceImport));
        if (ImGui.Button($"{T(TextKey.BulkSourceImport)}###bulk-source-import"))
        {
            switch (bulkSourceKind)
            {
                case 0: plugin.RefreshSourceOutfit(out bulkSourceStatus); break;
                case 1: plugin.RefreshSourceOutfitFromTarget(out bulkSourceStatus); break;
                case 2: plugin.ImportGlamourPlate(bulkSourcePlate, out bulkSourceStatus); break;
            }
        }
        if (pending)
            ImGui.EndDisabled();
        if (plugin.IsPlateImportPending)
        {
            ContinueBulkActionRow(T(TextKey.CancelPendingOperation));
            if (ImGui.Button($"{T(TextKey.CancelPendingOperation)}###plate-import-cancel"))
                plugin.CancelGlamourPlateImport();
        }
        ImGui.TextWrapped(T(bulkSourceKind == 2 ? TextKey.BulkPlateSourceHint : TextKey.BulkActorSourceHint));
        if (bulkSourceKind == 2)
            ImGui.TextWrapped(plugin.PlateAcquiredAt is { } acquired
                ? T(TextKey.PlateSourceAcquiredAt, acquired.ToLocalTime().ToString("g"))
                : T(TextKey.PlateSourceNotCached));
        if (!string.IsNullOrEmpty(bulkSourceStatus))
            ImGui.TextWrapped(bulkSourceStatus);
        ImGui.Spacing();
    }

    private static void ContinueBulkActionRow(string label)
    {
        ImGui.SameLine();
        if (ImGui.GetContentRegionAvail().X < ImGui.CalcTextSize(label).X + ImGui.GetStyle().FramePadding.X * 2)
            ImGui.NewLine();
    }

    private void SaveBulkOutfitFilterSettings()
    {
        var configuration = plugin.Configuration;
        configuration.BulkIncludeYourself = bulkIncludeYourself;
        configuration.BulkActorType = bulkActorType;
        configuration.BulkRace = bulkRace;
        configuration.BulkGender = bulkGender;
        configuration.BulkAge = bulkAge;
        configuration.BulkNameFilter = bulkNameFilter;
        configuration.BulkExclusionEnabled = bulkExclusionEnabled;
        configuration.BulkExcludeActorType = bulkExcludeActorType;
        configuration.BulkExcludeRace = bulkExcludeRace;
        configuration.BulkExcludeGender = bulkExcludeGender;
        configuration.BulkExcludeAge = bulkExcludeAge;
        configuration.BulkExcludeNameFilter = bulkExcludeNameFilter;
        plugin.Save();
    }

    private void DrawOutfitDisplay(string id, OutfitData? outfit, bool allowSourceEditing = false,
        LogicalActorKey? editActor = null, bool showWeapons = false, AppearanceData? appearance = null)
    {
        var equipment = plugin.GetOutfitEquipment(outfit).ToDictionary(static item => item.Slot);
        if (ImGui.BeginTable($"##{id}-table", 6, ImGuiTableFlags.RowBg | ImGuiTableFlags.BordersInnerH))
        {
            ImGui.TableSetupColumn(T(TextKey.Slot), ImGuiTableColumnFlags.WidthFixed, 80.0f);
            ImGui.TableSetupColumn(T(TextKey.ItemName), ImGuiTableColumnFlags.WidthStretch);
            ImGui.TableSetupColumn(T(TextKey.Set), ImGuiTableColumnFlags.WidthFixed, 65.0f);
            ImGui.TableSetupColumn(T(TextKey.Variant), ImGuiTableColumnFlags.WidthFixed, 55.0f);
            ImGui.TableSetupColumn(T(TextKey.Stain1), ImGuiTableColumnFlags.WidthFixed, 48.0f);
            ImGui.TableSetupColumn(T(TextKey.Stain2), ImGuiTableColumnFlags.WidthFixed, 48.0f);
            ImGui.TableHeadersRow();
            if (showWeapons)
            {
                DrawWeaponRow(id, TextKey.Mainhand, appearance?.Mainhand, appearance?.MainhandDyes ?? default, editActor);
                DrawWeaponRow(id, TextKey.Offhand, appearance?.Offhand, appearance?.OffhandDyes ?? default, editActor);
            }
            foreach (var slot in Enum.GetValues<OutfitSlot>())
            {
                var armor = outfit?.Equipment[(int)slot] ?? default;
                equipment.TryGetValue(slot, out var item);
                ImGui.TableNextRow();
                ImGui.TableNextColumn(); ImGui.TextUnformatted(slot.ToString());
                if (slot == OutfitSlot.Head && outfit is not null && (allowSourceEditing || editActor is not null))
                    DrawHeadgearSettings(id, outfit, editActor);
                ImGui.TableNextColumn();
                if (DrawEquipmentItem(outfit is not null, item, allowSourceEditing, id, slot, outfit, editActor))
                {
                    if (editActor is { } actor)
                        applySucceeded = plugin.SelectEquipment(new((int)slot, 0, 0), actor, out applyStatus);
                    else
                        plugin.TryUnequipSourceOutfitSlot(slot, out bulkActionStatus);
                }
                ImGui.TableNextColumn(); ImGui.TextUnformatted(outfit is null ? "-" : EquipmentDisplayFormatting.FormatSet(slot, armor.Set));
                ImGui.TableNextColumn(); ImGui.TextUnformatted(outfit is null ? "-" : EquipmentDisplayFormatting.FormatVariant(armor.Variant));
                ImGui.TableNextColumn(); DrawOutfitColor($"{id}-{slot}-1", outfit, slot, 0, allowSourceEditing, editActor);
                ImGui.TableNextColumn(); DrawOutfitColor($"{id}-{slot}-2", outfit, slot, 1, allowSourceEditing, editActor);
            }
            DrawFacewearRow(outfit, id, allowSourceEditing, editActor);
            ImGui.EndTable();
        }

        if (outfit is null)
            return;
        ImGui.TextUnformatted($"{T(TextKey.Hat)}: {(outfit.HatVisible ? T(TextKey.Visible) : T(TextKey.Hidden))}");
        ImGui.SameLine();
        ImGui.TextUnformatted($"{T(TextKey.Visor)}: {(outfit.VisorToggled ? T(TextKey.Toggled) : T(TextKey.Normal))}");
    }

    private void DrawWeaponRow(string id, TextKey slot, ulong? packed, WeaponDyes dyes, LogicalActorKey? actor)
    {
        var weapon = EquipmentDisplayFormatting.DecodeWeapon(packed ?? 0);
        var empty = packed.HasValue && weapon.Model == 0;
        var display = packed.HasValue && !empty ? plugin.GetWeaponDisplay(packed.Value) : null;
        ImGui.TableNextRow();
        ImGui.TableNextColumn(); ImGui.TextWrapped(T(slot));
        ImGui.TableNextColumn();
        ImGui.BeginGroup();
        var position = ImGui.GetCursorScreenPos();
        var size = new Vector2(32, 32);
        if (actor is not null && ImGui.Button($"+##weapon-{id}-{slot}", size))
        {
            equipmentPickerSlot = slot == TextKey.Mainhand ? 11 : 12;
            equipmentPickerActor = actor;
            equipmentPickerCurrent = new(equipmentPickerSlot, weapon.Model, 0,
                WeaponModel: (packed ?? 0) & WeaponSelection.ModelMask);
            equipmentSearch = string.Empty;
            equipmentPickerStatus = string.Empty;
            RefreshEquipmentResults();
            equipmentPickerOpen = true;
            equipmentPickerFocusRequested = true;
        }
        else if (actor is null)
            ImGui.Dummy(size);
        if (display?.IconId is > 0 && plugin.TryGetIconTexture(display.IconId, out var icon))
            ImGui.GetWindowDrawList().AddImage(icon!.Handle, position + new Vector2(2), position + size - new Vector2(2));
        ImGui.SameLine();
        ImGui.AlignTextToFramePadding();
        ImGui.TextWrapped(!packed.HasValue ? T(TextKey.Unavailable) : empty ? T(TextKey.NoEquipment)
            : display?.Name ?? T(TextKey.Unavailable));
        ImGui.EndGroup();
        if (actor is { } editActor && ImGui.IsItemHovered())
        {
            ImGui.SetTooltip(T(TextKey.ActorEquipmentHint));
            if (ImGui.IsMouseClicked(ImGuiMouseButton.Right))
                applySucceeded = plugin.SelectEquipment(new(slot == TextKey.Mainhand ? 11 : 12, 0, 0),
                    editActor, out applyStatus);
        }
        ImGui.TableNextColumn();
        ImGui.TextUnformatted(packed.HasValue ? $"w{weapon.Model:D4}\nb{weapon.Type:D4}" : "-");
        ImGui.TableNextColumn(); ImGui.TextUnformatted(packed.HasValue ? weapon.Variant.ToString() : "-");
        var dyeSlot = slot == TextKey.Mainhand ? 11 : 12;
        ImGui.TableNextColumn(); DrawEquipmentColor($"{id}-{slot}-1", T(slot),
            packed.HasValue ? dyes.AsArmor(packed.Value) : null, dyeSlot, 0, false, actor);
        ImGui.TableNextColumn(); DrawEquipmentColor($"{id}-{slot}-2", T(slot),
            packed.HasValue ? dyes.AsArmor(packed.Value) : null, dyeSlot, 1, false, actor);
    }

    private void DrawFacewearRow(OutfitData? outfit, string id, bool sourceEditing, LogicalActorKey? editActor)
    {
        var facewear = outfit?.Facewear;
        var available = facewear is { IsAvailable: true };
        var empty = available && facewear!.Value.ModelId == 0;
        var display = available && !empty ? plugin.GetFacewearDisplay(facewear!.Value.ModelId) : null;
        ImGui.TableNextRow();
        ImGui.TableNextColumn(); ImGui.TextWrapped(T(TextKey.Facewear));
        ImGui.TableNextColumn();
        ImGui.BeginGroup();
        DrawPickerIcon(id, 10, display?.Item.IconId ?? 0, outfit, sourceEditing || editActor is not null, editActor);
        ImGui.SameLine();
        ImGui.AlignTextToFramePadding();
        ImGui.TextWrapped(facewear is null ? "-" : empty ? T(TextKey.NoEquipment)
            : display is { } named && !string.IsNullOrWhiteSpace(named.Item.Name)
                ? named.Item.Name : T(TextKey.Unavailable));
        ImGui.EndGroup();
        if ((sourceEditing || editActor is not null) && outfit is not null && ImGui.IsItemHovered())
        {
            ImGui.SetTooltip(T(TextKey.ActorEquipmentHint));
            if (ImGui.IsMouseClicked(ImGuiMouseButton.Right))
            {
                if (editActor is { } actor)
                    applySucceeded = plugin.SelectEquipment(new(10, 0, 0), actor, out applyStatus);
                else
                    plugin.SelectEquipment(new(10, 0, 0), null, out bulkActionStatus);
            }
        }
        ImGui.TableNextColumn();
        ImGui.TextUnformatted(empty ? "0" : display is { } model ? model.Model.ToString() : "-");
        ImGui.TableNextColumn();
        ImGui.TextUnformatted(empty ? "0" : display is { } variant ? variant.Variant.ToString() : "-");
        ImGui.TableNextColumn(); ImGui.TextUnformatted("—");
        ImGui.TableNextColumn(); ImGui.TextUnformatted("—");
    }

    private bool DrawEquipmentItem(bool sourceAvailable, EquipmentDisplayEntry? item, bool allowSourceEditing,
        string id, OutfitSlot slot, OutfitData? outfit, LogicalActorKey? editActor)
    {
        ImGui.BeginGroup();
        DrawPickerIcon(id, (int)slot, item?.IconId ?? 0, outfit, allowSourceEditing || editActor is not null, editActor);
        var removeRequested = allowSourceEditing
            && sourceAvailable
            && ImGui.IsItemHovered()
            && ImGui.IsMouseClicked(ImGuiMouseButton.Right);
        ImGui.SameLine();
        ImGui.AlignTextToFramePadding();
        var name = !sourceAvailable
            ? "-"
            : item is { Set: 0 }
                ? T(TextKey.NoEquipment)
                : string.IsNullOrWhiteSpace(item?.Name)
                    ? T(TextKey.Unavailable)
                    : item.Name;
        ImGui.TextWrapped(name);
        ImGui.EndGroup();
        if (editActor is not null && sourceAvailable && ImGui.IsItemHovered())
        {
            ImGui.SetTooltip(T(TextKey.ActorEquipmentHint));
            removeRequested |= ImGui.IsMouseClicked(ImGuiMouseButton.Right);
        }
        return removeRequested;
    }

    private void DrawPickerIcon(string id, int slot, uint icon, OutfitData? outfit, bool editable, LogicalActorKey? actor)
    {
        var position = ImGui.GetCursorScreenPos();
        var size = new Vector2(32, 32);
        var clicked = false;
        if (editable && outfit is not null)
            clicked = ImGui.Button($"+##equipment-{id}-{slot}", size);
        else
            ImGui.Dummy(size);
        if (icon != 0 && plugin.TryGetIconTexture(icon, out var texture))
            ImGui.GetWindowDrawList().AddImage(texture!.Handle, position + new Vector2(2), position + size - new Vector2(2));
        if (editable && ImGui.IsItemHovered())
            ImGui.SetTooltip(T(TextKey.ChooseEquipmentHint));
        if (!clicked || outfit is null)
            return;
        equipmentPickerSlot = slot;
        equipmentPickerActor = actor;
        if (slot == 10)
        {
            var display = plugin.GetFacewearDisplay(outfit.Facewear.ModelId);
            equipmentPickerCurrent = new(slot, display?.Model ?? 0, display?.Variant ?? 0, outfit.Facewear.ModelId);
        }
        else
        {
            var armor = outfit.Equipment[slot];
            equipmentPickerCurrent = new(slot, armor.Set, armor.Variant);
        }
        equipmentSearch = string.Empty;
        equipmentNumber = slot == 10 ? equipmentPickerCurrent.Model.ToString()
            : EquipmentDisplayFormatting.FormatSet((OutfitSlot)slot, equipmentPickerCurrent.Model);
        equipmentVariant = equipmentPickerCurrent.Variant;
        equipmentPickerStatus = string.Empty;
        RefreshEquipmentResults();
        equipmentPickerOpen = true;
        equipmentPickerFocusRequested = true;
    }

    private void RefreshEquipmentResults()
    {
        equipmentPickerJob = plugin.CurrentWeaponJob;
        equipmentPickerLanguage = plugin.GameLanguage;
        equipmentResults = plugin.SearchEquipment(equipmentPickerSlot, equipmentSearch, ActiveEquipmentFilter);
        equipmentPickerCurrentDisplay = plugin.GetEquipmentChoices(equipmentPickerSlot)
            .FirstOrDefault(choice => choice.Key == equipmentPickerCurrent);
    }

    private void SelectPickerEquipment(EquipmentChoiceKey key)
    {
        if (plugin.SelectEquipment(key, equipmentPickerActor, out equipmentPickerStatus))
        {
            if (equipmentPickerActor is null) bulkActionStatus = equipmentPickerStatus;
            equipmentPickerOpen = false;
        }
    }

    private void DrawOutfitColor(string id, OutfitData? outfit, OutfitSlot slot, int channel,
        bool sourceEditing, LogicalActorKey? actor)
        => DrawEquipmentColor(id, slot.ToString(), outfit?.Equipment[(int)slot], (int)slot,
            channel, sourceEditing, actor);

    private bool SetEquipmentDye(int slot, int channel, DyeColor? color, bool clearDye, LogicalActorKey? actor)
    {
        if (actor is { } key)
        {
            applySucceeded = slot >= 11
                ? plugin.SetActorWeaponDye(key, slot == 12, channel, color, clearDye, out applyStatus)
                : plugin.SetActorDye(key, (OutfitSlot)slot, channel, color, clearDye, out applyStatus);
            return applySucceeded == true;
        }
        if (clearDye) plugin.ClearSourceDye((OutfitSlot)slot, channel);
        else plugin.SetSourceColor((OutfitSlot)slot, channel, color);
        return true;
    }

    private void DrawEquipmentColor(string id, string slotLabel, ArmorAppearance? value, int slot,
        int channel, bool sourceEditing, LogicalActorKey? actor)
    {
        if (value is not { } armor)
        {
            ImGui.TextUnformatted("-");
            return;
        }
        var editable = sourceEditing || actor is not null;
        var custom = channel == 0 ? armor.Color1 : armor.Color2;
        var stainId = channel == 0 ? armor.Stain1 : armor.Stain2;
        var originalColor = custom is null || custom.Value.UseOriginalColor;
        var undyed = originalColor && stainId == 0;
        var stain = plugin.GetStainDisplay(stainId);
        var rgb = custom is { UseOriginalColor: false } color ? new Vector3(color.R, color.G, color.B)
            : stain is { HasColor: true } ? new Vector3(stain.R, stain.G, stain.B) / 255f : Vector3.One;
        var label = $"{slotLabel} / {T(channel == 0 ? TextKey.Stain1 : TextKey.Stain2)}";
        var clicked = undyed
            ? ImGui.Button($"##color-{id}", new Vector2(24, 24))
            : ImGui.ColorButton($"##color-{id}", new Vector4(rgb, 1), ImGuiColorEditFlags.NoTooltip,
                new Vector2(24, 24));
        if (clicked && editable)
        {
            actorDyeDraft = rgb;
            actorOriginalColorDraft = originalColor;
            actorMetallicDraft = custom?.Metallic is { } metallic ? metallic ? 2 : 1 : 0;
            ImGui.OpenPopup($"color-picker-{id}");
        }
        if (ImGui.IsItemHovered())
        {
            ImGui.SetTooltip($"{label}\n{(undyed ? T(TextKey.NoDye) : !originalColor ? T(TextKey.FreeColor) : stain?.Name ?? T(TextKey.Unavailable))}"
                + (editable ? $"\n{T(TextKey.FreeColorHint)}" : string.Empty));
            if (editable && ImGui.IsMouseClicked(ImGuiMouseButton.Right))
                SetEquipmentDye(slot, channel, null, true, actor);
        }
        if (!editable || !ImGui.BeginPopup($"color-picker-{id}"))
            return;
        ImGui.TextUnformatted(label);
        if (actor is not null)
        {
            rgb = actorDyeDraft;
            originalColor = actorOriginalColorDraft;
        }
        var metallicMode = actor is not null ? actorMetallicDraft
            : custom?.Metallic is { } metal ? metal ? 2 : 1 : 0;
        ImGui.SetNextItemWidth(250);
        var changed = ImGui.ColorPicker3($"##picker-{id}", ref rgb,
            ImGuiColorEditFlags.DisplayHex | ImGuiColorEditFlags.PickerHueBar);
        if (changed)
        {
            originalColor = false;
            // A free color starts on the undyed finish unless metallic is enabled.
            if (metallicMode == 0)
                metallicMode = 1;
        }
        ImGui.SetNextItemWidth(250);
        changed |= ImGui.Combo(T(TextKey.Metallic), ref metallicMode,
            new[] { T(TextKey.DyeFinish), T(TextKey.MaterialOriginal), "ON" }, 3);
        ImGui.TextWrapped(T(TextKey.MetallicHint));
        DyeColor? selectedColor = originalColor && metallicMode == 0 ? null
            : new DyeColor(rgb.X, rgb.Y, rgb.Z)
                { Metallic = metallicMode == 0 ? null : metallicMode == 2, UseOriginalColor = originalColor };
        if (actor is not null)
        {
            actorDyeDraft = rgb;
            actorMetallicDraft = metallicMode;
            actorOriginalColorDraft = originalColor;
        }
        if (changed)
            SetEquipmentDye(slot, channel, selectedColor, false, actor);
        var restoreDye = stainId != 0 && ImGui.Button($"{T(TextKey.ClearFreeColor)}##{id}");
        var restoreUndyed = ImGui.Button($"{T(TextKey.RestoreUndyedColor)}##undyed-{id}");
        if (restoreDye || restoreUndyed)
        {
            if (SetEquipmentDye(slot, channel, null, restoreUndyed, actor) && actor is not null)
                ImGui.CloseCurrentPopup();
        }
        ImGui.TextWrapped(T(actor is null ? TextKey.FreeColorApplyHint : TextKey.ActorDyeApplyHint));
        ImGui.EndPopup();
    }

    private void DrawStainSwatch(string id, bool sourceAvailable, byte stainId)
    {
        if (!sourceAvailable)
        {
            ImGui.TextUnformatted("-");
            return;
        }

        var stain = plugin.GetStainDisplay(stainId);
        var color = stain is { HasColor: true }
            ? new Vector4(stain.R / 255.0f, stain.G / 255.0f, stain.B / 255.0f, 1.0f)
            : Vector4.Zero;
        ImGui.ColorButton(
            $"##stain-{id}",
            color,
            ImGuiColorEditFlags.NoTooltip | ImGuiColorEditFlags.NoPicker | ImGuiColorEditFlags.NoDragDrop,
            new Vector2(24.0f, 24.0f));
        if (!ImGui.IsItemHovered())
            return;
        if (stain is { HasColor: true })
            ImGui.SetTooltip($"{stain.Name}\nRGB: {stain.R}, {stain.G}, {stain.B}\n#{stain.R:X2}{stain.G:X2}{stain.B:X2}");
        else
            ImGui.SetTooltip(stain?.Name ?? T(TextKey.Unavailable));
    }

    private bool IsActorModifiedForDraw(LogicalActorKey actor)
    {
        if (!actorModifiedForDraw.TryGetValue(actor, out var modified))
            actorModifiedForDraw[actor] = modified = plugin.IsActorModified(actor);
        return modified;
    }

    private bool IsActorPinnedForDraw(LogicalActorKey actor)
    {
        var pinStart = UiTimestamp();
        if (!actorPinnedForDraw.TryGetValue(actor, out var pinned))
            actorPinnedForDraw[actor] = pinned = plugin.IsOutfitPinned(actor);
        AddUiTiming(6, pinStart);
        return pinned;
    }

    private void DrawActorsTab()
    {
        var uiStart = UiTimestamp();
        // Share display-only checks within this draw; never retain them across frames.
        actorModifiedForDraw.Clear();
        actorPinnedForDraw.Clear();
        var pinStart = UiTimestamp();
        DrawActorPinActions();
        AddUiTiming(1, pinStart);
        var actorCount = DrawActors();
        AddUiTiming(0, uiStart);
        ReportUiTiming(actorCount);
    }

    private void DrawActorPinActions()
    {
        var modifiedCount = plugin.CountModifiedPinActors(IsActorModifiedForDraw);
        var pinLabel = T(TextKey.PinModifiedActors, modifiedCount);
        var clearLabel = T(TextKey.UnpinAllActors, plugin.AppearancePinCount);
        ImGui.BeginDisabled(modifiedCount == 0);
        if (ImGui.Button($"{pinLabel}###pin-modified-actors"))
        {
            pinActionStatus = plugin.PinModifiedActors();
            actorModifiedForDraw.Clear();
            actorPinnedForDraw.Clear();
        }
        ImGui.EndDisabled();
        if (ImGui.IsItemHovered(ImGuiHoveredFlags.AllowWhenDisabled))
            ImGui.SetTooltip(T(TextKey.PinModifiedActorsHint));
        if (ImGui.GetContentRegionAvail().X >= ImGui.CalcTextSize(pinLabel).X
            + ImGui.CalcTextSize(clearLabel).X + ImGui.GetStyle().FramePadding.X * 4
            + ImGui.GetStyle().ItemSpacing.X)
            ImGui.SameLine();
        ImGui.BeginDisabled(plugin.AppearancePinCount == 0);
        if (ImGui.Button($"{clearLabel}###unpin-all-actors"))
        {
            pinActionStatus = plugin.UnpinAllActors();
            actorModifiedForDraw.Clear();
            actorPinnedForDraw.Clear();
        }
        ImGui.EndDisabled();
        if (ImGui.IsItemHovered(ImGuiHoveredFlags.AllowWhenDisabled))
            ImGui.SetTooltip(T(TextKey.UnpinAllActorsHint));
        if (pinActionStatus.Length != 0)
            ImGui.TextWrapped(pinActionStatus);
        ImGui.Separator();
    }

    private void DrawModelSearchTab()
    {
        DrawModelSearchControls();
        var source = plugin.GetModelSearchEntries();
        var key = (plugin.GameLanguage, selectedCategory, modelNameFilter, modelIdFilter,
            selectedRace, selectedTribe, selectedGender, includeAdultHumans, includeYoungNpc);
        if (!ReferenceEquals(filteredModelSource, source) || modelFilterKey != key)
        {
            filteredModels = source.Where(MatchesModelFilter).ToArray();
            filteredModelSource = source;
            modelFilterKey = key;
        }
        DrawModels(filteredModels);
    }

    private int DrawActors()
    {
        var listStart = UiTimestamp();
        var tableVisible = ImGui.BeginTable("##actor-results", 2, ImGuiTableFlags.BordersInnerV | ImGuiTableFlags.Resizable, Vector2.Zero);
        var countPosition = Vector2.Zero;
        var countSize = Vector2.Zero;
        if (tableVisible)
        {
            ImGui.TableSetupColumn(T(TextKey.Actors), ImGuiTableColumnFlags.WidthFixed, 280.0f);
            ImGui.TableSetupColumn(T(TextKey.Details), ImGuiTableColumnFlags.WidthStretch);
            ImGui.TableNextRow();
            ImGui.TableNextColumn();

            // Reserve the heading here, then draw the count from this frame's filter results.
            countPosition = ImGui.GetCursorScreenPos();
            countSize = new Vector2(Math.Max(0, ImGui.GetContentRegionAvail().X), ImGui.GetTextLineHeight());
            ImGui.Dummy(countSize);
            ImGui.SetNextItemWidth(-1);
            ImGui.InputTextWithHint("##actor-filter", T(TextKey.FilterByName), ref actorFilter, 128);
            ImGui.SetNextItemWidth(-1);
            var actorTypeNames = ActorTypeNames();
            ImGui.Combo("##actor-type", ref selectedActorType, actorTypeNames, actorTypeNames.Length);
            ImGui.SetNextItemWidth(-1);
            var outfitStateNames = ActorOutfitStateNames();
            ImGui.Combo("##actor-outfit-state", ref selectedActorOutfitState, outfitStateNames, outfitStateNames.Length);
            ImGui.SetNextItemWidth(-1);
            DrawActorRaceFilter();
            ImGui.SetNextItemWidth(-1);
            DrawActorGenderFilter();

            ImGui.TextUnformatted(T(TextKey.ActorSortOrder));
            ImGui.SetNextItemWidth(-1);
            var sortNames = new[] { T(TextKey.ActorSortDefault), T(TextKey.ActorSortNearest) };
            ImGui.Combo("##actor-sort", ref selectedActorSort, sortNames, sortNames.Length);
        }
        AddUiTiming(3, listStart);

        var filterStart = UiTimestamp();
        var visibleActors = plugin.GetVisibleActors();
        var pinnedActors = plugin.GetPinnedActorKeysForDisplay(visibleActors);
        Vector3? localPlayerPosition = null;
        foreach (var actor in visibleActors)
        {
            actorPinnedForDraw[actor.Key] = pinnedActors.Contains(actor.Key);
            if (actor.IsLocalPlayer)
                localPlayerPosition ??= actor.Current.Position;
        }
        IReadOnlyList<ActorEntry> actors = FilterActors(visibleActors, actorFilter, selectedActorType,
            selectedActorOutfitState, selectedActorRace, selectedActorGender,
            string.IsNullOrWhiteSpace(actorFilter) ? default : plugin.GameLanguage,
            IsActorPinnedForDraw, IsActorModifiedForDraw, ResolveActorForFilter);
        if (selectedActorKey is { } selectedKey && !plugin.TryResolveActor(selectedKey, out _))
            selectedActorKey = null;
        AddUiTiming(2, filterStart);

        if (tableVisible)
        {
            listStart = UiTimestamp();
            var draw = ImGui.GetWindowDrawList();
            draw.PushClipRect(countPosition, countPosition + countSize, true);
            draw.AddText(countPosition, ImGui.GetColorU32(ImGuiCol.Text), T(TextKey.VisibleActors, actors.Count));
            draw.PopClipRect();

            if (selectedActorSort == 1 && localPlayerPosition is { } origin)
                actors = ActorRegistry.OrderByDistanceForDisplay(actors, origin);

            var listHeight = Math.Max(120.0f, ImGui.GetContentRegionAvail().Y);
            if (ImGui.BeginChild("##actors", new Vector2(0, listHeight), true))
            {
                var targetKey = plugin.GetCurrentTargetActorKey();
                var clipper = ImGui.ImGuiListClipper();
                try
                {
                    clipper.Begin(actors.Count, ImGui.GetTextLineHeightWithSpacing());
                    while (clipper.Step())
                    for (var i = clipper.DisplayStart; i < clipper.DisplayEnd; ++i)
                    {
                        var actor = actors[i];
                        var selected = selectedActorKey == actor.Key;
                        var modified = IsActorModifiedForDraw(actor.Key);
                        var pinned = IsActorPinnedForDraw(actor.Key);
                        var localPlayerLabel = actor.IsLocalPlayer ? $" ({T(TextKey.IncludeYourself)})" : string.Empty;
                        var activated = DrawActorIndicatorRow(actor.Key, $"{actor.Name}{localPlayerLabel}",
                            selected, targetKey == actor.Key, modified, pinned, out var hovered);
                        if (hovered && (modified || pinned))
                            ImGui.SetTooltip(T(pinned ? TextKey.PinnedOutfit : TextKey.ModifiedOutfit));
                        if (activated)
                        {
                            selectedActorKey = actor.Key;
                            plugin.Diagnostics.Log.Write(new DiagnosticLogEntry
                            {
                                EventId = DiagnosticEventIds.UserActionRequested,
                                Category = DiagnosticCategory.UserAction,
                                Message = "Actor selected.",
                                ActorKey = plugin.Diagnostics.FormatActorKey(actor.Key, actor.Name),
                                Properties = new Dictionary<string, object?> { ["objectKind"] = actor.Kind, ["representationCount"] = actor.Representations.Count },
                            });
                        }
                    }
                }
                finally { clipper.Destroy(); }
            }

            ImGui.EndChild();
            ImGui.TableNextColumn();
            AddUiTiming(3, listStart);
            var detailsStart = UiTimestamp();
            DrawActorDetails();
            AddUiTiming(4, detailsStart);
            ImGui.EndTable();
        }
        return actors.Count;
    }

    private void DrawActorDetails()
    {
        if (ImGui.BeginChild("##actor-details", Vector2.Zero, false, ImGuiWindowFlags.NoScrollbar | ImGuiWindowFlags.NoScrollWithMouse))
        {
            if (selectedActorKey is not { } key
                || !plugin.TryResolveActorRepresentation(key, out var actor, out var current))
            {
                ImGui.TextDisabled(T(TextKey.SelectActor));
                ImGui.EndChild();
                return;
            }

            var namePosition = ImGui.GetCursorScreenPos();
            var nameSize = ImGui.GetFontSize() * 1.25f;
            ImGui.GetWindowDrawList().AddText(ImGui.GetFont(), nameSize, namePosition, ImGui.GetColorU32(ImGuiCol.Text), actor.Name);
            ImGui.Dummy(new Vector2(ImGui.CalcTextSize(actor.Name).X * 1.25f, nameSize + 4));
            var actorPinned = plugin.IsOutfitPinned(actor.Key);
            ImGui.BeginDisabled(!actorPinned && !plugin.IsActorModified(actor.Key));
            ImGui.PushID("actor-appearance-pin");
            var pinClicked = Dalamud.Interface.Components.ImGuiComponents.IconButtonWithText(Dalamud.Interface.FontAwesomeIcon.Thumbtack,
                T(actorPinned ? TextKey.UnpinOutfit : TextKey.PinCurrentAppearance), Vector2.Zero);
            ImGui.PopID();
            if (pinClicked)
            {
                plugin.TrySetOutfitPinned(actor.Key, !actorPinned, out pinActionStatus);
            }
            ImGui.EndDisabled();
            ImGui.SameLine();
            var restoreLabel = T(TextKey.RestoreAllActorChanges);
            if (ImGui.GetContentRegionAvail().X < ImGui.CalcTextSize(restoreLabel).X + ImGui.GetFontSize()
                + ImGui.GetStyle().ItemInnerSpacing.X + ImGui.GetStyle().FramePadding.X * 2)
                ImGui.NewLine();
            ImGui.PushID("actor-restore-all");
            var restoreAll = Dalamud.Interface.Components.ImGuiComponents.IconButtonWithText(
                Dalamud.Interface.FontAwesomeIcon.Undo, restoreLabel, Vector2.Zero);
            ImGui.PopID();
            if (actorPinned)
            {
                ImGui.SameLine();
                if (ImGui.GetContentRegionAvail().X < ImGui.CalcTextSize(T(TextKey.PinnedOutfit)).X)
                    ImGui.NewLine();
                ImGui.TextColored(new Vector4(1.0f, 0.74f, 0.25f, 1.0f), T(TextKey.PinnedOutfit));
            }
            DrawActorDetailTabs();
            switch (actorDetailTab)
            {
                case 0:
                    DrawCustomizeEditor(actor, current);
                    break;
                case 1:
                    DrawEquipmentCopyActions(current);
                    if (ImGui.BeginChild("##actor-equipment-scroll", Vector2.Zero, false))
                        DrawActorEquipment(actor, current);
                    ImGui.EndChild();
                    break;
                case 2:
                    if (ImGui.BeginChild("##actor-information-scroll", Vector2.Zero, false))
                        DrawActorInformation(actor, current);
                    ImGui.EndChild();
                    break;
            }
            if (restoreAll)
                applySucceeded = plugin.TryRestoreActor(actor.Key, out applyStatus);
        }
        ImGui.EndChild();
    }

    private void DrawActorInformation(ActorEntry actor, ActorSnapshot current)
    {
        var appearance = current.CurrentAppearance;
        DrawActorAppearanceInfo(current);
        if (ImGui.CollapsingHeader($"{T(TextKey.OtherCharacterInfo)}###actor-other-info")
            && ImGui.BeginTable("##actor-detail-fields", 2, ImGuiTableFlags.RowBg | ImGuiTableFlags.BordersInnerH))
        {
            ImGui.TableSetupColumn(T(TextKey.Field), ImGuiTableColumnFlags.WidthFixed, 150.0f);
            ImGui.TableSetupColumn(T(TextKey.Value), ImGuiTableColumnFlags.WidthStretch);
            DrawDetailRow(T(TextKey.ActorType), T(IsPlayerActor(actor) ? TextKey.Players : TextKey.Npcs));
            DrawDetailRow(T(TextKey.ObjectKind), actor.Kind.ToString());
            DrawDetailRow(T(TextKey.Representation), actor.Representations.Count.ToString());
            DrawDetailRow(T(TextKey.ObjectIndex), current.RepresentationKey.ObjectIndex.ToString());
            DrawDetailRow(T(TextKey.OriginalObjectIndex), actor.Key.OriginalObjectIndex.ToString());
            DrawDetailRow(T(TextKey.GameObjectId), $"0x{current.RepresentationKey.GameObjectId:X}");
            DrawDetailRow(T(TextKey.EntityId), $"0x{current.RepresentationKey.EntityId:X}");
            DrawDetailRow(T(TextKey.BaseId), current.BaseId.ToString());
            DrawDetailRow(T(TextKey.ModelCharaId), current.ModelCharaId.ToString());
            DrawDetailRow(T(TextKey.Category), appearance?.Category.ToString() ?? T(TextKey.Unavailable));
            ImGui.EndTable();
        }
        if (ImGui.CollapsingHeader($"{T(TextKey.RawAppearanceInfo)}###actor-raw-info")
            && ImGui.BeginTable("##actor-raw-fields", 2, ImGuiTableFlags.RowBg | ImGuiTableFlags.BordersInnerH))
        {
            ImGui.TableSetupColumn(T(TextKey.Field), ImGuiTableColumnFlags.WidthFixed, 150);
            ImGui.TableSetupColumn(T(TextKey.Value), ImGuiTableColumnFlags.WidthStretch);
            DrawDetailRow(
                T(TextKey.Customize),
                appearance is { Customize.IsEmpty: false }
                    ? Convert.ToHexString(appearance.Customize.AsSpan())
                    : T(TextKey.Unavailable));
            DrawDetailRow(T(TextKey.Mainhand), appearance?.Mainhand is { } mainhand ? $"0x{mainhand:X16}" : T(TextKey.Unavailable));
            DrawDetailRow(T(TextKey.Offhand), appearance?.Offhand is { } offhand ? $"0x{offhand:X16}" : T(TextKey.Unavailable));
            ImGui.EndTable();
        }
        if (ImGui.CollapsingHeader($"{T(TextKey.ActorStateInfo)}###actor-state-info")
            && ImGui.BeginTable("##actor-state-fields", 2, ImGuiTableFlags.RowBg | ImGuiTableFlags.BordersInnerH))
        {
            ImGui.TableSetupColumn(T(TextKey.Field), ImGuiTableColumnFlags.WidthFixed, 150);
            ImGui.TableSetupColumn(T(TextKey.Value), ImGuiTableColumnFlags.WidthStretch);
            DrawDetailRow(T(TextKey.Level), current.Level.ToString());
            DrawDetailRow(T(TextKey.IsLocalPlayer), current.IsLocalPlayer ? T(TextKey.Yes) : T(TextKey.No));
            DrawDetailRow(
                T(TextKey.BulkOutfitModified),
                plugin.IsOutfitModified(actor.Key) || plugin.IsOutfitPinned(actor.Key)
                    ? T(TextKey.Yes)
                    : T(TextKey.No));
            DrawDetailRow(T(TextKey.GPoseRepresentation), current.RepresentationKey.IsGPoseRepresentation ? T(TextKey.Yes) : T(TextKey.No));
            ImGui.EndTable();
        }

    }

    private void DrawActorEquipment(ActorEntry actor, ActorSnapshot current)
    {
        var appearance = current.CurrentAppearance;
        ImGui.Spacing();
        ImGui.TextUnformatted(T(TextKey.Equipment));
        var currentOutfit = EquipmentDisplayFormatting.CreateHumanOutfit(appearance);
        var equipmentStart = UiTimestamp();
        DrawOutfitDisplay($"actor-current-outfit-{actor.Key.GetHashCode()}", currentOutfit,
            editActor: actor.Key, showWeapons: true, appearance: appearance);
        AddUiTiming(5, equipmentStart);
        if (plugin.WeaponSelectionActor == actor.Key && !string.IsNullOrEmpty(plugin.WeaponSelectionStatus))
            ImGui.TextWrapped(plugin.WeaponSelectionStatus);

        ImGui.Spacing();
        var hasOutfitOverride = plugin.TryGetOutfitOverride(actor.Key, out var outfitState);
        if (hasOutfitOverride)
        {
            if (ImGui.CollapsingHeader($"{T(TextKey.OriginalEquipment)}###actor-original-outfit-header-{actor.Key.GetHashCode()}"))
                DrawOutfitDisplay($"actor-original-outfit-{actor.Key.GetHashCode()}", outfitState.Original);
            ImGui.Spacing();
            if (ImGui.CollapsingHeader($"{T(TextKey.AppliedEquipment)}###actor-applied-outfit-header-{actor.Key.GetHashCode()}"))
                DrawOutfitDisplay($"actor-applied-outfit-{actor.Key.GetHashCode()}", outfitState.Desired);
        }
        else if (plugin.TryGetPinnedOutfit(actor.Key, out var pinnedOutfit))
        {
            if (ImGui.CollapsingHeader($"{T(TextKey.AppliedEquipment)}###actor-applied-outfit-header-{actor.Key.GetHashCode()}"))
                DrawOutfitDisplay($"actor-pinned-outfit-{actor.Key.GetHashCode()}", pinnedOutfit);
        }

        ImGui.Spacing();
        var resetRow = MeasureResetRow(ImGui.GetContentRegionAvail().X, TextKey.EquipmentResetHint);
        if (DrawResetRow("###restore-actor", resetRow))
        {
            equipmentCopyOperation = null;
            equipmentCopyStatus = string.Empty;
            void ShowResult(bool success)
            {
                if (equipmentCopyStatusTarget == (actor.Key, current.RepresentationKey))
                    equipmentCopyStatus = $"{T(TextKey.RestoreOriginalState)}  {T(success ? TextKey.Succeeded : TextKey.Failed)}";
            }
            if (!plugin.StartActorEquipmentRestore(current, ShowResult))
                ShowResult(false);
        }
    }

    private static void PushDangerButtonColors()
    {
        ImGui.PushStyleColor(ImGuiCol.Button, new Vector4(0.55f, 0.08f, 0.08f, 1.0f));
        ImGui.PushStyleColor(ImGuiCol.ButtonHovered, new Vector4(0.75f, 0.12f, 0.12f, 1.0f));
        ImGui.PushStyleColor(ImGuiCol.ButtonActive, new Vector4(0.95f, 0.18f, 0.18f, 1.0f));
    }

    private void DrawActorRaceFilter()
    {
        if (ImGui.BeginCombo("##actor-race", GetRaceFilterName(selectedActorRace)))
        {
            for (var i = 0; i < HumanRaces.Length; ++i)
            {
                if (ImGui.Selectable($"{GetRaceFilterName(i)}###actor-race-{i}", selectedActorRace == i))
                    selectedActorRace = i;
            }

            ImGui.EndCombo();
        }
    }

    private void DrawActorGenderFilter()
    {
        if (ImGui.BeginCombo("##actor-gender", GetGenderFilterName(selectedActorGender)))
        {
            for (var i = 0; i < HumanGenders.Length; ++i)
            {
                if (ImGui.Selectable($"{GetGenderFilterName(i)}###actor-gender-{i}", selectedActorGender == i))
                    selectedActorGender = i;
            }

            ImGui.EndCombo();
        }
    }

    private void DrawModels(IReadOnlyList<ModelSearchEntry> models)
    {
        ImGui.TextUnformatted(T(TextKey.Results, models.Count));

        if (ImGui.BeginTable("##model-results", 2, ImGuiTableFlags.BordersInnerV | ImGuiTableFlags.Resizable, Vector2.Zero))
        {
            ImGui.TableSetupColumn(T(TextKey.Characters), ImGuiTableColumnFlags.WidthFixed, 280.0f);
            ImGui.TableSetupColumn(T(TextKey.Details), ImGuiTableColumnFlags.WidthStretch);
            ImGui.TableNextRow();
            ImGui.TableNextColumn();

            if (ImGui.BeginChild("##model-name-list", Vector2.Zero, true))
            {
                var clipper = ImGui.ImGuiListClipper();
                try
                {
                    clipper.Begin(models.Count);
                    while (clipper.Step())
                    for (var index = clipper.DisplayStart; index < clipper.DisplayEnd; ++index)
                    {
                        var model = models[index];
                        var selected = IsSelectedModel(model);
                        if (ImGui.Selectable($"{model.Name}##model-{model.RowId}-{model.Source}-{model.SourceId}", selected))
                        {
                            selectedModel = model;
                            plugin.ClearModelEquipmentFailure(plugin.GameLanguage);
                            var previewAssets = plugin.GetModelPreviewAssets(model);
                            var previewSupport = plugin.GetModelPreviewSupport(model);
                            plugin.Diagnostics.Log.Write(new DiagnosticLogEntry
                            {
                                EventId = DiagnosticEventIds.UserActionRequested,
                                Category = DiagnosticCategory.UserAction,
                                Message = "Model selected.",
                                Properties = new Dictionary<string, object?>
                                {
                                    ["modelCharaId"] = model.ModelId,
                                    ["modelName"] = model.Name,
                                    ["category"] = model.Category,
                                    ["race"] = model.Race,
                                    ["tribe"] = model.Tribe,
                                    ["completeness"] = model.Completeness,
                                    ["source"] = model.Source,
                                    ["sourceRowId"] = model.SourceId,
                                    ["previewReadiness"] = previewAssets.Readiness,
                                    ["previewAssetsPresent"] = previewAssets.PresentCount,
                                    ["previewAssetsMissing"] = previewAssets.MissingCount,
                                    ["previewAssetsNotUsed"] = previewAssets.OptionalMissingCount,
                                    ["previewBackend"] = previewSupport.PreferredBackend,
                                    ["previewCompleteness"] = previewSupport.Completeness,
                                    ["previewSupported"] = previewSupport.CanPreview,
                                    ["previewSupportReason"] = previewSupport.Reason,
                                },
                            });
                            plugin.Diagnostics.Log.Write(new DiagnosticLogEntry
                            {
                                EventId = DiagnosticEventIds.PreviewAssetsResolved,
                                Category = DiagnosticCategory.ModelSearch,
                                Message = "Model preview assets resolved.",
                                Outcome = previewAssets.Readiness.ToString(),
                                Properties = new Dictionary<string, object?>
                                {
                                    ["modelCharaId"] = model.ModelId,
                                    ["category"] = model.Category,
                                    ["type"] = model.Type,
                                    ["model"] = model.Model,
                                    ["base"] = model.Base,
                                    ["variant"] = model.Variant,
                                    ["presentAssets"] = previewAssets.PresentCount,
                                    ["missingAssets"] = previewAssets.MissingCount,
                                    ["notUsedAssets"] = previewAssets.OptionalMissingCount,
                                    ["preferredBackend"] = previewSupport.PreferredBackend,
                                    ["previewCompleteness"] = previewSupport.Completeness,
                                    ["previewSupported"] = previewSupport.CanPreview,
                                    ["supportReason"] = previewSupport.Reason,
                                    ["assetPaths"] = previewAssets.Assets.Select(static asset => $"{asset.Label}:{asset.IsRequired}:{asset.IsPresent}:{asset.Path}").ToArray(),
                                },
                            });
                        }
                    }
                }
                finally
                {
                    clipper.Destroy();
                }
            }
            ImGui.EndChild();
            ImGui.TableNextColumn();
            DrawModelDetails();
            ImGui.EndTable();
        }
    }

    private void DrawModelDetails()
    {
        if (modelEquipmentCopyTarget is { } copyTarget && !IsSelectedModel(copyTarget))
        {
            modelEquipmentCopyTarget = null;
            modelEquipmentCopyStatus = string.Empty;
        }
        if (modelCustomizeCopyTarget is { } customizeCopyTarget && !IsSelectedModel(customizeCopyTarget))
        {
            modelCustomizeCopyTarget = null;
            modelCustomizeCopyStatus = string.Empty;
        }
        if (ImGui.BeginChild("##model-details", Vector2.Zero, true))
        {
            if (selectedModel is not { } model)
            {
                plugin.SelectPreviewModel(null);
                ImGui.TextDisabled(T(TextKey.SelectCharacter));
                ImGui.EndChild();
                return;
            }

            DrawModelHeader(model);
            if (plugin.Configuration.Enable3DPreview)
            {
                plugin.SelectPreviewModel(model);
                DrawModelPreview();
            }
            else
            {
                plugin.SelectPreviewModel(null);
                ImGui.TextDisabled(T(TextKey.PreviewDisabled));
                ImGui.Spacing();
            }

            if (ImGui.BeginTable("##model-detail-fields", 2, ImGuiTableFlags.RowBg | ImGuiTableFlags.BordersInnerH))
            {
                ImGui.TableSetupColumn(T(TextKey.Field), ImGuiTableColumnFlags.WidthFixed, 110.0f);
                ImGui.TableSetupColumn(T(TextKey.Value), ImGuiTableColumnFlags.WidthStretch);
                DrawDetailRow(T(TextKey.ModelId), model.ModelId.ToString());
                DrawDetailRow(T(TextKey.Category), CategoryNames()[(int)model.Category]);
                DrawDetailRow(T(TextKey.Source), $"{model.Source} #{model.SourceId}");
                DrawDetailRow(T(TextKey.Type), model.Type.ToString());
                DrawDetailRow(T(TextKey.Model), model.Model.ToString());
                DrawDetailRow(T(TextKey.Base), model.Base.ToString());
                DrawDetailRow(T(TextKey.Variant), model.Variant.ToString());
                DrawDetailRow(T(TextKey.Data), model.Completeness.ToString());

                if (model.Category == ModelCategory.Human)
                {
                    DrawDetailRow(T(TextKey.Race), plugin.GetRaceName(model.Race));
                    DrawDetailRow(T(TextKey.Tribe), plugin.GetTribeName(model.Tribe));
                    DrawDetailRow("Gender", GetGenderName(model.Gender));
                    DrawDetailRow("Age", GetAgeName(model.BodyType));
                    DrawDetailRow("Body Type", model.BodyType.ToString());
                }

                ImGui.EndTable();
            }

            if (plugin.Configuration.Enable3DPreview)
            {
                DrawPreviewAssetReport(plugin.GetModelPreviewAssets(model));
                if (plugin.GetModelPreviewGeometry(model) is { } geometry)
                    DrawPreviewGeometryReport(geometry);
            }

            if (model.Category == ModelCategory.Human)
            {
                ImGui.Spacing();
                ImGui.TextUnformatted(T(TextKey.Equipment));
                var outfit = plugin.GetHumanOutfit(model);
                var ready = outfit is null ? true : plugin.PrepareModelEquipment(plugin.GameLanguage);
                if (ready == true)
                    DrawOutfitDisplay("model-equipment", outfit);
                else
                    ImGui.TextDisabled(ready is null ? "…" : T(TextKey.Unavailable));
            }

            if (awaitingApplyTerminal
                && awaitingApplyOperationId is { } awaitedOperationId
                && plugin.AppearanceOperationId == awaitedOperationId
                && plugin.AppearanceSucceeded is { } terminalSucceeded)
            {
                applyStatus = plugin.AppearanceStatus;
                applySucceeded = terminalSucceeded;
                awaitingApplyTerminal = false;
                awaitingApplyOperationId = null;
            }

            if (!string.IsNullOrWhiteSpace(applyStatus))
            {
                if (applySucceeded is { } succeeded)
                {
                    var color = succeeded
                        ? new Vector4(0.35f, 0.85f, 0.45f, 1.0f)
                        : new Vector4(0.95f, 0.35f, 0.35f, 1.0f);
                    ImGui.TextColored(color, applyStatus);
                }
                else
                {
                    ImGui.TextWrapped(applyStatus);
                }
            }
        }

        ImGui.EndChild();
    }

    private void DrawModelHeader(ModelSearchEntry model)
    {
        if (model.Category == ModelCategory.Human)
            ImGui.AlignTextToFramePadding();
        ImGui.TextUnformatted(model.Name);
        if (model.Category == ModelCategory.Human)
        {
            ImGui.SameLine();
            DrawModelEquipmentCopyActions(model);
            ImGui.SameLine();
            DrawModelCustomizeCopyActions(model);
        }

        ImGui.Spacing();
        if (ImGui.Button($"{T(TextKey.ApplyToYourself)}###apply-yourself"))
        {
            var accepted = plugin.TryApplyModelToLocalPlayer(model, out var operationId, out var localMessage);
            SetApplyRequestResult(accepted, operationId, localMessage);
        }

        ImGui.SameLine();
        if (ImGui.Button($"{T(TextKey.ApplyToTarget)}###apply-target"))
        {
            var accepted = plugin.TryApplyModelToTarget(model, out var operationId, out var targetMessage);
            SetApplyRequestResult(accepted, operationId, targetMessage);
        }

        if (!string.IsNullOrEmpty(modelEquipmentCopyStatus))
            ImGui.TextWrapped(modelEquipmentCopyStatus);
        if (!string.IsNullOrEmpty(modelCustomizeCopyStatus))
            ImGui.TextWrapped(modelCustomizeCopyStatus);
        ImGui.Separator();
    }

    private void SetApplyRequestResult(bool accepted, Guid operationId, string message)
    {
        applyStatus = message;
        applySucceeded = accepted ? null : false;
        awaitingApplyTerminal = accepted;
        awaitingApplyOperationId = accepted ? operationId : null;
    }

    private void DrawModelPreview()
    {
        var available = ImGui.GetContentRegionAvail();
        var size = Math.Clamp(Math.Min(available.X, 320.0f), 240.0f, 512.0f);
        if (ImGui.BeginChild("##model-preview", new Vector2(size, size), true,
            ImGuiWindowFlags.NoScrollbar | ImGuiWindowFlags.NoScrollWithMouse))
        {
            var preview = plugin.ModelPreview;
            ImGui.TextDisabled(T(TextKey.Preview3D));
            ImGui.Spacing();
            var position = ImGui.GetCursorScreenPos();
            var canvas = ImGui.GetContentRegionAvail();
            var canvasSize = new Vector2(Math.Max(1.0f, canvas.X), Math.Max(1.0f, canvas.Y));
            if (preview.State == ModelPreviewState.Ready)
                DrawModelPreviewCanvas(position, canvasSize);
            else
                ImGui.TextWrapped(GetPreviewStatus(preview));
        }
        ImGui.EndChild();
        var canReset = plugin.ModelPreview.State == ModelPreviewState.Ready;
        if (!canReset)
            ImGui.BeginDisabled();
        if (ImGui.Button(T(TextKey.ResetCamera)))
            plugin.ResetModelPreviewCamera();
        if (!canReset)
            ImGui.EndDisabled();
        ImGui.SameLine();
        var canFocus = canReset && plugin.CanFocusModelPreviewFace;
        if (!canFocus)
            ImGui.BeginDisabled();
        if (ImGui.Button(T(TextKey.FacePreview)))
            plugin.FocusModelPreviewFace();
        if (!canFocus)
            ImGui.EndDisabled();
        ImGui.Spacing();
    }

    private string GetPreviewStatus(ModelPreviewSnapshot preview)
        => preview.State switch
        {
            ModelPreviewState.Idle => T(TextKey.PreviewSelectModel),
            ModelPreviewState.Suspended => T(TextKey.PreviewSuspended),
            ModelPreviewState.Loading => T(TextKey.PreviewLoading),
            ModelPreviewState.Unsupported when selectedModel is { } model
                => GetPreviewSupportStatus(plugin.GetModelPreviewSupport(model)),
            ModelPreviewState.Unsupported => T(TextKey.PreviewUnavailable),
            ModelPreviewState.Failed => T(TextKey.PreviewFailed),
            ModelPreviewState.Ready => T(TextKey.StaticPreviewReady),
            _ => preview.Status,
        };

    private void DrawModelPreviewCanvas(Vector2 position, Vector2 canvasSize)
    {
        ImGui.InvisibleButton("##software-preview-canvas", canvasSize, ImGuiButtonFlags.MouseButtonLeft);
        if (ImGui.IsItemActive() && !ImGui.IsItemActivated() && ImGui.IsMouseDown(ImGuiMouseButton.Left))
        {
            var delta = ImGui.GetIO().MouseDelta;
            if (delta != Vector2.Zero)
                plugin.OrbitModelPreview(delta.X, delta.Y);
        }

        var texture = plugin.RenderModelPreview((int)canvasSize.X, (int)canvasSize.Y);
        if (texture != 0)
            ImGui.GetWindowDrawList().AddImage(new ImTextureID(texture), position, position + canvasSize);
    }

    private string GetPreviewSupportStatus(ModelPreviewSupport support)
    {
        var backend = support.PreferredBackend switch
        {
            ModelPreviewBackendKind.CharaView => "CharaView",
            ModelPreviewBackendKind.AssetRenderer => "Asset Renderer",
            _ => T(TextKey.None),
        };
        var reason = support.Reason switch
        {
            ModelPreviewSupportReason.InvalidHumanData => T(TextKey.PreviewInputInvalid),
            ModelPreviewSupportReason.MissingModel => T(TextKey.PreviewModelMissing),
            ModelPreviewSupportReason.MissingSkeleton => T(TextKey.PreviewSkeletonMissing),
            ModelPreviewSupportReason.MissingModelAndSkeleton => T(TextKey.PreviewModelAndSkeletonMissing),
            ModelPreviewSupportReason.CharaViewSlotOwnershipUnavailable
                or ModelPreviewSupportReason.CharaViewTextureOwnershipUnavailable
                or ModelPreviewSupportReason.CharaViewSlotAndTextureOwnershipUnavailable
                => T(TextKey.PreviewCharaViewUnsafe),
            ModelPreviewSupportReason.AssetRendererUnavailable => T(TextKey.PreviewAssetRendererUnavailable),
            _ => T(TextKey.PreviewUnavailable),
        };
        return $"{T(TextKey.PreviewBackend, backend)}\n{reason}";
    }

    private void DrawPreviewAssetReport(ModelPreviewAssetReport report)
    {
        ImGui.Spacing();
        ImGui.TextUnformatted(T(TextKey.PreviewAssets));
        ImGui.SameLine();
        var readinessColor = report.Readiness is ModelPreviewReadiness.HumanDataReady or ModelPreviewReadiness.AssetsComplete
            ? new Vector4(0.35f, 0.85f, 0.45f, 1.0f)
            : report.Readiness == ModelPreviewReadiness.AssetsPartial
                ? new Vector4(0.95f, 0.75f, 0.25f, 1.0f)
                : new Vector4(0.95f, 0.35f, 0.35f, 1.0f);
        ImGui.TextColored(readinessColor, GetPreviewReadinessName(report.Readiness));

        if (report.Assets.Count == 0)
            return;
        if (!ImGui.BeginTable("##preview-assets", 3, ImGuiTableFlags.RowBg | ImGuiTableFlags.BordersInnerH))
            return;
        ImGui.TableSetupColumn(T(TextKey.Asset), ImGuiTableColumnFlags.WidthFixed, 80.0f);
        ImGui.TableSetupColumn(T(TextKey.Status), ImGuiTableColumnFlags.WidthFixed, 65.0f);
        ImGui.TableSetupColumn(T(TextKey.Path), ImGuiTableColumnFlags.WidthStretch);
        ImGui.TableHeadersRow();
        foreach (var asset in report.Assets)
        {
            ImGui.TableNextRow();
            ImGui.TableNextColumn(); ImGui.TextUnformatted(GetPreviewAssetLabel(asset.Label));
            ImGui.TableNextColumn();
            var statusColor = asset.IsPresent
                ? new Vector4(0.35f, 0.85f, 0.45f, 1.0f)
                : asset.IsRequired
                    ? new Vector4(0.95f, 0.45f, 0.35f, 1.0f)
                    : new Vector4(0.65f, 0.65f, 0.65f, 1.0f);
            var statusText = asset.IsPresent
                ? T(TextKey.Ready)
                : asset.IsRequired
                    ? T(TextKey.Missing)
                    : T(TextKey.NotUsed);
            ImGui.TextColored(
                statusColor,
                statusText);
            ImGui.TableNextColumn(); ImGui.TextWrapped(asset.Path ?? T(TextKey.InMemoryAppearance));
        }
        ImGui.EndTable();
    }

    private void DrawPreviewGeometryReport(ModelPreviewGeometryReport report)
    {
        ImGui.Spacing();
        ImGui.TextUnformatted(T(TextKey.PreviewGeometry));
        ImGui.SameLine();
        var ready = report.State == ModelPreviewGeometryState.Ready;
        var partial = report.State == ModelPreviewGeometryState.Partial;
        var color = ready
            ? new Vector4(0.35f, 0.85f, 0.45f, 1.0f)
            : partial
                ? new Vector4(0.95f, 0.75f, 0.25f, 1.0f)
                : new Vector4(0.95f, 0.35f, 0.35f, 1.0f);
        var status = ready
            ? T(TextKey.GeometryReady)
            : partial
                ? T(TextKey.GeometryPartial)
                : T(TextKey.GeometryUnavailable);
        ImGui.TextColored(color, status);

        if (report.Bounds is not { } bounds)
            return;
        if (!ImGui.BeginTable("##preview-geometry", 2, ImGuiTableFlags.RowBg | ImGuiTableFlags.BordersInnerH))
            return;
        ImGui.TableSetupColumn(T(TextKey.Field), ImGuiTableColumnFlags.WidthFixed, 150.0f);
        ImGui.TableSetupColumn(T(TextKey.Value), ImGuiTableColumnFlags.WidthStretch);
        DrawDetailRow(T(TextKey.Meshes), report.MeshCount.ToString());
        DrawDetailRow(T(TextKey.SkippedMeshes), report.SkippedMeshCount.ToString());
        DrawDetailRow(T(TextKey.Vertices), report.VertexCount.ToString());
        DrawDetailRow(T(TextKey.Indices), report.IndexCount.ToString());
        DrawDetailRow(T(TextKey.Triangles), report.TriangleCount.ToString());
        DrawDetailRow(T(TextKey.LodCount), report.MaximumLodCount.ToString());
        DrawDetailRow(T(TextKey.Bounds),
            $"({bounds.Min.X:F2}, {bounds.Min.Y:F2}, {bounds.Min.Z:F2}) - ({bounds.Max.X:F2}, {bounds.Max.Y:F2}, {bounds.Max.Z:F2})");
        if (report.AutoFrame is { } autoFrame)
            DrawDetailRow(T(TextKey.AutoFrameDistance), autoFrame.Distance.ToString("F2"));
        ImGui.EndTable();
    }

    private string GetPreviewReadinessName(ModelPreviewReadiness readiness)
        => T(readiness switch
        {
            ModelPreviewReadiness.HumanDataReady => TextKey.HumanDataReady,
            ModelPreviewReadiness.AssetsComplete => TextKey.AssetsComplete,
            ModelPreviewReadiness.AssetsPartial => TextKey.AssetsPartial,
            ModelPreviewReadiness.AssetsMissing => TextKey.AssetsMissing,
            _ => TextKey.InvalidModelData,
        });

    private string GetPreviewAssetLabel(string label)
        => label switch
        {
            "Head" => T(TextKey.Head),
            "Body" => T(TextKey.Body),
            "Hands" => T(TextKey.Hands),
            "Legs" => T(TextKey.Legs),
            "Feet" => T(TextKey.Feet),
            "Skeleton" => T(TextKey.Skeleton),
            "Customize + Equipment" => T(TextKey.InMemoryAppearance),
            _ => label,
        };

    private static void DrawDetailRow(string field, string value)
    {
        ImGui.TableNextRow();
        ImGui.TableNextColumn();
        ImGui.TextDisabled(field);
        ImGui.TableNextColumn();
        ImGui.TextUnformatted(value);
    }

    private bool IsSelectedModel(ModelSearchEntry model)
    {
        return selectedModel is { } selected
            && selected.RowId == model.RowId
            && selected.Source == model.Source
            && selected.SourceId == model.SourceId;
    }

    private void DrawModelSearchControls()
    {
        ImGui.TextUnformatted(T(TextKey.Category));
        ImGui.SetNextItemWidth(180.0f);
        var categoryNames = CategoryNames();
        ImGui.Combo("##model-category", ref selectedCategory, categoryNames, categoryNames.Length);

        ImGui.SameLine();
        ImGui.TextUnformatted(T(TextKey.Name));
        ImGui.SameLine();
        ImGui.SetNextItemWidth(Math.Max(180.0f, ImGui.GetContentRegionAvail().X * 0.45f));
        ImGui.InputTextWithHint("##model-name-filter", T(TextKey.SearchHint), ref modelNameFilter, 128);

        ImGui.SameLine();
        ImGui.TextUnformatted(T(TextKey.ModelId));
        ImGui.SameLine();
        ImGui.SetNextItemWidth(110.0f);
        ImGui.InputTextWithHint("##model-id-filter", "e.g. 123", ref modelIdFilter, 32);

        if ((ModelCategory)selectedCategory != ModelCategory.Human)
            return;

        ImGui.SetNextItemWidth(150.0f);
        if (ImGui.BeginCombo($"{T(TextKey.Race)}###model-race", GetRaceFilterName(selectedRace)))
        {
            for (var i = 0; i < HumanRaces.Length; ++i)
            {
                if (ImGui.Selectable($"{GetRaceFilterName(i)}###model-race-{i}", selectedRace == i))
                {
                    selectedRace = i;
                    if (!HumanTribeCatalog.IsValidForRace(HumanRaces[selectedRace], selectedTribe))
                        selectedTribe = 0;
                }
            }

            ImGui.EndCombo();
        }

        ImGui.SameLine();
        ImGui.SetNextItemWidth(170.0f);
        if (ImGui.BeginCombo($"{T(TextKey.Tribe)}###model-tribe", GetTribeFilterName(selectedTribe)))
        {
            if (ImGui.Selectable($"{T(TextKey.AnyTribe)}###model-tribe-0", selectedTribe == 0))
                selectedTribe = 0;
            foreach (var tribe in HumanTribeCatalog.GetTribes(HumanRaces[selectedRace]))
            {
                if (ImGui.Selectable($"{plugin.GetTribeName(tribe)}###model-tribe-{tribe}", selectedTribe == tribe))
                    selectedTribe = tribe;
            }
            ImGui.EndCombo();
        }

        ImGui.SameLine();
        ImGui.SetNextItemWidth(150.0f);
        if (ImGui.BeginCombo($"{T(TextKey.Gender)}###model-gender", GetGenderFilterName(selectedGender)))
        {
            for (var i = 0; i < HumanGenders.Length; ++i)
            {
                if (ImGui.Selectable($"{GetGenderFilterName(i)}###model-gender-{i}", selectedGender == i))
                    selectedGender = i;
            }

            ImGui.EndCombo();
        }

        ImGui.Checkbox($"{T(TextKey.Adult)}###include-adult", ref includeAdultHumans);
        ImGui.SameLine();
        ImGui.Checkbox($"{T(TextKey.YoungNpc)}###include-young", ref includeYoungNpc);
    }

    private static bool IsPlayerActor(ActorEntry actor)
        => actor.Key.ObjectKind == Dalamud.Game.ClientState.Objects.Enums.ObjectKind.Pc;

    private ActorSnapshot? ResolveActorForFilter(LogicalActorKey key)
    {
        var resolveStart = UiTimestamp();
        var resolved = plugin.TryResolveActorRepresentation(key, out _, out var representation);
        AddUiTiming(7, resolveStart);
        return resolved ? representation : null;
    }

    internal static ActorEntry[] FilterActors(IReadOnlyList<ActorEntry> source, string name, int actorType,
        int outfitState, int raceIndex, int genderIndex, Dalamud.Game.ClientLanguage language,
        Func<LogicalActorKey, bool> isPinned, Func<LogicalActorKey, bool> isModified,
        Func<LogicalActorKey, ActorSnapshot?> resolve)
    {
        var hasName = !string.IsNullOrWhiteSpace(name);
        var race = HumanRaces[raceIndex];
        var gender = HumanGenders[genderIndex];
        return source.Where(Matches).ToArray();

        bool Matches(ActorEntry actor)
        {
            if (hasName && !GameTextComparison.Contains(actor.Name, name, language))
                return false;
            if (actorType == 1 && !IsPlayerActor(actor))
                return false;
            if (actorType is 2 or 3 && IsPlayerActor(actor))
                return false;

            if (outfitState != 0)
            {
                var pinned = isPinned(actor.Key);
                if (outfitState == 1 && (pinned || isModified(actor.Key)))
                    return false;
                if (outfitState == 2 && (pinned || !isModified(actor.Key)))
                    return false;
                if (outfitState == 3 && !pinned)
                    return false;
            }

            var representation = resolve(actor.Key);
            if (representation is null)
                return false;
            // A non-human draw can retain the original actor's human attributes.
            if (representation.CurrentAppearance is { Category: not ModelCategory.Human })
                return actorType != 3 && race == 0 && gender == byte.MaxValue;

            return (actorType != 3 || representation.BodyType == (byte)NpcAge.Young)
                && (race == 0 || representation.Race == race)
                && (gender == byte.MaxValue || representation.Gender == gender);
        }
    }

    private string[] ActorOutfitStateNames()
        =>
        [
            T(TextKey.All),
            T(TextKey.Unapplied),
            T(TextKey.ModifiedOutfit),
            T(TextKey.PinnedOutfit),
        ];

    private bool MatchesModelFilter(ModelSearchEntry model)
    {
        var category = (ModelCategory)selectedCategory;
        if (model.Category != category)
            return false;

        if (!string.IsNullOrWhiteSpace(modelNameFilter)
            && !plugin.ContainsGameText(model.Name, modelNameFilter))
            return false;

        if (!string.IsNullOrWhiteSpace(modelIdFilter)
            && !model.ModelId.ToString().Contains(modelIdFilter, StringComparison.Ordinal))
            return false;

        if (category != ModelCategory.Human)
            return true;

        var race = HumanRaces[selectedRace];
        if (race != 0 && model.Race != race)
            return false;

        if (selectedTribe != 0 && model.Tribe != selectedTribe)
            return false;

        var gender = HumanGenders[selectedGender];
        if (gender != byte.MaxValue && model.Gender != gender)
            return false;

        return (includeAdultHumans && !model.IsYoungNpc)
            || (includeYoungNpc && model.IsYoungNpc);
    }

    private string GetGenderName(byte gender)
    {
        return gender switch
        {
            0 => T(TextKey.Male),
            1 => T(TextKey.Female),
            _ => T(TextKey.Unknown, gender),
        };
    }

    private string GetAgeName(byte bodyType)
    {
        return bodyType switch
        {
            (byte)NpcAge.Normal => T(TextKey.Adult),
            (byte)NpcAge.Old => T(TextKey.Old),
            (byte)NpcAge.Young => T(TextKey.YoungNpc),
            _ => T(TextKey.Unknown, bodyType),
        };
    }

    private string[] CategoryNames() => [T(TextKey.Human), T(TextKey.Demihuman), T(TextKey.Monster)];
    private string[] ActorTypeNames() => [T(TextKey.All), T(TextKey.Players), T(TextKey.Npcs), T(TextKey.YoungNpc)];
    private string[] BulkActorTypeNames() => [T(TextKey.All), T(TextKey.Players), T(TextKey.Npcs)];
    private string[] BulkAgeNames() => [T(TextKey.Everyone), T(TextKey.Adult), T(TextKey.Child)];
    private string GetRaceFilterName(int index) => HumanRaces[index] == 0 ? T(TextKey.AnyRace) : plugin.GetRaceName(HumanRaces[index]);
    private string GetTribeFilterName(uint tribe) => tribe == 0 ? T(TextKey.AnyTribe) : plugin.GetTribeName(tribe);
    private string GetGenderFilterName(int index) => HumanGenders[index] == byte.MaxValue ? T(TextKey.AnyGender) : GetGenderName(HumanGenders[index]);
    private string T(TextKey key, params object[] arguments) => plugin.Localizer.Get(key, arguments);
}
