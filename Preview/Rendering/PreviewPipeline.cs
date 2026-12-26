using System.Numerics;
using System.Reflection;
using System.Runtime.CompilerServices;
using TerraFX.Interop.DirectX;
using TerraFX.Interop.Windows;
using static System.Runtime.InteropServices.Marshal;
using static TerraFX.Interop.DirectX.D3D11_BIND_FLAG;
using static TerraFX.Interop.DirectX.D3D11_BLEND;
using static TerraFX.Interop.DirectX.D3D11_COMPARISON_FUNC;
using static TerraFX.Interop.DirectX.D3D11_FILTER;
using static TerraFX.Interop.DirectX.D3D11_STENCIL_OP;
using static TerraFX.Interop.DirectX.DXGI_FORMAT;

namespace ActorMorpher.Preview;

internal sealed unsafe partial class PreviewPipeline : IDisposable
{
    private const int ShadowSize = 1024;
    private readonly PreviewResources resources = new();
    private readonly PreviewTextureArrays.Gpu arrays = new();
    private readonly PreviewResources model = new();
    private readonly ID3D11Device* device;
    private readonly ID3D11DeviceContext* commands;
    private readonly ID3D11DeviceContext* immediate;
    private readonly ID3D11VertexShader* vertex;
    private readonly ID3D11VertexShader* screen;
    private readonly ID3D11PixelShader* depth;
    private readonly ID3D11PixelShader* opaque;
    private readonly ID3D11PixelShader* transparent;
    private readonly ID3D11PixelShader* shadow;
    private readonly ID3D11PixelShader* ground;
    private readonly ID3D11PixelShader* resolve;
    private readonly ID3D11InputLayout* layout;
    private ID3D11Buffer* vertices;
    private ID3D11Buffer* camera;
    private readonly ID3D11RasterizerState* twoSided;
    private readonly ID3D11RasterizerState* oneSided;
    private readonly ID3D11DepthStencilState* readOnlyDepth;
    private readonly ID3D11DepthStencilState* markVisible;
    private readonly ID3D11DepthStencilState* maskedDepth;
    private readonly ID3D11DepthStencilState* maskedReadOnlyDepth;
    private readonly ID3D11BlendState* multiply;
    private readonly ID3D11BlendState* accumulate;
    private readonly ID3D11SamplerState* surfaceSampler;
    private readonly ID3D11SamplerState* indexSampler;
    private readonly ID3D11SamplerState* shadowSampler;
    private readonly ID3D11SamplerState* decalSampler;
    private ID3D11DepthStencilView* shadowDepth;
    private ID3D11ShaderResourceView* shadowView;
    private Part[] parts = [];
    private PreviewTargets? targets;

    internal readonly nint DeviceHandle;
    internal PreviewRenderData? Data { get; private set; }

    internal static void PrepareDrawMethods(CancellationToken token)
    {
        // Only the four constructors and the first-frame paths measured on the UI thread.
        Prepare(typeof(PreviewPipeline), nameof(SetModel), nameof(Upload), nameof(VertexShader),
            nameof(PixelShader), nameof(InputLayout), nameof(Rasterizer), nameof(DepthState),
            nameof(Blend), nameof(Sampler), nameof(Frame), nameof(Draw), nameof(Screen), nameof(Mesh));
        Prepare(typeof(PreviewResources), nameof(PreviewResources.Buffer), nameof(PreviewResources.Texture),
            nameof(PreviewResources.Surface), nameof(PreviewResources.Color), nameof(PreviewResources.Depth),
            nameof(PreviewResources.Shadow));
        Prepare(typeof(PreviewTargets));
        Prepare(typeof(Part));

        void Prepare(Type type, params string[] names)
        {
            const BindingFlags flags = BindingFlags.Instance | BindingFlags.DeclaredOnly
                | BindingFlags.Public | BindingFlags.NonPublic;
            token.ThrowIfCancellationRequested();
            RuntimeHelpers.PrepareMethod(type.GetConstructors(flags).Single().MethodHandle);
            foreach (var name in names)
            {
                token.ThrowIfCancellationRequested();
                if (type.GetMethod(name, flags) is { IsGenericMethod: false } method)
                    RuntimeHelpers.PrepareMethod(method.MethodHandle);
            }
        }
    }

