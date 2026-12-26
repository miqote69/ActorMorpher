namespace ActorMorpher.Preview;

internal sealed class GpuPreviewRenderer : IDisposable
{
    private readonly Lazy<PreviewShaders> shaders = new();
    private bool drawMethodsPrepared;
    private PreviewPipeline? pipeline;

    // The worker only touches managed data, even when selection changes during preparation.
    internal PreviewRenderData Prepare(SoftwareModelPreviewScene scene,
        IReadOnlyDictionary<string, ModelPreviewTexturePayload?> textures, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        var data = new PreviewRenderData(scene, textures, shaders.Value, token);
        if (!drawMethodsPrepared)
        {
            // Only the single preparation worker enters here. No D3D methods are invoked.
            try { PreviewPipeline.PrepareDrawMethods(token); }
            catch (Exception) when (!token.IsCancellationRequested)
            {
                // Pre-JIT is optional. The runtime can still compile on first use.
            }
            drawMethodsPrepared = true;
        }
        token.ThrowIfCancellationRequested();
        return data;
    }

    // The returned SRV is borrowed until the next resize, replacement or Clear.
    internal nint Render(nint deviceHandle, PreviewRenderData data, SoftwareModelPreviewView view, int width, int height)
    {
        try
        {
            pipeline ??= new PreviewPipeline(deviceHandle, data.Shaders);
            if (pipeline.DeviceHandle != deviceHandle)
                throw new InvalidOperationException("The preview device has changed.");
            if (pipeline.Data != data)
                pipeline.SetModel(data);
            return pipeline.Draw(view, width, height);
        }
        catch
        {
            Clear();
            throw;
        }
    }

    internal void ClearModel() => pipeline?.ClearModel();

    internal void Clear()
    {
        pipeline?.Dispose();
        pipeline = null;
    }

    public void Dispose() => Clear();
}
