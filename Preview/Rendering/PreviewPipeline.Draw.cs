using System.Numerics;
using TerraFX.Interop.DirectX;
using static System.Runtime.InteropServices.Marshal;

namespace ActorMorpher.Preview;

internal sealed unsafe partial class PreviewPipeline
{
    private readonly record struct Camera(Matrix4x4 ViewProjection, Matrix4x4 LightProjection,
        Matrix4x4 InverseViewProjection, Vector4 EyeAndScale, Vector4 GroundAndDepth, Vector4 ResolveScale);

    private (float Yaw, float Pitch, float Zoom, bool IsFace)? lastView;

    private Camera Frame(SoftwareModelPreviewView view, int width, int height, int scale)
    {
        var bounds = Data!.Bounds;
        var aspect = (float)width / height;
        if (!ModelPreviewCameraFraming.TryCalculate(bounds, aspect, out var frame, padding: 1.06f))
            throw new InvalidDataException("Invalid preview camera bounds.");
        var size = bounds.Size;
        var radius = size.Length() * 0.5f;
        var extent = MathF.Max(size.X, MathF.Max(size.Y, size.Z));
        var key = Vector3.Normalize(new Vector3(3, 5, 4));
        var light = Matrix4x4.CreateLookAt(frame.Target + key * (radius * 2.3f), frame.Target, Vector3.UnitY)
            * Matrix4x4.CreateOrthographic(2.04f * radius, 2.04f * radius, radius * 0.01f, radius * 5);
        var (sinYaw, cosYaw) = MathF.SinCos(view.Yaw);
        var (sinPitch, cosPitch) = MathF.SinCos(view.Pitch);
        // Only the viewing camera moves. The light and ground stay centered on the full model.
        var target = view.FaceBounds?.Center ?? frame.Target;
        var distance = view.FaceBounds is { } face
            ? ModelPreviewCameraFraming.FaceDistance(face, aspect) : frame.Distance / view.Zoom;
        var eye = target + new Vector3(-sinYaw * cosPitch, sinPitch, cosYaw * cosPitch) * distance;
        var projection = Matrix4x4.CreatePerspectiveFieldOfView(35 * MathF.PI / 180, aspect,
            MathF.Max(radius * 0.01f, distance - radius * 1.25f), distance + radius * 2);
        var perspective = Matrix4x4.CreateLookAt(eye, target, Vector3.UnitY) * projection;
        if (!Matrix4x4.Invert(perspective, out var inverse))
            throw new InvalidDataException("Invalid preview camera matrix.");
        return new(perspective, light, inverse, new(eye, extent),
            new(frame.Target.X, bounds.Min.Y, frame.Target.Z, -projection.M43), new(scale, 0, 0, 0));
    }

