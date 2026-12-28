using Dalamud.Hooking;
using Dalamud.Plugin.Services;
using FFXIVClientStructs.FFXIV.Client.Graphics.Kernel;
using FFXIVClientStructs.FFXIV.Client.Graphics.Render;
using FFXIVClientStructs.FFXIV.Client.System.Resource.Handle;

namespace ActorMorpher.Interop;

// OnRenderMaterial only selects the shader. Texture binding happens AFTER it
// returns, inside the same mesh draw. Scope the model to that entire call.
internal sealed unsafe class AuRaMaterialDraw : IDisposable
{
    private const string DrawMeshSignature = "40 55 53 56 57 41 54 41 55 41 56 41 57 48 8D 6C 24 F8 48 81 EC 08 01 00 00 48 8B 05 ?? ?? ?? ?? 48 33 C4 48 89 45 F0 65 48 8B 04 25 58 00 00 00 48 8B D9 8B 0D ?? ?? ?? ?? 4D 8B E8 41 8B F1 4C 8B FA";
    private const string BindMaterialSignature = "48 89 5C 24 08 48 89 6C 24 10 48 89 74 24 18 48 89 7C 24 20 41 54 41 56 41 57 48 83 EC 20 44 8B 05 ?? ?? ?? ?? 48 8B F2 65 48 8B 04 25 58 00 00 00 48 8B D9 4C 8B 35 ?? ?? ?? ?? BD ?? ?? ?? ?? 4A 8B 3C C0 48 03 EF";

    private delegate void DrawMesh(ModelRenderer* renderer, ModelRenderer.OnRenderModelParams* parameters,
        void* geometry, uint mesh);
    private delegate void BindMaterial(void* shader, Material* material);
    private readonly Hook<DrawMesh> draw;
    private readonly Hook<BindMaterial> bind;

    internal readonly record struct Key(nint Model, nint Material);
    internal readonly record struct Binding(nint Callback, int Index, nint Handle, nint Source, nint Replacement,
        int NormalIndex = -1, nint NormalSource = 0);
    private readonly object sync = new();
    private Dictionary<Key, Binding> active = [];
    [ThreadStatic] private static Model* current;
    [ThreadStatic] private static Texture* held;

    public AuRaMaterialDraw(IGameInteropProvider interop, ISigScanner scanner)
    {
        var drawAddress = scanner.ScanText(DrawMeshSignature);
        var bindAddress = scanner.ScanText(BindMaterialSignature);
        draw = interop.HookFromAddress<DrawMesh>(drawAddress, Draw);
        try
        {
            bind = interop.HookFromAddress<BindMaterial>(bindAddress, Bind);
        }
        catch
        {
            draw.Dispose();
            throw;
        }
    }

    internal void Start()
    {
        if (draw.IsEnabled) return;
        bind.Enable();
        draw.Enable();
    }

    // The framework owns all textures in the published set. A draw holds an
    // extra kernel reference while it records commands, including nested draws.
    // The kernel queues zero-ref textures for deferred destruction.
    internal void Publish(Dictionary<Key, Binding> next)
    {
        lock (sync) Volatile.Write(ref active, next);
    }

    internal void Stop()
    {
        if (!draw.IsEnabled) return;
        Publish([]);
        draw.Disable();
        bind.Disable();
    }

    private void Draw(ModelRenderer* renderer, ModelRenderer.OnRenderModelParams* parameters,
        void* geometry, uint mesh)
    {
        var outer = current;
        var previous = held;
        current = parameters == null ? null : parameters->Model;
        held = null;
        try { draw.Original(renderer, parameters, geometry, mesh); }
        finally
        {
            if (held != null) held->DecRef();
            held = previous;
            current = outer;
        }
    }

    private void Bind(void* shader, Material* material)
    {
        var model = current;
        var key = new Key((nint)model, (nint)material);
        if (model != null && material != null && held == null
            && Volatile.Read(ref active).ContainsKey(key))
        {
            Binding value;
            lock (sync)
            {
                if (active.TryGetValue(key, out value) && Matches(model, material, value))
                {
                    held = (Texture*)value.Replacement;
                    held->IncRef();
                }
            }
            if (held != null)
            {
                // The binder reads the entry array and handle synchronously and
                // enqueues only the kernel texture. Never modify a shared handle.
                var entries = stackalloc Material.TextureEntry[material->TextureCount];
                var copy = *material;
                var handle = *material->Textures[value.Index].Texture;
                Substitute(&copy, entries, &handle, value.Index, held);
                bind.Original(shader, &copy);
                return;
            }
        }
        bind.Original(shader, material);
    }

    internal static bool Matches(Model* model, Material* material, Binding binding)
        => (nint)model->RenderMaterialCallback == binding.Callback
            && (uint)binding.Index < material->TextureCount && material->Textures != null
            && (nint)material->Textures[binding.Index].Texture == binding.Handle
            && (nint)material->Textures[binding.Index].Texture->Texture == binding.Source
            && (binding.NormalIndex < 0
                || ((uint)binding.NormalIndex < material->TextureCount
                    && material->Textures[binding.NormalIndex].Texture != null
                    && (nint)material->Textures[binding.NormalIndex].Texture->Texture == binding.NormalSource));

    internal static void Substitute(Material* copy, Material.TextureEntry* entries,
        TextureResourceHandle* handle, int index, Texture* texture)
    {
        copy->TexturesSpan.CopyTo(new Span<Material.TextureEntry>(entries, copy->TextureCount));
        copy->Textures = entries;
        entries[index].Texture = handle;
        handle->Texture = texture;
    }

    public void Dispose()
    {
        Publish([]);
        draw.Dispose();
        bind.Dispose();
    }
}
