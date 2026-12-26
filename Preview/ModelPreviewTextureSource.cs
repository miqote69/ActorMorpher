using Dalamud.Plugin.Services;
using Lumina.Data.Files;
using System.Numerics;

namespace ActorMorpher.Preview;

public sealed class ModelPreviewTextureSource(IDataManager dataManager)
{
    private const uint SamplerDiffuse = 0x115306BE;
    private const uint SamplerColorMap0 = 0x1E6FEF9C;
    private const uint SamplerColorMap1 = 0x6968DF0A;
    private const uint SamplerNormal = 0x0C5EC1F1;
    private const uint SamplerMask = 0x8A4E82B6;
    private const uint CharacterIndexSampler = 0x565F8FD8;
    private const uint SamplerFlow = 0xA7E197F6;
    private const uint SamplerCatchlight = 0xFEA0F3D2;
    private readonly PreviewTextureArrays arrays = new();
    private readonly MtrlPreviewParser parser = new();
    private readonly ModelPreviewStainSource stainSource = new(dataManager);
    private byte[]? humanCmp;
    private bool humanCmpLoaded;
    private readonly PreviewResourceCache<TextureKey, ModelPreviewTexturePayload> payloadCache = new();

    public ModelPreviewTextureContext CreateContext(ModelSearchEntry? model)
    {
        if (model is not ({ Category: ModelCategory.Human, HumanAppearance.Customize.Length: >= 26 }
            or { Category: ModelCategory.Demihuman, ModelAppearance.Customize.Length: >= 26 }))
            return ModelPreviewTextureContext.Default;
        if (!humanCmpLoaded)
        {
            humanCmpLoaded = true;
            humanCmp = dataManager.GetFile("chara/xls/charamake/human.cmp")?.Data;
        }
        return ModelPreviewTextureContext.FromModel(model, humanCmp);
    }

    public ModelPreviewTexturePayload? Load(string materialPath, ModelPreviewTextureContext context,
        CancellationToken token = default)
        => payloadCache.GetOrCreate(TextureKey.From(materialPath, context),
            () => LoadUncached(materialPath, context, token),
            static payload => payload.SizeInBytes);

    internal readonly record struct TextureKey(string Path, ModelPreviewTextureContext Colors, ModelPreviewStains Stains)
    {
        public static TextureKey From(string path, ModelPreviewTextureContext context)
            => new(path, context with { EquipmentStains = Array.Empty<ModelPreviewStains>() }, context.StainsForMaterial(path));
    }

    private ModelPreviewTexturePayload? LoadUncached(string materialPath, ModelPreviewTextureContext context,
        CancellationToken token)
    {
        if (string.IsNullOrWhiteSpace(materialPath))
            return null;
        var materialData = dataManager.GetFile(materialPath)?.Data;
        if (materialData is null)
            return null;
        token.ThrowIfCancellationRequested();
        var material = parser.Parse(materialData);
        material = stainSource.Apply(material, context.StainsForMaterial(materialPath));

        PreviewTexture? Read(string? path)
        {
            token.ThrowIfCancellationRequested();
            if (path is null)
                return null;
            TexFile? texture;
            try { texture = dataManager.GetFile<TexFile>(path); }
            catch (FileNotFoundException) { texture = null; }
            token.ThrowIfCancellationRequested();
            return texture is null ? null : PreviewTexture.FromFile(texture);
        }

        var normalPath = material.FindTexture(SamplerNormal, "_n.tex", "_norm.tex");
        var maskPath = material.FindTexture(SamplerMask, "_m.tex", "_mask.tex", "_s.tex");
        var diffusePath = material.FindTexture(SamplerDiffuse)
            ?? material.FindTexture(SamplerColorMap0)
            ?? material.FindTexture(SamplerColorMap1)
            ?? material.FindTexture(SamplerDiffuse, "_d.tex", "_base.tex", "_diff.tex");
        switch (material.ShaderPackage.ToLowerInvariant())
        {
            case "characterocclusion.shpk" when Read(normalPath ?? (material.Samplers.Count == 0
                ? material.TexturePaths.FirstOrDefault() : null)) is { } shadow:
                return new(PreviewMaterialKind.EyeOcclusion, normal: shadow);
            case "charactertattoo.shpk" when Read(normalPath) is { } tattoo:
                return context.Tattoo(material, materialPath, tattoo);
            case "hair.shpk" when Read(normalPath) is { } hair && Read(maskPath) is { } hairMask:
                return context.Hair(material, materialPath, hair, hairMask);
            case "iris.shpk" when Read(maskPath) is { } eyeMask:
                var sphere = (int)material.Scalar(0x074953E9, 0);
                if (sphere >= 0)
                    arrays.Load(dataManager.GameData, token);
                return Iris(material, context, Read(diffusePath), Read(normalPath), eyeMask, sphere, arrays);
            case "characterreflection.shpk":
                return new(PreviewMaterialKind.Reflection, normal: Read(normalPath), mask: Read(maskPath))
                {
                    Catchlight = Read(material.FindTexture(SamplerCatchlight)),
                    MipBias = material.Scalar(0x39551220, 0),
                };
            case "skin.shpk" when Read(diffusePath) is { } skin && Read(normalPath) is { } skinNormal:
                return Skin(materialPath, material, context, skin, skinNormal, path => dataManager.GetFile(path)?.Data, token, Read);
        }

        var diffuse = Read(diffusePath);
        if (material.EquipmentRows.Length > 0)
        {
            var index = Read(material.FindTexture(CharacterIndexSampler, "_id.tex"));
            var flow = material.UsesFlow ? Optional(() => Read(material.FindTexture(SamplerFlow)), token) : null;
            var catchlight = material.ShaderPackage.Equals("characterscroll.shpk", StringComparison.OrdinalIgnoreCase)
                ? Optional(() => Read(material.FindTexture(SamplerCatchlight)), token) : null;
            var tiled = material.EquipmentRows.Any(row => row.Tile.Y != 0 || row.Tile.W != 0);
            if (tiled)
                arrays.Load(dataManager.GameData, token);
            return Character(material, diffuse, Read(normalPath), index, () => Read(maskPath), token,
                flow, catchlight, tiled ? arrays : null);
        }
        if (material.DiffuseRows.Count > 0 && Read(material.FindTexture(CharacterIndexSampler, "_id.tex")) is { } otherIndex)
            return new(PreviewMaterialKind.Character, diffuse, Read(normalPath), index: otherIndex, rows: material.DiffuseRows);
        return diffuse is null ? null : new(PreviewMaterialKind.Diffuse, diffuse);
    }

