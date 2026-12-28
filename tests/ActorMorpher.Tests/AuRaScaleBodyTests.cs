using System.IO;
using System.Text;
using ActorMorpher.Appearance;
using ActorMorpher.Interop;
using FFXIVClientStructs.FFXIV.Client.Graphics.Kernel;
using FFXIVClientStructs.FFXIV.Client.Graphics.Render;
using FFXIVClientStructs.FFXIV.Client.System.Resource.Handle;
using Xunit;

namespace ActorMorpher.Tests;

public sealed unsafe class AuRaScaleBodyTests
{
    private static string LocalPath(string relative) => Path.GetFullPath(relative).Replace('\\', '/');

    [Theory]
    [InlineData("c1401b0001_b_d_aura_rean_gen3.tex", false, "b", "c1401b0101_base_aura_xaela_gen3.tex")]
    [InlineData("c1401b0101_base_aura_xaela_gen3.tex", true, "b", "c1401b0001_b_d_aura_rean_gen3.tex")]
    [InlineData("c1401b0001_base_aura_rean_bibo.tex", false, "bibo", "c1401b0101_base_aura_xaela_bibo.tex")]
    [InlineData("c1401b0101_base_aura_xaela_bibo.tex", true, "bibo", "c1401b0001_base_aura_rean_bibo.tex")]
    [InlineData("c1401b0001_base.tex", false, "a", "c1401b0101_base.tex")]
    [InlineData("c1401b0101_base.tex", true, "a", "c1401b0001_base.tex")]
    public void UsesTheLoadedPairAndInvalidatesANormalOnlyChange(string file, bool dark, string suffix, string other)
    {
        var body = dark ? "b0101" : "b0001";
        var name = Encoding.UTF8.GetBytes($"|collection|mods/mt_c1401{body}_{suffix}.mtrl");
        var layout = AuRaBodyTextures.GetLayout(name);
        Assert.Equal(suffix switch { "a" => AuRaBodyLayout.ModdedA, "b" => AuRaBodyLayout.Gen3, _ => AuRaBodyLayout.Bibo }, layout);
        var colorPath = LocalPath("skin/" + file);
        var normalPath = LocalPath(suffix switch
        {
            "a" => "shared/c1401b0001_norm.tex",
            "b" => "shared/c1401b0001_b_n_aura_rean_gen3.tex",
            _ => "shared/c1401b0001_norm_aura_rean_bibo.tex",
        });
        var colorBytes = Encoding.UTF8.GetBytes("|collection|" + colorPath);
        var normalBytes = Encoding.UTF8.GetBytes(normalPath);
        fixed (byte* c = colorBytes, n = normalBytes)
        {
            Texture diffuse = default, normal = default, changed = default;
            TextureResourceHandle dc = default, nm = default;
            dc.Texture = &diffuse;
            nm.Texture = &normal;
            dc.FileName.BufferPtr = c;
            dc.FileName.Length = dc.FileName.Capacity = (ulong)colorBytes.Length;
            nm.FileName.BufferPtr = n;
            nm.FileName.Length = nm.FileName.Capacity = (ulong)normalBytes.Length;
            var entries = stackalloc Material.TextureEntry[2];
            entries[0] = new() { Texture = &nm };
            entries[1] = new() { Texture = &dc };
            Material material = new() { TextureCount = 2, Textures = entries };
            foreach (var different in new[] { AuRaBodyLayout.Gen3, AuRaBodyLayout.Bibo, AuRaBodyLayout.ModdedA })
                if (different != layout) Assert.False(AuRaBodyTextures.TryFind(&material, different, out _, out _, out _));
            Assert.True(AuRaBodyTextures.TryFind(&material, layout, out var ci, out var ni, out var source));
            Assert.Equal(1, ci);
            Assert.Equal(0, ni);
            Assert.Equal(dark, source.IsDark);
            Assert.True(source.UsesBodyMap);
            Assert.Equal(layout, source.Layout);
            var otherPath = LocalPath("other/" + other);
            Assert.Equal(otherPath, AuRaBodyTextures.OtherClan(source, 202, (requested, actor) =>
            {
                Assert.Equal(202, actor);
                var folder = dark ? "b0001" : "b0101";
                Assert.Equal($"chara/human/c1401/obj/body/{folder}/texture/{other}", requested);
                return "|collection|" + otherPath;
            }));
            Assert.Null(AuRaBodyTextures.OtherClan(source, 202, (path, _) => path));
            Assert.Null(AuRaBodyTextures.OtherClan(source, 202, (_, _) => colorPath));
            Assert.Equal(colorPath, source.Path);
            Assert.Equal(normalPath, source.Counterpart);
            Model model = default;
            var binding = new AuRaMaterialDraw.Binding(0, ci, (nint)(&dc), source.BaseTexture, 1, ni, source.NormalTexture);
            Assert.True(AuRaMaterialDraw.Matches(&model, &material, binding));
            nm.Texture = &changed;
            Assert.False(AuRaMaterialDraw.Matches(&model, &material, binding));
            Assert.True(AuRaBodyTextures.TryFind(&material, layout, out _, out _, out var updated));
            Assert.NotEqual(source, updated);
            nm.Texture = null;
            Assert.False(AuRaBodyTextures.TryFind(&material, layout, out _, out _, out _));
            Assert.False(AuRaMaterialDraw.Matches(&model, &material, binding));
            nm.Texture = &normal;
            dc.Texture = &changed;
            Assert.False(AuRaMaterialDraw.Matches(&model, &material, binding));
        }
    }

