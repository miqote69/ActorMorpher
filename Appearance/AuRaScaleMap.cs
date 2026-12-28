using System.Collections.Immutable;
using System.Numerics;
using Lumina.Data.Files;

namespace ActorMorpher.Appearance;

internal readonly record struct AuRaColors(Vector3? Body, Vector3? Highlight)
{
    internal static AuRaColors From(ImmutableArray<CustomizeColorOverride> colors)
    {
        Vector3? body = null, highlight = null;
        foreach (var color in colors)
        {
            if (color.Index == CustomizeColorOverride.Scales)
                body = new(color.R, color.G, color.B);
            if (color.Index == CustomizeColorOverride.ScaleHighlight)
                highlight = new(color.R, color.G, color.B);
        }
        return new(body, highlight);
    }
}

internal enum AuRaBodyLayout { Vanilla, Gen3, Bibo, ModdedA }

// Match the texture actually referenced by the model. Horn material letters vary
// with the face, and tails 1 and 2 can point to the same base texture.
internal readonly record struct AuRaBase(string Path, string Counterpart, bool IsDark, bool IsTail)
{
    // Modded bodies use the material's diffuse and normal files for Path and
    // Counterpart, with an optional second diffuse in OtherClanPath.
    // Standard materials use the two clans' base textures for Path and Counterpart.
    internal AuRaBodyLayout Layout { get; init; }
    internal bool UsesBodyMap => Layout != AuRaBodyLayout.Vanilla;
    internal string? OtherClanPath { get; init; }
    internal nint BaseTexture { get; init; }
    internal nint NormalTexture { get; init; }
    internal bool IsFace => Path.EndsWith("_fac_base.tex", StringComparison.Ordinal);

    // The right half of the face atlas is shared between the horns and optional
    // ornaments. The latter use their own material and keep the original texture.
    internal static bool IsFaceOrHorn(ReadOnlySpan<byte> material)
        => material.EndsWith("_fac_a.mtrl"u8) || material.EndsWith("_fac_c.mtrl"u8)
            || material.EndsWith("c1401f0002_fac_b.mtrl"u8) || material.EndsWith("c1401f0102_fac_b.mtrl"u8)
            || material.EndsWith("c1401f0003_fac_b.mtrl"u8) || material.EndsWith("c1401f0103_fac_b.mtrl"u8);

    internal static bool TryIdentify(string path, out AuRaBase source)
    {
        source = default;
        if (!path.StartsWith("chara/human/c1", StringComparison.Ordinal)
            || !path.EndsWith("_base.tex", StringComparison.Ordinal)) return false;
        var parts = path.Split('/');
        if (parts is not ["chara", "human", "c1301" or "c1401", "obj", _, _, "texture", _]) return false;
        var id = parts[5];
        if (id.Length != 5 || id[1] != '0' || id[2] is not ('0' or '1') || id[3] != '0'
            || id[4] is < '1' or > '4') return false;
        var suffix = (parts[4], id[0]) switch
        {
            ("face", 'f') => "_fac_base.tex",
            ("body", 'b') when id[4] == '1' => "_base.tex",
            ("tail", 't') => "_etc_base.tex",
            _ => null,
        };
        if (suffix == null || parts[7] != parts[2] + id + suffix) return false;
        var dark = id[2] == '1';
        var other = id[..2] + (dark ? "0" : "1") + id[3..];
        source = new(path, path.Replace(id, other, StringComparison.Ordinal), dark, id[0] == 't');
        return true;
    }
}

internal sealed class AuRaScaleMap
{
    private readonly struct Sample(int offset, byte coverage, byte shade)
    {
        internal readonly int Offset = offset;
        internal readonly byte Coverage = coverage;
        internal readonly byte Shade = shade;
    }
    private readonly Sample[] samples;
    private readonly byte[] highlightWeights;
    private readonly int? bodySolidCount;
    private readonly byte[] original;
    private readonly byte[] output;
    internal int Width { get; }
    internal int Height { get; }
    internal bool UsesComparison { get; }

