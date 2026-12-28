using ActorMorpher.Appearance;
using ActorMorpher.Localization;
using Dalamud.Bindings.ImGui;
using System.Numerics;
using static ActorMorpher.Appearance.CustomizeColorOverride;

namespace ActorMorpher.Customization;

internal static partial class CustomizeEditor
{
    private static readonly (int Index, TextKey Label, TextKey Title)[] ColorParts =
    [
        (8, TextKey.CustomizeChipSkin, TextKey.CustomSkin),
        (15, TextKey.CustomizeChipEyes, TextKey.CustomizeEyeColor),
        (20, TextKey.CustomizeChipLip, TextKey.CustomLipColor),
        (10, TextKey.CustomizeChipHair, TextKey.CustomHairColor),
        (13, TextKey.CustomizeChipFeatures, TextKey.CustomFeatureColor),
        (25, TextKey.CustomizeChipPaint, TextKey.CustomFacePaintColor),
        (Scales, TextKey.CustomizeChipScales, TextKey.CustomizeScaleColor),
    ];

    private static void DrawColors(CustomizeEditState draft, CustomizeCatalog catalog, Func<TextKey, string> text,
        Func<uint, ImTextureID?> texture, ref int colorIndex, ref int colorMode)
    {
        var customize = draft.ToCustomize().AsSpan();
        var partCount = draft.IsAuRa ? ColorParts.Length : ColorParts.Length - 1;
        if (!draft.IsAuRa && colorIndex == Scales) colorIndex = ColorParts[0].Index;
        var fur = catalog.GetOptions(customize, 20);
        Section(text(TextKey.CustomizePaletteSection));
        var width = ImGui.GetContentRegionAvail().X;
        var gap = ImGui.GetStyle().ItemSpacing.X;
        var left = ImGui.GetCursorPosX();
        var em = ImGui.GetTextLineHeight();
        string Label(int i) => text(ColorParts[i].Index == 20 && fur.Count != 0
            ? TextKey.CustomizeChipFur : ColorParts[i].Label);
        var widest = 0f;
        for (var i = 0; i < partCount; i++)
            widest = Math.Max(widest, ImGui.CalcTextSize(Label(i)).X);
        var minimum = widest + em + 3 + 6 + 8; // label, swatch, gap and padding
        var columns = width >= partCount * minimum + (partCount - 1) * gap ? partCount : (partCount + 1) / 2;
        var chipWidth = Math.Max(1, (width - gap * (columns - 1)) / columns);
        var stacked = chipWidth < minimum;
        var chipHeight = MathF.Max(32, em + 12);
        if (stacked)
        {
            var wrap = Math.Max(1, chipWidth - 6);
            for (var i = 0; i < partCount; i++)
                chipHeight = Math.Max(chipHeight, em + 15 +
                    ImGui.CalcTextSize(ChipCaption(Label(i), wrap), false, wrap).Y);
        }
        var title = TextKey.CustomSkin;
        Span<(Vector2 Start, Vector2 End)> swatches = stackalloc (Vector2, Vector2)[partCount];
        for (var i = 0; i < partCount; i++)
        {
            var column = i % columns;
            if (column != 0) ImGui.SameLine(left + column * (chipWidth + gap));
            var index = ColorParts[i].Index;
            if (ColorChip(index, Label(i), index == colorIndex, new Vector2(chipWidth, chipHeight),
                stacked, out swatches[i]))
                colorIndex = index;
        }
        foreach (var part in ColorParts.AsSpan(0, partCount))
            if (part.Index == colorIndex) title = part.Title;

        Vector3? firstSwatch = null;
        ImGui.Spacing();
        if (colorIndex == 20)
            Flag(draft, 19, 0x80, TextKey.CustomLipstick, text);
        if (colorIndex == Scales)
            DrawScaleColors(draft, text, width);
        else if (colorIndex == 20 && fur.Count != 0)
        {
            ClearHexInput();
            Choices(draft, catalog, 20, title, text, texture);
        }
        else
        {
            var first = colorIndex;
            (int Index, TextKey Title)? second = null;
            if (colorIndex == 15)
            {
                var oddEyes = draft.OddEyes;
                if (DrawToggle(15, ref oddEyes, text(TextKey.CustomizeOddEyes)))
                    draft.SetOddEyes(oddEyes);
                if (oddEyes)
                {
                    title = TextKey.CustomLeftEye;
                    second = (9, TextKey.CustomRightEye);
                }
                else first = 9;
            }
            else if (colorIndex == 10)
            {
                Toggle(draft, 7, 0x80, TextKey.CustomHighlights, text);
                if (draft.GetValue(7, 0x80) != 0) second = (11, TextKey.CustomHighlightColor);
            }

            var alternateTitle = colorIndex == 15
                ? text(title == TextKey.CustomLeftEye ? TextKey.CustomizeEyeColor : TextKey.CustomLeftEye)
                : null;
            DrawColorMode(text(title), text, ref colorMode, alternateTitle);
            if (colorMode == 0) ClearHexInput();
            firstSwatch = DrawColorPanel(draft, catalog, customize, first, colorMode, text, width);
            if (second is { } extra)
            {
                ImGui.Spacing();
                ImGui.TextUnformatted(text(extra.Title));
                DrawColorPanel(draft, catalog, customize, extra.Index, colorMode, text, width);
            }
        }
        // Paint after the controls so clicks and drags use the same color as this frame's HEX swatch.
        for (var i = 0; i < partCount; i++)
        {
            var index = ColorParts[i].Index;
            if (index == Scales)
            {
                DrawChipSwatch(swatches[i], draft.GetColor(Scales) is { } scales ? new Vector4(scales, 1) : null, null);
                continue;
            }
            var sampleIndex = index == 15 && !draft.OddEyes ? 9 : index;
            var pattern = index == 20 && fur.Count != 0;
            var value = draft.GetValue(index);
            var id = pattern ? fur.FirstOrDefault(x => x.Value == value).IconId : 0;
            var rgb = colorMode == 1 && !pattern
                ? index == colorIndex ? firstSwatch : draft.GetColor(sampleIndex)
                : null;
            var sample = rgb is { } color ? new Vector4(color, 1)
                : ColorSample(draft, sampleIndex, pattern ? [] : catalog.GetColors(customize, sampleIndex));
            DrawChipSwatch(swatches[i], sample, id == 0 ? null : texture(id));
        }
        Features(draft, catalog, text, texture);
        Choices(draft, catalog, 24, TextKey.CustomFacePaint, text, texture, 0x7F);
        Flag(draft, 24, 0x80, TextKey.CustomReversed, text);
    }