    internal static ModelPreviewTexturePayload Iris(MtrlPreviewData material, ModelPreviewTextureContext context,
        PreviewTexture? diffuse, PreviewTexture? normal, PreviewTexture mask, int sphere, PreviewTextureArrays arrays)
    {
        var color = context.FacialFeatureColor;
        var option = new Vector3(color.X, color.Y, color.Z);
        material.TryGetConstantVector3(0x38A64362, out var emissive);
        var emission = Vector3.Lerp(emissive * emissive, option * option * material.Scalar(0x7918D232, 1),
            material.Scalar(0x8EA14846, 0));
        return new(PreviewMaterialKind.Iris, diffuse, normal, mask, tint: context.EyeColor, highlight: context.HeterochromiaColor)
        {
            Iris = new(option, material.Scalar(0x29253809, 0), emission, sphere),
            Arrays = arrays,
        };
    }

    private static PreviewTexture? Optional(Func<PreviewTexture?> read, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        try
        {
            var texture = read();
            token.ThrowIfCancellationRequested();
            return texture;
        }
        catch (Exception error) when (error is not OperationCanceledException && !token.IsCancellationRequested)
        {
            // An optional detail map must not remove the underlying material.
            return null;
        }
    }

    internal static ModelPreviewTexturePayload Character(MtrlPreviewData material,
        PreviewTexture? diffuse, PreviewTexture? normal, PreviewTexture? index,
        Func<PreviewTexture?> readMask, CancellationToken token, PreviewTexture? flow = null,
        PreviewTexture? catchlight = null, PreviewTextureArrays? arrays = null)
    {
        var mask = Optional(readMask, token);
        EquipmentSurface? surface = null;
        var scroll = material.ShaderPackage.Equals("characterscroll.shpk", StringComparison.OrdinalIgnoreCase);
        if (mask is not null || scroll)
        {
            var legacy = material.ShaderPackage.Equals("characterlegacy.shpk", StringComparison.OrdinalIgnoreCase);
            var shader = mask is null ? EquipmentShader.UnmaskedScroll : !legacy ? EquipmentShader.Modern
                : material.UsesCompatibility ? EquipmentShader.LegacyCompatibility : EquipmentShader.Legacy;
            surface = new(shader, material.EquipmentRows, legacy && material.UsesVertexMask,
                material.Scalar(0xB5545FBB, 1), material.Scalar(0xB61D7498, 0))
            {
                TileMipBias = material.Scalar(0x6421DD30, 0),
                ScrollScales = scroll
                    ? new(material.Scalar(0x43345395, 1), material.Scalar(0x4172EDCC, 1),
                        material.Scalar(0xDA3D022F, 1), material.Scalar(0xD87BBC76, 1)) : null,
            };
        }
        return new(PreviewMaterialKind.Character, diffuse, normal, mask, index, rows: material.DiffuseRows)
            { Equipment = surface, Flow = flow, Catchlight = catchlight, Arrays = arrays };
    }

