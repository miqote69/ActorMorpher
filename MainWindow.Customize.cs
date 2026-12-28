using ActorMorpher.Customization;
using ActorMorpher.Localization;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface;
using Dalamud.Interface.Utility;
using System.Numerics;

namespace ActorMorpher;

public sealed partial class MainWindow
{
    private CustomizeEditState? customizeDraft;
    private int customizeCategory;
    private int customizeColorIndex = 8;
    private int customizeColorMode;
    internal ActorSnapshot? ScalePanelActor { get; set; }
    private string customizeStatus = string.Empty;
    private Guid? customizeOperation;
    private bool? customizeSucceeded;
    private int actorDetailTab;
    private CustomizeCopyData? customizeCopy;
    private string customizeCopySource = string.Empty;
    private ModelSearchEntry? modelCustomizeCopyTarget;
    private string modelCustomizeCopyStatus = string.Empty;

    private void DrawModelCustomizeCopyActions(ModelSearchEntry model)
    {
        ImGui.PushStyleVar(ImGuiStyleVar.FrameRounding, 4f);
        ImGui.PushStyleVar(ImGuiStyleVar.FramePadding, new Vector2(10, 6));
        ImGui.PushStyleColor(ImGuiCol.Button, new Vector4(0.16f, 0.17f, 0.18f, 0.95f));
        ImGui.PushStyleColor(ImGuiCol.ButtonHovered, new Vector4(0.23f, 0.24f, 0.25f, 0.95f));
        ImGui.PushStyleColor(ImGuiCol.ButtonActive, new Vector4(0.30f, 0.31f, 0.32f, 0.95f));
        ImGui.BeginDisabled(model.ModelAppearance is not { Category: ModelCategory.Human, Customize.Length: 26 });
        if (ImGui.Button($"{T(TextKey.CustomizeCopy)}###model-customize-copy")
            && CustomizeCopyData.TryCreate(model.ModelAppearance, out var data))
        {
            customizeCopy = data;
            customizeCopySource = model.Name;
            modelCustomizeCopyTarget = model;
            modelCustomizeCopyStatus = T(TextKey.CustomizeCopied, model.Name);
        }
        ImGui.EndDisabled();
        ImGui.PopStyleColor(3);
        ImGui.PopStyleVar(2);
    }

    private void DrawActorDetailTabs()
    {
        TextKey[] tabs = [TextKey.CustomizeEditor, TextKey.Equipment, TextKey.CustomizeInfoTab];
        CustomizeEditor.DrawTabs("actor-detail-tab", ref actorDetailTab, tabs.Select(key => T(key)).ToArray(), false);
    }

    internal void RebaseCustomizeDraft(ActorSnapshot current, AppearanceData applied, CustomizeLiveRequest? pending,
        CustomizeCopyData? original)
    {
        if (customizeDraft is null || !customizeDraft.Matches(current))
            return;
        if (applied is not { Category: ModelCategory.Human, Customize.Length: 26 })
        {
            customizeDraft = null;
            return;
        }
        var draft = new CustomizeEditState(current, applied.Customize, applied.CustomizeColors, original,
            applied.ExtendedHeight, applied.ExtendedBust);
        if (pending is not null && CustomizeCopyData.TryCreate(pending.CreateAppearance(applied), out var data))
            draft.Paste(data);
        customizeDraft = draft;
    }

    internal void ClearCustomizeDraft(LogicalActorKey actor)
    {
        if (customizeDraft?.Actor == actor)
            customizeDraft = null;
    }

