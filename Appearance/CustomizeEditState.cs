using System.Collections.Immutable;
using System.Numerics;
using static ActorMorpher.Appearance.CustomizeColorOverride;

namespace ActorMorpher.Appearance;

public sealed class CustomizeEditState
{
    private readonly byte[] values;
    private readonly byte[] fieldChangeMasks;
    private readonly ImmutableArray<CustomizeColorOverride> originalColors;
    private readonly int? originalHeight;
    private readonly int? originalBust;
    private readonly Dictionary<int, CustomizeColorOverride> colors;
    private readonly Dictionary<int, Vector3> renderedColors = new();
    private bool? oddEyes;
    private Vector3? previousScaleHighlight;

    public CustomizeEditState(ActorSnapshot target, ImmutableArray<byte> customize,
        ImmutableArray<CustomizeColorOverride> colorOverrides = default)
        : this(target, customize, colorOverrides, null) { }

    internal CustomizeEditState(ActorSnapshot target, ImmutableArray<byte> customize,
        ImmutableArray<CustomizeColorOverride> colorOverrides, CustomizeCopyData? savedOriginal, int? extendedHeight = null,
        int? extendedBust = null)
    {
        Actor = target.LogicalKey;
        Representation = target.RepresentationKey;
        Original = savedOriginal?.Customize ?? customize;
        ExtendedHeight = extendedHeight;
        originalHeight = savedOriginal is null ? extendedHeight : savedOriginal.ExtendedHeight;
        ExtendedBust = extendedBust;
        originalBust = savedOriginal is null ? extendedBust : savedOriginal.ExtendedBust;
        values = customize.ToArray();
        fieldChangeMasks = new byte[values.Length];
        originalColors = ColorsForRace(Original, savedOriginal?.CustomizeColors ?? colorOverrides);
        colors = ColorsForRace(customize, colorOverrides).ToDictionary(color => color.Index);
    }

    public LogicalActorKey Actor { get; }
    public ActorRepresentationKey Representation { get; }
    public ImmutableArray<byte> Original { get; }
    internal CustomizeCopyData GetOriginal() => new(Original, originalColors, originalHeight, originalBust);
    internal int? ExtendedHeight { get; private set; }
    internal int Height => ExtendedHeight ?? values[3];
    internal int? ExtendedBust { get; private set; }
    internal int Bust => ExtendedBust ?? values[23];
    public long Revision { get; private set; }
    internal uint ColorChangeMask { get; private set; }
    public bool HasChanges => ExtendedHeight != originalHeight || ExtendedBust != originalBust
        || !values.AsSpan().SequenceEqual(Original.AsSpan())
        || !ToColorOverrides().AsSpan().SequenceEqual(originalColors.AsSpan());

    public bool Matches(ActorSnapshot target)
        => Actor == target.LogicalKey && Representation == target.RepresentationKey;

    public byte GetValue(int index, byte mask = byte.MaxValue)
        => (byte)(values[index] & mask);

    public void SetValue(int index, byte value, byte mask = byte.MaxValue)
    {
        var next = (byte)((values[index] & ~mask) | (value & mask));
        var removedColor = colors.Remove(index);
        if (next == values[index] && !removedColor && !(index == 3 && ExtendedHeight.HasValue)
            && !(index == 23 && ExtendedBust.HasValue)) return;
        if (index == 3) ExtendedHeight = null;
        if (index == 23) ExtendedBust = null;
        fieldChangeMasks[index] |= mask;
        if (removedColor) ColorChangeMask |= 1u << index;
        values[index] = next;
        if (index == 0 && !IsAuRa) ResetScaleColors();
        Revision++;
    }

    internal void SetHeight(int height) => SetSize(3, height);
    internal void SetBust(int bust) => SetSize(23, bust);

    private void SetSize(int index, int value)
    {
        var native = (byte)Math.Clamp(value, 0, 100);
        int? extension = native == value ? null : value;
        if (values[index] == native && (index == 3 ? ExtendedHeight : ExtendedBust) == extension) return;
        values[index] = native;
        if (index == 3) ExtendedHeight = extension;
        else ExtendedBust = extension;
        fieldChangeMasks[index] = byte.MaxValue;
        Revision++;
    }

    public bool HasColorOverride(int index) => colors.ContainsKey(index);

    internal bool IsAuRa => values[0] == 6;

    private static ImmutableArray<CustomizeColorOverride> ColorsForRace(ImmutableArray<byte> customize,
        ImmutableArray<CustomizeColorOverride> source)
        => source.IsDefaultOrEmpty ? [] : source
            .Where(color => !color.IsScale || (customize[0] == 6 && color.Index != LegacyTailScales))
            .OrderBy(color => color.Index).ToImmutableArray();