    private static void DrawScaleColors(CustomizeEditState draft, Func<TextKey, string> text, float width)
    {
        var highlight = draft.HasColorOverride(ScaleHighlight);
        if (DrawToggle(ScaleHighlight, ref highlight, text(TextKey.CustomizeScaleHighlights)))
            draft.SetScaleHighlight(highlight);
        if (ImGui.Button(text(TextKey.CustomizeResetScales)))
        {
            draft.ResetScaleColors();
            ClearHexInput();
        }
        ImGui.TextWrapped(text(TextKey.CustomizeOriginalScales));
        DrawScalePanel(Scales, TextKey.CustomizeScaleColor);
        if (draft.HasColorOverride(ScaleHighlight)) DrawScalePanel(ScaleHighlight, TextKey.CustomizeScaleHighlightColor);

        void DrawScalePanel(int index, TextKey label)
        {
            ImGui.Spacing();
            ImGui.TextWrapped($"{text(label)} · {text(TextKey.FreeColor)}");
            DrawFreeColor(draft, index, draft.GetColor(index), text, width);
        }
    }

    private static Vector3? DrawColorPanel(CustomizeEditState draft, CustomizeCatalog catalog, ReadOnlySpan<byte> customize,
        int index, int mode, Func<TextKey, string> text, float width)
    {
        if (mode == 0) DrawPalette(draft, index, catalog.GetColors(customize, index), text, width);
        else if (draft.GetColor(index) is { } rgb) return DrawFreeColor(draft, index, rgb, text, width);
        else ImGui.TextDisabled(text(TextKey.CustomizeColorUnavailable));
        return null;
    }

