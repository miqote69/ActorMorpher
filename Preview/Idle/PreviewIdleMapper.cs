using System.Numerics;
using System.Runtime.InteropServices;

namespace ActorMorpher.Preview;

internal sealed partial class PreviewIdleSource
{
    private readonly record struct Pair(int Source, float Ratio);

    // A human SKLB can name up to four donor skeletons. The variant name is the
    // zero-based header slot. Only a unique same-body donor or an identical rig
    // distinguishes an idle when the target has no resident PAP of its own.
    private Matrix4x4[]? MappedIdle(Skeleton target, ref PreviewHavok tags, byte[] sklb, int header, int model)
    {
        int slot = -1, id = -1, count = 0;
        for (int i = 0; i < 4; ++i)
        {
            int candidate = I32(sklb, header + 4 * (i + 1));
            if (candidate is <= 0 or > 9999 || candidate % 100 != model % 100) continue;
            slot = i;
            id = candidate;
            ++count;
        }
        if (count > 1)
        {
            slot = -1;
            for (int i = 0; i < 4; ++i)
            {
                int candidate = I32(sklb, header + 4 * (i + 1));
                if (candidate is <= 0 or > 9999 || candidate % 100 != model % 100) continue;
                var mappings = tags.Mappers(i);
                if (mappings.Count == 0 || !SameBind(Body(mappings[0].Source), target)) continue;
                if (slot >= 0) return null;
                slot = i;
                id = candidate;
            }
        }
        if (slot < 0) return null;
        string code = $"c{id:D4}";
        string root = $"chara/human/{code}";
        if (read($"{root}/skeleton/base/b0001/skl_{code}b0001.sklb") is not { } data) return null;
        var sourceTags = Open(data, out var sourceId, out _);
        if (sourceId != id) return null;
        var source = Body(sourceTags.Skeleton());
        Pair[]? pairs = null;
        foreach (var (embedded, mapping) in tags.Mappers(slot))
        {
            if (!SameBind(Body(embedded), source)) return null;
            var current = ReadPairs(mapping, source, target);
            if (pairs != null && !pairs.AsSpan().SequenceEqual(current)) return null;
            pairs = current;
        }
        if (pairs == null || count > 1 && pairs.Any(p => p.Ratio != 1)) return null;
        var pap = read($"{root}/animation/a0001/bt_common/resident/idle.pap");
        var pose = Decode(source, pap, id, code);
        return pose == null ? null : Transfer(source, target, pairs, pose);
    }

    private static bool SameBind(Skeleton a, Skeleton b)
    {
        if (!a.Names.AsSpan().SequenceEqual(b.Names) || !a.Parent.AsSpan().SequenceEqual(b.Parent)) return false;
        // Embedded and standalone rigs can differ by a few float rounding units.
        var x = MemoryMarshal.Cast<Matrix4x4, float>(a.Bind.AsSpan());
        var y = MemoryMarshal.Cast<Matrix4x4, float>(b.Bind.AsSpan());
        for (int i = 0; i < x.Length; ++i)
            if (!(Math.Abs(x[i] - y[i]) <= 1e-5f)) return false;
        return true;
    }

    private static Pair[] ReadPairs(PreviewHavok.Item mapping, Skeleton source, Skeleton target)
    {
        var a = (int[])mapping["boneA"];
        var b = (int[])mapping["boneB"];
        var data = MemoryMarshal.Cast<byte, float>(((ReadOnlyMemory<byte>)mapping["aFromBTransform"]).Span);
        if (a.Length != target.Names.Length || b.Length != a.Length || data.Length != 12 * a.Length)
            throw new InvalidDataException("incomplete mapping");
        var pairs = new Pair[b.Length];
        for (int i = 0; i < b.Length; i++)
        {
            float ratio = data[i * 12 + 8];
            if (source.Names[a[i]] != target.Names[b[i]] || pairs[b[i]].Ratio != 0 ||
                !float.IsFinite(ratio) || ratio <= 0 || ratio != data[i * 12 + 9] || ratio != data[i * 12 + 10])
                throw new InvalidDataException("inconsistent mapping");
            pairs[b[i]] = new Pair(a[i], ratio);
        }
        return pairs;
    }

    private static Quaternion Rotation(Matrix4x4 matrix, out Vector3 scale)
        => Matrix4x4.Decompose(matrix, out scale, out var rotation, out _)
            ? rotation : throw new InvalidDataException("bone rotation");

    private static Matrix4x4[] Transfer(Skeleton source, Skeleton target, Pair[] pairs, Matrix4x4[] animation)
    {
        var from = World(source);
        var to = World(target);
        var pose = new Matrix4x4[to.Length];
        for (int i = 0; i < pose.Length; ++i)
        {
            var (j, ratio) = pairs[i];
            int a = source.Parent[j], b = target.Parent[i];
            var parent = b < 0 ? Matrix4x4.Identity : pose[b];
            var local = animation[j];
            if (a >= 0)
            {
                if (!Matrix4x4.Invert(animation[a], out var inverse)) throw new InvalidDataException("parent pose");
                local *= inverse;
            }
            // Transfer displacement in the target parent's bind axes, and rotation
            // relative to the donor's world bind. Keep the target's own proportions.
            var basis = a < 0 || b < 0 ? Quaternion.Identity
                : Quaternion.Inverse(Rotation(to[b], out _)) * Rotation(from[a], out _);
            var translation = target.Bind[i].Translation
                + Vector3.Transform(local.Translation - source.Bind[j].Translation, basis) * ratio;
            var rotation = Quaternion.Inverse(Rotation(parent, out _)) * Rotation(animation[j], out _)
                * Quaternion.Inverse(Rotation(from[j], out _)) * Rotation(to[i], out _);
            Rotation(target.Bind[i], out var targetScale);
            Rotation(source.Bind[j], out var sourceScale);
            Rotation(local, out var animatedScale);
            pose[i] = PreviewIdleFrame.Transform(translation, rotation, targetScale * animatedScale / sourceScale) * parent;
        }
        return pose;
    }
}
