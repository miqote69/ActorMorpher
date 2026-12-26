using System.Numerics;

namespace ActorMorpher.Preview;

public static class HumanCmpPreviewPalette
{
    private const int ColorParametersSize = 9_216;
    private const int RaceParametersOffset = ColorParametersSize * 2;
    private const int GenderTribeParametersSize = 5_120;
    private const int SkinParametersOffset = 0;
    private const int SkinColorSize = 4;
    private const int HairParametersOffset = 1_024;
    private const int HairColorSize = 8;
    private const int HighlightParametersOffset = 1_024;
    private const int EyeParametersOffset = 0;
    private const int LipDarkParametersOffset = 2_048;
    private const int LipLightParametersOffset = 4_096;
    private const int FacePaintDarkParametersOffset = 2_560;
    private const int FacialFeatureParametersOffset = 3_072;
    private const int FacePaintLightParametersOffset = 4_608;

    public static bool TryGetHairColors(
        byte[] data,
        byte tribe,
        byte sex,
        byte hairColor,
        byte highlightColor,
        out Vector4 main,
        out Vector4 highlight)
    {
        main = default;
        highlight = default;
        if (tribe is < 1 or > 16 || sex > 1)
            return false;

        var genderTribeIndex = (tribe - 1) * 2 + sex;
        var mainOffset = RaceParametersOffset
            + genderTribeIndex * GenderTribeParametersSize
            + HairParametersOffset
            + hairColor * HairColorSize;
        var highlightOffset = HighlightParametersOffset + highlightColor * 4;
        if (mainOffset > data.Length - 4 || highlightOffset > data.Length - 4)
            return false;

        main = ReadRgba(data, mainOffset);
        highlight = ReadRgba(data, highlightOffset);
        return true;
    }

    public static bool TryGetSkinColor(
        byte[] data,
        byte tribe,
        byte sex,
        byte skinColor,
        out Vector4 color)
    {
        color = default;
        if (tribe is < 1 or > 16 || sex > 1)
            return false;

        var genderTribeIndex = (tribe - 1) * 2 + sex;
        var offset = RaceParametersOffset
            + genderTribeIndex * GenderTribeParametersSize
            + SkinParametersOffset
            + skinColor * SkinColorSize;
        if (offset > data.Length - 4)
            return false;

        color = ReadRgba(data, offset);
        return true;
    }

    public static bool TryGetEyeColor(byte[] data, byte colorIndex, out Vector4 color)
        => TryGetSharedColor(data, EyeParametersOffset, colorIndex, out color);

    public static bool TryGetFacialFeatureColor(byte[] data, byte colorIndex, out Vector4 color)
        => TryGetSharedColor(data, FacialFeatureParametersOffset, colorIndex, out color);

    public static bool TryGetLipColor(byte[] data, byte packedColorIndex, out Vector4 color)
        => TryGetSharedColor(data, (packedColorIndex & 0x80) == 0 ? LipDarkParametersOffset : LipLightParametersOffset,
            (byte)(packedColorIndex & 0x7F), out color);

    public static bool TryGetFacePaintColor(byte[] data, byte packedColorIndex, out Vector4 color)
    {
        var offset = (packedColorIndex & 0x80) == 0
            ? FacePaintDarkParametersOffset
            : FacePaintLightParametersOffset;
        return TryGetSharedColor(data, offset, checked((byte)(packedColorIndex & 0x7F)), out color);
    }

    private static bool TryGetSharedColor(byte[] data, int parameterOffset, byte colorIndex, out Vector4 color)
    {
        color = default;
        var offset = parameterOffset + colorIndex * 4;
        if (offset > data.Length - 4)
            return false;
        color = ReadRgba(data, offset);
        return true;
    }

    private static Vector4 ReadRgba(byte[] data, int offset)
        => new(
            data[offset] / 255.0f,
            data[offset + 1] / 255.0f,
            data[offset + 2] / 255.0f,
            data[offset + 3] / 255.0f);
}
