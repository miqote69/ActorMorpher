using FFXIVClientStructs.FFXIV.Client.Graphics.Render;
using System.Text;

namespace ActorMorpher.Interop;

// Each layout has its own UVs. Both clans can resolve to the Raen normal
// within a layout, but a Gen3 diffuse must never use a Bibo normal.
internal static unsafe class AuRaBodyTextures
{
    internal static AuRaBodyLayout GetLayout(ReadOnlySpan<byte> path)
    {
        var name = FileName(path);
        if (Ascii.EqualsIgnoreCase(name, "mt_c1401b0001_bibo.mtrl"u8) || Ascii.EqualsIgnoreCase(name, "mt_c1401b0101_bibo.mtrl"u8))
            return AuRaBodyLayout.Bibo;
        if (Ascii.EqualsIgnoreCase(name, "mt_c1401b0001_b.mtrl"u8) || Ascii.EqualsIgnoreCase(name, "mt_c1401b0101_b.mtrl"u8))
            return AuRaBodyLayout.Gen3;
        if (Ascii.EqualsIgnoreCase(name, "mt_c1401b0001_a.mtrl"u8) || Ascii.EqualsIgnoreCase(name, "mt_c1401b0101_a.mtrl"u8))
            return AuRaBodyLayout.ModdedA;
        return AuRaBodyLayout.Vanilla;
    }

    private static ReadOnlySpan<byte> FileName(ReadOnlySpan<byte> path)
        => path[(path.LastIndexOfAny("/\\|"u8) + 1)..];

    private static ReadOnlySpan<byte> Diffuse(AuRaBodyLayout layout, bool dark) => layout switch
    {
        AuRaBodyLayout.Gen3 => dark ? "c1401b0101_base_aura_xaela_gen3.tex"u8 : "c1401b0001_b_d_aura_rean_gen3.tex"u8,
        AuRaBodyLayout.Bibo => dark ? "c1401b0101_base_aura_xaela_bibo.tex"u8 : "c1401b0001_base_aura_rean_bibo.tex"u8,
        AuRaBodyLayout.ModdedA => dark ? "c1401b0101_base.tex"u8 : "c1401b0001_base.tex"u8,
        _ => default,
    };

    private static bool IsNormal(AuRaBodyLayout layout, ReadOnlySpan<byte> name) => layout switch
    {
        AuRaBodyLayout.Gen3 => Ascii.EqualsIgnoreCase(name, "c1401b0001_b_n_aura_rean_gen3.tex"u8)
            || Ascii.EqualsIgnoreCase(name, "c1401b0001_norm_aura_xaela_gen3.tex"u8),
        AuRaBodyLayout.Bibo => Ascii.EqualsIgnoreCase(name, "c1401b0001_norm_aura_rean_bibo.tex"u8)
            || Ascii.EqualsIgnoreCase(name, "c1401b0001_norm_aura_xaela_bibo.tex"u8),
        AuRaBodyLayout.ModdedA => Ascii.EqualsIgnoreCase(name, "c1401b0001_norm.tex"u8)
            || Ascii.EqualsIgnoreCase(name, "c1401b0101_norm.tex"u8),
        _ => false,
    };

    // Look up the pair on the actual material, never in global mod settings.
    // Material texture entries need not follow the order of the file table.
    internal static bool TryFind(Material* material, AuRaBodyLayout layout, out int diffuse, out int normal, out AuRaBase source)
    {
        diffuse = normal = -1;
        source = default;
        var dark = false;
        if (material->Textures == null || layout == AuRaBodyLayout.Vanilla) return false;
        for (var i = 0; i < material->TextureCount; ++i)
        {
            var handle = material->Textures[i].Texture;
            if (handle == null || handle->Texture == null) continue;
            ReadOnlySpan<byte> path = handle->FileName.AsSpan();
            // Vanilla _a textures use the same filenames but relative game paths.
            if (layout == AuRaBodyLayout.ModdedA && !path.Contains((byte)':')) continue;
            var name = FileName(path);
            var xaela = Ascii.EqualsIgnoreCase(name, Diffuse(layout, true));
            if (xaela || Ascii.EqualsIgnoreCase(name, Diffuse(layout, false)))
            {
                diffuse = i;
                dark = xaela;
            }
            else if (IsNormal(layout, name))
                normal = i;
        }
        if (diffuse < 0 || normal < 0) return false;
        var colorHandle = material->Textures[diffuse].Texture;
        var normalHandle = material->Textures[normal].Texture;
        var colorPath = LocalPath(colorHandle->FileName.ToString());
        var normalPath = LocalPath(normalHandle->FileName.ToString());
        if (colorPath == null || normalPath == null) return false;
        source = new(colorPath, normalPath, dark, false)
        {
            Layout = layout,
            BaseTexture = (nint)colorHandle->Texture,
            NormalTexture = (nint)normalHandle->Texture,
        };
        return true;
    }

    internal static string? OtherClan(AuRaBase source, int objectIndex, Func<string, int, string> resolve)
    {
        var folder = source.IsDark ? "b0001" : "b0101";
        if (!source.UsesBodyMap) return null;
        var file = Encoding.UTF8.GetString(Diffuse(source.Layout, !source.IsDark));
        var resolved = resolve($"chara/human/c1401/obj/body/{folder}/texture/{file}", objectIndex);
        if (string.IsNullOrEmpty(resolved)) return null;
        var path = LocalPath(resolved);
        return path != null && string.Equals(Path.GetFileName(path), file, StringComparison.OrdinalIgnoreCase)
            ? path : null;
    }

    private static string? LocalPath(string name)
    {
        // A Penumbra resource handle may prefix the resolved path with |...|.
        var path = name[(name.LastIndexOf('|') + 1)..];
        return path.Length > 3 && char.IsAsciiLetter(path[0]) && path[1] == ':'
            && path[2] is '/' or '\\' ? path : null;
    }
}
