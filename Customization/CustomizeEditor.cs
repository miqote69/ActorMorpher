using ActorMorpher.Appearance;
using ActorMorpher.Localization;
using Dalamud.Bindings.ImGui;
using System.Numerics;

namespace ActorMorpher.Customization;

internal static partial class CustomizeEditor
{
    private static readonly Vector4 Selected = new(0.54f, 0.23f, 0.26f, 0.88f);
    private static readonly Vector4 SelectedBorder = new(0.91f, 0.43f, 0.46f, 1f);
    private static readonly TextKey[] Categories =
        [TextKey.CustomizeBasic, TextKey.CustomizeFaceTab, TextKey.CustomizeHairTab, TextKey.CustomizeColors];

    internal static void DrawCategories(ref int category, Func<TextKey, string> text)
        => DrawTabs("customize-category", ref category, Categories.Select(text).ToArray(), true);

    internal static void DrawTabs(string id, ref int category, IReadOnlyList<string> labels, bool fillWidth)
    {
        ImGui.PushStyleVar(ImGuiStyleVar.FrameRounding, 3f);
        ImGui.PushStyleVar(ImGuiStyleVar.FrameBorderSize, 0f);
        ImGui.PushStyleColor(ImGuiCol.ButtonHovered, new Vector4(0.26f, 0.27f, 0.28f, 0.95f));
        var gap = ImGui.GetStyle().ItemSpacing.X;
        var columns = labels.Count;
        if (fillWidth && labels.Max(label => ImGui.CalcTextSize(label).X) + 2 * ImGui.GetStyle().FramePadding.X
            > (ImGui.GetContentRegionAvail().X - gap * (columns - 1)) / columns)
            columns = 2;
        var width = (ImGui.GetContentRegionAvail().X - gap * (columns - 1)) / columns;
        for (var i = 0; i < labels.Count; i++)
        {
            if (i % columns != 0) ImGui.SameLine();
            var selected = i == category;
            ImGui.PushStyleColor(ImGuiCol.Button, Vector4.Zero);
            ImGui.PushStyleColor(ImGuiCol.Text, selected ? SelectedBorder : ImGui.GetStyle().Colors[(int)ImGuiCol.Text]);
            if (ImGui.Button($"{labels[i]}##{id}-{i}", new Vector2(fillWidth ? width : ImGui.CalcTextSize(labels[i]).X + 32, 32))) category = i;
            ImGui.PopStyleColor(2);
            if (selected)
                ImGui.GetWindowDrawList().AddLine(ImGui.GetItemRectMin() + new Vector2(1, 31),
                    ImGui.GetItemRectMax() - new Vector2(1, 1), ImGui.GetColorU32(SelectedBorder), 2);
        }
        ImGui.PopStyleColor();
        ImGui.PopStyleVar(2);
        ImGui.Separator();
    }