    private static Vector4? ColorSample(CustomizeEditState draft, int index, IReadOnlyList<CustomizeColor> palette)
    {
        if (draft.HasColorOverride(index) && draft.GetColor(index) is { } rgb)
            return new Vector4(rgb, 1);
        var value = draft.GetValue(index);
        if (value < palette.Count && palette[value].Value == value)
            return palette[value].Color;
        foreach (var item in palette)
            if (item.Value == value) return item.Color;
        return null;
    }

    private static string ChipCaption(string label, float wrap)
        => wrap > 0 && label == "フェイスペイント" && ImGui.CalcTextSize(label, false, wrap).Y > ImGui.GetTextLineHeight()
            ? "フェイス\nペイント" : label;

    private static bool ColorChip(int index, string label, bool selected, Vector2 size,
        bool stacked, out (Vector2 Start, Vector2 End) bounds)
    {
        var pos = ImGui.GetCursorScreenPos();
        if (selected) ImGui.PushStyleColor(ImGuiCol.Border, SelectedBorder);
        var clicked = ImGui.Button($"##color-part-{index}", size);
        if (selected) ImGui.PopStyleColor();
        var draw = ImGui.GetWindowDrawList();
        var wrap = stacked ? Math.Max(1, size.X - 6) : 0;
        var caption = ChipCaption(label, wrap);
        var labelSize = ImGui.CalcTextSize(caption, false, wrap);
        var swatch = Math.Min(ImGui.GetTextLineHeight() + 3, size.X * 0.3f);
        var start = pos + (stacked ? new Vector2((size.X - swatch) / 2, 4)
            : new Vector2((size.X - labelSize.X - swatch - 6) / 2, (size.Y - swatch) / 2));
        var end = start + new Vector2(swatch);
        bounds = (start, end);
        var labelPos = stacked ? new Vector2(pos.X + (size.X - labelSize.X) / 2, end.Y + 4)
            : new Vector2(end.X + 6, pos.Y + (size.Y - labelSize.Y) / 2);
        draw.AddText(ImGui.GetFont(), ImGui.GetFontSize(), labelPos,
            selected ? ImGui.GetColorU32(SelectedBorder) : ImGui.GetColorU32(ImGuiCol.Text), caption, wrap);
        if (ImGui.IsItemHovered()) ImGui.SetTooltip(label);
        return clicked;
    }

    private static void DrawChipSwatch((Vector2 Start, Vector2 End) bounds, Vector4? color, ImTextureID? image)
    {
        var (start, end) = bounds;
        var draw = ImGui.GetWindowDrawList();
        if (color is { } c) draw.AddRectFilled(start, end, ImGui.GetColorU32(c with { W = 1 }), 3);
        else if (image is { } icon) draw.AddImage(icon, start, end);
        else draw.AddLine(start with { Y = end.Y }, end with { Y = start.Y }, ImGui.GetColorU32(ImGuiCol.TextDisabled));
        draw.AddRect(start, end, ImGui.GetColorU32(new Vector4(1, 1, 1, .18f)), 3);
    }