    internal PreviewPipeline(nint deviceHandle, PreviewShaders shaders)
    {
        ArgumentOutOfRangeException.ThrowIfZero(deviceHandle);
        DeviceHandle = deviceHandle;
        try
        {
            // IUiBuilder.DeviceHandle is an IUnknown. Only the queried interface is owned.
            var iid = typeof(ID3D11Device).GUID;
            ID3D11Device* acquired = null;
            ThrowExceptionForHR(((IUnknown*)deviceHandle)->QueryInterface(&iid, (void**)&acquired).Value);
            device = resources.Own(acquired);
            ID3D11DeviceContext* context = null;
            device->GetImmediateContext(&context);
            immediate = resources.Own(context);
            context = null;
            ThrowExceptionForHR(device->CreateDeferredContext(0, &context).Value);
            commands = resources.Own(context);
            vertex = VertexShader(shaders.Vertex);
            layout = InputLayout(shaders.Vertex);
            screen = VertexShader(shaders.FullScreen);
            depth = PixelShader(shaders.Depth);
            opaque = PixelShader(shaders.Opaque);
            transparent = PixelShader(shaders.Transparent);
            shadow = PixelShader(shaders.Shadow);
            ground = PixelShader(shaders.Ground);
            resolve = PixelShader(shaders.Resolve);
            twoSided = Rasterizer(D3D11_CULL_MODE.D3D11_CULL_NONE);
            oneSided = Rasterizer(D3D11_CULL_MODE.D3D11_CULL_BACK);
            readOnlyDepth = DepthState(write: false);
            markVisible = DepthState(write: true, mark: true);
            maskedDepth = DepthState(write: true, masked: true);
            maskedReadOnlyDepth = DepthState(write: false, masked: true);
            multiply = Blend(true);
            accumulate = Blend(false);
            surfaceSampler = Sampler(D3D11_FILTER_MIN_MAG_MIP_LINEAR);
            indexSampler = Sampler(D3D11_FILTER_MIN_MAG_MIP_POINT);
            shadowSampler = Sampler(D3D11_FILTER_COMPARISON_MIN_MAG_LINEAR_MIP_POINT);
            decalSampler = Sampler(D3D11_FILTER_MIN_MAG_MIP_LINEAR, clamp: true);
        }
        catch { Dispose(); throw; }
    }

    internal void SetModel(PreviewRenderData data)
    {
        ClearModel();
        Data = data;
        shadowDepth = model.Shadow(device, ShadowSize, out shadowView);
        camera = model.Buffer(device, null, (uint)sizeof(Camera), D3D11_BIND_CONSTANT_BUFFER);
        fixed (PreviewVertex* mesh = data.Vertices)
            vertices = model.Buffer(device, mesh, checked((uint)(data.Vertices.Length * sizeof(PreviewVertex))),
                D3D11_BIND_VERTEX_BUFFER);
        parts = new Part[data.Batches.Length];
        for (var i = 0; i < parts.Length; i++)
            parts[i] = Upload(data.Batches[i]);
        data.CompleteUpload();
    }

    internal void ClearModel()
    {
        Data = null;
        lastView = null;
        targets?.Dispose();
        targets = null;
        model.Dispose();
        parts = [];
        vertices = null;
        camera = null;
        shadowView = null;
        shadowDepth = null;
    }

    private readonly struct Part
    {
        internal readonly uint First, Count;
        internal readonly bool BothSides, IsClothingGroup;
        internal readonly PreviewMaterialKind Kind;
        internal readonly ID3D11Buffer* Material;
        internal readonly ID3D11ShaderResourceView* Diffuse;
        internal readonly ID3D11ShaderResourceView* Normal;
        internal readonly ID3D11ShaderResourceView* Mask;
        internal readonly ID3D11ShaderResourceView* Index;
        internal readonly ID3D11ShaderResourceView* Flow;
        internal readonly ID3D11ShaderResourceView* Catchlight;

        internal Part(PreviewBatch batch, ID3D11Buffer* buffer, PreviewResources resources, ID3D11Device* device)
        {
            First = batch.First;
            Count = batch.Count;
            BothSides = batch.TwoSided;
            IsClothingGroup = batch.IsClothingGroup;
            var source = batch.Material;
            Kind = source?.Kind ?? PreviewMaterialKind.Untextured;
            Material = buffer;
            Diffuse = resources.Texture(device, source?.Diffuse);
            Normal = resources.Texture(device, source?.Normal);
            Mask = resources.Texture(device, source?.Mask);
            Index = resources.Texture(device, source?.Index);
            Flow = resources.Texture(device, source?.Flow);
            Catchlight = resources.Texture(device, source?.Catchlight);
        }
    }