    internal static void DrawFields(CustomizeEditState draft, CustomizeCatalog catalog, int category,
        Func<TextKey, string> text, Func<uint, ImTextureID?> texture, ref bool extended, ref bool extendedBust,
        ref int colorIndex, ref int colorMode)
    {
        ImGui.PushStyleVar(ImGuiStyleVar.FrameRounding, 3f);
        ImGui.PushStyleVar(ImGuiStyleVar.FrameBorderSize, 1f);
        ImGui.PushStyleColor(ImGuiCol.FrameBg, new Vector4(0.14f, 0.15f, 0.16f, 1));
        ImGui.PushStyleColor(ImGuiCol.FrameBgHovered, new Vector4(0.20f, 0.21f, 0.22f, 1));
        ImGui.PushStyleColor(ImGuiCol.FrameBgActive, new Vector4(0.24f, 0.25f, 0.26f, 1));
        ImGui.PushStyleColor(ImGuiCol.Button, new Vector4(0.17f, 0.18f, 0.19f, 1));
        ImGui.PushStyleColor(ImGuiCol.ButtonHovered, new Vector4(0.23f, 0.24f, 0.25f, 1));
        ImGui.PushStyleColor(ImGuiCol.ButtonActive, new Vector4(0.28f, 0.29f, 0.30f, 1));
        switch (category)
        {
            case 0:
                Section(text(TextKey.CustomizeBasicSection));
                Basics(draft, catalog, text);
                Section(text(TextKey.CustomizeBuildSection));
                SizeSlider(draft, catalog, 3, TextKey.CustomHeight, text, ref extended);
                SizeSlider(draft, catalog, 23, TextKey.CustomBust, text, ref extendedBust);
                var standard = false;
                SizeSlider(draft, catalog, 21, TextKey.CustomSize, text, ref standard);
                Choices(draft, catalog, 22, TextKey.CustomExtraShape, text, texture);
                break;
            case 1:
                Choices(draft, catalog, 5, TextKey.CustomFace, text, texture);
                Section(text(TextKey.CustomizeEyeArea));
                Types(draft, catalog, 14, TextKey.CustomEyebrows, text);
                Types(draft, catalog, 16, TextKey.CustomEyeShape, text, 0x7F);
                ImGui.SetCursorPosX(ImGui.GetCursorPosX() + LabelWidth());
                Toggle(draft, 16, 0x80, TextKey.CustomSmallIris, text);
                Section(text(TextKey.CustomizeContourMouth));
                Types(draft, catalog, 17, TextKey.CustomNose, text);
                Types(draft, catalog, 18, TextKey.CustomJaw, text);
                Types(draft, catalog, 19, TextKey.CustomMouth, text, 0x7F);
                break;
            case 2:
                Choices(draft, catalog, 6, TextKey.CustomHair, text, texture);
                break;
            case 3:
                DrawColors(draft, catalog, text, texture, ref colorIndex, ref colorMode);
                break;
        }
        ImGui.PopStyleColor(6);
        ImGui.PopStyleVar(2);
    }

    private static void Basics(CustomizeEditState draft, CustomizeCatalog catalog, Func<TextKey, string> text)
    {
        var width = ImGui.GetContentRegionAvail().X;
        var left = ImGui.GetCursorPosX();
        var top = ImGui.GetCursorPosY();
        var sex = draft.GetValue(1);
        var label = sex <= 1 ? text(TextKey.Gender) : $"{text(TextKey.Gender)}: {Unknown(sex, text)}";
        var genderWidth = ImGui.CalcTextSize(label).X + 84 + 2 * ImGui.GetStyle().ItemSpacing.X;
        var side = Math.Max(width * 0.32f, genderWidth);
        var inline = width >= 515 && width - side >= LabelWidth() + 200;
        var combo = Math.Min(300, Math.Max(1, width - LabelWidth() - (inline ? side + 16 : 0)));
        ImGui.BeginGroup();
        Label(text(TextKey.CustomizeOrigin));
        Origin(draft, catalog, text, combo);
        ImGui.Spacing();
        Label(text(TextKey.BodyType));
        Named(draft, 2, catalog.GetBodyTypes(draft.ToCustomize().AsSpan()).Select(value => new CustomizeNamedValue(value,
            text(value switch { 1 => TextKey.Adult, 3 => TextKey.Old, 4 => TextKey.YoungNpc, _ => TextKey.Unknown }))).ToArray(), text, combo);
        ImGui.EndGroup();
        if (inline)
        {
            var height = ImGui.GetItemRectSize().Y;
            ImGui.SameLine(left + width - side);
            ImGui.SetCursorPosY(top + Math.Max(0, (height - 42) / 2));
        }
        ImGui.BeginGroup();
        if (width >= genderWidth)
        {
            var position = ImGui.GetCursorScreenPos();
            ImGui.Dummy(new Vector2(ImGui.CalcTextSize(label).X, 42));
            ImGui.GetWindowDrawList().AddText(position + new Vector2(0, (42 - ImGui.GetTextLineHeight()) / 2),
                ImGui.GetColorU32(ImGuiCol.Text), label);
            ImGui.SameLine();
        }
        else ImGui.TextWrapped(label);
        Gender(draft, catalog);
        ImGui.EndGroup();
    }

