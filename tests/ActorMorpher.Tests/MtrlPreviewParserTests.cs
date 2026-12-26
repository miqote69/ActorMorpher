using ActorMorpher.Preview;
using System;
using System.Buffers.Binary;
using System.IO;
using System.Numerics;
using System.Text;
using System.Threading;
using TerraFX.Interop.DirectX;
using Xunit;

namespace ActorMorpher.Tests;

public sealed class MtrlPreviewParserTests
{
    [Fact]
    public void ParsesTextureSamplersAndLegacyDiffuseRows()
    {
        var parsed = new MtrlPreviewParser().Parse(CreateMaterial());

        Assert.Equal("character.shpk", parsed.ShaderPackage);
        Assert.Equal("diffuse.tex", parsed.FindTexture(0x115306BE));
        Assert.Equal("index_id.tex", parsed.FindTexture(1449103320));
        Assert.Equal(16, parsed.DiffuseRows.Count);
        Assert.Equal(1.0f, parsed.DiffuseRows[0].X);
        Assert.Equal(1.0f, parsed.DiffuseRows[1].Y);
        Assert.True(parsed.TryGetConstantVector3(0x2C2A34DD, out var diffuseColor));
        Assert.Equal(new System.Numerics.Vector3(0.2415f, 0.2595833f, 0.35f), diffuseColor);
        Assert.Equal(1u, parsed.ShaderFlags);
        Assert.False(parsed.ShowBackfaces);
    }

    [Fact]
    public void RejectsTruncatedDataSet()
    {
        var data = CreateMaterial();
        Array.Resize(ref data, 100);

        Assert.Throws<EndOfStreamException>(() => new MtrlPreviewParser().Parse(data));
    }

    [Fact]
    public void ResolvesHairMaskFromSamplerMaskAndLegacySTextureSuffix()
    {
        var material = new MtrlPreviewData(
            1,
            "hair.shpk",
            ["gaia_s.tex"],
            [new MtrlPreviewSampler(0x8A4E82B6, "gaia_s.tex")],
            [],
            false,
            [],
            []);

        Assert.Equal("gaia_s.tex", material.FindTexture(0x8A4E82B6, "_m.tex", "_mask.tex", "_s.tex"));
    }

    [Fact]
    public void SamplerBindingsTakePriorityOverSuffixesAndPermitExplicitSharing()
    {
        var material = new MtrlPreviewParser().Parse(CreateMaterial()) with
        {
            TexturePaths = ["catchlight_d.tex", "actual_d.tex", "wrinkle_mask.tex"],
            Samplers = [new(0xFEA0F3D2, "catchlight_d.tex"), new(0xB3F13975, "wrinkle_mask.tex")],
        };
        Assert.Equal("actual_d.tex", material.FindTexture(0x115306BE, "_d.tex"));
        Assert.Null(material.FindTexture(0x8A4E82B6, "_mask.tex"));
        var shared = material with { Samplers = [new(0x8A4E82B6, "shared.tex"), new(0x115306BE, "shared.tex")] };
        Assert.Equal("shared.tex", shared.FindTexture(0x115306BE, "_d.tex"));
        Assert.Equal("shared.tex", shared.FindTexture(0x8A4E82B6, "_mask.tex"));
    }