    private static void DrawColorMode(string title, Func<TextKey, string> text, ref int mode, string? alternateTitle)
    {
        var palette = text(TextKey.CustomizeGamePalette);
        var free = text(TextKey.FreeColor);
        var left = ImGui.GetCursorPosX();
        var width = ImGui.GetContentRegionAvail().X;
        var gap = ImGui.GetStyle().ItemSpacing.X;
        var controls = ImGui.CalcTextSize(palette).X + ImGui.CalcTextSize(free).X + 48 + gap;
        var titleWidth = ImGui.CalcTextSize(title).X;
        if (alternateTitle is not null) titleWidth = Math.Max(titleWidth, ImGui.CalcTextSize(alternateTitle).X);
        ImGui.AlignTextToFramePadding();
        ImGui.TextWrapped(title);
        // Reserve the taller wrapped eye heading on this same line, including its text baseline.
        if (alternateTitle is not null && titleWidth >= width)
        {
            var height = ImGui.CalcTextSize(alternateTitle, false, Math.Max(1, width)).Y;
            if (height > ImGui.GetItemRectSize().Y)
            {
                ImGui.SameLine(0, 0);
                ImGui.Dummy(new Vector2(0, height + ImGui.GetStyle().FramePadding.Y));
            }
        }
        if (width >= controls + titleWidth + gap) ImGui.SameLine(left + width - controls);
        else if (width >= controls) ImGui.SetCursorPosX(left + width - controls);
        for (var i = 0; i < 2; i++)
        {
            if (i != 0 && width >= controls) ImGui.SameLine();
            var label = i == 0 ? palette : free;
            var selected = mode == i;
            if (selected) ImGui.PushStyleColor(ImGuiCol.Button, Selected);
            if (ImGui.Button(label + "##color-mode", new Vector2(ImGui.CalcTextSize(label).X + 24, 29))) mode = i;
            if (selected) ImGui.PopStyleColor();
        }
        ImGui.Spacing();
    }

    // The palette stores eight shades per hue. Change the layout only, never the game's byte IDs.
    internal static int PaletteOffset(int cell, int columns)
        => cell / (8 * columns) * (8 * columns) + cell % columns * 8 + cell / columns % 8;

    private static void DrawPalette(CustomizeEditState draft, int index, IReadOnlyList<CustomizeColor> colors,
        Func<TextKey,string> text, float width)
    {
        if (colors.Count == 0) { ImGui.TextDisabled(text(TextKey.CustomizeNoSamples)); return; }
        var columns = width >= 32 * (ImGui.GetTextLineHeight() + 3) ? 32 : 16;
        var side = Math.Max(1, (width - 3 * (columns - 1)) / columns);
        var left = ImGui.GetCursorPosX();
        ImGui.PushStyleVar(ImGuiStyleVar.ItemSpacing, new Vector2(3));
        ImGui.PushStyleVar(ImGuiStyleVar.FrameBorderSize, 0);
        for (var cell = 0; cell < colors.Count; cell++)
        {
            var column = cell % columns;
            if (column != 0)
            {
                ImGui.SameLine();
                ImGui.SetCursorPosX(left + column * (side + 3));
            }
            var choice = colors[colors.Count == 256 ? PaletteOffset(cell, columns) : cell];
            if (ImGui.ColorButton($"##customize-color-{index}-{choice.Value}", choice.Color with { W = 1 },
                ImGuiColorEditFlags.NoTooltip | ImGuiColorEditFlags.NoDragDrop | ImGuiColorEditFlags.NoBorder, new Vector2(side)))
                draft.ChoosePaletteColor(index, choice.Value);
            if (!draft.HasColorOverride(index) && draft.GetValue(index) == choice.Value)
            {
                var draw = ImGui.GetWindowDrawList();
                var min = ImGui.GetItemRectMin();
                var white = ImGui.GetColorU32(Vector4.One);
                draw.AddRect(min - Vector2.One, ImGui.GetItemRectMax() + Vector2.One, white, 2, ImDrawFlags.None, 2);
                var a = min + new Vector2(.2f, .52f) * side;
                var b = min + new Vector2(.42f, .74f) * side;
                var c = min + new Vector2(.82f, .26f) * side;
                var shade = ImGui.GetColorU32(new Vector4(0, 0, 0, .55f));
                draw.AddLine(a,b,shade,4);
                draw.AddLine(b,c,shade,4);
                draw.AddLine(a,b,white,2);
                draw.AddLine(b,c,white,2);
            }
        }
        ImGui.PopStyleVar(2);
        if (ColorSample(draft, index, colors) is not { } selected) return;
        var rgb = new Vector3(selected.X, selected.Y, selected.Z);
        var hex = FormatHex(rgb);
        ImGui.PushID(index);
        DrawHexSwatch(rgb);
        ImGui.InputTextWithHint("##palette-hex", "#RRGGBB", ref hex, 128,
            ImGuiInputTextFlags.ReadOnly | ImGuiInputTextFlags.AutoSelectAll);
        DrawHexButtons(rgb, text, width, allowPaste: false);
        ImGui.PopID();
    }