    private static void Origin(CustomizeEditState draft, CustomizeCatalog catalog, Func<TextKey, string> text, float width)
    {
        var race = draft.GetValue(0);
        var tribe = draft.GetValue(4);
        var raceName = catalog.GetRaceName(race) ?? Unknown(race, text);
        var tribeName = catalog.GetTribeName(tribe) ?? Unknown(tribe, text);
        ImGui.SetNextItemWidth(width);
        if (!ImGui.BeginCombo("##customize-origin", $"{raceName} / {tribeName}")) return;
        foreach (var choice in catalog.GetOrigins())
            if (ImGui.Selectable($"{choice.RaceName} / {choice.TribeName}##{choice.Race}-{choice.Tribe}",
                race == choice.Race && tribe == choice.Tribe))
            {
                // Both values belong to the one explicitly selected origin; no other values are changed.
                draft.SetValue(0, choice.Race);
                draft.SetValue(4, choice.Tribe);
            }
        ImGui.EndCombo();
    }

    private static string Unknown(byte value, Func<TextKey, string> text)
        => string.Format(text(TextKey.Unknown), value);

    private static void Gender(CustomizeEditState draft, CustomizeCatalog catalog)
    {
        var value = draft.GetValue(1);
        for (byte sex = 0; sex < 2; sex++)
        {
            if (sex != 0) ImGui.SameLine();
            var selected = value == sex;
            ImGui.PushStyleColor(ImGuiCol.Button, new Vector4(0.17f, 0.18f, 0.19f, 0.9f));
            ImGui.PushStyleVar(ImGuiStyleVar.FrameRounding, 3);
            if (ImGui.Button($"##customize-gender-{sex}", new Vector2(42)) && value != sex)
            {
                draft.SetValue(1, sex);
                if (!catalog.HasFaceModel(draft.ToCustomize().AsSpan())) draft.SetValue(5, 1);
            }
            ImGui.PopStyleVar();
            ImGui.PopStyleColor();
            var position = ImGui.GetItemRectMin();
            var draw = ImGui.GetWindowDrawList();
            var ink = ImGui.GetColorU32(ImGuiCol.Text);
            void Line(Vector2 from, Vector2 to, uint color, float thickness)
            {
                draw.AddLine(from, to, color, thickness);
                draw.AddCircleFilled(from, thickness / 2, color, 8);
                draw.AddCircleFilled(to, thickness / 2, color, 8);
            }
            if (sex == 0)
            {
                var center = position + new Vector2(18, 24);
                var tip = position + new Vector2(32, 10);
                draw.AddCircle(center, 8, ink, 32, 2);
                Line(center + new Vector2(5.6f, -5.6f), tip, ink, 2);
                Line(tip, tip + new Vector2(-8, 0), ink, 2);
                Line(tip, tip + new Vector2(0, 8), ink, 2);
            }
            else
            {
                var center = position + new Vector2(21, 15);
                draw.AddCircle(center, 8, ink, 32, 2);
                Line(center + new Vector2(0, 8), center + new Vector2(0, 20), ink, 2);
                Line(center + new Vector2(-6, 15), center + new Vector2(6, 15), ink, 2);
            }
            draw.AddRect(position, ImGui.GetItemRectMax(),
                ImGui.GetColorU32(new Vector4(0.45f, 0.46f, 0.48f, 0.8f)),
                3, ImDrawFlags.None, 1);
            if (selected)
            {
                var check = ImGui.GetColorU32(SelectedBorder);
                Line(position + new Vector2(4, 35), position + new Vector2(7, 38), check, 2);
                Line(position + new Vector2(7, 38), position + new Vector2(12, 32), check, 2);
            }

        }
    }