    internal static ModelPreviewTexturePayload Skin(string path, MtrlPreviewData material,
        ModelPreviewTextureContext context, PreviewTexture skin, PreviewTexture normal,
        Func<string, byte[]?> readDecal, CancellationToken token, Func<string, PreviewTexture?>? readTexture = null)
    {
        var face = path.Contains("/obj/face/", StringComparison.Ordinal) && path.Contains("_fac_", StringComparison.OrdinalIgnoreCase);
        PreviewTexture? paint = null;
        var id = context.FacePaint & 0x7F;
        if (face && id != 0)
        {
            token.ThrowIfCancellationRequested();
            try
            {
                if (readDecal($"chara/common/texture/decal_face/_decal_{id}.tex") is { } bytes)
                    paint = PreviewTexture.FromFaceDecal(bytes);
            }
            catch (Exception error) when (error is not OperationCanceledException && !token.IsCancellationRequested)
            {
                // A missing or malformed optional decal must not discard the underlying face.
            }
            token.ThrowIfCancellationRequested();
        }
        // Only the exact sampler is the specular/roughness map. A wrinkle mask can have the same suffix.
        PreviewTexture? surface = null;
        if (readTexture != null && material.FindTexture(SamplerMask) is { } maskPath)
        {
            surface = Optional(() => readTexture(maskPath), token);
        }
        return new(PreviewMaterialKind.Skin, skin, normal, mask: paint, index: surface, tint: context.SkinColor,
            lip: face && material.UsesLipMask ? context.LipColor : default,
            paint: paint is null ? default : context.FacePaintColor, flipPaint: face && (context.FacePaint & 0x80) != 0);
    }
}