    internal static bool TryParseHex(string? input, out Vector3 rgb)
    {
        rgb = default;
        var digits = input.AsSpan().Trim();
        if (!digits.IsEmpty && digits[0] == '#') digits = digits[1..];
        if (digits.Length != 6) return false;
        var packed = 0;
        foreach (var c in digits)
        {
            if (!char.IsAsciiHexDigit(c)) return false;
            packed = (packed << 4) | (c <= '9' ? c - '0' : (c | 32) - 'a' + 10);
        }
        rgb = new Vector3(packed >> 16, packed >> 8 & 255, packed & 255) / 255f;
        return true;
    }

    internal static string FormatHex(Vector3 color)
    {
        static int Channel(float value) => (int)MathF.Round(Math.Clamp(value, 0, 1) * 255f);
        return $"#{Channel(color.X):X2}{Channel(color.Y):X2}{Channel(color.Z):X2}";
    }

    // Keep the hue when saturation/value reach zero, and discard partial input on editor changes.
    private sealed class ColorInput(CustomizeEditState owner, int index)
    {
        public readonly CustomizeEditState Owner = owner;
        public readonly int Index = index;
        public int Frame;
        public int TextId;
        public string Hex = "";
        public bool Invalid;
        public Vector3 Rgb;
        public Vector3 Hsv;

        public void Sync(Vector3? selected)
        {
            var rgb = Rgb = selected ?? Vector3.UnitX;
            ImGui.ColorConvertRGBtoHSV(rgb.X, rgb.Y, rgb.Z, ref Hsv.X, ref Hsv.Y, ref Hsv.Z);
            Hex = selected.HasValue ? FormatHex(rgb) : "";
            Invalid = false;
        }
    }

    private static readonly ColorInput?[] colorInputs = new ColorInput?[2];
    internal static void ClearHexInput() => Array.Clear(colorInputs);

    private static void DrawHexSwatch(Vector3? rgb)
    {
        ImGui.Spacing();
        if (rgb is { } color)
            ImGui.ColorButton("##current-color", new Vector4(color, 1),
                ImGuiColorEditFlags.NoTooltip | ImGuiColorEditFlags.NoDragDrop, new Vector2(ImGui.GetFrameHeight()));
        else
        {
            ImGui.Dummy(new Vector2(ImGui.GetFrameHeight()));
            DrawChipSwatch((ImGui.GetItemRectMin(), ImGui.GetItemRectMax()), null, null);
        }
        ImGui.SameLine();
        ImGui.AlignTextToFramePadding();
        ImGui.TextUnformatted("HEX");
        ImGui.SameLine();
        ImGui.SetNextItemWidth(Math.Max(110, ImGui.CalcTextSize("#FFFFFF").X + 24));
    }

    private static bool DrawHexButtons(Vector3? rgb, Func<TextKey, string> text, float width, bool allowPaste)
    {
        var buttons = (allowPaste ? 2 : 1) * (ImGui.GetFrameHeight() + ImGui.GetStyle().ItemSpacing.X);
        if (ImGui.GetItemRectMax().X + buttons <= ImGui.GetCursorScreenPos().X + width)
            ImGui.SameLine();
        ImGui.BeginDisabled(!rgb.HasValue);
        if (HexButton(text(TextKey.CustomizeHexCopy), paste: false) && rgb is { } color)
            ImGui.SetClipboardText(FormatHex(color));
        ImGui.EndDisabled();
        if (!allowPaste) return false;
        ImGui.SameLine();
        return HexButton(text(TextKey.CustomizePaste), paste: true);
    }

