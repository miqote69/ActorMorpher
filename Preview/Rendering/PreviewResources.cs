using TerraFX.Interop.DirectX;
using TerraFX.Interop.Windows;
using static System.Runtime.InteropServices.Marshal;
using static TerraFX.Interop.DirectX.D3D11_BIND_FLAG;
using static TerraFX.Interop.DirectX.DXGI_FORMAT;

namespace ActorMorpher.Preview;

// A model and its size-dependent targets have separate lifetimes, including on partial creation.
internal sealed unsafe class PreviewResources : IDisposable
{
    private readonly List<nint> owned = [];

    internal T* Own<T>(T* value) where T : unmanaged
    {
        owned.Add((nint)value);
        return value;
    }

    public void Dispose()
    {
        for (var i = owned.Count - 1; i >= 0; i--)
            ((IUnknown*)owned[i])->Release();
        owned.Clear();
    }

    internal ID3D11Buffer* Buffer(ID3D11Device* device, void* data, uint size, D3D11_BIND_FLAG binding)
    {
        var desc = new D3D11_BUFFER_DESC
        {
            ByteWidth = size, BindFlags = (uint)binding,
            Usage = data == null ? D3D11_USAGE.D3D11_USAGE_DEFAULT : D3D11_USAGE.D3D11_USAGE_IMMUTABLE,
        };
        var initial = new D3D11_SUBRESOURCE_DATA { pSysMem = data };
        ID3D11Buffer* buffer = null;
        ThrowExceptionForHR(device->CreateBuffer(&desc, data == null ? null : &initial, &buffer).Value);
        return Own(buffer);
    }

    internal ID3D11ShaderResourceView* Texture(ID3D11Device* device, PreviewTexture? source)
    {
        if (source == null)
            return null;
        var desc = new D3D11_TEXTURE2D_DESC
        {
            Width = (uint)source.Width, Height = (uint)source.Height, MipLevels = (uint)source.Mips.Length,
            ArraySize = 1, Format = source.Format, SampleDesc = new DXGI_SAMPLE_DESC { Count = 1 },
            Usage = D3D11_USAGE.D3D11_USAGE_IMMUTABLE, BindFlags = (uint)D3D11_BIND_SHADER_RESOURCE,
        };
        ID3D11Texture2D* texture = null;
        var initial = stackalloc D3D11_SUBRESOURCE_DATA[source.Mips.Length];
        fixed (byte* pixels = source.Pixels)
        {
            for (var level = 0; level < source.Mips.Length; level++)
            {
                var mip = source.Mips[level];
                initial[level] = new() { pSysMem = pixels + mip.Offset, SysMemPitch = mip.Pitch };
            }
            ThrowExceptionForHR(device->CreateTexture2D(&desc, initial, &texture).Value);
        }
        try
        {
            ID3D11ShaderResourceView* view = null;
            ThrowExceptionForHR(device->CreateShaderResourceView((ID3D11Resource*)texture, null, &view).Value);
            return Own(view);
        }
        finally { texture->Release(); }
    }

    internal ID3D11Resource* Surface(ID3D11Device* device, int width, int height, DXGI_FORMAT format,
        uint samples, D3D11_BIND_FLAG bindings)
    {
        var desc = new D3D11_TEXTURE2D_DESC
        {
            Width = (uint)width, Height = (uint)height, MipLevels = 1, ArraySize = 1, Format = format,
            SampleDesc = new DXGI_SAMPLE_DESC { Count = samples }, BindFlags = (uint)bindings,
        };
        ID3D11Texture2D* texture = null;
        ThrowExceptionForHR(device->CreateTexture2D(&desc, null, &texture).Value);
        return (ID3D11Resource*)Own(texture);
    }

    internal PreviewSurface Color(ID3D11Device* device, int width, int height, DXGI_FORMAT format,
        uint samples)
    {
        var resource = Surface(device, width, height, format, samples, D3D11_BIND_RENDER_TARGET | D3D11_BIND_SHADER_RESOURCE);
        ID3D11RenderTargetView* target = null;
        ID3D11ShaderResourceView* view = null;
        ThrowExceptionForHR(device->CreateRenderTargetView(resource, null, &target).Value);
        Own(target);
        ThrowExceptionForHR(device->CreateShaderResourceView(resource, null, &view).Value);
        return new(target, Own(view));
    }

    internal ID3D11DepthStencilView* Depth(ID3D11Device* device, int width, int height)
    {
        var resource = Surface(device, width, height, DXGI_FORMAT_D32_FLOAT_S8X24_UINT, 4, D3D11_BIND_DEPTH_STENCIL);
        ID3D11DepthStencilView* view = null;
        ThrowExceptionForHR(device->CreateDepthStencilView(resource, null, &view).Value);
        return Own(view);
    }

    internal ID3D11DepthStencilView* Shadow(ID3D11Device* device, int size, out ID3D11ShaderResourceView* shader)
    {
        var resource = Surface(device, size, size, DXGI_FORMAT_R32_TYPELESS, 1,
            D3D11_BIND_DEPTH_STENCIL | D3D11_BIND_SHADER_RESOURCE);
        var depthDesc = new D3D11_DEPTH_STENCIL_VIEW_DESC
        {
            Format = DXGI_FORMAT_D32_FLOAT, ViewDimension = D3D11_DSV_DIMENSION.D3D11_DSV_DIMENSION_TEXTURE2D,
        };
        ID3D11DepthStencilView* depth = null;
        ThrowExceptionForHR(device->CreateDepthStencilView(resource, &depthDesc, &depth).Value);
        Own(depth);
        var readDesc = new D3D11_SHADER_RESOURCE_VIEW_DESC
        {
            Format = DXGI_FORMAT_R32_FLOAT, ViewDimension = D3D_SRV_DIMENSION.D3D11_SRV_DIMENSION_TEXTURE2D,
        };
        readDesc.Texture2D.MipLevels = 1;
        ID3D11ShaderResourceView* read = null;
        ThrowExceptionForHR(device->CreateShaderResourceView(resource, &readDesc, &read).Value);
        shader = Own(read);
        return depth;
    }
}

internal readonly unsafe struct PreviewSurface(ID3D11RenderTargetView* target, ID3D11ShaderResourceView* view)
{
    internal readonly ID3D11RenderTargetView* Target = target;
    internal readonly ID3D11ShaderResourceView* View = view;
}

internal sealed unsafe class PreviewTargets : IDisposable
{
    private readonly PreviewResources resources = new();
    internal readonly PreviewSurface Solid, Layers, Transmission, Output;
    internal readonly ID3D11DepthStencilView* Depth;
    internal readonly int Width, Height, Scale;

    internal PreviewTargets(ID3D11Device* device, int width, int height, int scale)
    {
        Width = width;
        Height = height;
        Scale = scale;
        width = checked(width * scale);
        height = checked(height * scale);
        try
        {
            Solid = resources.Color(device, width, height, DXGI_FORMAT_R16G16B16A16_FLOAT, 4);
            Layers = resources.Color(device, width, height, DXGI_FORMAT_R16G16B16A16_FLOAT, 4);
            Transmission = resources.Color(device, width, height, DXGI_FORMAT_R8_UNORM, 4);
            Depth = resources.Depth(device, width, height);
            Output = resources.Color(device, Width, Height, DXGI_FORMAT_R8G8B8A8_UNORM, 1);
        }
        catch { Dispose(); throw; }
    }

    public void Dispose() => resources.Dispose();
}