    private static void Named(CustomizeEditState draft, int index,
        IReadOnlyList<CustomizeNamedValue> choices, Func<TextKey, string> text, float width)
    {
        var value = draft.GetValue(index);
        var name = choices.FirstOrDefault(choice => choice.Value == value).Name;
        ImGui.SetNextItemWidth(width);
        if (!ImGui.BeginCombo($"##customize-{index}", name ?? Unknown(value, text))) return;
        foreach (var choice in choices)
            if (ImGui.Selectable($"{choice.Name}##{choice.Value}", value == choice.Value)) draft.SetValue(index, choice.Value);
        ImGui.EndCombo();
    }

    private static void Unavailable(TextKey label, Func<TextKey, string> text)
    {
        ImGui.TextWrapped(text(label));
        NoSamples(text);
    }

    private static void NoSamples(Func<TextKey, string> text)
    {
        ImGui.PushTextWrapPos();
        ImGui.TextDisabled(text(TextKey.CustomizeNoSamples));
        ImGui.PopTextWrapPos();
    }

    private static void SizeSlider(CustomizeEditState draft, CustomizeCatalog catalog, int index, TextKey label,
        Func<TextKey, string> text, ref bool extended)
    {
        var choices = catalog.GetOptions(draft.ToCustomize().AsSpan(), index);
        if (choices.Count == 0) { Unavailable(label, text); return; }
        var min = extended ? -100 : choices.Min(c => c.Value);
        var max = extended ? 200 : choices.Max(c => c.Value);
        var value = index switch { 3 => draft.Height, 23 => draft.Bust, _ => draft.GetValue(index) };
        var extra = text(TextKey.ExtendHeightRange);
        var gap = ImGui.GetStyle().ItemSpacing.X;
        var toggleWidth = Math.Max(110, ToggleHeight() * 1.8f + gap + ImGui.CalcTextSize(extra).X);
        var outputWidth = Math.Max(44, ImGui.CalcTextSize("-100").X);
        var room = ImGui.GetContentRegionAvail().X - LabelWidth() - outputWidth - gap;
        var inline = room >= toggleWidth + gap + 160;
        var width = Math.Max(1, room - (inline ? toggleWidth + gap : 0));
        Label(text(label));
        ImGui.BeginGroup();
        var id = $"##customize-{index}";
        // Preserve native keyboard and Ctrl-click editing when the slider is in text mode.
        var typing = ImGuiP.TempInputIsActive(ImGui.GetID(id));
        if (!typing)
        {
            ImGui.PushStyleVar(ImGuiStyleVar.FrameBorderSize, 0);
            ImGui.PushStyleColor(ImGuiCol.FrameBg, Vector4.Zero);
            ImGui.PushStyleColor(ImGuiCol.FrameBgActive, Vector4.Zero);
            ImGui.PushStyleColor(ImGuiCol.FrameBgHovered, Vector4.Zero);
            ImGui.PushStyleColor(ImGuiCol.SliderGrab, Vector4.Zero);
            ImGui.PushStyleColor(ImGuiCol.SliderGrabActive, Vector4.Zero);
            ImGui.PushStyleColor(ImGuiCol.Text, Vector4.Zero);
        }
        ImGui.SetNextItemWidth(width);
        if (ImGui.SliderInt(id, ref value, min, max, "%d",
            index == 21 ? ImGuiSliderFlags.NoInput : ImGuiSliderFlags.AlwaysClamp))
        {
            value = Math.Clamp(value, min, max);
            if (index == 3) draft.SetHeight(value);
            else if (index == 23) draft.SetBust(value);
            else draft.SetValue(index, (byte)value);
        }
        var draw = ImGui.GetWindowDrawList();
        var left = ImGui.GetItemRectMin().X;
        var right = ImGui.GetItemRectMax().X;
        var y = ImGui.GetItemRectMax().Y;
        if (!typing)
        {
            ImGui.PopStyleColor(6);
            ImGui.PopStyleVar();
            var center = y - ImGui.GetItemRectSize().Y / 2;
            var inset = Math.Min(width / 2, 2 + ImGui.GetStyle().GrabMinSize / 2);
            var x = left + inset + (width - 2 * inset) * Math.Clamp((float)(value - min) / Math.Max(1, max - min), 0, 1);
            draw.AddRectFilled(new(left, center - 3), new(right, center + 3), ImGui.GetColorU32(new Vector4(.22f, .22f, .24f, 1)), 3);
            draw.AddRectFilled(new(left, center - 3), new(x, center + 3), ImGui.GetColorU32(new Vector4(.75f, .37f, .41f, 1)), 3);
            draw.AddRectFilled(new(x - 6, center - 8), new(x + 6, center + 8), ImGui.GetColorU32(ImGuiCol.Text), 3);
        }
        var neutral = ImGui.GetColorU32(ImGuiCol.TextDisabled);
        var ends = extended ? ImGui.GetColorU32(SelectedBorder) : neutral;
        void Tick(string number, float x, float align, uint color)
            => draw.AddText(new Vector2(x - ImGui.CalcTextSize(number).X * align, y + 2), color, number);
        Tick(min.ToString(), left, 0, ends);
        Tick(max.ToString(), right, 1, ends);
        var note = !extended && (value < min || value > max) ? text(TextKey.CustomizeOutOfRange) : null;
        var wrapNote = note is not null && ImGui.CalcTextSize(note).X + ImGui.CalcTextSize("100").X * 2 + 8 > width;
        if (note is not null && !wrapNote)
            Tick(note, left + width / 2, .5f, ImGui.GetColorU32(SelectedBorder));
        else if (extended && width >= ImGui.CalcTextSize("-100").X * 5)
        {
            Tick("0", left + width / 3, .5f, neutral);
            Tick("100", right - width / 3, .5f, neutral);
        }
        ImGui.Dummy(new Vector2(width, ImGui.GetTextLineHeight() + 3));
        if (note is not null && wrapNote)
        {
            ImGui.PushTextWrapPos(ImGui.GetCursorPosX() + width);
            ImGui.TextColored(SelectedBorder, note);
            ImGui.PopTextWrapPos();
        }
        ImGui.EndGroup();
        ImGui.SameLine();
        var output = value.ToString();
        var pos = ImGui.GetCursorScreenPos();
        ImGui.Dummy(new Vector2(outputWidth, ImGui.GetFrameHeight()));
        draw.AddText(pos + new Vector2((outputWidth - ImGui.CalcTextSize(output).X) / 2, ImGui.GetStyle().FramePadding.Y),
            ImGui.GetColorU32(ImGuiCol.Text), output);
        if (index != 21)
        {
            if (inline) ImGui.SameLine();
            DrawToggle(index, ref extended, extra);
        }
        ImGui.Spacing();
    }