    internal static AuRaScaleMap Load(AuRaBase source, Func<string, TexFile?> read)
    {
        var current = read(source.Path);
        var other = read(source.Counterpart);
        if (current == null || other == null || current.Header.Width != other.Header.Width
            || current.Header.Height != other.Header.Height)
            throw new InvalidDataException("Au Ra base texture pair unavailable.");
        byte[]? otherClan = null;
        // The other clan is optional. Resolve it on the same loading worker.
        if (source.UsesBodyMap && source.OtherClanPath is { } path && read(path) is { } pair
            && pair.Header.Width == current.Header.Width && pair.Header.Height == current.Header.Height)
        {
            try { otherClan = pair.ImageData; }
            catch (Exception error) when (error is not (OutOfMemoryException or OperationCanceledException))
            {
                // A damaged optional texture cannot supply the paired mask.
                otherClan = null;
            }
        }
        return new(source, current.Header.Width, current.Header.Height, current.ImageData, other.ImageData, otherClan);
    }

    internal AuRaScaleMap(AuRaBase source, int width, int height, byte[] current, byte[] other, byte[]? otherClan = null)
    {
        if (current.Length != checked(width * height * 4) || other.Length != current.Length)
            throw new InvalidDataException("Invalid Au Ra texture dimensions.");
        Width = width;
        Height = height;
        output = (byte[])current.Clone();
        if (source.UsesBodyMap)
        {
            UsesComparison = otherClan?.Length == current.Length;
            (samples, bodySolidCount, original) = BodySamples(width, current, other,
                UsesComparison ? otherClan : null, source.IsDark);
            highlightWeights = HighlightWeights(samples);
            return;
        }
        original = current;
        var light = source.IsDark ? other : current;
        var dark = source.IsDark ? current : other;
        var mask = new List<Sample>();
        // Both clans have the same UVs. Skin changes slightly between the two BC1
        // maps, but scales are far lighter in the Raen map, even on the horns.
        // Use a soft edge; normal.B alone also selects lips and other facial details.
        // Vanilla lip texels differ by up to 35 summed RGB levels across the pair.
        const int skinNoise = 3 * 12;
        const int fullScale = 3 * 56;
        var face = source.IsFace;
        for (var i = 0; i < current.Length; i += 4)
        {
            var a = light[i] + light[i + 1] + light[i + 2];
            var b = dark[i] + dark[i + 1] + dark[i + 2];
            var delta = a - b;
            // All eight standard face meshes keep skin on the left and horns on
            // the right. Deep horn grooves can be dark on both clans.
            var solid = source.IsTail || (face && (i / 4) % width >= width / 2);
            if (!solid && (delta <= skinNoise || (delta < fullScale && !TouchesScale(i)))) continue;
            var coverage = solid ? 255 : Math.Min(255, (delta - skinNoise) * 255 / (fullScale - skinNoise));
            // Use the same relief for either clan, including light colors on Xaela.
            mask.Add(new(i, (byte)coverage, (byte)((a + b + 3) / 6)));
        }
        samples = mask.ToArray();
        highlightWeights = HighlightWeights(samples);

        // Small differences also occur around the eyes on male faces. Only
        // blend a transition texel if it actually borders a scale.
        bool TouchesScale(int offset)
        {
            var x = offset / 4 % width;
            var y = offset / 4 / width;
            for (var row = Math.Max(0, y - 1); row <= Math.Min(height - 1, y + 1); ++row)
            for (var column = Math.Max(0, x - 1); column <= Math.Min(width - 1, x + 1); ++column)
            {
                var p = (row * width + column) * 4;
                if (light[p] + light[p + 1] + light[p + 2] - dark[p] - dark[p + 1] - dark[p + 2] >= fullScale)
                    return true;
            }
            return false;
        }
    }