    private static bool HexButton(string tooltip, bool paste)
    {
        var size = ImGui.GetFrameHeight();
        var clicked = ImGui.Button(paste ? "##paste-hex" : "##copy-hex", new Vector2(size));
        var draw = ImGui.GetWindowDrawList();
        var ink = ImGui.GetColorU32(ImGuiCol.Text);
        var origin = ImGui.GetItemRectMin();
        var scale = size / 24f;
        var stroke = Math.Max(1, 1.6f * scale);
        Vector2 Point(float x, float y) => origin + new Vector2(x, y) * scale;
        if (paste)
        {
            draw.PathLineTo(Point(9, 6));
            draw.PathLineTo(Point(5, 6));
            draw.PathLineTo(Point(5, 20));
            draw.PathLineTo(Point(19, 20));
            draw.PathLineTo(Point(19, 6));
            draw.PathLineTo(Point(15, 6));
            draw.PathStroke(ink, ImDrawFlags.None, stroke);
            draw.AddRect(Point(9, 4), Point(15, 8), ink, scale, ImDrawFlags.None, stroke);
        }
        else
        {
            draw.PathLineTo(Point(6, 16));
            draw.PathLineTo(Point(5, 16));
            draw.PathLineTo(Point(5, 4));
            draw.PathLineTo(Point(15, 4));
            draw.PathLineTo(Point(15, 5));
            draw.PathStroke(ink, ImDrawFlags.None, stroke);
            draw.AddRect(Point(9, 8), Point(19, 20), ink, scale, ImDrawFlags.None, stroke);
        }
        if (ImGui.IsItemHovered()) ImGui.SetTooltip(tooltip);
        return clicked;
    }

    private static Vector3? DrawFreeColor(CustomizeEditState draft, int index, Vector3? selected, Func<TextKey,string> text, float width)
    {
        var frame = ImGui.GetFrameCount();
        ref var colorInput = ref colorInputs[index is 9 or 11 or ScaleHighlight ? 1 : 0];
        if (colorInput is not { } input || input.Owner != draft || input.Index != index || input.Frame != frame - 1)
        {
            colorInput = input = new ColorInput(draft, index) { TextId = frame };
            input.Sync(selected);
        }
        input.Frame = frame;
        if (selected.HasValue && input.Rgb != selected && !input.Invalid) input.Sync(selected);
        ImGui.PushID(index);
        if (DrawSvHue(ref input.Hsv, width, selected.HasValue))
        {
            var hsv = input.Hsv;
            var rgb = Vector3.Zero;
            ImGui.ColorConvertHSVtoRGB(hsv.X, hsv.Y, hsv.Z, ref rgb.X, ref rgb.Y, ref rgb.Z);
            draft.ChooseFreeColor(index, rgb);
            selected = input.Rgb = rgb;
            input.Hex = FormatHex(rgb);
            input.Invalid = false;
        }

        DrawHexSwatch(selected);
        var changed = ImGui.InputTextWithHint($"##hex-{input.TextId}", "#RRGGBB", ref input.Hex, 128,
            ImGuiInputTextFlags.AutoSelectAll);
        var io = ImGui.GetIO();
        var paste = ImGui.IsItemActive() && ((io.KeyCtrl && ImGui.IsKeyPressed(ImGuiKey.V, false)) ||
            (io.KeyShift && ImGui.IsKeyPressed(ImGuiKey.Insert, false)));
        var canceled = ImGui.IsKeyPressed(ImGuiKey.Escape, false);
        paste |= DrawHexButtons(selected, text, width, allowPaste: true);
        if (paste)
        {
            // Native text input can discard newlines or truncate pasted data. Validate the original
            // clipboard only for a paste action, and retire the native edit buffer in either case.
            input.TextId = frame + 1;
            if (TryParseHex(ImGui.GetClipboardText(), out var pasted))
            {
                input.Sync(pasted);
                draft.ChooseFreeColor(index, pasted);
            }
            else
            {
                input.Hex = selected is { } color ? FormatHex(color) : "";
                input.Invalid = true;
            }
        }
        else if (changed)
        {
            if (canceled) input.Sync(selected);
            else if (TryParseHex(input.Hex, out var entered))
            {
                var typed = input.Hex;
                input.Sync(entered);
                input.Hex = typed;
                draft.ChooseFreeColor(index, entered);
            }
            else input.Invalid = true;
        }
        if (input.Invalid)
        {
            ImGui.PushTextWrapPos(ImGui.GetCursorPosX() + width);
            ImGui.TextColored(SelectedBorder, text(TextKey.CustomizeInvalidHex));
            ImGui.PopTextWrapPos();
        }
        ImGui.PopID();
        return selected;
    }