    [Fact]
    public void StandardUvReplacementRequiresAnExactLocalPairOnTheMaterial()
    {
        const string vanilla = "chara/human/c1401/obj/body/b0001/texture/c1401b0001_base.tex";
        Assert.True(AuRaBase.TryIdentify(vanilla, out var source));
        Assert.False(source.UsesBodyMap);
        Assert.Equal(AuRaBodyLayout.Vanilla, AuRaBodyTextures.GetLayout("mods/mt_c1401b0001_bibopube.mtrl"u8));
        Assert.Equal(AuRaBodyLayout.Vanilla, AuRaBodyTextures.GetLayout("mods/extra_mt_c1401b0001_a.mtrl"u8));
        var diffuse = LocalPath("skin/c1401b0001_base.tex");
        var normal = Path.GetFullPath(@"skin\c1401b0101_norm.tex");
        Assert.True(Find(diffuse, normal));
        Assert.False(Find(vanilla, normal));
        Assert.False(Find(diffuse, "chara/human/c1401/obj/body/b0101/texture/c1401b0101_norm.tex"));
        Assert.False(Find(LocalPath("skin/extra_c1401b0001_base.tex"), normal));
        Assert.False(Find(diffuse, LocalPath("skin/c1401b0001_norm_aura_rean_bibo.tex")));
        Assert.False(Find(diffuse, LocalPath("skin/c1401b0001_b_n_aura_rean_gen3.tex")));

        static bool Find(string colorPath, string normalPath)
        {
            var colorBytes = Encoding.UTF8.GetBytes(colorPath);
            var normalBytes = Encoding.UTF8.GetBytes(normalPath);
            fixed (byte* c = colorBytes, n = normalBytes)
            {
                Texture color = default, normalTexture = default;
                TextureResourceHandle dc = default, nm = default;
                dc.Texture = &color;
                nm.Texture = &normalTexture;
                dc.FileName.BufferPtr = c;
                dc.FileName.Length = dc.FileName.Capacity = (ulong)colorBytes.Length;
                nm.FileName.BufferPtr = n;
                nm.FileName.Length = nm.FileName.Capacity = (ulong)normalBytes.Length;
                var entries = stackalloc Material.TextureEntry[2];
                entries[0] = new() { Texture = &dc };
                entries[1] = new() { Texture = &nm };
                Material material = new() { TextureCount = 2, Textures = entries };
                return AuRaBodyTextures.TryFind(&material, AuRaBodyLayout.ModdedA, out _, out _, out _);
            }
        }
    }
}
