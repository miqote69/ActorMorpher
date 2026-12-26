using System.Collections.Immutable;

namespace ActorMorpher.Appearance;

public sealed class CustomizeCopyData
{
    [Newtonsoft.Json.JsonConstructor]
    internal CustomizeCopyData(ImmutableArray<byte> customize, ImmutableArray<CustomizeColorOverride> customizeColors,
        int? extendedHeight = null, int? extendedBust = null)
    {
        Customize = customize;
        CustomizeColors = customizeColors;
        ExtendedHeight = extendedHeight;
        ExtendedBust = extendedBust;
    }

    public ImmutableArray<byte> Customize { get; }
    public ImmutableArray<CustomizeColorOverride> CustomizeColors { get; }
    [Newtonsoft.Json.JsonProperty(NullValueHandling = Newtonsoft.Json.NullValueHandling.Ignore)]
    public int? ExtendedHeight { get; }
    [Newtonsoft.Json.JsonProperty(NullValueHandling = Newtonsoft.Json.NullValueHandling.Ignore)]
    public int? ExtendedBust { get; }

    internal static bool TryCreate(AppearanceData? appearance, out CustomizeCopyData data)
    {
        data = null!;
        if (appearance is not { Category: ModelCategory.Human, Customize.Length: 26 }) return false;
        data = new CustomizeCopyData(appearance.Customize, appearance.CustomizeColors, appearance.ExtendedHeight, appearance.ExtendedBust);
        return true;
    }

    internal AppearanceData ApplyTo(AppearanceData appearance)
        => appearance with { Customize = Customize, CustomizeColors = CustomizeColors,
            ExtendedHeight = ExtendedHeight, ExtendedBust = ExtendedBust };
}