    internal nint Draw(SoftwareModelPreviewView view, int width, int height)
    {
        var key = (view.Yaw, view.Pitch, view.Zoom, view.IsFace);
        var scale = view.IsFace ? 2 : 1;
        if (targets == null || targets.Width != width || targets.Height != height || targets.Scale != scale)
        {
            targets?.Dispose();
            targets = new PreviewTargets(device, width, height, scale);
        }
        else if (lastView == key)
            return (nint)targets.Output.View;

        var frame = Frame(view, width, height, scale);
        commands->ClearState();
        var sceneBuffer = camera;
        commands->VSSetConstantBuffers(0, 1, &sceneBuffer);
        commands->PSSetConstantBuffers(0, 1, &sceneBuffer);
        var samplers = stackalloc ID3D11SamplerState*[] { surfaceSampler, indexSampler, shadowSampler, decalSampler };
        commands->PSSetSamplers(0, 4, samplers);
        var common = stackalloc ID3D11ShaderResourceView*[] { arrays.Normal, arrays.Orb, arrays.Sphere };
        commands->PSSetShaderResources(10, 3, common);
        commands->IASetPrimitiveTopology(D3D_PRIMITIVE_TOPOLOGY.D3D11_PRIMITIVE_TOPOLOGY_TRIANGLELIST);
        var viewport = new D3D11_VIEWPORT { Width = ShadowSize, Height = ShadowSize, MaxDepth = 1 };
        const uint depthFlag = (uint)D3D11_CLEAR_FLAG.D3D11_CLEAR_DEPTH;
        if (lastView == null)
        {
            // The model, pose and light never change during the lifetime of a pipeline.
            var shadowCamera = frame with { ViewProjection = frame.LightProjection, GroundAndDepth = default };
            commands->UpdateSubresource((ID3D11Resource*)camera, 0, null, &shadowCamera, 0, 0);
            commands->RSSetViewports(1, &viewport);
            commands->OMSetRenderTargets(0, null, shadowDepth);
            commands->ClearDepthStencilView(shadowDepth, depthFlag, 1, 0);
            Mesh(shadow);
        }

        var unbiased = frame with { GroundAndDepth = frame.GroundAndDepth with { W = 0 } };
        commands->UpdateSubresource((ID3D11Resource*)camera, 0, null, &unbiased, 0, 0);
        viewport.Width = width * scale;
        viewport.Height = height * scale;
        commands->RSSetViewports(1, &viewport);
        var solid = targets.Solid.Target;
        commands->OMSetRenderTargets(1, &solid, null);
        var lighting = shadowView;
        commands->PSSetShaderResources(4, 1, &lighting);
        Screen(ground);

        // Mark samples where a face, hair or another non-clothing surface wins at true depth.
        commands->OMSetRenderTargets(0, null, targets.Depth);
        commands->ClearDepthStencilView(targets.Depth, depthFlag | (uint)D3D11_CLEAR_FLAG.D3D11_CLEAR_STENCIL, 1, 0);
        Mesh(depth, clothing: true);
        commands->OMSetRenderTargets(1, &solid, targets.Depth);
        commands->OMSetDepthStencilState(markVisible, 1);
        Mesh(opaque, clothing: false);
        commands->OMSetDepthStencilState(readOnlyDepth, 0);
        commands->OMSetBlendState(multiply, null, uint.MaxValue);
        Mesh(opaque, eyelids: true);

        var layerTargets = stackalloc ID3D11RenderTargetView*[] { targets.Layers.Target, targets.Transmission.Target };
        var zero = Vector4.Zero;
        var one = Vector4.One;
        commands->ClearRenderTargetView(layerTargets[0], (float*)&zero);
        commands->ClearRenderTargetView(layerTargets[1], (float*)&one);
        commands->OMSetRenderTargets(2, layerTargets, targets.Depth);
        commands->OMSetBlendState(accumulate, null, uint.MaxValue);
        Mesh(transparent, clothing: false);
        commands->OMSetDepthStencilState(maskedReadOnlyDepth, 1);
        Mesh(transparent, clothing: true);

        // Preserve the mask. Only unmarked samples compare clothing and skin with their usual offsets.
        commands->ClearDepthStencilView(targets.Depth, depthFlag, 1, 0);
        commands->UpdateSubresource((ID3D11Resource*)camera, 0, null, &frame, 0, 0);
        commands->OMSetRenderTargets(1, &solid, targets.Depth);
        commands->OMSetBlendState(null, null, uint.MaxValue);
        commands->OMSetDepthStencilState(maskedDepth, 0);
        Mesh(opaque, clothing: true);
        commands->OMSetRenderTargets(2, layerTargets, targets.Depth);
        commands->OMSetBlendState(accumulate, null, uint.MaxValue);
        commands->OMSetDepthStencilState(maskedReadOnlyDepth, 0);
        Mesh(transparent, clothing: true);

        var output = targets.Output.Target;
        viewport.Width = width;
        viewport.Height = height;
        commands->RSSetViewports(1, &viewport);
        commands->OMSetRenderTargets(1, &output, null);
        commands->OMSetDepthStencilState(null, 0);
        commands->OMSetBlendState(null, null, uint.MaxValue);
        var sources = stackalloc ID3D11ShaderResourceView*[]
            { targets.Solid.View, targets.Layers.View, targets.Transmission.View };
        commands->PSSetShaderResources(5, 3, sources);
        Screen(resolve);

        ID3D11CommandList* list = null;
        ThrowExceptionForHR(commands->FinishCommandList(false, &list).Value);
        try { immediate->ExecuteCommandList(list, true); }
        finally { list->Release(); }
        lastView = key;
        return (nint)targets.Output.View;
    }

    private void Screen(ID3D11PixelShader* shader)
    {
        commands->RSSetState(twoSided);
        commands->IASetInputLayout(null);
        commands->VSSetShader(screen, null, 0);
        commands->PSSetShader(shader, null, 0);
        commands->Draw(3, 0);
    }

    private void Mesh(ID3D11PixelShader* shader, bool? clothing = null, bool eyelids = false)
    {
        commands->VSSetShader(vertex, null, 0);
        commands->PSSetShader(shader, null, 0);
        commands->IASetInputLayout(layout);
        var mesh = vertices;
        uint stride = (uint)sizeof(PreviewVertex), offset = 0;
        commands->IASetVertexBuffers(0, 1, &mesh, &stride, &offset);
        var textures = stackalloc ID3D11ShaderResourceView*[6];
        foreach (var part in parts)
        {
            if ((clothing.HasValue && part.IsClothingGroup != clothing.Value) ||
                (part.Kind == PreviewMaterialKind.EyeOcclusion) != eyelids ||
                (shader == transparent && part.Kind == PreviewMaterialKind.Untextured))
                continue;
            commands->RSSetState(part.BothSides ? twoSided : oneSided);
            var material = part.Material;
            commands->VSSetConstantBuffers(1, 1, &material);
            commands->PSSetConstantBuffers(1, 1, &material);
            textures[0] = part.Diffuse;
            textures[1] = part.Normal;
            textures[2] = part.Mask;
            textures[3] = part.Index;
            commands->PSSetShaderResources(0, 4, textures);
            textures[4] = part.Flow;
            textures[5] = part.Catchlight;
            commands->PSSetShaderResources(8, 2, textures + 4);
            commands->Draw(part.Count, part.First);
        }
    }
}