    [Theory]
    [InlineData(0x71ADA939, true)]
    [InlineData(0x337C6BC4, false)]
    public void FlowUsesOnlyTheCorrespondingShaderKey(uint value, bool enabled)
    {
        var material = new MtrlPreviewParser().Parse(CreateMaterial(0x40D1481E, value));
        Assert.Equal(enabled, material.UsesFlow);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void IrisWithoutDiffuseKeepsAvailableMapsAndShaderConstants(bool hasNormal)
    {
        var material = new MtrlPreviewParser().Parse(CreateMaterial()) with
        {
            Constants = [new(0x29253809, [0.25f]), new(0x38A64362, [1, 0.5f, 0])],
        };
        var texture = PreviewTexture.FromBgra(1, 1, [0, 0, 0, 255]);
        var iris = ModelPreviewTextureSource.Iris(material, ModelPreviewTextureContext.Default, null,
            hasNormal ? texture : null, texture, 0, new PreviewTextureArrays());
        Assert.Equal(PreviewMaterialKind.Iris, iris.Kind);
        Assert.Null(iris.Diffuse);
        Assert.Same(texture, iris.Mask);
        Assert.Equal(hasNormal, iris.Normal is not null);
        Assert.Equal(0.25f, iris.Iris!.OptionBlend);
        Assert.Equal(new Vector3(1, 0.25f, 0), iris.Iris.Emissive);
    }

    [Fact]
    public void DemihumanHairUsesMaterialDiffuseColorForMainAndHighlight()
    {
        var material = new MtrlPreviewData(
            1,
            "hair.shpk",
            [],
            [],
            [new MtrlPreviewConstant(0x2C2A34DD, [0.2415f, 0.2595833f, 0.35f])],
            false,
            [],
            []);
        var context = ModelPreviewTextureContext.Default with { UseMaterialHairColor = true };

        var resolved = context.ForHairMaterial(material);

        var expected = new System.Numerics.Vector4(0.2415f, 0.2595833f, 0.35f, 1.0f);
        Assert.Equal(expected, resolved.HairColor);
        Assert.Equal(expected, resolved.HairHighlightColor);
    }

    [Fact]
    public void ParsesDawntrailDyeRowsAndAppliesStainingTemplateDiffuseColor()
    {
        var material = new MtrlPreviewParser().Parse(CreateDawntrailMaterial());
        var stm = new StmPreviewFile(CreateStm(1007, 0.04f, 0.36f, 0.09f));

        var dyed = ModelPreviewStainSource.Apply(material, new ModelPreviewStains(51, 0), stm);

        Assert.True(material.IsDawntrail);
        Assert.Equal(new MtrlPreviewDyeRow(7, 0, true), material.DyeRows[0]);
        Assert.Equal(0.04f, dyed.DiffuseRows[0].X, 3);
        Assert.Equal(0.36f, dyed.DiffuseRows[0].Y, 3);
        Assert.Equal(0.09f, dyed.DiffuseRows[0].Z, 3);

        var texture = PreviewTexture.FromBgra(1, 1, [1, 2, 3, 255]);
        var payload = ModelPreviewTextureSource.Character(dyed,
            null, texture, texture, () => texture, default);
        Assert.Same(dyed.DiffuseRows, payload.Rows);
        Assert.Equal(EquipmentShader.Legacy, payload.Equipment!.Shader);
    }

    [Theory]
    [InlineData("characterlegacy.shpk", false)]
    [InlineData("characterlegacy.shpk", true)]
    [InlineData("character.shpk", false)]
    [InlineData("characterglass.shpk", false)]
    [InlineData("characterinc.shpk", true)]
    [InlineData("characterscroll.shpk", false)]
    [InlineData("charactertransparency.shpk", true)]
    [InlineData("characterstockings.shpk", false)]
    public void EquipmentUsesShaderKeysAndFullColorRowsWithoutADyeTable(string shader, bool compatibility)
    {
        var material = new MtrlPreviewParser().Parse(CreateEquipmentMaterial(shader, compatibility));
        var mask = PreviewTexture.FromBgra(1, 1, [20, 40, 60, 255]);
        var index = PreviewTexture.FromBgra(1, 1, [0, 128, 255, 255]);
        var payload = ModelPreviewTextureSource.Character(material,
            compatibility ? mask : null, null, index, () => mask, default);
        Assert.False(material.IsDawntrail);
        Assert.Same(index, payload.Index);
        Assert.Same(mask, payload.Mask);
        var surface = Assert.IsType<EquipmentSurface>(payload.Equipment);
        Assert.Equal(shader != "characterlegacy.shpk" ? EquipmentShader.Modern
            : compatibility ? EquipmentShader.LegacyCompatibility : EquipmentShader.Legacy, surface.Shader);
        Assert.Equal(shader == "characterlegacy.shpk", surface.VertexMask);
        Assert.Equal(shader == "characterscroll.shpk" ? Vector4.One : (Vector4?)null, surface.ScrollScales);
        Assert.Equal(32, surface.Rows.Length);
        Assert.Equal(new Vector3(1.5f, 0.25f, 0.5f), payload.Rows![31]);
        Assert.Equal(new EquipmentRow(new Vector3(0.75f, 1.25f, 0.125f), 2, 15, 0.5f, 0.875f)
            { Tile = new(4, 0.5f, 3, -0.25f), Matrix = new(2, 1, -1, 2), Scroll = new(0.5f, 1, 2, 3) }, surface.Rows[31]);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void StaticScrollKeepsBothUvScalesAndSeparateCatchlight(bool hasMask)
    {
        var material = new MtrlPreviewParser().Parse(CreateEquipmentMaterial("characterscroll.shpk", false)) with
        {
            Constants = [new(0x43345395, [2]), new(0x4172EDCC, [3]), new(0xDA3D022F, [4]), new(0xD87BBC76, [5])],
        };
        var texture = PreviewTexture.FromBgra(1, 1, [1, 2, 3, 255]);
        var payload = ModelPreviewTextureSource.Character(material, null, null, texture, () => hasMask ? texture : null, default,
            catchlight: texture);
        Assert.Equal(new Vector4(2, 3, 4, 5), payload.Equipment!.ScrollScales);
        Assert.Equal(hasMask ? EquipmentShader.Modern : EquipmentShader.UnmaskedScroll, payload.Equipment.Shader);
        Assert.Same(material.DiffuseRows, payload.Rows);
        Assert.Same(material.EquipmentRows, payload.Equipment.Rows);
        Assert.Same(texture, payload.Index);
        Assert.Equal(hasMask, payload.Mask is not null);
        Assert.Null(payload.Diffuse);
        Assert.Same(texture, payload.Catchlight);
    }

    [Fact]
    public void LegacyMaskAndNormalSurviveMissingIndexAndSixteenRowTable()
    {
        var material = new MtrlPreviewParser().Parse(CreateLegacyDyeMaterial());
        var texture = PreviewTexture.FromBgra(1, 1, [1, 2, 3, 255]);
        var payload = ModelPreviewTextureSource.Character(material, texture, texture, null, () => texture, default);
        Assert.Equal(16, payload.Equipment!.Rows.Length);
        Assert.Same(texture, payload.Mask);
        Assert.Same(texture, payload.Normal);
        Assert.Null(payload.Index);
    }

    [Fact]
    public void EquipmentMaskFailureKeepsExistingColorsAndCancellation()
    {
        var parser = new MtrlPreviewParser();
        var material = parser.Parse(CreateEquipmentMaterial("character.shpk", false));
        var texture = PreviewTexture.FromBgra(1, 1, [1, 2, 3, 255]);
        var calls = 0;
        PreviewTexture Read() { calls++; throw new InvalidDataException(); }
        var payload = ModelPreviewTextureSource.Character(material, null, texture, texture, Read, default);
        Assert.Same(material.DiffuseRows, payload.Rows);
        Assert.Same(texture, payload.Normal);
        Assert.Null(payload.Mask);
        Assert.Null(payload.Equipment);
        Assert.Throws<OperationCanceledException>(() =>
            ModelPreviewTextureSource.Character(material, null, null, texture, Read, new CancellationToken(true)));
        Assert.Equal(1, calls);
    }

    [Fact]
    public void InfersLegacyDyeTableFromLegacyDataSetSize()
    {
        var material = new MtrlPreviewParser().Parse(CreateLegacyDyeMaterial());
        var stm = new StmPreviewFile(CreateLegacyStm(7, 0.25f, 0.5f, 0.75f));

        var dyed = ModelPreviewStainSource.Apply(material, new ModelPreviewStains(12, 0), stm);

        Assert.False(material.IsDawntrail);
        Assert.Equal(new MtrlPreviewDyeRow(7, 0, true), material.DyeRows[0]);
        Assert.Equal(0.25f, dyed.DiffuseRows[0].X, 3);
        Assert.Equal(0.5f, dyed.DiffuseRows[0].Y, 3);
        Assert.Equal(0.75f, dyed.DiffuseRows[0].Z, 3);
    }

    [Fact]
    public void FaceTattooKeepsFeatureTintAndSeparateMaterialMultiplier()
    {
        const string face = "chara/human/c0101/obj/face/f0001/material/mt_c0101f0001_etc_b.mtrl";
        var material = new MtrlPreviewParser().Parse(CreateMaterial()) with { ShaderPackage = "charactertattoo.shpk" };
        var normal = PreviewTexture.FromBgra(1, 1, [0, 0, 0, 255]);
        var context = ModelPreviewTextureContext.Default with { FacialFeatureColor = Vector4.One };
        var detail = context.Tattoo(material, face, normal);
        Assert.True(detail.IsFaceDetail);
        Assert.Equal(context.FacialFeatureColor, detail.Tint);
        Assert.Equal(new Vector4(0.2415f, 0.2595833f, 0.35f, 1), detail.Highlight);
        Assert.Equal(Vector4.One, context.Tattoo(material with { Constants = [] }, face, normal).Highlight);
        var body = context.Tattoo(material, "chara/human/obj/body/mt_etc_b.mtrl", normal);
        Assert.False(body.IsFaceDetail);
        Assert.Equal(context.FacialFeatureColor, body.Tint);
        Assert.Equal(Vector4.Zero, body.Highlight);
    }

    [Fact]
    public void FaceHairKeySelectsFeatureColorWithoutChangingHeadHairOrMaterialOverrides()
    {
        var face = "chara/human/c0101/obj/face/f0001/material/mt_c0101f0001_etc_a.mtrl";
        var keyed = new MtrlPreviewParser().Parse(CreateMaterial(0x24826489, 0x6E5B8F10)) with { ShaderPackage = "hair.shpk" };
        var context = ModelPreviewTextureContext.Default;
        var colors = context.ForHairMaterial(keyed, face);
        var texture = PreviewTexture.FromBgra(1, 1, [0, 0, 0, 255]);
        var detail = context.Hair(keyed, face, texture, texture);
        Assert.True(detail.IsFaceDetail);
        Assert.Null(detail.HeadHair);
        Assert.Equal(colors.HairColor, detail.Tint);
        Assert.Equal(colors.HairHighlightColor, detail.Highlight);
        Assert.True(context.Hair(keyed with { UsesFacialFeatureColor = false }, face, texture, texture).IsFaceDetail);
        var hair = context.Hair(keyed with
        {
            Constants = [new(0x2C2A34DD, [1.4f, 1.2f, 1]), new(0xB5545FBB, [0.5f]), new(0x39551220, [0.75f]),
                new(0xAD94E254, [0.2f]), new(0x29AC0223, [0.75f])],
        }, "chara/human/obj/hair/mt_hir_a.mtrl", texture, texture);
        Assert.False(hair.IsFaceDetail);
        Assert.Equal(new HeadHairSurface(new(1.4f, 1.2f, 1), 0.5f, 0.75f, 0.2f, 0.75f), hair.HeadHair);
        Assert.Equal(context.HairColor, colors.HairColor);
        Assert.Equal(context.FacialFeatureColor, colors.HairHighlightColor);
        Assert.Equal(context, context.ForHairMaterial(keyed, "chara/human/obj/hair/mt_hir_a.mtrl"));
        Assert.Equal(context, context.ForHairMaterial(new MtrlPreviewParser().Parse(CreateMaterial()), face));
        var fixedColors = (context with { UseMaterialHairColor = true }).ForHairMaterial(keyed, face);
        Assert.Equal(fixedColors.HairColor, fixedColors.HairHighlightColor);
    }

    [Theory]
    [InlineData(0x6120, DXGI_FORMAT.DXGI_FORMAT_BC4_UNORM, 8)]
    [InlineData(0x3420, DXGI_FORMAT.DXGI_FORMAT_BC1_UNORM, 8)]
    [InlineData(0x1450, DXGI_FORMAT.DXGI_FORMAT_B8G8R8A8_UNORM, 16)]
    public void FacePaintUsesRawRedChannelTextureAndPreservesMipOffsets(ushort format, DXGI_FORMAT expected, int pitch)
    {
        var tex = new byte[168];
        BinaryPrimitives.WriteUInt16LittleEndian(tex.AsSpan(4), format);
        tex[8] = tex[10] = 4;
        tex[12] = 1;
        tex[14] = 2;
        tex[28] = 80;
        tex[32] = 152;
        var material = new MtrlPreviewParser().Parse(CreateMaterial());
        var skin = PreviewTexture.FromBgra(1, 1, [1, 2, 3, 255]);
        var context = ModelPreviewTextureContext.Default with { FacePaint = 0x80 | 54, LipColor = Vector4.One };
        string? path = null;
        var face = ModelPreviewTextureSource.Skin("chara/human/obj/face/mt_fac_a.mtrl", material, context, skin, skin,
            p => { path = p; return tex; }, default);
        Assert.Equal("chara/common/texture/decal_face/_decal_54.tex", path);
        Assert.Equal(expected, face.Mask!.Format);
        Assert.Equal(new PreviewMip(80, (uint)pitch), face.Mask.Mips[0]);
        Assert.Equal(new PreviewMip(152, 8), face.Mask.Mips[1]);
        Assert.True(face.FlipPaint);
        Assert.Equal(context.FacePaintColor, face.Paint);
        Assert.Equal(context.LipColor, face.Lip);
    }

    [Theory]
    [InlineData(0x380CAED0u, 0xF5673524u, true)]
    [InlineData(0x380CAED0u, 1u, false)]
    [InlineData(0xB616DC5Au, 0x600EF9DFu, false)]
    public void LipMaskRespectsPartKeysAndBrokenDecalKeepsFace(uint key, uint value, bool lip)
    {
        var material = new MtrlPreviewParser().Parse(CreateMaterial(key, value));
        var skin = PreviewTexture.FromBgra(1, 1, [1, 2, 3, 255]);
        var context = ModelPreviewTextureContext.Default with { FacePaint = 54, LipColor = Vector4.One };
        const string path = "chara/human/obj/face/mt_fac_a.mtrl";
        var face = ModelPreviewTextureSource.Skin(path, material, context, skin, skin, _ => [1], default);
        Assert.Same(skin, face.Diffuse);
        Assert.Equal(lip ? Vector4.One : Vector4.Zero, face.Lip);
        Assert.Equal(Vector4.Zero, face.Paint);
        Assert.Null(face.Mask);
    }

    [Fact]
    public void FaceSkinUsesOnlyExactSurfaceMaskAndPreservesMissingMaskAndCancellation()
    {
        const string path = "chara/human/obj/face/mt_fac_a.mtrl";
        var material = new MtrlPreviewParser().Parse(CreateMaterial()) with
        {
            TexturePaths = ["wrinkles_mask.tex", "skin.tex"],
            Samplers = [new(0x8A4E82B6, "skin.tex")],
        };
        var skin = PreviewTexture.FromBgra(1, 1, [1, 2, 3, 255]);
        var context = ModelPreviewTextureContext.Default with { LipColor = Vector4.One };
        var surface = ModelPreviewTextureSource.Skin(path, material, context, skin, skin, _ => null, default,
            name => name == "skin.tex" ? skin : null);
        Assert.Same(skin, surface.Index);
        Assert.Null(surface.Mask);
        var body = ModelPreviewTextureSource.Skin("chara/human/obj/body/mt_body_a.mtrl", material,
            context with { FacePaint = 19 }, skin, skin, _ => throw new InvalidOperationException(), default, _ => skin);
        Assert.Same(skin, body.Index);
        Assert.Equal(Vector4.Zero, body.Lip);
        Assert.Null(body.Mask);
        var missing = ModelPreviewTextureSource.Skin(path, material with { Samplers = [] }, context, skin, skin,
            _ => null, default, _ => skin);
        Assert.Null(missing.Index);
        var unreadable = ModelPreviewTextureSource.Skin(path, material, context, skin, skin, _ => null, default,
            _ => throw new InvalidDataException());
        Assert.Null(unreadable.Index);
        Assert.Equal(Vector4.One, unreadable.Lip);
        Assert.Throws<OperationCanceledException>(() =>
            ModelPreviewTextureSource.Skin(path, material, context, skin, skin, _ => null, default,
                _ => throw new OperationCanceledException()));
    }

    [Fact]
    public void BodyAndDisabledPaintSkipDecalLookupAndCancellationIsPreserved()
    {
        var material = new MtrlPreviewParser().Parse(CreateMaterial());
        var skin = PreviewTexture.FromBgra(1, 1, [1, 2, 3, 255]);
        var context = ModelPreviewTextureContext.Default with { FacePaint = 54, LipColor = Vector4.One };
        const string path = "chara/human/obj/face/mt_fac_a.mtrl";
        var calls = 0;
        byte[]? Read(string _) { calls++; return null; }
        var body = ModelPreviewTextureSource.Skin("chara/human/obj/body/mt_fac_a.mtrl", material, context, skin, skin, Read, default);
        Assert.Equal(Vector4.Zero, body.Lip);
        ModelPreviewTextureSource.Skin(path, material, context with { FacePaint = 128 }, skin, skin, Read, default);
        Assert.Throws<OperationCanceledException>(() =>
            ModelPreviewTextureSource.Skin(path, material, context, skin, skin, Read, new CancellationToken(true)));
        Assert.Equal(0, calls);
    }

    private static byte[] CreateMaterial(uint key = 0, uint value = 0)
    {
        var strings = Encoding.UTF8.GetBytes("diffuse.tex\0index_id.tex\0character.shpk\0");
        const int dataSetSize = 512;
        var data = new byte[16 + 8 + strings.Length + dataSetSize + 12 + 8 + 24 + 12 + (key == 0 ? 0 : 8)];
        var writer = new Writer(data);
        writer.UInt32(1);
        writer.UInt32(dataSetSize << 16);
        writer.UInt16(strings.Length);
        writer.UInt16(25);
        writer.Byte(2);
        writer.Byte(0);
        writer.Byte(0);
        writer.Byte(0);
        writer.UInt32(0);
        writer.UInt32(12);
        writer.Bytes(strings);
        writer.Half(1); writer.Half(0); writer.Half(0);
        writer.Skip(32 - 6);
        writer.Half(0); writer.Half(1); writer.Half(0);
        writer.Skip(dataSetSize - 32 - 6);
        writer.UInt16(12);
        writer.UInt16(key == 0 ? 0 : 1);
        writer.UInt16(1);
        writer.UInt16(2);
        writer.UInt32(1);
        if (key != 0)
        {
            writer.UInt32(key);
            writer.UInt32(value);
        }
        writer.UInt32(0x2C2A34DD);
        writer.UInt16(0);
        writer.UInt16(12);
        writer.Sampler(0x115306BE, 0);
        writer.Sampler(1449103320, 1);
        writer.Single(0.2415f);
        writer.Single(0.2595833f);
        writer.Single(0.35f);
        return data;
    }

    private static byte[] CreateEquipmentMaterial(string shader, bool compatibility)
    {
        var strings = Encoding.UTF8.GetBytes(shader + "\0");
        var data = new byte[16 + strings.Length + 4 + 2048 + 12 + 8 + (compatibility ? 8 : 0)];
        var writer = new Writer(data);
        writer.UInt32(1);
        writer.UInt32(2048 << 16);
        writer.UInt16(strings.Length);
        writer.Skip(5);
        writer.Byte(4);
        writer.Bytes(strings);
        writer.UInt32(0x0534);
        writer.Skip(31 * 64);
        writer.Half(1.5f); writer.Half(0.25f); writer.Half(0.5f); writer.Half(15);
        writer.Half(0.75f); writer.Half(1.25f); writer.Half(0.125f); writer.Half(2);
        writer.Half(0.5f); writer.Half(1); writer.Half(2);
        writer.Skip(10);
        writer.Half(0.5f); writer.Half(0); writer.Half(0.875f);
        writer.Skip(4);
        writer.Half(-0.25f);
        writer.Skip(2);
        writer.Half(3);
        writer.Skip(2);
        writer.Half(4f / 64); writer.Half(0.5f); writer.Half(3);
        writer.Half(2); writer.Half(1); writer.Half(-1); writer.Half(2);
        writer.UInt16(0);
        writer.UInt16(compatibility ? 2 : 1);
        writer.Skip(8);
        writer.UInt32(0xF52CCF05); writer.UInt32(0xA7D2FF60);
        if (compatibility) { writer.UInt32(0xB616DC5A); writer.UInt32(0x600EF9DF); }
        return data;
    }

    private static byte[] CreateDawntrailMaterial()
    {
        var strings = Encoding.UTF8.GetBytes("characterlegacy.shpk\0");
        const int dataSetSize = 2176;
        var data = new byte[16 + strings.Length + 4 + dataSetSize + 12];
        var writer = new Writer(data);
        writer.UInt32(1);
        writer.UInt32(dataSetSize << 16);
        writer.UInt16(strings.Length);
        writer.UInt16(0);
        writer.Byte(0);
        writer.Byte(0);
        writer.Byte(0);
        writer.Byte(4);
        writer.Bytes(strings);
        writer.UInt32(0x053C);
        writer.Half(1); writer.Half(1); writer.Half(1);
        writer.Skip(2048 - 6);
        writer.UInt32(0x0001 | (7u << 16));
        writer.Skip(128 - 4);
        writer.UInt16(0);
        writer.UInt16(0);
        writer.UInt16(0);
        writer.UInt16(0);
        writer.UInt32(0);
        return data;
    }

    private static byte[] CreateLegacyDyeMaterial()
    {
        var strings = Encoding.UTF8.GetBytes("characterlegacy.shpk\0");
        const int dataSetSize = 544;
        var data = new byte[16 + strings.Length + dataSetSize + 12];
        var writer = new Writer(data);
        writer.UInt32(1);
        writer.UInt32(dataSetSize << 16);
        writer.UInt16(strings.Length);
        writer.UInt16(0);
        writer.Byte(0);
        writer.Byte(0);
        writer.Byte(0);
        writer.Byte(0);
        writer.Bytes(strings);
        writer.Half(1); writer.Half(1); writer.Half(1);
        writer.Skip(512 - 6);
        writer.UInt16(0x0001 | (7 << 5));
        writer.Skip(32 - 2);
        writer.UInt16(0);
        writer.UInt16(0);
        writer.UInt16(0);
        writer.UInt16(0);
        writer.UInt32(0);
        return data;
    }

    private static byte[] CreateStm(ushort template, float red, float green, float blue)
    {
        var data = new byte[8 + 8 + 24 + 6];
        var writer = new Writer(data);
        writer.UInt16(0x534D);
        writer.UInt16(0x0200);
        writer.UInt16(1);
        writer.Byte(3);
        writer.Byte(9);
        writer.UInt32(template);
        writer.UInt32(0);
        for (var index = 0; index < 12; ++index)
            writer.UInt16(3);
        writer.Half(red);
        writer.Half(green);
        writer.Half(blue);
        return data;
    }

    private static byte[] CreateLegacyStm(ushort template, float red, float green, float blue)
    {
        var data = new byte[8 + 8 + 10 + 6];
        var writer = new Writer(data);
        writer.UInt16(0x534D);
        writer.UInt16(0x0101);
        writer.UInt16(1);
        writer.Byte(0);
        writer.Byte(0);
        writer.UInt32(template);
        writer.UInt32(0);
        for (var index = 0; index < 5; ++index)
            writer.UInt16(3);
        writer.Half(red);
        writer.Half(green);
        writer.Half(blue);
        return data;
    }

    private sealed class Writer(byte[] data)
    {
        private int position;
        public void Byte(byte value) => data[position++] = value;
        public void UInt16(int value)
        {
            BinaryPrimitives.WriteUInt16LittleEndian(data.AsSpan(position), checked((ushort)value));
            position += 2;
        }
        public void UInt32(uint value)
        {
            BinaryPrimitives.WriteUInt32LittleEndian(data.AsSpan(position), value);
            position += 4;
        }
        public void Half(float value) => UInt16(BitConverter.HalfToUInt16Bits((Half)value));
        public void Single(float value)
        {
            BinaryPrimitives.WriteSingleLittleEndian(data.AsSpan(position), value);
            position += 4;
        }
        public void Bytes(byte[] value)
        {
            value.CopyTo(data, position);
            position += value.Length;
        }
        public void Sampler(uint id, byte textureIndex)
        {
            UInt32(id);
            UInt32(0);
            Byte(textureIndex);
            Skip(3);
        }
        public void Skip(int count) => position += count;
    }
}