    private Part Upload(PreviewBatch batch)
    {
        var material = batch.Material;
        var rows = material?.Rows;
        Span<Vector4> constants = stackalloc Vector4[206];
        constants.Clear();
        constants[0] = material?.Tint ?? batch.BaseColor;
        constants[1] = material?.Highlight ?? default;
        constants[2] = new((int)(material?.Kind ?? 0), rows?.Count ?? 0, material?.Diffuse != null ? 1 : 0,
            material?.Normal != null ? 1 : 0);
        constants[3] = new(batch.DepthOffset, material?.FlipPaint == true ? 1 : 0,
            material?.IsFaceDetail == true ? 1 : 0,
            material is { Kind: PreviewMaterialKind.Skin, Index: not null } ? 1 : 0);
        constants[36] = material?.Lip ?? default;
        constants[37] = material?.Paint ?? default;
        if (rows != null)
            for (var i = 0; i < rows.Count; i++)
                constants[i + 4] = new Vector4(rows[i], 1);
        if (material?.Equipment is { } equipment)
        {
            constants[38] = new((int)equipment.Shader, equipment.VertexMask ? 1 : 0,
                equipment.NormalScale, equipment.MinDiffuse);
            for (var i = 0; i < equipment.Rows.Length; i++)
            {
                var row = equipment.Rows[i];
                constants[39 + i] = new(row.Specular, row.Strength);
                constants[71 + i] = new(row.Gloss, row.Roughness, row.Metalness, 0);
                var tile = row.Tile;
                var layers = material.Arrays is { } shared && (tile.Y != 0 || tile.W != 0)
                    ? arrays.Upload(device, resources, shared, tile.Y == 0 ? -1 : (int)tile.X, tile.W == 0 ? -1 : (int)tile.Z)
                    : (-1, -1);
                constants[105 + i] = new(layers.Item1, tile.Y, layers.Item2, tile.W);
                constants[137 + i] = row.Matrix;
                if (equipment.ScrollScales.HasValue)
                    constants[172 + i] = row.Scroll;
            }
        }
        if (material?.HeadHair is { } hair)
        {
            constants[103] = new(hair.Diffuse, hair.NormalScale);
            constants[104] = new(1, hair.MipBias, hair.VertexAlphaBlend, hair.AlphaThreshold);
        }
        constants[169] = new(material?.Flow != null ? 1 : 0, material?.Catchlight != null ? 1 : 0,
            material?.Index != null ? 1 : 0, material?.Equipment?.TileMipBias ?? material?.MipBias ?? 0);
        if (material?.Equipment?.ScrollScales is { } scales)
        {
            constants[204] = scales;
            constants[205].X = 1;
        }
        if (material?.Iris is { } iris)
        {
            var sphere = iris.Sphere >= 0 && material.Arrays is { } shared
                ? arrays.Upload(device, resources, shared, -1, iris.Sphere).Sphere : -1;
            constants[170] = new(iris.OptionColor, iris.OptionBlend);
            constants[171] = new(iris.Emissive, sphere);
        }
        fixed (Vector4* raw = constants)
        {
            var buffer = model.Buffer(device, raw, (uint)(constants.Length * sizeof(Vector4)), D3D11_BIND_CONSTANT_BUFFER);
            return new Part(batch, buffer, model, device);
        }
    }

    private ID3D11VertexShader* VertexShader(byte[] code)
    {
        ID3D11VertexShader* shader = null;
        fixed (byte* bytes = code)
            ThrowExceptionForHR(device->CreateVertexShader(bytes, (nuint)code.Length, null, &shader).Value);
        return resources.Own(shader);
    }

    private ID3D11PixelShader* PixelShader(byte[] code)
    {
        ID3D11PixelShader* shader = null;
        fixed (byte* bytes = code)
            ThrowExceptionForHR(device->CreatePixelShader(bytes, (nuint)code.Length, null, &shader).Value);
        return resources.Own(shader);
    }

    private ID3D11InputLayout* InputLayout(byte[] code)
    {
        fixed (byte* position = "POSITION\0"u8, normal = "NORMAL\0"u8, uv = "TEXCOORD\0"u8,
            color = "COLOR\0"u8, bytes = code)
        {
            var elements = stackalloc D3D11_INPUT_ELEMENT_DESC[6];
            elements[0] = new() { SemanticName = (sbyte*)position, Format = DXGI_FORMAT_R32G32B32_FLOAT };
            elements[1] = new() { SemanticName = (sbyte*)normal, Format = DXGI_FORMAT_R32G32B32_FLOAT, AlignedByteOffset = 12 };
            elements[2] = new() { SemanticName = (sbyte*)uv, Format = DXGI_FORMAT_R32G32_FLOAT, AlignedByteOffset = 24 };
            elements[3] = new() { SemanticName = (sbyte*)color, Format = DXGI_FORMAT_R32G32B32A32_FLOAT, AlignedByteOffset = 32 };
            elements[4] = new() { SemanticName = (sbyte*)uv, SemanticIndex = 1, Format = DXGI_FORMAT_R32G32_FLOAT, AlignedByteOffset = 48 };
            elements[5] = new() { SemanticName = (sbyte*)uv, SemanticIndex = 2, Format = DXGI_FORMAT_R32G32B32_FLOAT, AlignedByteOffset = 56 };
            ID3D11InputLayout* result = null;
            ThrowExceptionForHR(device->CreateInputLayout(elements, 6, bytes, (nuint)code.Length, &result).Value);
            return resources.Own(result);
        }
    }