    private void DrawCustomizeEditor(ActorEntry actor, ActorSnapshot current)
    {
        if (customizeDraft is null || !customizeDraft.Matches(current))
        {
            customizeDraft = null;
            customizeOperation = null;
            customizeSucceeded = null;
            if (!plugin.TryBeginCustomizeEdit(current, out var draft, out _))
            {
                DrawCustomizeCopyActions(current, false);
                ImGui.TextWrapped(T(TextKey.CustomizeUnavailable));
                return;
            }
            customizeDraft = draft;
            customizeStatus = string.Empty;
        }
        if (customizeSucceeded is { } succeeded)
        {
            customizeStatus = T(succeeded ? TextKey.CustomizeApplied : TextKey.CustomizeApplyFailed);
            customizeOperation = null;
            customizeSucceeded = null;
        }
        CustomizeEditor.DrawCategories(ref customizeCategory, key => T(key));
        DrawCustomizeCopyActions(current, true);
        if (customizeCategory == 3 && customizeColorMode == 1)
            customizeDraft.UpdateRenderedColors(plugin.CaptureCustomizeColors(current));
        var before = customizeDraft.Revision;
        customizeDraft.BeginFieldChanges();
        if (customizeCategory == 2)
            CustomizeEditor.DrawHairHeader(customizeDraft, plugin.CustomizeCatalog, key => T(key));
        var footerWidth = ImGui.GetContentRegionAvail().X;
        var status = customizeCategory == 3 && customizeColorIndex == CustomizeColorOverride.Scales
            && plugin.ScaleStatus(current.RepresentationKey) is { } scaleStatus ? T(scaleStatus) : customizeStatus;
        var resetRow = MeasureResetRow(footerWidth, TextKey.CustomizeRealtimeHint);
        var footer = 3 * ImGui.GetStyle().ItemSpacing.Y + 2 + resetRow.Height
            + (!string.IsNullOrEmpty(status)
                ? ImGui.CalcTextSize(status, false, Math.Max(1, footerWidth)).Y + ImGui.GetStyle().ItemSpacing.Y : 0);
        var colors = customizeCategory == 3;
        if (colors)
            ImGui.PushStyleVar(ImGuiStyleVar.WindowPadding, new Vector2(ImGui.GetStyle().ItemSpacing.X + 2, 0));
        // Reserve the scrollbar width so resizing the grid cannot toggle the scrollbar each frame.
        var visible = ImGui.BeginChild($"##customize-scroll-{customizeCategory}", new Vector2(0, -footer), false,
            ImGuiWindowFlags.AlwaysVerticalScrollbar | (colors ? ImGuiWindowFlags.AlwaysUseWindowPadding : ImGuiWindowFlags.None));
        if (colors) ImGui.PopStyleVar();
        if (visible)
        {
            var owner = plugin.PlateOwner;
            var ranges = customizeCategory == 0 ? plugin.Configuration.GetSizeRanges(owner, actor) : default;
            var (extended, extendedBust) = ranges;
            CustomizeEditor.DrawFields(customizeDraft, plugin.CustomizeCatalog, customizeCategory, key => T(key),
                icon => plugin.TryGetIconTexture(icon, out var wrap) ? wrap!.Handle : null,
                ref extended, ref extendedBust, ref customizeColorIndex, ref customizeColorMode);
            if (colors && customizeDraft.IsAuRa && customizeColorIndex == CustomizeColorOverride.Scales)
                ScalePanelActor = current;
            if (ranges != (extended, extendedBust))
            {
                plugin.Configuration.SetSizeRanges(owner, actor, extended, extendedBust);
                plugin.Save();
            }
        }
        ImGui.EndChild();
        if (customizeDraft.Revision != before)
            SubmitCustomizeEdit(current, customizeDraft.GetFieldChangeMasks(), customizeDraft.ColorChangeMask);
        ImGui.Separator();
        if (!string.IsNullOrEmpty(status)) ImGui.TextWrapped(status);
        ImGui.PushID("customize-reset");
        var reset = DrawResetRow("##reset", resetRow);
        ImGui.PopID();
        if (reset)
        {
            CustomizeEditor.ClearHexInput();
            customizeDraft.Reset();
            SubmitCustomizeEdit(current, reset: true);
        }
    }

    private readonly record struct ResetRowLayout(string Label, Vector2 LabelSize, Vector2 ButtonSize,
        string Hint, float HintSpacing, float HintWidth, float Height, float Scale);

    private ResetRowLayout MeasureResetRow(float width, TextKey hintKey)
    {
        var scale = ImGuiHelpers.GlobalScale;
        var label = T(TextKey.CustomizeReset);
        var labelSize = ImGui.CalcTextSize(label);
        var resetWidth = Math.Max(100 * scale, labelSize.X + ImGui.GetFrameHeight() + 24 * scale);
        var resetHeight = 34 * scale;
        var labelOffsetY = MathF.Ceiling((resetHeight - labelSize.Y) * 0.5f);
        var hint = T(hintKey);
        var hintSpacing = 24 * scale;
        var hintWidth = Math.Max(1, width - resetWidth - hintSpacing);
        var hintHeight = ImGui.CalcTextSize(hint, false, hintWidth).Y;
        var rowHeight = Math.Max(resetHeight, labelOffsetY + hintHeight);
        return new(label, labelSize, new Vector2(resetWidth, resetHeight), hint, hintSpacing, hintWidth, rowHeight, scale);
    }

    private bool DrawResetRow(string id, ResetRowLayout row)
    {
        ImGui.PushStyleColor(ImGuiCol.Button, Vector4.Zero);
        var reset = ImGui.Button(id, row.ButtonSize);
        ImGui.PopStyleColor();
        var min = ImGui.GetItemRectMin();
        var max = ImGui.GetItemRectMax();
        var center = (min + max) * 0.5f;
        var labelY = MathF.Round(center.Y - row.LabelSize.Y * 0.5f);
        var gap = 3 * row.Scale;
        float labelX;
        var draw = ImGui.GetWindowDrawList();
        var textColor = ImGui.GetColorU32(ImGuiCol.Text);
        using (plugin.PushIconFont())
        {
            var icon = FontAwesomeIcon.Undo.ToIconString();
            var size = ImGui.CalcTextSize(icon);
            var iconX = MathF.Round(center.X - (size.X + gap + row.LabelSize.X) * 0.5f);
            draw.AddText(new Vector2(iconX, MathF.Round(center.Y - size.Y * 0.5f)), textColor, icon);
            labelX = iconX + size.X + gap;
        }
        draw.AddText(new Vector2(labelX, labelY), textColor, row.Label);
        var separatorX = max.X + 8 * row.Scale;
        draw.AddLine(new Vector2(separatorX, center.Y - 8 * row.Scale), new Vector2(separatorX, center.Y + 8 * row.Scale),
            ImGui.GetColorU32(ImGuiCol.Separator));
        draw.AddText(ImGui.GetFont(), ImGui.GetFontSize(), new Vector2(max.X + row.HintSpacing, labelY),
            ImGui.GetColorU32(ImGuiCol.TextDisabled), row.Hint, row.HintWidth);
        if (row.Height > row.ButtonSize.Y)
        {
            ImGui.SameLine(0, row.HintSpacing);
            ImGui.Dummy(new Vector2(row.HintWidth, row.Height));
        }
        return reset;
    }

