using Lumina.Data.Files;
using System.Numerics;
using System.Runtime.InteropServices;
using TerraFX.Interop.DirectX;

namespace ActorMorpher.Preview;

// The shader consumes native texture channels. The worker keeps the original BC data and mip chain.
internal sealed record PreviewTexture(int Width, int Height, DXGI_FORMAT Format, byte[] Pixels, PreviewMip[] Mips)
{
    internal static PreviewTexture FromBgra(int width, int height, byte[] pixels)
    {
        if (width <= 0 || height <= 0 || checked(width * height * 4) != pixels.Length)
            throw new InvalidDataException("Invalid preview texture dimensions.");
        return new(width, height, DXGI_FORMAT.DXGI_FORMAT_B8G8R8A8_UNORM, pixels,
            [new PreviewMip(0, (uint)width * 4)]);
    }

    internal static PreviewTexture FromFile(TexFile texture)
        => FromNative(texture.Header, texture.Data, texture.HeaderLength, texture);

    internal static unsafe PreviewTexture FromFaceDecal(byte[] data)
    {
        // Lumina's TexFile loader cannot decode the game's BC4 face decals.
        if (!MemoryMarshal.TryRead<TexFile.TexHeader>(data, out var header)
            || header.Format is not (TexFile.TextureFormat.BC4 or TexFile.TextureFormat.BC1
                or TexFile.TextureFormat.B8G8R8A8 or TexFile.TextureFormat.B8G8R8X8))
            throw new InvalidDataException("Invalid face decal header.");
        return FromNative(header, data, sizeof(TexFile.TexHeader), null);
    }

    private static unsafe PreviewTexture FromNative(TexFile.TexHeader header, byte[] data, int headerLength, TexFile? texture)
    {
        int width = header.Width, height = header.Height;
        if (width <= 0 || height <= 0 || (long)width * height > 16_777_216)
            throw new InvalidDataException("Invalid preview texture dimensions.");

        var blockSize = header.Format switch
        {
            TexFile.TextureFormat.BC1 or TexFile.TextureFormat.BC4 => 8,
            TexFile.TextureFormat.BC2 or TexFile.TextureFormat.BC3
                or TexFile.TextureFormat.BC5 or TexFile.TextureFormat.BC7 => 16,
            TexFile.TextureFormat.B8G8R8A8 or TexFile.TextureFormat.B8G8R8X8 => 0,
            _ => -1,
        };
        if (blockSize < 0 || blockSize > 0 && ((width | height) & 3) != 0)
        {
            if (texture is null)
                throw new InvalidDataException("Invalid face decal block size.");
            return FromBgra(width, height, texture.ImageData);
        }

        var format = header.Format == TexFile.TextureFormat.BC4
            ? DXGI_FORMAT.DXGI_FORMAT_BC4_UNORM
            : (DXGI_FORMAT)TexFile.GetDxgiFormatFromTextureFormat(header.Format).Item1;
        var count = Math.Max(1, header.MipCount);
        if (count > 13 || count > BitOperations.Log2((uint)Math.Max(width, height)) + 1)
            throw new InvalidDataException("Invalid preview texture mip count.");
        var mips = new PreviewMip[count];
        for (var level = 0; level < count; level++)
        {
            var w = Math.Max(1, width >> level);
            var h = Math.Max(1, height >> level);
            var pitch = blockSize == 0 ? w * 4 : (w + 3) / 4 * blockSize;
            var rows = blockSize == 0 ? h : (h + 3) / 4;
            var offset = checked((int)header.OffsetToSurface[level]);
            if (offset < headerLength || offset > data.Length - checked(pitch * rows))
                throw new InvalidDataException("Truncated preview texture.");
            mips[level] = new PreviewMip(offset, (uint)pitch);
        }
        return new(width, height, format, data, mips);
    }
}

internal readonly record struct PreviewMip(int Offset, uint Pitch);

internal enum PreviewMaterialKind { Untextured, Diffuse, Skin, Hair, Iris, Tattoo, Character, EyeOcclusion, Reflection }
internal enum EquipmentShader { UnmaskedScroll = 0, Legacy = 1, LegacyCompatibility, Modern }
internal sealed record EquipmentSurface(EquipmentShader Shader, EquipmentRow[] Rows, bool VertexMask,
    float NormalScale, float MinDiffuse)
{
    internal float TileMipBias { get; init; }
    internal Vector4? ScrollScales { get; init; }
}
internal sealed record HeadHairSurface(Vector3 Diffuse, float NormalScale, float MipBias,
    float VertexAlphaBlend, float AlphaThreshold);
internal sealed record IrisSurface(Vector3 OptionColor, float OptionBlend, Vector3 Emissive, int Sphere);

public sealed class ModelPreviewTexturePayload
{
    internal ModelPreviewTexturePayload(PreviewMaterialKind kind, PreviewTexture? diffuse = null,
        PreviewTexture? normal = null, PreviewTexture? mask = null, PreviewTexture? index = null,
        Vector4 tint = default, Vector4 highlight = default, IReadOnlyList<Vector3>? rows = null,
        Vector4 lip = default, Vector4 paint = default, bool flipPaint = false)
    {
        Kind = kind;
        Diffuse = diffuse;
        Normal = normal;
        Mask = mask;
        Index = index;
        Tint = tint;
        Highlight = highlight;
        Lip = lip;
        Paint = paint;
        FlipPaint = flipPaint;
        Rows = rows;
    }

    internal PreviewMaterialKind Kind { get; }
    internal PreviewTexture? Diffuse { get; }
    internal PreviewTexture? Normal { get; }
    internal PreviewTexture? Mask { get; }
    internal PreviewTexture? Index { get; }
    internal PreviewTexture? Flow { get; init; }
    internal PreviewTexture? Catchlight { get; init; }
    internal PreviewTextureArrays? Arrays { get; init; }
    internal float MipBias { get; init; }
    internal Vector4 Tint { get; }
    internal Vector4 Highlight { get; }
    internal bool IsFaceDetail { get; init; }
    internal EquipmentSurface? Equipment { get; init; }
    internal HeadHairSurface? HeadHair { get; init; }
    internal IrisSurface? Iris { get; init; }
    internal Vector4 Lip { get; }
    internal Vector4 Paint { get; }
    internal bool FlipPaint { get; }
    internal IReadOnlyList<Vector3>? Rows { get; }
    internal long SizeInBytes => (Diffuse?.Pixels.LongLength ?? 0) + (Normal?.Pixels.LongLength ?? 0)
        + (Mask?.Pixels.LongLength ?? 0) + (Index?.Pixels.LongLength ?? 0) + (Rows?.Count ?? 0) * 12L
        + (Flow?.Pixels.LongLength ?? 0) + (Catchlight?.Pixels.LongLength ?? 0)
        + (Equipment?.Rows.Length ?? 0) * System.Runtime.CompilerServices.Unsafe.SizeOf<EquipmentRow>() + 1024;

    public static ModelPreviewTexturePayload FromBgra(int width, int height, byte[] pixels)
        => new(PreviewMaterialKind.Diffuse, PreviewTexture.FromBgra(width, height, pixels));
}