    private static void Flag(CustomizeEditState draft, int index, byte mask, TextKey label, Func<TextKey, string> text)
        => Toggle(draft, index, mask, label, text);

    private static void Toggle(CustomizeEditState draft, int index, byte mask, TextKey label, Func<TextKey, string> text)
    {
        var enabled = draft.GetValue(index, mask) != 0;
        if (DrawToggle(index, ref enabled, text(label)))
            draft.SetValue(index, enabled ? mask : (byte)0, mask);
    }

    private static float ToggleHeight() => Math.Max(18, ImGui.GetTextLineHeight());

    private static bool DrawToggle(int index, ref bool enabled, string label)
    {
        var height = ToggleHeight();
        var size = new Vector2(height * 1.8f, height);
        var pos = ImGui.GetCursorScreenPos();
        ImGui.PushStyleVar(ImGuiStyleVar.FrameRounding, height / 2);
        ImGui.PushStyleVar(ImGuiStyleVar.FrameBorderSize, 0);
        ImGui.PushStyleColor(ImGuiCol.Button, enabled ? new Vector4(.72f, .29f, .33f, 1) : new Vector4(.29f, .29f, .31f, 1));
        var changed = ImGui.Button($"##customize-toggle-{index}", size);
        if (changed) enabled = !enabled;
        ImGui.PopStyleColor();
        ImGui.PopStyleVar(2);
        var draw = ImGui.GetWindowDrawList();
        draw.AddCircleFilled(pos + new Vector2(enabled ? size.X - height / 2 : height / 2, height / 2),
            height / 2 - 3, ImGui.GetColorU32(ImGuiCol.Text), 32);
        ImGui.SameLine();
        ImGui.PushTextWrapPos(ImGui.GetCursorPosX() + ImGui.GetContentRegionAvail().X);
        ImGui.TextUnformatted(label);
        ImGui.PopTextWrapPos();
        return changed;
    }