    private void DrawCustomizeCopyActions(ActorSnapshot current, bool hasHumanDraft)
    {
        var human = hasHumanDraft && current.CurrentAppearance is { Category: ModelCategory.Human, Customize.Length: 26 };
        ImGui.PushStyleVar(ImGuiStyleVar.FrameRounding, 4f);
        ImGui.PushStyleVar(ImGuiStyleVar.FramePadding, new Vector2(10, 6));
        ImGui.PushStyleColor(ImGuiCol.Button, new Vector4(0.16f, 0.17f, 0.18f, 0.95f));
        ImGui.PushStyleColor(ImGuiCol.ButtonHovered, new Vector4(0.23f, 0.24f, 0.25f, 0.95f));
        ImGui.PushStyleColor(ImGuiCol.ButtonActive, new Vector4(0.30f, 0.31f, 0.32f, 0.95f));
        var width = ImGui.GetContentRegionAvail().X;
        var origin = ImGui.GetCursorScreenPos().X;
        var spacing = ImGui.GetStyle().ItemSpacing.X;
        ImGui.BeginDisabled(!human);
        if (ImGui.Button($"{T(TextKey.CustomizeCopy)}###customize-copy"))
        {
            if (plugin.TryCopyCustomize(current, out var data, out _))
            {
                customizeCopy = data;
                customizeCopySource = current.Name;
                customizeStatus = T(TextKey.CustomizeCopied, current.Name);
            }
            else customizeStatus = T(TextKey.CustomizeCopyFailed);
        }
        ImGui.EndDisabled();
        if (ImGui.GetItemRectMax().X - origin + spacing + ImGui.CalcTextSize(T(TextKey.CustomizePaste)).X + 20 <= width)
            ImGui.SameLine();
        ImGui.BeginDisabled(!human || customizeCopy is null);
        if (ImGui.Button($"{T(TextKey.CustomizePaste)}###customize-paste"))
        {
            CustomizeEditor.ClearHexInput();
            var requestId = Guid.NewGuid();
            customizeOperation = requestId;
            customizeSucceeded = null;
            SetCustomizeSubmissionStatus(plugin.TryPasteCustomize(current, customizeDraft!, customizeCopy!, requestId, out _));
        }
        ImGui.EndDisabled();
        if (customizeCopy is not null && ImGui.IsItemHovered(ImGuiHoveredFlags.AllowWhenDisabled))
            ImGui.SetTooltip(T(TextKey.CustomizeCopySource, customizeCopySource));
        ImGui.PopStyleColor(3);
        ImGui.PopStyleVar(2);
        var hint = T(TextKey.CustomizeCopyHint);
        if (ImGui.GetItemRectMax().X - origin + spacing + ImGui.CalcTextSize(hint).X <= width)
        {
            ImGui.SameLine();
            ImGui.AlignTextToFramePadding();
        }
        ImGui.PushTextWrapPos();
        ImGui.TextDisabled(hint);
        ImGui.PopTextWrapPos();
        ImGui.Separator();
    }

    private void SubmitCustomizeEdit(ActorSnapshot current, System.Collections.Immutable.ImmutableArray<byte> customizeMasks = default,
        uint colorMask = uint.MaxValue, bool reset = false)
    {
        var requestId = Guid.NewGuid();
        customizeOperation = requestId;
        customizeSucceeded = null;
        SetCustomizeSubmissionStatus(plugin.TryApplyCustomize(current, customizeDraft!, requestId, out _, customizeMasks, colorMask, reset));
    }

    private void SetCustomizeSubmissionStatus(bool accepted)
    {
        if (accepted)
        {
            customizeStatus = T(customizeSucceeded is { } succeeded
                ? succeeded ? TextKey.CustomizeApplied : TextKey.CustomizeApplyFailed
                : TextKey.CustomizeApplying);
        }
        else
        {
            customizeSucceeded = false;
            customizeStatus = T(TextKey.CustomizeApplyFailed);
        }
    }

    private void OnCustomizeOperationCompleted(Guid operation, bool succeeded)
    {
        if (customizeOperation == operation)
            customizeSucceeded = succeeded;
    }
}
