using Dalamud.Plugin;
using Dalamud.Plugin.Services;
using FFXIVClientStructs.FFXIV.Client.Graphics.Kernel;
using FFXIVClientStructs.FFXIV.Client.Graphics.Scene;
using Lumina.Data.Files;
using static ActorMorpher.Interop.AuRaMaterialDraw;

namespace ActorMorpher.Interop;

internal sealed unsafe class NativeAuRaScales(IGameInteropProvider interop, ISigScanner scanner,
    IObjectTable objects, IDataManager data, IPluginLog log, IDalamudPluginInterface pluginInterface) : IDisposable
{
    private readonly record struct BodyKey(ActorRepresentationKey Actor, nint Human, AuRaBase Source);
    private sealed record PreparedBody(BodyKey Key, AuRaBase Source, Task<AuRaScaleMap?> Pending);
    private PreparedBody? prepared;
    private readonly Dictionary<BodyKey, AuRaBase> bodyPairs = [];
    private readonly HashSet<BodyKey> usedPairs = [];
    private readonly Dalamud.Plugin.Ipc.ICallGateSubscriber<string, int, string> resolvePath =
        pluginInterface.GetIpcSubscriber<string, int, string>("Penumbra.ResolveGameObjectPath");
    private readonly record struct Tint(AuRaBase Source, AuRaColors Colors);
    private readonly Dictionary<AuRaBase, Task<AuRaScaleMap?>> maps = [];
    private readonly Dictionary<Tint, nint> textures = [];
    private readonly HashSet<AuRaBase> usedMaps = [];
#if DEBUG
    private readonly HashSet<(AuRaBase Source, int Slot)> readySlots = [];
#endif
    private readonly HashSet<Tint> usedTextures = [];
    private readonly Dictionary<string, AuRaBase> paths = new(StringComparer.Ordinal);
    private readonly HashSet<ActorRepresentationKey> unavailable = [];
    private readonly HashSet<ActorRepresentationKey> loading = [];
    private AuRaMaterialDraw? draw;
    private bool hookFailed;

    internal bool Unavailable(ActorRepresentationKey actor) => unavailable.Contains(actor);
    internal bool Loading(ActorRepresentationKey actor) => loading.Contains(actor);

    // Follow the managed representation, including GPose copies and newly loaded
    // equipment. A reset removes the binding, exposing the untouched original.
    internal void Update(IReadOnlyList<ActorEntry> actors, uint territory, ActorSnapshot? scalePanel)
    {
        usedMaps.Clear();
        usedTextures.Clear();
        usedPairs.Clear();
        unavailable.Clear();
        loading.Clear();
        Dictionary<Key, Binding>? next = null;
        for (var i = 0; i < actors.Count; ++i)
        {
            var representations = actors[i].Representations;
            for (var j = 0; j < representations.Count; ++j)
            {
                var actor = representations[j];
                if (!actor.IsAppearanceManaged || actor.RepresentationKey.TerritoryId != territory
                    || actor.CurrentAppearance is not { Category: ModelCategory.Human, Customize: [6, ..] } appearance
                    || appearance.CustomizeColors.IsDefaultOrEmpty) continue;
                var colors = AuRaColors.From(appearance.CustomizeColors);
                if (colors == default) continue;
                if (scalePanel?.RepresentationKey == actor.RepresentationKey) scalePanel = null;
                if (hookFailed)
                {
                    unavailable.Add(actor.RepresentationKey);
                    continue;
                }
                var human = (Human*)NativeCustomizeColors.Resolve(objects, actor, out _);
                if (human == null || human->Customize.Race != 6 || human->Models == null)
                {
                    unavailable.Add(actor.RepresentationKey);
                    continue;
                }
                next ??= [];
                Collect(human, actor.RepresentationKey, colors, next);
            }
        }
        // On reset the last active CPU map is still available until cleanup below.
        prepared = PrepareGen3(scalePanel, territory);
        if (next == null && maps.Count == 0 && bodyPairs.Count == 0) return;
        if (next is { Count: > 0 }) draw!.Publish(next);
        else draw?.Stop();
        foreach (var key in textures.Keys)
        {
            if (usedTextures.Contains(key)) continue;
            if (textures.Remove(key, out var texture) && texture != 0)
                ((Texture*)texture)->DecRef();
        }
        foreach (var source in maps.Keys)
            if (!usedMaps.Contains(source)) maps.Remove(source);
#if DEBUG
        readySlots.RemoveWhere(entry => !usedMaps.Contains(entry.Source));
#endif
        foreach (var pair in bodyPairs.Keys)
            if (!usedPairs.Contains(pair)) bodyPairs.Remove(pair);
    }

    private PreparedBody? PrepareGen3(ActorSnapshot? panel, uint territory)
    {
        // Keep the single running load across tab changes and transient model gaps.
        // It can also finish between Resolve deferring a tint and this cleanup.
        if (prepared is { } current && (!current.Pending.IsCompleted
            || (usedMaps.Contains(current.Source) && !maps.ContainsKey(current.Source)))) return current;
        if (panel == null || panel.RepresentationKey.TerritoryId != territory) return null;
        // The editor can resolve a GPose copy directly, outside the managed list.
        var human = (Human*)NativeCustomizeColors.Resolve(objects, panel, out _);
        if (human == null || human->Customize.Race != 6 || human->Models == null) return null;
        for (var slot = 0; slot < human->SlotCount; ++slot)
        {
            var model = human->Models[slot];
            if (model == null || model->Materials == null || model->RenderMaterialCallback != &human->RenderMaterialCallback)
                continue;
            for (var index = 0; index < model->MaterialCount; ++index)
            {
                var material = model->Materials[index];
                if (material == null || material->MaterialResourceHandle == null
                    || AuRaBodyTextures.GetLayout(material->MaterialResourceHandle->FileName.AsSpan()) != AuRaBodyLayout.Gen3
                    || !AuRaBodyTextures.TryFind(material, AuRaBodyLayout.Gen3, out _, out _, out var body)) continue;
                var key = new BodyKey(panel.RepresentationKey, (nint)human, body);
                if (prepared?.Key == key) return prepared;
                // Do not populate the active comparison cache from a speculative lookup.
                var source = bodyPairs.TryGetValue(key, out var active) ? active : ResolveOtherClan(key);
                if (!maps.TryGetValue(source, out var pending))
                    pending = prepared is { } prior && prior.Source == source ? prior.Pending : Task.Run(() => Load(source));
                return new(key, source, pending);
            }
        }
        return null;
    }

    private void Collect(Human* human, ActorRepresentationKey actor, AuRaColors colors, Dictionary<Key, Binding> next)
    {
        var found = false;
        for (var slot = 0; slot < human->SlotCount; ++slot)
        {
            var model = human->Models[slot];
            if (model == null || model->Materials == null) continue;
            for (var index = 0; index < model->MaterialCount; ++index)
            {
                var material = model->Materials[index];
                if (material == null) continue;
                var matched = false;
                var layout = material->MaterialResourceHandle != null
                    ? AuRaBodyTextures.GetLayout(material->MaterialResourceHandle->FileName.AsSpan())
                    : AuRaBodyLayout.Vanilla;
                int first = 0, normal = -1;
                AuRaBase body = default;
                if (layout != AuRaBodyLayout.Vanilla
                    && AuRaBodyTextures.TryFind(material, layout, out var diffuse, out var mask, out body))
                {
                    first = diffuse;
                    normal = mask;
                }
                for (var i = first; material->Textures != null && i < material->TextureCount; ++i)
                {
                    if (body.UsesBodyMap && i != first) break;
                    var handle = material->Textures[i].Texture;
                    if (handle == null || handle->Texture == null) continue;
                    var original = (nint)handle->Texture;
                    if (body.UsesBodyMap && original != body.BaseTexture) break;
                    var source = body;
                    if (!source.UsesBodyMap)
                    {
                        ReadOnlySpan<byte> name = handle->FileName.AsSpan();
                        if (!name.StartsWith("chara/human/c1"u8) || !name.EndsWith("_base.tex"u8)) continue;
                        var path = handle->FileName.ToString();
                        if (!paths.TryGetValue(path, out source))
                        {
                            if (!AuRaBase.TryIdentify(path, out source)) continue;
                            paths.Add(path, source);
                        }
                    }
                    if (source.IsFace && (material->MaterialResourceHandle == null
                        || !AuRaBase.IsFaceOrHorn(material->MaterialResourceHandle->FileName.AsSpan()))) continue;
                    matched = true;
                    // Render models are owned by their CharacterBase callback, even when
                    // two actors use exactly the same material and texture handles.
                    if (model->RenderMaterialCallback != &human->RenderMaterialCallback)
                    {
                        unavailable.Add(actor);
                        break;
                    }
                    found = true;
                    if (source.UsesBodyMap) source = WithOtherClan(new(actor, (nint)human, source));
                    var texture = Resolve(new(source, colors), actor, slot);
                    if (texture != 0)
                    {
                        if (next.Count == 0 && !StartDraw(actor)) return;
                        next[new((nint)model, (nint)material)] = new((nint)model->RenderMaterialCallback,
                            i, (nint)handle, original, texture, normal, source.NormalTexture);
                    }
                    break;
                }
                // A covered body part can have no material at all. Report a missing
                // texture on a present material even if another part was resolved.
                // The _a filename alone also matches vanilla and unrelated replacements.
                if (!matched && (layout is AuRaBodyLayout.Gen3 or AuRaBodyLayout.Bibo || (material->MaterialResourceHandle != null
                    && ExpectsTint(material->MaterialResourceHandle->FileName.AsSpan(), colors))))
                    unavailable.Add(actor);
            }
        }
        if (!found) unavailable.Add(actor);
    }

    // Resolve the comparison map once per loaded pair on the framework thread.
    // The actual actor and both textures may change independently in GPose.
    private AuRaBase WithOtherClan(BodyKey key)
    {
        usedPairs.Add(key);
        if (bodyPairs.TryGetValue(key, out var cached)) return cached;
        return bodyPairs[key] = ResolveOtherClan(key);
    }

    private AuRaBase ResolveOtherClan(BodyKey key)
    {
        string? other = null;
        try
        {
            if (resolvePath.HasFunction)
                other = AuRaBodyTextures.OtherClan(key.Source, key.Actor.ObjectIndex, resolvePath.InvokeFunc);
        }
        catch (Exception error)
        {
            log.Debug("Au Ra comparison path unavailable ({Reason}).", error.GetType().Name);
        }
        return key.Source with { OtherClanPath = other };
    }

    private bool StartDraw(ActorRepresentationKey actor)
    {
        try
        {
            draw ??= new(interop, scanner);
            draw.Start();
            return true;
        }
        catch (Exception error)
        {
            draw?.Dispose();
            draw = null;
            hookFailed = true;
            unavailable.Add(actor);
            log.Warning("Au Ra material binding unavailable ({Reason}).", error.GetType().Name);
            return false;
        }
    }

    internal static bool ExpectsTint(ReadOnlySpan<byte> path, AuRaColors colors)
    {
        if (!path.StartsWith("chara/human/c1301/obj/"u8) && !path.StartsWith("chara/human/c1401/obj/"u8))
            return false;
        return colors != default && (path.IndexOf("/obj/tail/"u8) >= 0 || path.IndexOf("/obj/body/"u8) >= 0
            || (path.IndexOf("/obj/face/"u8) >= 0 && AuRaBase.IsFaceOrHorn(path)));
    }

    internal static Task<AuRaScaleMap?>? AcquireMap(AuRaBase source, AuRaBase? preparedSource,
        Task<AuRaScaleMap?>? pending, Func<AuRaBase, AuRaScaleMap?> load)
    {
        if (pending != null && preparedSource == source)
        {
            // Only a subsequent frame that still requests the tint may start a
            // normal load if preparation fails or the comparison was unavailable.
            if (!pending.IsCompleted) return null;
            if (pending.IsCompletedSuccessfully && pending.Result is { } map
                && (source.OtherClanPath == null || map.UsesComparison)) return pending;
        }
        return Task.Run(() => load(source));
    }

    private nint Resolve(Tint tint, ActorRepresentationKey actor, int slot)
    {
        usedMaps.Add(tint.Source);
        if (!maps.TryGetValue(tint.Source, out var pending))
        {
            var source = tint.Source;
            pending = AcquireMap(source, prepared?.Source, prepared?.Pending, Load);
            if (pending != null) maps.Add(source, pending);
        }
        if (pending == null || !pending.IsCompleted)
        {
            loading.Add(actor);
            return 0;
        }
        usedTextures.Add(tint);
        if (!textures.TryGetValue(tint, out var texture))
        {
            var map = pending.GetAwaiter().GetResult();
            texture = map == null ? 0 : Upload(map, tint.Colors);
            textures.Add(tint, texture);
        }
#if DEBUG
        if (tint.Source.UsesBodyMap && texture != 0 && readySlots.Add((tint.Source, slot))
            && pending.GetAwaiter().GetResult() is { } ready)
            log.Information("Au Ra {Layout} scale texture ready (slot={Slot}, {Width}x{Height}, paired={Paired}).",
                tint.Source.Layout, slot, ready.Width, ready.Height, ready.UsesComparison);
#endif
        if (texture == 0) unavailable.Add(actor);
        return texture;
    }

    private AuRaScaleMap? Load(AuRaBase source)
    {
        try
        {
            return AuRaScaleMap.Load(source, path =>
            {
                if (!source.UsesBodyMap) return data.GetFile<TexFile>(path);
                try { return data.GameData.GetFileFromDisk<TexFile>(path, Path.GetFileName(path)); }
                catch (Exception error) when (path == source.OtherClanPath)
                {
                    log.Debug("Au Ra comparison texture unavailable ({Reason}).", error.GetType().Name);
                    return null;
                }
            });
        }
        catch (Exception error)
        {
            log.Warning("Could not load Au Ra scale maps ({Reason}).", error.GetType().Name);
            return null;
        }
    }

    private static nint Upload(AuRaScaleMap map, AuRaColors colors)
    {
        fixed (byte* pixels = map.Tint(colors.Body, colors.Highlight))
        {
            var texture = Texture.CreateTexture2D(map.Width, map.Height, 1, TextureFormat.B8G8R8A8_UNORM,
                TextureFlags.TextureType2D | TextureFlags.Managed | TextureFlags.Immutable, 7);
            if (texture == null) return 0;
            if (texture->InitializeContents(pixels)) return (nint)texture;
            texture->DecRef();
            return 0;
        }
    }

    public void Dispose()
    {
        prepared = null;
        draw?.Dispose();
        foreach (var texture in textures.Values)
            if (texture != 0) ((Texture*)texture)->DecRef();
        textures.Clear();
        maps.Clear();
        bodyPairs.Clear();
    }
}
