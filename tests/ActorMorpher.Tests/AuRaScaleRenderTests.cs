using System;
using System.Collections.Immutable;
using System.Linq;
using System.Numerics;
using System.Threading.Tasks;
using ActorMorpher.Appearance;
using ActorMorpher.Interop;
using Dalamud.Game.ClientState.Objects.Enums;
using FFXIVClientStructs.FFXIV.Client.Graphics.Kernel;
using FFXIVClientStructs.FFXIV.Client.Graphics.Render;
using FFXIVClientStructs.FFXIV.Client.System.Resource.Handle;
using Xunit;
using static ActorMorpher.Appearance.CustomizeColorOverride;

namespace ActorMorpher.Tests;

public class AuRaScaleRenderTests
{
    [Fact]
    public async Task Gen3FirstTintDefersUntilPreparedAndPromotesOnlyTheMatchingCompleteMap()
    {
        var source = new AuRaBase("diffuse", "normal", false, false)
        {
            Layout = AuRaBodyLayout.Gen3, BaseTexture = 1, NormalTexture = 2, OtherClanPath = "other"
        };
        byte[] diffuse = [145, 145, 145, 255], normal = [140, 0, 0, 255];
        var paired = new AuRaScaleMap(source, 1, 1, diffuse, normal, [25, 25, 25, 255]);
        var unpaired = new AuRaScaleMap(source, 1, 1, diffuse, normal);
        var preparation = new TaskCompletionSource<AuRaScaleMap?>();
        var loads = 0;
        AuRaScaleMap Load(AuRaBase actual)
        {
            Assert.Equal(source, actual);
            ++loads;
            return paired;
        }

        Assert.Null(NativeAuRaScales.AcquireMap(source, source, preparation.Task, Load));
        Assert.Null(NativeAuRaScales.AcquireMap(source, source, preparation.Task, Load));
        preparation.SetResult(paired);
        Assert.Same(preparation.Task, NativeAuRaScales.AcquireMap(source, source, preparation.Task, Load));
        Assert.Equal(0, loads);

        var incomplete = new TaskCompletionSource<AuRaScaleMap?>();
        foreach (var stale in new[] { source with { BaseTexture = 3 }, source with { NormalTexture = 4 },
                                     source with { OtherClanPath = "old" } })
            Assert.Same(paired, await NativeAuRaScales.AcquireMap(source, stale, incomplete.Task, Load)!);
        Assert.Equal(3, loads);
        // Leaving the panel or clearing the tint must not schedule work on completion.
        Assert.Null(NativeAuRaScales.AcquireMap(source, source, incomplete.Task, Load));
        incomplete.SetResult(unpaired);
        Assert.Equal(3, loads);
        Assert.Same(paired, await NativeAuRaScales.AcquireMap(source, source, incomplete.Task, Load)!);
        Assert.Same(paired, await NativeAuRaScales.AcquireMap(source, source, Task.FromResult<AuRaScaleMap?>(null), Load)!);
        Assert.Equal(5, loads);
    }

