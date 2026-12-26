using System.Buffers.Binary;
using System.Numerics;

namespace ActorMorpher.Preview;

// Runs on the preview worker. The MDL cache contains the unposed, PBD-adjusted geometry.
internal sealed class PreviewPose(
    Func<string, byte[]?> read,
    Func<string, IReadOnlyDictionary<string, Matrix4x4>?> load,
    Func<string, IReadOnlyDictionary<string, string>?> parents)
{
    private readonly Dictionary<string, byte[]?> templates = new(StringComparer.Ordinal);
    private static readonly IReadOnlyDictionary<string, string> NoParents = new Dictionary<string, string>();

    // Parent maps are looked up lazily once per model, including an absent EST or SKLB.
    private struct Attachment
    {
        public string? Table, Slot;
        public char Prefix;
        public ushort Set, Race, SharedHairRace;
        public IReadOnlyDictionary<string, string>? Primary, Shared;

        public readonly bool FollowsHead(string bone)
            => Prefix is 'f' or 'h' or 'm'
                || Prefix == 't' && bone.StartsWith("j_ex_met_", StringComparison.Ordinal);
    }

    internal IReadOnlyList<ModelPreviewCpuModel> Apply(
        ModelPreviewAssetReport assets, IReadOnlyList<ModelPreviewCpuModel> models, CancellationToken token = default)
    {
        var path = assets.Assets.FirstOrDefault(static asset =>
            asset.Kind == ModelPreviewAssetKind.Skeleton && asset.IsPresent)?.Path;
        if (path is null || (assets.HumanTargetCode != 0
                && !path.StartsWith($"chara/human/c{assets.HumanTargetCode:D4}/skeleton/", StringComparison.Ordinal))
            || load(path) is not { } offsets)
            return models;

        var posed = new ModelPreviewCpuModel[models.Count];
        var hasHead = offsets.TryGetValue("j_kao", out var head);
        for (var i = 0; i < models.Count; i++)
        {
            var model = models[i];
            var meshes = new ModelPreviewCpuMesh[model.Meshes.Count];
            var extra = assets.Category == ModelCategory.Human
                ? AttachmentFor(model.SourcePath, assets.HumanTargetCode) : default;
            for (var j = 0; j < meshes.Length; j++)
            {
                token.ThrowIfCancellationRequested();
                if (PoseMesh(model.Meshes[j], offsets, ref extra, hasHead ? head : null) is not { } mesh)
                    return models;
                meshes[j] = mesh;
            }
            var bounds = meshes[0].Bounds;
            for (var j = 1; j < meshes.Length; j++)
                bounds = bounds.Union(meshes[j].Bounds);
            posed[i] = model with { Meshes = meshes, Bounds = bounds };
        }
        return posed;
    }

    private ModelPreviewCpuMesh? PoseMesh(ModelPreviewCpuMesh mesh, IReadOnlyDictionary<string, Matrix4x4> offsets,
        ref Attachment extra, Matrix4x4? head)
    {
        if (mesh.Bones is not { Count: > 0 } bones || mesh.Skin is not { } skin || skin.Length != mesh.Vertices.Length)
            return null;
        var palette = new (bool Checked, Matrix4x4? Transform)[bones.Count];
        var vertices = (ModelPreviewVertex[])mesh.Vertices.Clone();
        var used = new bool[vertices.Length];
        var min = new Vector3(float.PositiveInfinity);
        var max = new Vector3(float.NegativeInfinity);
        // Variant and face filters leave unreferenced vertices in the original buffers.
        foreach (var index in mesh.Indices)
        {
            if (used[index])
                continue;
            used[index] = true;
            ref readonly var binding = ref skin[index];
            var blend = default(Matrix4x4);
            float total = 0;
            bool missingAttachment = false;
            for (var k = 0; k < binding.Count; k++)
            {
                var weight = binding.Weight(k);
                if (weight == 0)
                    continue;
                var bone = binding.Indices[k];
                if (!float.IsFinite(weight) || weight < 0 || bone >= bones.Count)
                    return null;
                ref var entry = ref palette[bone];
                if (!entry.Checked)
                {
                    var name = bones[bone];
                    if (offsets.TryGetValue(name, out var resolved) || TryAttachment(name, ref extra, offsets, out resolved))
                        entry.Transform = resolved;
                    else if (!extra.FollowsHead(name))
                        return null;
                    entry.Checked = true;
                }
                if (entry.Transform is not { } transform)
                {
                    missingAttachment = true;
                    continue;
                }
                blend += transform * weight;
                total += weight;
            }
            if (total > 0)
                blend *= 1.0f / total;
            else if (missingAttachment && head.HasValue)
                blend = head.Value;
            else
                return null;
            if (!Matrix4x4.Invert(blend, out var inverse))
                return null;
            var vertex = vertices[index];
            var position = Vector3.Transform(vertex.Position, blend);
            var normal = Vector3.Normalize(Vector3.TransformNormal(vertex.Normal, Matrix4x4.Transpose(inverse)));
            if (!float.IsFinite(position.LengthSquared()) || !float.IsFinite(normal.LengthSquared()))
                return null;
            vertices[index] = vertex with
            {
                Position = position, Normal = normal, HairFlow = Vector3.TransformNormal(vertex.HairFlow, blend),
            };
            min = Vector3.Min(min, position);
            max = Vector3.Max(max, position);
        }
        return mesh with { Vertices = vertices, Bounds = new ModelPreviewBounds(min, max) };
    }

    private static bool TryParentTransform(string name, IReadOnlyDictionary<string, string> extra,
        IReadOnlyDictionary<string, Matrix4x4> offsets, out Matrix4x4 transform)
    {
        // Extra bones retain their local bind pose, so inherit the first animated ancestor's offset.
        for (var depth = 0; depth < extra.Count && extra.TryGetValue(name, out var parent); depth++)
        {
            if (offsets.TryGetValue(parent, out transform))
                return true;
            name = parent;
        }
        transform = default;
        return false;
    }

    private static Attachment AttachmentFor(string? path, ushort race)
    {
        var name = Path.GetFileNameWithoutExtension(path.AsSpan());
        if (race == 0 || name.Length < 14 || name[0] != 'c' || !ushort.TryParse(name[1..5], out var source)
            || !ushort.TryParse(name[6..^4], out var set))
            return default;
        var (table, slot, prefix) = name[^4..] switch
        {
            "_fac" when name[5] == 'f' => ("faceskeletontemplate", "face", 'f'),
            "_hir" when name[5] == 'h' => ("hairskeletontemplate", "hair", 'h'),
            "_met" when name[5] == 'e' => ("extra_met", "met", 'm'),
            "_top" when name[5] == 'e' => ("extra_top", "top", 't'),
            _ => (null, null, default(char)),
        };
        return new Attachment
        {
            Table = table,
            Slot = slot,
            Prefix = prefix,
            Set = set,
            Race = prefix is 'm' or 't' ? source : race,
            SharedHairRace = prefix == 'h' && source != race ? source : (ushort)0,
        };
    }

    private bool TryAttachment(string name, ref Attachment extra,
        IReadOnlyDictionary<string, Matrix4x4> offsets, out Matrix4x4 transform)
    {
        transform = default;
        if (extra.Table is null)
            return false;
        extra.Primary ??= ExtraParents(extra, extra.Race) ?? NoParents;
        if (TryParentTransform(name, extra.Primary, offsets, out transform))
            return true;
        // Shared hair can have bones absent from the wearer's same-numbered template.
        if (extra.SharedHairRace == 0)
            return false;
        extra.Shared ??= ExtraParents(extra, extra.SharedHairRace) ?? NoParents;
        return TryParentTransform(name, extra.Shared, offsets, out transform);
    }

    private IReadOnlyDictionary<string, string>? ExtraParents(in Attachment extra, ushort race)
    {
        var table = extra.Table!;
        if (!templates.TryGetValue(table, out var data))
        {
            try
            {
                templates[table] = data = read($"chara/xls/charadb/{table}.est");
            }
            catch (Exception error) when (error is not OperationCanceledException)
            {
                // Without its template the extra skeleton cannot be matched.
                return null;
            }
        }
        if (data is not { Length: >= 4 })
            return null;
        var count = BinaryPrimitives.ReadInt32LittleEndian(data);
        if (count <= 0 || count > (data.Length - 4) / 6)
            return null;
        var key = (uint)race << 16 | extra.Set;
        for (var i = 0; i < count; i++)
        {
            if (BinaryPrimitives.ReadUInt32LittleEndian(data.AsSpan(4 + i * 4)) != key)
                continue;
            var id = BinaryPrimitives.ReadUInt16LittleEndian(data.AsSpan(4 + count * 4 + i * 2));
            return id == 0 ? null : parents(
                $"chara/human/c{race:D4}/skeleton/{extra.Slot}/{extra.Prefix}{id:D4}/skl_c{race:D4}{extra.Prefix}{id:D4}.sklb");
        }
        return null;
    }
}
