namespace ActorMorpher.Preview;

public sealed class SoftwareModelPreviewBackend(
    Func<ModelSearchEntry, ModelPreviewAssetReport> resolveAssets,
    Func<string, byte, ushort, byte, ModelPreviewCpuModel?> loadModel,
    Func<string, bool>? showBackfaces = null,
    Func<string, bool>? isBodySkin = null,
    Func<string, bool>? isLowerBodyEquipment = null,
    ModelPreviewGeometryInspector? geometryInspector = null,
    Func<ModelSearchEntry, ModelPreviewGeometryReport?>? getGeometry = null,
    Action<ModelSearchEntry, ModelPreviewGeometryReport>? publishGeometry = null,
    Func<ModelSearchEntry?, ModelPreviewTextureContext>? createContext = null,
    Func<string, ModelPreviewTextureContext, CancellationToken, ModelPreviewTexturePayload?>? loadTexture = null,
    IDiagnosticLog? diagnostics = null,
    Func<ModelPreviewAssetReport, IReadOnlyList<ModelPreviewCpuModel>, CancellationToken,
        IReadOnlyList<ModelPreviewCpuModel>>? applyPose = null) : IModelPreviewBackend
{
    private readonly SoftwareModelPreviewSceneBuilder sceneBuilder = new(showBackfaces, isBodySkin, isLowerBodyEquipment);
    private readonly GpuPreviewRenderer renderer = new();
    private ModelPreviewSelectionKey? selection;
    private SoftwareModelPreviewView? view;
    private Request? requested;
    private Task? worker;
    private CancellationTokenSource? cancellation;
    private long generation;
    private bool disposed;

    public ModelPreviewSnapshot Snapshot { get; private set; }
        = new(0, ModelPreviewState.Idle, null, "Select a model to inspect its preview status.");

    internal PreviewRenderData? RenderData { get; private set; }

    public void Select(ModelSearchEntry? model)
    {
        // A suspension may arrive during the debounce, after the old model was already dropped.
        if (model is null)
            renderer.Clear();
        ChangeSelection(model);
    }

    public void CancelForReplacement() => ChangeSelection(null);

    private void ChangeSelection(ModelSearchEntry? model)
    {
        var next = ModelPreviewSelectionKey.From(model);
        if (disposed || selection == next)
            return;
        selection = next;
        generation++;
        cancellation?.Cancel();
        requested = null;
        view = null;
        RenderData = null;
        renderer.ClearModel();
        if (model is null)
        {
            Snapshot = new(generation, ModelPreviewState.Idle, null, "Select a model to inspect its preview status.");
            return;
        }
        requested = new Request(model, resolveAssets(model), getGeometry?.Invoke(model) is null);
        Snapshot = new(generation, ModelPreviewState.Loading, model.ModelId, "Preparing the selected model preview...");
        Process();
    }

    public void Process()
    {
        if (requested is not { } request || worker is { IsCompleted: false })
            return;

        cancellation?.Dispose();
        cancellation = null;
        worker = null;
        if (!request.Started)
        {
            request.Started = true;
            cancellation = new CancellationTokenSource();
            var token = cancellation.Token;
            worker = Task.Run(() => Prepare(request, token));
            return;
        }

        // A replacement has its own request even when it has the same model and source.
        // Only the current request can reach publication, after its worker has exited.
        requested = null;
        if (request.Geometry is { } geometry)
            publishGeometry?.Invoke(request.Model, geometry);
        if (request.Error is { } error)
            diagnostics?.Error(DiagnosticEventIds.PreviewStateChanged, DiagnosticCategory.ModelSearch,
                "Model preview preparation failed.", error);
        if (request.View is null)
        {
            Snapshot = new(generation, ModelPreviewState.Failed, request.Model.ModelId,
                "No renderable static model geometry is available.");
            return;
        }
        view = request.View;
        RenderData = request.RenderData;
        Snapshot = new(generation, ModelPreviewState.Ready, request.Model.ModelId, "Static 3D preview ready.");
    }

    private void Prepare(Request request, CancellationToken token)
    {
        try
        {
            token.ThrowIfCancellationRequested();
            if (request.Inspect)
                request.Geometry = geometryInspector?.Inspect(request.Assets, token);
            var scene = BuildScene(request.Model, request.Assets, token);
            if (scene is null)
                return;

            token.ThrowIfCancellationRequested();
            var textures = new Dictionary<string, ModelPreviewTexturePayload?>(StringComparer.Ordinal);
            if (loadTexture is not null)
            {
                var context = createContext?.Invoke(request.Model) ?? ModelPreviewTextureContext.Default;
                foreach (var triangle in scene.Triangles)
                {
                    token.ThrowIfCancellationRequested();
                    var path = triangle.MaterialPath;
                    if (string.IsNullOrWhiteSpace(path) || !textures.TryAdd(path, null))
                        continue;
                    try
                    {
                        textures[path] = loadTexture(path, context, token);
                    }
                    catch (Exception) when (!token.IsCancellationRequested)
                    {
                        // Keep the original untextured drawing for a missing or malformed material.
                    }
                }
            }
            token.ThrowIfCancellationRequested();
            request.RenderData = renderer.Prepare(scene, textures, token);
            request.View = DefaultView(scene);
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested)
        {
        }
        catch (Exception exception)
        {
            request.Error = exception;
        }
    }

    private SoftwareModelPreviewScene? BuildScene(ModelSearchEntry model, ModelPreviewAssetReport assets,
        CancellationToken token)
    {
        var models = new List<ModelPreviewCpuModel>();
        var requiredModelFailed = false;
        var facialFeatures = model.Category == ModelCategory.Human
            && model.HumanAppearance is { Customize.Length: > 12 }
                ? model.HumanAppearance.Customize[12]
                : (byte)0;
        foreach (var asset in assets.Assets.Where(static asset =>
                     asset.Kind == ModelPreviewAssetKind.Model && asset.IsPresent && asset.Path is not null))
        {
            token.ThrowIfCancellationRequested();
            try
            {
                if (loadModel(asset.Path!, asset.MaterialVariant, assets.HumanTargetCode, facialFeatures) is { } loaded)
                    models.Add(loaded);
            }
            catch (Exception) when (!token.IsCancellationRequested)
            {
                requiredModelFailed |= asset.IsRequired;
                // A malformed optional part must not suppress other valid model parts.
            }
        }
        token.ThrowIfCancellationRequested();
        if (models.Count == 0 || requiredModelFailed)
            return null;
        var posed = applyPose?.Invoke(assets, models, token) ?? models;
        token.ThrowIfCancellationRequested();
        // Optional assets can be missing. Match the posed models by source, not by list index.
        ModelPreviewBounds? face = null;
        foreach (var part in posed)
        {
            if (part.SourcePath is { } path && assets.Assets.Any(asset =>
                asset.Kind == ModelPreviewAssetKind.Model && asset.IsPresent && asset.Path == path
                && (model.Category, asset.Label) is (ModelCategory.Human, "Face") or (ModelCategory.Demihuman, "Head")))
                face = face?.Union(part.Bounds) ?? part.Bounds;
        }
        return sceneBuilder.Build(posed) with { FaceBounds = face is { IsValid: true } ? face : null };
    }

    public SoftwareModelPreviewView? GetView() => view;

    internal nint Render(nint deviceHandle, int width, int height)
    {
        if (view is not { } current || RenderData is not { } data)
            return 0;
        try
        {
            return renderer.Render(deviceHandle, data, current, width, height);
        }
        catch (Exception error)
        {
            view = null;
            RenderData = null;
            renderer.Clear();
            Snapshot = new(generation, ModelPreviewState.Failed, Snapshot.ModelId, "The model preview could not be rendered.");
            diagnostics?.Error(DiagnosticEventIds.PreviewStateChanged, DiagnosticCategory.ModelSearch,
                Snapshot.Status, error);
            return 0;
        }
    }

    public void Orbit(float deltaX, float deltaY)
    {
        if (view is not { } current || !float.IsFinite(deltaX) || !float.IsFinite(deltaY))
            return;
        view = current with
        {
            Yaw = MathF.IEEERemainder(current.Yaw + deltaX * 0.012f, MathF.Tau),
            Pitch = Math.Clamp(current.Pitch + deltaY * 0.012f, -1.35f, 1.35f),
        };
    }

    public void AdjustZoom(float wheelDelta)
    {
        if (view is not { } current || !float.IsFinite(wheelDelta))
            return;
        view = current with { Zoom = Math.Clamp(current.Zoom * MathF.Exp(wheelDelta * 0.12f), 0.35f, 3.0f) };
    }

    public void ResetCamera()
    {
        if (view is { } current)
            view = DefaultView(current.Scene);
    }

    public void FocusFace()
    {
        if (view is { Scene.FaceBounds: not null } current)
            view = new SoftwareModelPreviewView(current.Scene, 0, -0.12f, 1) { IsFace = true };
    }

    public void Dispose()
    {
        if (disposed)
            return;
        Select(null);
        disposed = true;
        worker?.GetAwaiter().GetResult();
        cancellation?.Dispose();
        renderer.Dispose();
    }

    private static SoftwareModelPreviewView DefaultView(SoftwareModelPreviewScene scene)
        => new(scene, 0.0f, 0.08f, 1.0f);

    private sealed record Request(ModelSearchEntry Model, ModelPreviewAssetReport Assets, bool Inspect)
    {
        public bool Started;
        public ModelPreviewGeometryReport? Geometry;
        public SoftwareModelPreviewView? View;
        public PreviewRenderData? RenderData;
        public Exception? Error;
    }
}
