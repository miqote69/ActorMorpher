namespace ActorMorpher.Appearance;

public readonly record struct CustomizeColorOverride(int Index, float R, float G, float B)
{
    // Plugin-only color keys, never offsets into the game's 26 customization bytes.
    internal const int Scales = 26;
    // Older Dev pins can contain 27. Never treat it as a highlight or native field.
    internal const int LegacyTailScales = 27;
    internal const int ScaleHighlight = 28;
    internal static bool IsScaleIndex(int index) => index is Scales or LegacyTailScales or ScaleHighlight;
    internal bool IsScale => IsScaleIndex(Index);
}