    private static void Types(CustomizeEditState draft, CustomizeCatalog catalog, int index,
        TextKey label, Func<TextKey, string> text, byte mask = 255)
    {
        var options = catalog.GetOptions(draft.ToCustomize().AsSpan(), index);
        if (options.Count == 0) { Unavailable(label, text); return; }
        var value = draft.GetValue(index, mask);
        var panel = ImGui.GetContentRegionAvail().X;
        Label(text(label));
        var available = ImGui.GetContentRegionAvail().X;
        var names = options.Select((option, i) => string.IsNullOrWhiteSpace(option.Label)
            ? string.Format(text(TextKey.CustomizeTypeLabel), i + 1) : option.Label).ToArray();
        var minimum = Math.Max(63, names.Max(name => ImGui.CalcTextSize(name).X) + ImGui.GetStyle().FramePadding.X * 2);
        var gap = ImGui.GetStyle().ItemSpacing.X;
        var count = Math.Clamp((int)((available + gap) / (minimum + gap)), 1, options.Count);
        var width = Math.Min((available - (count - 1) * gap) / count, Math.Max(minimum, Math.Min(94, panel * .13f)));
        var height = Math.Max(29, ImGui.GetFrameHeight());
        ImGui.BeginGroup();
        for (var i = 0; i < options.Count; ++i)
        {
            if (i % count != 0) ImGui.SameLine();
            var option = options[i];
            if (value == option.Value) ImGui.PushStyleColor(ImGuiCol.Button, Selected);
            if (ImGui.Button($"{names[i]}##customize-type-{index}-{option.Value}", new Vector2(width, height)))
                draft.SetValue(index, option.Value, mask);
            if (value == option.Value) ImGui.PopStyleColor();
        }
        ImGui.EndGroup();
        ImGui.Spacing();
    }

    private static float LabelWidth() => Math.Min(106, ImGui.GetContentRegionAvail().X * .21f);

    private static void Label(string label)
    {
        var x = ImGui.GetCursorPosX() + LabelWidth();
        ImGui.BeginGroup();
        ImGui.AlignTextToFramePadding();
        ImGui.PushTextWrapPos(x - 6);
        ImGui.TextUnformatted(label);
        ImGui.PopTextWrapPos();
        ImGui.EndGroup();
        ImGui.SameLine();
        ImGui.SetCursorPosX(x);
    }

    private static void Section(string label) => Section(label, null);

    private static void Section(string label, string? note)
    {
        ImGui.Spacing();
        var width = ImGui.GetContentRegionAvail().X;
        var pos = ImGui.GetCursorScreenPos();
        ImGui.TextUnformatted(label);
        if (note is not null)
        {
            if (ImGui.GetItemRectSize().X + ImGui.CalcTextSize(note).X + 10 <= width) ImGui.SameLine();
            ImGui.TextDisabled(note);
        }
        var right = ImGui.GetItemRectMax();
        var y = right.Y - ImGui.GetTextLineHeight() / 2;
        if (right.X + 10 < pos.X + width)
            ImGui.GetWindowDrawList().AddLine(new(right.X + 10, y), new(pos.X + width, y), ImGui.GetColorU32(ImGuiCol.Separator));
        ImGui.Spacing();
    }