    private static (Sample[] Samples, int SolidCount, byte[] OriginalColors) BodySamples(int width,
        byte[] diffuse, byte[] normal, byte[]? otherClan, bool isDark)
    {
        // A paired map uses one byte per texel during loading. Single-clan maps
        // retain the original normal-only mask without allocating this buffer.
        var coverage = otherClan is null ? null : new byte[normal.Length / 4];
        int core = 0, edges = 0;
        long sum = 0;
        for (var i = 0; i < normal.Length; i += 4)
        {
            var blue = normal[i];
            if (blue is < 113 or > 174)
            {
                if (coverage is null && blue is >= 175 and < 190) ++edges;
                continue;
            }
            if (coverage is not null) coverage[i / 4] = 255;
            ++core;
            sum += Brightness(i);
        }

        // Normalize only from the normal-defined core so added tips do not change
        // the overall brightness. Both clans use the same relief when paired.
        var factor = sum > 0 ? 80d * core / sum : 1d / (otherClan is null ? 3 : 6);
        var solidCount = core;
        if (otherClan is not null && coverage is not null)
        {
            var added = ExtendBodyMask(width, normal, coverage, isDark ? otherClan : diffuse, isDark ? diffuse : otherClan);
            solidCount += added.Solid;
            edges += added.Edges;
            // Preserve the normal-only fringe without using it to seed the search.
            for (var p = 0; p < coverage.Length; ++p)
            {
                var blue = normal[p * 4];
                if (blue is < 175 or >= 190) continue;
                if (coverage[p] == 0) ++edges;
                coverage[p] = Math.Max(coverage[p], NormalCoverage(blue));
            }
        }
        var mask = new Sample[solidCount + edges];
        // Keep the original BGR only for masked texels. A highlight can be used
        // without a base tint, including after a previous full recolor.
        var originalColors = new byte[mask.Length * 3];
        int solid = 0, edge = solidCount;
        for (var i = 0; i < normal.Length; i += 4)
        {
            var amount = coverage is not null ? coverage[i / 4] : NormalCoverage(normal[i]);
            if (amount == 0) continue;
            var shade = (byte)Math.Min(255, Math.Round(Brightness(i) * factor));
            var index = amount == 255 ? solid++ : edge++;
            mask[index] = new(i, amount, shade);
            diffuse.AsSpan(i, 3).CopyTo(originalColors.AsSpan(index * 3));
        }
        return (mask, solidCount, originalColors);

        int Brightness(int i) => SumRgb(diffuse, i) + (otherClan is null ? 0 : SumRgb(otherClan, i));
        static byte NormalCoverage(byte blue) => blue switch
        {
            < 113 or >= 190 => 0,
            <= 174 => 255,
            _ => Feather((190 - blue) / 16f),
        };
    }

    private static int SumRgb(byte[] pixels, int i) => pixels[i] + pixels[i + 1] + pixels[i + 2];

    private static byte Feather(float t) => (byte)Math.Clamp((int)MathF.Round(255 * t * t * (3 - 2 * t)), 1, 254);

    private static (int Solid, int Edges) ExtendBodyMask(int width, byte[] normal, byte[] coverage,
        byte[] light, byte[] dark)
    {
        // Queue only newly connected pixels. A thin diagonal tip can extend any
        // distance from a core, but an isolated clan difference is never a seed.
        int solid = 0, edges = 0;
        var pending = new Queue<int>();
        for (var p = 0; p < coverage.Length; ++p)
        {
            if (normal[p * 4] is < 113 or > 174) continue;
            Extend(p);
            while (pending.TryDequeue(out var next)) Extend(next);
        }
        return (solid, edges);

        void Extend(int p)
        {
            var x = p % width;
            var left = x == 0 ? 0 : -1;
            var right = x == width - 1 ? 0 : 1;
            for (var row = p < width ? p : p - width; row < coverage.Length && row <= p + width; row += width)
            for (var q = row + left; q <= row + right; ++q)
            {
                if (coverage[q] != 0) continue;
                var delta = SumRgb(light, q * 4) - SumRgb(dark, q * 4);
                if (delta < 3 * 30) continue;
                if (delta >= 3 * 56)
                {
                    coverage[q] = 255;
                    ++solid;
                }
                else
                {
                    coverage[q] = Feather((delta - 3 * 30) / (3f * (56 - 30)));
                    ++edges;
                }
                pending.Enqueue(q);
            }
        }
    }