    private static bool DrawSvHue(ref Vector3 hsv, float width, bool hasColor)
    {
        static uint Hue(float hue)
        {
            var c = Vector3.Zero;
            ImGui.ColorConvertHSVtoRGB(hue, 1, 1, ref c.X, ref c.Y, ref c.Z);
            return ImGui.GetColorU32(new Vector4(c, 1));
        }

        var draw = ImGui.GetWindowDrawList();
        width = Math.Max(1, width);
        var sv = ImGui.GetCursorScreenPos();
        var size = new Vector2(width, Math.Max(120, ImGui.GetTextLineHeight() * 9));
        var old = hsv;
        var mouse = ImGui.GetMousePos();
        ImGui.InvisibleButton("##sv", size);
        var picked = ImGui.IsItemActive();
        if (ImGui.IsItemActive())
        {
            hsv.Y = Math.Clamp((mouse.X - sv.X) / size.X, 0, 1);
            hsv.Z = 1 - Math.Clamp((mouse.Y - sv.Y) / size.Y, 0, 1);
        }
        ImGui.Spacing();
        var bar = ImGui.GetCursorScreenPos();
        var height = ImGui.GetTextLineHeight();
        ImGui.InvisibleButton("##hue", new Vector2(width, height));
        picked |= ImGui.IsItemActive();
        if (ImGui.IsItemActive()) hsv.X = Math.Clamp((mouse.X - bar.X) / width, 0, 1);

        var white = ImGui.GetColorU32(Vector4.One);
        var black = ImGui.GetColorU32(new Vector4(0, 0, 0, 1));
        var hue = Hue(hsv.X);
        draw.AddRectFilledMultiColor(sv, sv + size, white, hue, hue, white);
        draw.AddRectFilledMultiColor(sv, sv + size, 0, 0, black, black);
        var dot = sv + size * new Vector2(hsv.Y, 1 - hsv.Z);
        // Allow the ring into the horizontal padding, inside both the parent clip and the scrollbar.
        var window = ImGuiP.GetCurrentWindowRead();
        var clip = window.ClipRect;
        clip.Min.X = Math.Max(sv.X - 10, Math.Max(window.InnerRect.Min.X, window.OuterRectClipped.Min.X));
        clip.Max.X = Math.Min(sv.X + width + 10, Math.Min(window.InnerRect.Max.X, window.OuterRectClipped.Max.X));
        draw.PushClipRect(clip.Min, clip.Max, false);
        if (hasColor || picked)
        {
            draw.AddCircle(dot, 7, black, 24, 3);
            draw.AddCircle(dot, 7, white, 24, 1.5f);
        }
        draw.PopClipRect();
        for (var i = 0; i < 6; i++)
        {
            var a = Hue(i / 6f);
            var b = Hue((i + 1) / 6f);
            draw.AddRectFilledMultiColor(bar + new Vector2(width * i / 6, 0),
                bar + new Vector2(width * (i + 1) / 6, height), a, b, b, a);
        }
        var cursor = bar + new Vector2(width * hsv.X, 0);
        if (hasColor || picked)
        {
            draw.AddRect(cursor - new Vector2(3, 2), cursor + new Vector2(3, height + 2), black, 2, ImDrawFlags.None, 4);
            draw.AddRect(cursor - new Vector2(3, 2), cursor + new Vector2(3, height + 2), white, 2, ImDrawFlags.None, 2);
        }
        return hsv != old || (!hasColor && picked);
    }
}