    internal void SetScaleHighlight(bool enabled)
    {
        if (!IsAuRa || enabled == HasColorOverride(ScaleHighlight)) return;
        if (enabled) SetColor(ScaleHighlight, previousScaleHighlight ?? Vector3.One);
        else
        {
            previousScaleHighlight = GetColor(ScaleHighlight);
            RemoveScaleColor(ScaleHighlight);
        }
    }

    internal void ResetScaleColors()
    {
        previousScaleHighlight = null;
        RemoveScaleColor(Scales);
        RemoveScaleColor(ScaleHighlight);
    }

    private void RemoveScaleColor(int index)
    {
        if (!colors.Remove(index)) return;
        ColorChangeMask |= 1u << index;
        Revision++;
    }

    // Keep the initial or selected mode when matching colors during an edit.
    internal bool OddEyes => oddEyes ??= (HasColorOverride(15) || HasColorOverride(9)
        ? HasColorOverride(15) != HasColorOverride(9) || GetColor(15) != GetColor(9)
        : values[15] != values[9]);

    internal void SetOddEyes(bool enabled)
    {
        oddEyes = enabled;
        if (enabled) return;
        if (values[15] != values[9] || !HasColorOverride(9)) SetValue(15, values[9]);
        if (colors.TryGetValue(9, out var eye)) SetColor(15, new(eye.R, eye.G, eye.B));
    }

    internal void ChoosePaletteColor(int index, byte value)
    {
        if (index == 9 && !OddEyes) SetValue(15, value);
        SetValue(index, value);
    }

    internal void ChooseFreeColor(int index, Vector3 rgb)
    {
        if (index == 9 && !OddEyes) SetColor(15, rgb);
        SetColor(index, rgb);
    }

    public Vector3? GetColor(int index)
        => colors.TryGetValue(index, out var color) ? new(color.R, color.G, color.B)
            : IsScaleIndex(index) ? null
            : renderedColors.TryGetValue(index, out var rendered) ? rendered : null;

    public void UpdateRenderedColors(ImmutableArray<CustomizeColorOverride> captured)
    {
        foreach (var color in captured)
            renderedColors[color.Index] = new(color.R, color.G, color.B);
    }

    internal void ClearRenderedColors() => renderedColors.Clear();

    public void SetColor(int index, Vector3 value)
    {
        if (index == LegacyTailScales || (IsScaleIndex(index) && !IsAuRa)) return;
        var next = new CustomizeColorOverride(index, value.X, value.Y, value.Z);
        if (colors.TryGetValue(index, out var previous) && previous == next) return;
        colors[index] = next;
        ColorChangeMask |= 1u << index;
        Revision++;
    }

    internal void BeginFieldChanges()
    {
        Array.Clear(fieldChangeMasks);
        ColorChangeMask = 0;
    }

    internal ImmutableArray<byte> GetFieldChangeMasks() => fieldChangeMasks.ToImmutableArray();

    public void Reset()
    {
        oddEyes = null;
        previousScaleHighlight = null;
        if (!HasChanges) return;
        Original.AsSpan().CopyTo(values);
        ExtendedHeight = originalHeight;
        ExtendedBust = originalBust;
        colors.Clear();
        foreach (var color in originalColors) colors.Add(color.Index, color);
        Revision++;
    }

    public void Paste(CustomizeCopyData data)
    {
        oddEyes = null;
        previousScaleHighlight = null;
        var copiedColors = ColorsForRace(data.Customize, data.CustomizeColors);
        if (ExtendedHeight == data.ExtendedHeight && ExtendedBust == data.ExtendedBust
            && values.AsSpan().SequenceEqual(data.Customize.AsSpan())
            && ToColorOverrides().AsSpan().SequenceEqual(copiedColors.AsSpan())) return;
        data.Customize.AsSpan().CopyTo(values);
        ExtendedHeight = data.ExtendedHeight;
        ExtendedBust = data.ExtendedBust;
        colors.Clear();
        foreach (var color in copiedColors) colors.Add(color.Index, color);
        Revision++;
    }

    public ImmutableArray<byte> ToCustomize() => values.ToImmutableArray();
    public ImmutableArray<CustomizeColorOverride> ToColorOverrides()
        => colors.Values.OrderBy(color => color.Index).ToImmutableArray();

    internal AppearanceData CreateAppearance(AppearanceData current)
        => current with { Customize = ToCustomize(), CustomizeColors = ToColorOverrides(),
            ExtendedHeight = ExtendedHeight, ExtendedBust = ExtendedBust };
}