    internal static void DrawHairHeader(CustomizeEditState draft, CustomizeCatalog catalog, Func<TextKey, string> text)
    {
        ImGui.Spacing();
        var value = draft.GetValue(6);
        var name = catalog.GetOptions(draft.ToCustomize().AsSpan(), 6).FirstOrDefault(option => option.Value == value).Label;
        var right = ImGui.GetCursorScreenPos().X + ImGui.GetContentRegionAvail().X - ImGui.GetStyle().ScrollbarSize;
        ImGui.TextUnformatted(text(TextKey.CustomHair));
        ImGui.SameLine();
        ImGui.PushStyleColor(ImGuiCol.Text, SelectedBorder);
        ImGui.TextUnformatted(FitHairLabel(name ?? value.ToString(), right - ImGui.GetCursorScreenPos().X));
        ImGui.PopStyleColor();
        var end = ImGui.GetItemRectMax();
        var y = end.Y - ImGui.GetTextLineHeight() / 2;
        if (end.X + 10 < right)
            ImGui.GetWindowDrawList().AddLine(new(end.X + 10, y), new(right, y), ImGui.GetColorU32(ImGuiCol.Separator));
        HairTooltip(name);
        ImGui.Spacing();
    }

    private static unsafe string FitHairLabel(string label, float width)
    {
        if (ImGui.CalcTextSize(label).X <= width) return label;
        var ellipsis = ImGui.GetFont().FindGlyphNoFallback('…') != null ? "…" : "...";
        var available = width - ImGui.CalcTextSize(ellipsis).X;
        var end = 0;
        foreach (var rune in label.EnumerateRunes())
        {
            var next = end + rune.Utf16SequenceLength;
            if (ImGui.CalcTextSize(label[..next]).X > available) break;
            end = next;
        }
        return label[..end] + ellipsis;
    }

    private static void HairTooltip(string? name)
    {
        if (name is null || !ImGui.IsItemHovered()) return;
        ImGui.BeginTooltip();
        ImGui.TextUnformatted(name);
        ImGui.EndTooltip();
    }

    private static void Choices(CustomizeEditState draft, CustomizeCatalog catalog, int index, TextKey label,
        Func<TextKey, string> text, Func<uint, ImTextureID?> texture, byte mask = 255)
    {
        var options = catalog.GetOptions(draft.ToCustomize().AsSpan(), index);
        if (index != 6 && options.Count != 0 && options.All(option => option.IconId == 0))
        {
            Types(draft, catalog, index, label, text, mask);
            return;
        }
        if (index != 6) Section(text(label));
        if (options.Count == 0) NoSamples(text);
        else
        {
            var available = ImGui.GetContentRegionAvail().X;
            var gap = ImGui.GetStyle().ItemSpacing.X;
            var columns = index == 5 ? (available < 515 ? 2 : 4)
                : Math.Clamp((int)((available + gap) / (78 + gap)), 1, 8);
            var width = MathF.Floor((available - gap * (columns - 1)) / columns);
            var height = Math.Min(width, index == 5 ? 146 : 96) + ImGui.GetTextLineHeight() + 12;
            var rowHeight = height + ImGui.GetStyle().ItemSpacing.Y;
            var rows = (options.Count + columns - 1) / columns;
            var clipper = ImGui.ImGuiListClipper();
            try
            {
                clipper.Begin(rows, rowHeight);
                while (clipper.Step())
                    for (var row = clipper.DisplayStart; row < clipper.DisplayEnd; ++row)
                        for (var column = 0; column < columns && row * columns + column < options.Count; ++column)
                        {
                            if (column != 0) ImGui.SameLine();
                            var choice = options[row * columns + column];
                            var selected = index == 5
                                ? CustomizeCatalog.IsFaceSelected(draft.ToCustomize().AsSpan(), choice.Value)
                                : draft.GetValue(index, mask) == choice.Value;
                            if (Card($"{index}-{choice.Value}-{choice.IconId}", choice, selected,
                                new Vector2(width, height), texture,
                                index == 5 ? string.Format(text(TextKey.CustomizeTypeLabel), choice.Value)
                                    : index == 24 && choice.Value == 0 ? text(TextKey.None)
                                    : choice.Label, hair: index == 6)) draft.SetValue(index, choice.Value, mask);
                        }
            }
            finally { clipper.Destroy(); }
        }
        ImGui.Spacing();
    }