    private ID3D11RasterizerState* Rasterizer(D3D11_CULL_MODE cull)
    {
        var desc = new D3D11_RASTERIZER_DESC
        {
            FillMode = D3D11_FILL_MODE.D3D11_FILL_SOLID, CullMode = cull,
            FrontCounterClockwise = true, DepthClipEnable = true, MultisampleEnable = true,
        };
        ID3D11RasterizerState* state = null;
        ThrowExceptionForHR(device->CreateRasterizerState(&desc, &state).Value);
        return resources.Own(state);
    }

    private ID3D11DepthStencilState* DepthState(bool write, bool mark = false, bool masked = false)
    {
        var face = new D3D11_DEPTH_STENCILOP_DESC
        {
            StencilFunc = masked ? D3D11_COMPARISON_EQUAL : D3D11_COMPARISON_ALWAYS,
            StencilFailOp = D3D11_STENCIL_OP_KEEP,
            StencilDepthFailOp = D3D11_STENCIL_OP_KEEP,
            StencilPassOp = mark ? D3D11_STENCIL_OP_REPLACE : D3D11_STENCIL_OP_KEEP,
        };
        var desc = new D3D11_DEPTH_STENCIL_DESC
        {
            DepthEnable = true,
            DepthWriteMask = write ? D3D11_DEPTH_WRITE_MASK.D3D11_DEPTH_WRITE_MASK_ALL
                : D3D11_DEPTH_WRITE_MASK.D3D11_DEPTH_WRITE_MASK_ZERO,
            DepthFunc = write ? D3D11_COMPARISON_LESS : D3D11_COMPARISON_LESS_EQUAL,
            StencilEnable = mark || masked,
            StencilReadMask = 1, StencilWriteMask = (byte)(mark ? 1 : 0),
            FrontFace = face, BackFace = face,
        };
        ID3D11DepthStencilState* state = null;
        ThrowExceptionForHR(device->CreateDepthStencilState(&desc, &state).Value);
        return resources.Own(state);
    }

    private ID3D11BlendState* Blend(bool eye)
    {
        static D3D11_RENDER_TARGET_BLEND_DESC Target(D3D11_BLEND source, D3D11_BLEND destination) => new()
        {
            BlendEnable = true, SrcBlend = source, DestBlend = destination,
            BlendOp = D3D11_BLEND_OP.D3D11_BLEND_OP_ADD,
            SrcBlendAlpha = D3D11_BLEND_ONE, DestBlendAlpha = D3D11_BLEND_ONE,
            BlendOpAlpha = D3D11_BLEND_OP.D3D11_BLEND_OP_ADD,
            RenderTargetWriteMask = (byte)D3D11_COLOR_WRITE_ENABLE.D3D11_COLOR_WRITE_ENABLE_ALL,
        };
        var desc = new D3D11_BLEND_DESC { IndependentBlendEnable = !eye };
        desc.RenderTarget[0] = eye ? Target(D3D11_BLEND_ZERO, D3D11_BLEND_SRC_COLOR)
            : Target(D3D11_BLEND_ONE, D3D11_BLEND_ONE);
        if (!eye)
            desc.RenderTarget[1] = Target(D3D11_BLEND_ZERO, D3D11_BLEND_INV_SRC_COLOR);
        ID3D11BlendState* state = null;
        ThrowExceptionForHR(device->CreateBlendState(&desc, &state).Value);
        return resources.Own(state);
    }

    private ID3D11SamplerState* Sampler(D3D11_FILTER filter, bool clamp = false)
    {
        var compare = filter == D3D11_FILTER_COMPARISON_MIN_MAG_LINEAR_MIP_POINT;
        var mode = compare || clamp ? D3D11_TEXTURE_ADDRESS_MODE.D3D11_TEXTURE_ADDRESS_CLAMP
            : D3D11_TEXTURE_ADDRESS_MODE.D3D11_TEXTURE_ADDRESS_WRAP;
        var desc = new D3D11_SAMPLER_DESC
        {
            Filter = filter, AddressU = mode, AddressV = mode, AddressW = mode, MaxLOD = float.MaxValue,
            ComparisonFunc = D3D11_COMPARISON_FUNC.D3D11_COMPARISON_LESS_EQUAL,
        };
        ID3D11SamplerState* state = null;
        ThrowExceptionForHR(device->CreateSamplerState(&desc, &state).Value);
        return resources.Own(state);
    }

    public void Dispose()
    {
        ClearModel();
        resources.Dispose();
    }
}