public sealed record ModelPreviewTextureContext(
    Vector4 HairColor,
    Vector4 HairHighlightColor,
    Vector4 SkinColor,
    Vector4 EyeColor,
    Vector4 HeterochromiaColor,
    Vector4 FacialFeatureColor,
    Vector4 FacePaintColor,
    byte FacePaint,
    bool UseMaterialHairColor,
    IReadOnlyList<ModelPreviewStains> EquipmentStains)
{
    private const uint DiffuseColorConstant = 0x2C2A34DD;
    public Vector4 LipColor { get; init; }

    public static ModelPreviewTextureContext Default { get; } = new(
        new Vector4(130, 64, 13, 255) / 255.0f,
        new Vector4(77, 126, 240, 255) / 255.0f,
        Vector4.One,
        new Vector4(75, 55, 40, 255) / 255.0f,
        new Vector4(75, 55, 40, 255) / 255.0f,
        new Vector4(40, 25, 20, 255) / 255.0f,
        new Vector4(80, 45, 45, 255) / 255.0f,
        0,
        false,
        Array.Empty<ModelPreviewStains>());

    public static ModelPreviewTextureContext FromModel(ModelSearchEntry? model, byte[]? humanCmp)
    {
        IReadOnlyList<byte>? customize = model switch
        {
            { Category: ModelCategory.Human, HumanAppearance.Customize.Length: >= 26 } human
                => human.HumanAppearance.Customize,
            { Category: ModelCategory.Demihuman, ModelAppearance.Customize.Length: >= 26 } demihuman
                => demihuman.ModelAppearance.Customize,
            _ => null,
        };
        IReadOnlyList<ulong>? equipment = model switch
        {
            { Category: ModelCategory.Human, HumanAppearance.Equipment.Length: 10 } human
                => human.HumanAppearance.Equipment,
            { Category: ModelCategory.Demihuman, ModelAppearance.Equipment.Length: 10 } demihuman
                => demihuman.ModelAppearance.Equipment,
            _ => null,
        };
        var equipmentStains = equipment is null
            ? Array.Empty<ModelPreviewStains>()
            : equipment.Select(static packed => new ModelPreviewStains(
                checked((byte)((packed >> 24) & 0xFF)),
                checked((byte)((packed >> 32) & 0xFF)))).ToArray();
        var useMaterialHairColor = model?.Category == ModelCategory.Demihuman;
        var fallback = Default with
        {
            UseMaterialHairColor = useMaterialHairColor,
            EquipmentStains = equipmentStains,
        };
        if (customize is null || humanCmp is null)
            return fallback;

        var hair = fallback.HairColor;
        var highlight = fallback.HairHighlightColor;
        var skin = fallback.SkinColor;
        var eye = fallback.EyeColor;
        var lip = Vector4.Zero;
        var facialFeature = fallback.FacialFeatureColor;
        var facePaint = fallback.FacePaintColor;
        if (HumanCmpPreviewPalette.TryGetHairColors(
            humanCmp,
            customize[4],
            customize[1],
            customize[10],
            customize[11],
            out var resolvedHair,
            out var resolvedHighlight))
        {
            hair = resolvedHair;
            highlight = resolvedHighlight;
        }
        if ((customize[7] & 0x80) == 0)
            highlight = hair;
        HumanCmpPreviewPalette.TryGetSkinColor(
            humanCmp,
            customize[4],
            customize[1],
            customize[8],
            out skin);
        if (skin == default)
            skin = fallback.SkinColor;
        if (HumanCmpPreviewPalette.TryGetEyeColor(humanCmp, customize[15], out var resolvedEye))
            eye = resolvedEye;
        var heterochromia = HumanCmpPreviewPalette.TryGetEyeColor(humanCmp, customize[9], out var rightEye)
            ? rightEye : eye;
        if ((customize[19] & 0x80) != 0)
            HumanCmpPreviewPalette.TryGetLipColor(humanCmp, customize[20], out lip);
        if (HumanCmpPreviewPalette.TryGetFacialFeatureColor(humanCmp, customize[13], out var resolvedFeature))
            facialFeature = resolvedFeature;
        if (HumanCmpPreviewPalette.TryGetFacePaintColor(humanCmp, customize[25], out var resolvedFacePaint))
            facePaint = resolvedFacePaint;
        return new ModelPreviewTextureContext(
            hair,
            highlight,
            skin,
            eye,
            heterochromia,
            facialFeature,
            facePaint,
            customize[24],
            useMaterialHairColor,
            equipmentStains) { LipColor = lip };
    }

    internal ModelPreviewTexturePayload Tattoo(MtrlPreviewData material, string path, PreviewTexture normal)
    {
        var face = path.Contains("/obj/face/", StringComparison.Ordinal);
        var multiplier = face && material.TryGetConstantVector3(DiffuseColorConstant, out var diffuse)
            ? new Vector4(diffuse, 1) : Vector4.One;
        return new(PreviewMaterialKind.Tattoo, normal: normal, tint: FacialFeatureColor,
            highlight: face ? multiplier : default) { IsFaceDetail = face };
    }

    internal ModelPreviewTexturePayload Hair(MtrlPreviewData material, string path, PreviewTexture normal, PreviewTexture mask)
    {
        var colors = ForHairMaterial(material, path);
        return new(PreviewMaterialKind.Hair, normal: normal, mask: mask,
            tint: colors.HairColor, highlight: colors.HairHighlightColor)
        {
            IsFaceDetail = path.Contains("/obj/face/", StringComparison.Ordinal),
            HeadHair = path.Contains("/obj/hair/", StringComparison.Ordinal)
                ? new(material.TryGetConstantVector3(DiffuseColorConstant, out var diffuse) ? diffuse : Vector3.One,
                    material.Scalar(0xB5545FBB, 1), material.Scalar(0x39551220, 0),
                    material.Scalar(0xAD94E254, 1), material.Scalar(0x29AC0223, 0)) : null,
        };
    }

    public ModelPreviewTextureContext ForHairMaterial(MtrlPreviewData material, string materialPath = "")
    {
        if (!UseMaterialHairColor
            || !material.TryGetConstantVector3(DiffuseColorConstant, out var diffuseColor))
            return material.UsesFacialFeatureColor && materialPath.Contains("/obj/face/", StringComparison.Ordinal)
                ? this with { HairHighlightColor = FacialFeatureColor } : this;
        var materialColor = new Vector4(diffuseColor, 1.0f);
        return this with
        {
            HairColor = materialColor,
            HairHighlightColor = materialColor,
        };
    }

    public ModelPreviewStains StainsForMaterial(string materialPath)
    {
        if (EquipmentStains.Count != 10)
            return default;
        foreach (var (token, slot) in MaterialSlots)
        {
            if (materialPath.Contains(token, StringComparison.OrdinalIgnoreCase))
                return EquipmentStains[(int)slot];
        }
        return default;
    }

    private static readonly (string Token, OutfitSlot Slot)[] MaterialSlots =
    [
        ("_met_", OutfitSlot.Head),
        ("_top_", OutfitSlot.Body),
        ("_glv_", OutfitSlot.Hands),
        ("_dwn_", OutfitSlot.Legs),
        ("_sho_", OutfitSlot.Feet),
        ("_ear_", OutfitSlot.Ears),
        ("_nek_", OutfitSlot.Neck),
        ("_wri_", OutfitSlot.Wrists),
        ("_rir_", OutfitSlot.RightRing),
        ("_ril_", OutfitSlot.LeftRing),
    ];
}