    private static bool Card(string id, CustomizeOption choice, bool selected, Vector2 size, Func<uint, ImTextureID?> texture,
        string? label = null, bool hair = false)
    {
        var position = ImGui.GetCursorScreenPos();
        ImGui.PushStyleVar(ImGuiStyleVar.FrameBorderSize, 0);
        ImGui.PushStyleColor(ImGuiCol.Button, Vector4.Zero);
        ImGui.PushStyleColor(ImGuiCol.ButtonHovered, new Vector4(1, 1, 1, 0.04f));
        ImGui.PushStyleColor(ImGuiCol.ButtonActive, new Vector4(1, 1, 1, 0.08f));
        var clicked = ImGui.Button($"##customize-card-{id}", size);
        ImGui.PopStyleColor(3);
        ImGui.PopStyleVar();
        var draw = ImGui.GetWindowDrawList();
        if (choice.IconId != 0 && texture(choice.IconId) is { } icon)
        {
            var side = Math.Min(size.X, size.Y - ImGui.GetTextLineHeight() - 12);
            var top = position + new Vector2((size.X - side) / 2, 0);
            draw.AddImage(icon, top, top + new Vector2(side));
        }
        label ??= choice.Value.ToString();
        if (hair) label = FitHairLabel(label, size.X);
        var textSize = ImGui.CalcTextSize(label);
        var textPos = position + new Vector2(Math.Max(0, (size.X - textSize.X - (selected && !hair ? 18 : 0)) / 2), size.Y - ImGui.GetTextLineHeight() - 3);
        var ink = ImGui.GetColorU32(selected ? SelectedBorder : ImGui.GetStyle().Colors[(int)ImGuiCol.Text]);
        draw.AddText(textPos, ink, label);
        if (selected && hair)
        {
            var center = new Vector2(position.X + size.X / 2, textPos.Y - 5);
            draw.AddLine(center + new Vector2(-24, 0), center + new Vector2(10, 0), ink, 2);
            draw.AddLine(center + new Vector2(14, 0), center + new Vector2(17, 3), ink, 2);
            draw.AddLine(center + new Vector2(17, 3), center + new Vector2(24, -3), ink, 2);
        }
        else if (selected)
        {
            var length = Math.Min(size.X, Math.Max(30, (textSize.X + 18) * 1.32f));
            var start = position + new Vector2((size.X - length) / 2, size.Y - ImGui.GetTextLineHeight() - 8);
            draw.AddLine(start, start + new Vector2(length, 0), ink, 2);
            var check = textPos + new Vector2(textSize.X + 6, ImGui.GetTextLineHeight() * 0.5f);
            draw.AddLine(check, check + new Vector2(4, 4), ink, 2);
            draw.AddLine(check + new Vector2(4, 4), check + new Vector2(11, -5), ink, 2);
        }
        if (hair) HairTooltip(choice.Label);
        return clicked;
    }

    private static void Features(CustomizeEditState draft, CustomizeCatalog catalog, Func<TextKey, string> text, Func<uint, ImTextureID?> texture)
    {
        var choices = catalog.GetOptions(draft.ToCustomize().AsSpan(), 12);
        Section(text(TextKey.CustomizeFeaturesSection), text(TextKey.CustomizeMultiple));
        var gap = ImGui.GetStyle().ItemSpacing.X;
        var available = ImGui.GetContentRegionAvail().X;
        var columns = Math.Clamp((int)((available + gap) / (64 + gap)), 1, 7);
        var width = (available - gap * (columns - 1)) / columns;
        var size = new Vector2(width, Math.Min(width, 96) + ImGui.GetTextLineHeight() + 12);
        for (var i = 0; i < choices.Count; i++)
        {
            if (i % columns != 0) ImGui.SameLine();
            var choice = choices[i];
            var selected = draft.GetValue(12, choice.Value) != 0;
            if (Card($"feature-{choice.Value}", choice, selected, size, texture, (i + 1).ToString()))
                draft.SetValue(12, selected ? (byte)0 : choice.Value, choice.Value);
        }
        if (choices.Count == 0) NoSamples(text);
    }
}