    // Compute the transition once per map. Ignore partially covered skin at the edges.
    private static byte[] HighlightWeights(ReadOnlySpan<Sample> mask)
    {
        Span<int> histogram = stackalloc int[256];
        histogram.Clear();
        var count = 0;
        foreach (var sample in mask)
        {
            if (sample.Coverage != 255) continue;
            ++histogram[sample.Shade];
            ++count;
        }
        var weights = new byte[256];
        if (count == 0) return weights;
        var median = (Level(histogram, (count - 1) / 2) + Level(histogram, count / 2)) * .5f;
        var start = median * 1.15f - 8;
        for (var i = 0; i < weights.Length; ++i)
        {
            var t = Math.Clamp((i - start) / 16f, 0, 1);
            weights[i] = (byte)MathF.Round(255 * t * t * (3 - 2 * t));
        }
        return weights;

        static int Level(ReadOnlySpan<int> counts, int index)
        {
            var level = 0;
            while (index >= counts[level]) index -= counts[level++];
            return level;
        }
    }

    // The upload buffer is private to the map. Only the framework thread uses it.
    internal byte[] Tint(Vector3? color, Vector3? highlight = null)
    {
        var baseColor = Vector3.Clamp(color.GetValueOrDefault(), Vector3.Zero, Vector3.One);
        var accent = Vector3.Clamp(highlight.GetValueOrDefault(), Vector3.Zero, Vector3.One);
        Span<byte> lookup = stackalloc byte[256 * 3];
        for (var i = 0; i < 256; ++i)
        {
            var scale = i * 255f / 80f;
            var value = Vector3.Min(baseColor * scale, new Vector3(255));
            if (highlight.HasValue)
            {
                var lit = Vector3.Min(accent * scale, new Vector3(255));
                value = color.HasValue ? Vector3.Lerp(value, lit, highlightWeights[i] / 255f) : lit;
            }
            lookup[i * 3] = (byte)MathF.Round(value.Z);
            lookup[i * 3 + 1] = (byte)MathF.Round(value.Y);
            lookup[i * 3 + 2] = (byte)MathF.Round(value.X);
        }
        var first = 0;
        if (bodySolidCount is { } core && color.HasValue)
        {
            // A 4K body has over 1.5 million core texels. Write BGR together,
            // keeping the high alpha byte of the existing BGRA8 pixel.
            Span<uint> bgr = stackalloc uint[256];
            for (var i = 0; i < bgr.Length; ++i)
                bgr[i] = (uint)(lookup[3 * i] | lookup[3 * i + 1] << 8 | lookup[3 * i + 2] << 16);
            var pixels = System.Runtime.InteropServices.MemoryMarshal.Cast<byte, uint>(output.AsSpan());
            for (var i = 0; i < core; ++i)
            {
                ref readonly var sample = ref samples[i];
                ref var pixel = ref pixels[sample.Offset / 4];
                pixel = (pixel & 0xff000000u) | bgr[sample.Shade];
            }
            first = core;
        }
        for (var i = first; i < samples.Length; ++i)
        {
            ref readonly var pixel = ref samples[i];
            var p = pixel.Offset;
            var src = bodySolidCount.HasValue ? i * 3 : p;
            var c = pixel.Shade * 3;
            var amount = color.HasValue ? pixel.Coverage
                : highlight.HasValue ? (pixel.Coverage * highlightWeights[pixel.Shade] + 127) / 255 : 0;
            for (var j = 0; j < 3; ++j)
                output[p + j] = (byte)((original[src + j] * (255 - amount) + lookup[c + j] * amount + 127) / 255);
        }
        return output;
    }
}