    [Fact]
    public void WholeBodyColorsIgnoreLegacyTailOverridesAndAllowBlackHighlights()
    {
        var body = new CustomizeColorOverride(Scales, 1, 0, 0);
        var legacy = new CustomizeColorOverride(LegacyTailScales, 0, 0, 1);
        var highlight = new CustomizeColorOverride(ScaleHighlight, 0, 0, 0);
        Assert.Equal(new AuRaColors(Vector3.UnitX, null), AuRaColors.From([body, legacy]));
        Assert.Equal(new AuRaColors(Vector3.UnitX, Vector3.Zero), AuRaColors.From([body, highlight, legacy]));
        Assert.Equal(new AuRaColors(null, Vector3.Zero), AuRaColors.From([highlight]));
        Assert.Equal(default, AuRaColors.From([new(8, 0, 1, 0), legacy]));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void BothClansUseTheSameSmoothHighlightOnRaisedTailScales(bool dark)
    {
        byte[] shades = [40, 60, 100, 115, 128];
        var light = shades.SelectMany(s => new byte[] { (byte)(s + 30), (byte)(s + 30), (byte)(s + 30), 71 }).ToArray();
        var deep = shades.SelectMany(s => new byte[] { (byte)(s - 30), (byte)(s - 30), (byte)(s - 30), 71 }).ToArray();
        var current = dark ? deep : light;
        var map = new AuRaScaleMap(new("", "", dark, true), shades.Length, 1, current, dark ? light : deep);
        var red = map.Tint(Vector3.UnitX).ToArray();
        var mixed = map.Tint(Vector3.UnitX, Vector3.UnitZ);
        Assert.Equal(red[..12], mixed[..12]);
        Assert.Equal(new byte[] { 128, 0, 127, 71, 255, 0, 0, 71 }, mixed[12..]);
        Assert.Equal(red, map.Tint(Vector3.UnitX));
        var accent = map.Tint(null, Vector3.Zero);
        Assert.Equal(current[..12], accent[..12]);
        Assert.Equal(new byte[] { 0, 0, 0, 71 }, accent[16..]);
    }

    [Fact]
    public void HighlightOnlyRestoresOriginalBodyColorsAndRespectsEdgesSkinAndAlpha()
    {
        byte[] shades = [200, 40, 60, 80, 92, 128, 220];
        byte[] blue = [182, 113, 130, 140, 160, 174, 200];
        var diffuse = shades.SelectMany(s => new byte[] { (byte)(s - 3), s, (byte)(s + 3), 97 }).ToArray();
        var normal = blue.SelectMany(b => new byte[] { b, 0, 0, 255 }).ToArray();
        var source = new AuRaBase("body", "normal", false, false) { Layout = AuRaBodyLayout.ModdedA };
        var map = new AuRaScaleMap(source, blue.Length, 1, diffuse, normal);
        var red = map.Tint(Vector3.UnitX).ToArray();
        var black = map.Tint(null, Vector3.Zero).ToArray();
        Assert.InRange(black[1], (byte)99, (byte)100);
        Assert.Equal(diffuse[4..16], black[4..16]);
        Assert.Equal(new byte[] { 0, 0, 0, 97 }, black[20..24]);
        Assert.Equal(diffuse[24..], black[24..]);
        Assert.Equal(new byte[] { 255, 0, 0, 97 }, map.Tint(Vector3.UnitX, Vector3.UnitZ)[20..24]);
        Assert.Equal(black, map.Tint(null, Vector3.Zero));
        Assert.Equal(red, map.Tint(Vector3.UnitX));
        Assert.Equal(diffuse, map.Tint(null));
    }

    [Theory]
    [InlineData("chara/human/c1301/obj/face/f0104/texture/c1301f0104_fac_base.tex", true, false)]
    [InlineData("chara/human/c1401/obj/body/b0001/texture/c1401b0001_base.tex", false, false)]
    [InlineData("chara/human/c1401/obj/tail/t0101/texture/c1401t0101_etc_base.tex", true, true)]
    public void ResolveActualBasePairAndRejectOtherMaterials(string file, bool dark, bool tail)
    {
        Assert.True(AuRaBase.TryIdentify(file, out var source));
        Assert.Equal(dark, source.IsDark);
        Assert.Equal(tail, source.IsTail);
        Assert.True(AuRaBase.TryIdentify(source.Counterpart, out var pair));
        Assert.Equal(!dark, pair.IsDark);
        Assert.Equal(file, pair.Counterpart);
        Assert.False(AuRaBase.TryIdentify(file.Replace("_base", "_norm"), out _));
        Assert.False(AuRaBase.TryIdentify(file.Replace("c1301", "c0101").Replace("c1401", "c0201"), out _));
        Assert.False(AuRaBase.TryIdentify("mod/" + file, out _));
    }

    [Fact]
    public void RecolorPreservesSkinAlphaReliefAndDoesNotCompoundOrEditEitherSource()
    {
        byte[] light = [121, 135, 156, 225, 129, 131, 130, 99, 99, 100, 101, 175];
        // First pixel reproduces the largest summed difference in the lip region.
        byte[] dark = [109, 123, 145, 225, 29, 30, 31, 99, 18, 19, 20, 175];
        var first = light.ToArray();
        var second = dark.ToArray();
        var map = new AuRaScaleMap(new("", "", false, false), 3, 1, light, dark);
        var xe = new AuRaScaleMap(new("", "", true, false), 3, 1, dark, light);
        var red = map.Tint(Vector3.UnitX).ToArray();
        Assert.Equal(light[..4], red[..4]);
        Assert.Equal(dark[..4], xe.Tint(Vector3.UnitX)[..4]);
        Assert.Equal(red[4..], xe.Tint(Vector3.UnitX)[4..]);
        Assert.Equal(0, red[4]);
        Assert.Equal(255, red[6]);
        Assert.True(red[6] > red[10]);
        Assert.Equal(light[7], red[7]);
        Assert.Equal(light[11], red[11]);
        Assert.Equal(255, map.Tint(Vector3.UnitZ)[4]);
        Assert.Equal(red, map.Tint(Vector3.UnitX));
        Assert.Equal(first, light);
        Assert.Equal(second, dark);
    }

    [Fact]
    public void SingleBodyMapUsesNormalBlueForCoreAndSoftEdgesWithoutChangingSkinOrAlpha()
    {
        byte[] blue = [112, 113, 174, 175, 182, 189, 190, 255];
        var normal = blue.SelectMany(b => new byte[] { b, 130, 147, 255 }).ToArray();
        var diffuse = blue.SelectMany(b => new byte[] { 145, 140, 150, b }).ToArray();
        var first = diffuse.ToArray();
        var second = normal.ToArray();
        var source = new AuRaBase("body", "normal", false, false) { Layout = AuRaBodyLayout.Gen3 };
        var map = new AuRaScaleMap(source, blue.Length, 1, diffuse, normal);
        var red = map.Tint(Vector3.UnitX).ToArray();
        Assert.Equal(first[..4], red[..4]);
        Assert.Equal(first[24..], red[24..]);
        Assert.Equal(new byte[] { 0, 0, 255, 113, 0, 0, 255, 174 }, red[4..12]);
        Assert.True(0 < red[12] && red[12] < red[16] && red[16] < red[20] && red[20] < first[20]);
        Assert.InRange(red[16], (byte)71, (byte)73);
        Assert.Equal(blue, red.Where((_, i) => i % 4 == 3));
        Assert.Equal(255, map.Tint(Vector3.UnitZ)[4]);
        Assert.Equal(red, map.Tint(Vector3.UnitX));
        Assert.Equal(first, diffuse);
        Assert.Equal(second, normal);
        var incomplete = new AuRaScaleMap(source, blue.Length, 1, diffuse, normal, new byte[4]);
        Assert.False(incomplete.UsesComparison);
        Assert.Equal(red, incomplete.Tint(Vector3.UnitX));
    }

    [Theory]
    [InlineData(false, 145, 29)]
    [InlineData(true, 26, 5)]
    public void SingleBodyMapNormalizesEachClanFromItsOwnScaleCoreAndKeepsRelief(bool dark, int mean, int variation)
    {
        byte[] normal = [113, 0, 0, 255, 140, 0, 0, 255, 174, 0, 0, 255, 190, 0, 0, 255];
        var diffuse = new[] { mean - variation, mean, mean + variation, 254 }
            .SelectMany(v => new byte[] { (byte)v, (byte)v, (byte)v, 255 }).ToArray();
        var source = new AuRaBase("body", "normal", dark, false) { Layout = AuRaBodyLayout.Gen3 };
        var result = new AuRaScaleMap(source, 4, 1, diffuse, normal).Tint(new(.5f, 0, 0));
        Assert.Equal(128, result[6]);
        Assert.True(result[2] < result[6] && result[6] < result[10]);
        Assert.Equal(diffuse[12..], result[12..]);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void PairedBodyMapsFollowThinDiagonalTipsAndShareReliefAcrossClans(bool bibo)
    {
        const int side = 33;
        var light = Enumerable.Range(0, side * side).SelectMany(_ => new byte[] { 100, 100, 100, 71 }).ToArray();
        var dark = light.ToArray();
        var normal = Enumerable.Repeat((byte)230, light.Length).ToArray();
        normal[0] = 113; // This core texel has no clan difference.
        for (var i = 1; i < side; ++i)
        {
            var offset = 4 * i * (side + 1);
            light.AsSpan(offset, 3).Fill(140);
            dark.AsSpan(offset, 3).Fill(60);
        }
        light.AsSpan(light.Length - 4, 3).Fill(160);
        dark.AsSpan(dark.Length - 4, 3).Fill(90);
        // This isolated difference must not connect across the row boundary.
        var isolated = 4 * (side - 1);
        dark.AsSpan(isolated, 3).Fill(10);
        var source = new AuRaBase("raen", "normal", false, false)
            { Layout = bibo ? AuRaBodyLayout.Bibo : AuRaBodyLayout.Gen3, OtherClanPath = "xaela" };
        var reverse = source with { IsDark = true, Path = "xaela", OtherClanPath = "raen" };
        var color = new Vector3(.5f, 0, 0);
        var raen = new AuRaScaleMap(source, side, side, light, normal, dark).Tint(color);
        var xaela = new AuRaScaleMap(reverse, side, side, dark, normal, light).Tint(color);
        Assert.Equal(new byte[] { 0, 0, 128, 71 }, raen[..4]);
        Assert.Equal(new byte[] { 0, 0, 159, 71 }, raen[^4..]);
        Assert.Equal(raen[^4..], xaela[^4..]);
        Assert.Equal(light[4..(4 * side)], raen[4..(4 * side)]);
        Assert.Equal(dark[4..(4 * side)], xaela[4..(4 * side)]);
    }

    [Fact]
    public void PairedBodyMapsPreserveNormalEdgesWithoutUsingThemAsSeeds()
    {
        byte[] blue = [174, 189, 175, 182, 200];
        var normal = blue.SelectMany(b => new byte[] { b, 0, 0, 255 }).ToArray();
        var light = Enumerable.Repeat((byte)180, normal.Length).ToArray();
        var dark = new byte[] { 180, 100, 150, 180, 100 }.SelectMany(b => new byte[] { b, b, b, 180 }).ToArray();
        var source = new AuRaBase("raen", "normal", false, false) { Layout = AuRaBodyLayout.ModdedA };
        var single = new AuRaScaleMap(source, blue.Length, 1, light, normal).Tint(Vector3.Zero);
        var paired = new AuRaScaleMap(source, blue.Length, 1, light, normal, dark).Tint(Vector3.Zero);
        Assert.Equal(0, paired[4]); // Strong connected difference overrides the faint normal edge.
        Assert.Equal(single[8..16], paired[8..16]); // Weak and absent differences retain normal coverage.
        Assert.Equal(light[16..], paired[16..]); // The normal-only edge does not connect the last pixel.
    }

    [Fact]
    public void PairedBodyMapsBlendConnectedEdgesAndStopAtSkin()
    {
        byte[] difference = [0, 30, 43, 55, 56, 29, 80];
        var light = difference.SelectMany(_ => new byte[] { 180, 180, 180, 98 }).ToArray();
        var dark = difference.SelectMany(d => new byte[] { (byte)(180 - d), (byte)(180 - d), (byte)(180 - d), 98 }).ToArray();
        var normal = Enumerable.Repeat((byte)200, light.Length).ToArray();
        normal[0] = 174;
        var source = new AuRaBase("raen", "normal", false, false) { Layout = AuRaBodyLayout.Gen3 };
        var map = new AuRaScaleMap(source, difference.Length, 1, light, normal, dark);
        Assert.True(map.UsesComparison);
        var red = map.Tint(Vector3.UnitX);
        Assert.True(180 > red[4] && red[4] > red[8] && red[8] > red[12] && red[12] > 0);
        Assert.Equal(0, red[16]);
        Assert.Equal(light[20..], red[20..]);
        Assert.Equal(light.Where((_, i) => i % 4 == 3), red.Where((_, i) => i % 4 == 3));
    }

    [Fact]
    public void ClearingHighlightUsesOnlyTheScalePathEvenWithUnrelatedRgbAndEquipment()
    {
        var current = AppearanceData.Create(0, ModelCategory.Human, 0, AppearanceCompleteness.Complete,
            Enumerable.Repeat((byte)6, 26), Enumerable.Repeat(123UL, 10)) with
        {
            CustomizeColors = [new(8, 0, 0, 1), new(Scales, 1, 0, 0), new(ScaleHighlight, 0, 1, 0)]
        };
        var request = new CustomizeLiveRequest(Guid.NewGuid(), new(1, 1, 1, 0, ObjectKind.Pc, 30),
            new(1, 1, 1, false, 30), current.Customize, [], new byte[26].ToImmutableArray(), 1u << ScaleHighlight);
        var result = request.CreateAppearance(current);
        Assert.True(request.ChangesOnlyScales);
        Assert.True(request.CanApplyColorsDirectly(current, result));
        Assert.Equal(current.Equipment, result.Equipment);
        Assert.Equal(current.CustomizeColors.Take(2), result.CustomizeColors);
        Assert.False((request with { ColorMask = (1u << ScaleHighlight) | (1u << 8) }).ChangesOnlyScales);
    }

    [Fact]
    public void SmallClanDifferencesAreBlendedAtScaleEdgesButNotAroundTheEyes()
    {
        byte[] light = [110, 110, 110, 255, 84, 84, 84, 255, 84, 84, 84, 255];
        byte[] dark = [30, 30, 30, 255, 30, 30, 30, 255, 30, 30, 30, 255];
        var map = new AuRaScaleMap(new("", "", false, false), 3, 1, light, dark);
        var output = map.Tint(Vector3.UnitX);
        Assert.Equal(0, output[0]);
        Assert.InRange(output[4], 1, 83);
        Assert.Equal(light[8..], output[8..]);
    }

    [Fact]
    public void DarkHornGroovesFollowTheBodyColorWithoutTintingSkinOrOptionalOrnaments()
    {
        Assert.True(AuRaBase.TryIdentify("chara/human/c1301/obj/face/f0003/texture/c1301f0003_fac_base.tex", out var face));
        byte[] light = [30, 30, 30, 255, 30, 30, 30, 255];
        var map = new AuRaScaleMap(face, 2, 1, light, light);
        var output = map.Tint(Vector3.UnitX);
        Assert.Equal(light[..4], output[..4]);
        Assert.Equal(0, output[4]);
        Assert.True(output[6] > 0);
        Assert.True(AuRaBase.IsFaceOrHorn("/mt_c1301f0003_fac_c.mtrl"u8));
        Assert.False(AuRaBase.IsFaceOrHorn("/mt_c1301f0003_fac_b.mtrl"u8));
        Assert.False(AuRaBase.IsFaceOrHorn("/mt_c1401f0104_fac_b.mtrl"u8));
        Assert.True(AuRaBase.IsFaceOrHorn("/mt_c1401f0103_fac_b.mtrl"u8));
    }

    [Fact]
    public void MissingTextureIsRelevantOnlyForTheRequestedScaleMaterials()
    {
        var body = new AuRaColors(Vector3.UnitX, null);
        var accent = new AuRaColors(null, Vector3.Zero);
        Assert.True(NativeAuRaScales.ExpectsTint("chara/human/c1401/obj/face/f0102/material/mt_c1401f0102_fac_b.mtrl"u8, body));
        Assert.False(NativeAuRaScales.ExpectsTint("chara/human/c1401/obj/face/f0102/material/mt_c1401f0102_iri_a.mtrl"u8, body));
        Assert.True(NativeAuRaScales.ExpectsTint("chara/human/c1401/obj/tail/t0002/material/v0001/mt_c1401t0002_a.mtrl"u8, body));
        Assert.True(NativeAuRaScales.ExpectsTint("chara/human/c1401/obj/tail/t0002/material/v0001/mt_c1401t0002_a.mtrl"u8, accent));
        Assert.True(NativeAuRaScales.ExpectsTint("chara/human/c1301/obj/body/b0001/material/v0001/mt_c1301b0001_a.mtrl"u8, accent));
        Assert.True(NativeAuRaScales.ExpectsTint("chara/human/c1401/obj/face/f0102/material/mt_c1401f0102_fac_b.mtrl"u8, accent));
        Assert.False(NativeAuRaScales.ExpectsTint("chara/human/c1401/obj/tail/t0002/material/v0001/mt_c1401t0002_a.mtrl"u8, default));
    }

    [Fact]
    public unsafe void DrawCopiesOnlyTheTargetEntryAndRetainsTheOriginalForAnotherModel()
    {
        Texture source = default, replacement = default;
        TextureResourceHandle handle = default;
        handle.Texture = &source;
        var entries = stackalloc Material.TextureEntry[2];
        entries[0] = new() { Texture = &handle, Id = 2 };
        entries[1] = new() { Texture = &handle, Id = 8 };
        var shared = new Material { TextureCount = 2, Textures = entries };
        Model model = default, other = default;
        ModelRenderer.Callback callback = default;
        model.RenderMaterialCallback = &callback;
        var binding = new AuRaMaterialDraw.Binding((nint)(&callback), 1, (nint)(&handle), (nint)(&source), (nint)(&replacement));
        Assert.NotEqual(new AuRaMaterialDraw.Key((nint)(&model), (nint)(&shared)),
            new AuRaMaterialDraw.Key((nint)(&other), (nint)(&shared)));
        Assert.True(AuRaMaterialDraw.Matches(&model, &shared, binding));
        Assert.False(AuRaMaterialDraw.Matches(&other, &shared, binding));
        var privateEntries = stackalloc Material.TextureEntry[2];
        var copy = shared;
        var privateHandle = handle;
        AuRaMaterialDraw.Substitute(&copy, privateEntries, &privateHandle, 1, &replacement);
        Assert.True(copy.Textures[0].Texture == &handle);
        Assert.Equal(8u, copy.Textures[1].Id);
        Assert.True(copy.Textures[1].Texture->Texture == &replacement);
        Assert.True(shared.Textures[1].Texture == &handle && handle.Texture == &source);
        handle.Texture = null;
        Assert.False(AuRaMaterialDraw.Matches(&model, &shared, binding));
    }
}
