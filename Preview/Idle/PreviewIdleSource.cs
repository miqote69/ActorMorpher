using System.Buffers.Binary;
using System.Numerics;
using System.Runtime.InteropServices;
using static ActorMorpher.Preview.PreviewHavok;

namespace ActorMorpher.Preview;

internal sealed partial class PreviewIdleSource(Func<string, byte[]?> read)
{
    private sealed record Skeleton(string[] Names, int[] Parent, Matrix4x4[] Bind);
    private readonly PreviewResourceCache<(string, Type), object> cache = new();

    internal IReadOnlyDictionary<string, Matrix4x4>? Load(string skeletonPath)
        => Cached<Matrix4x4>(skeletonPath, LoadOffsets);

    internal IReadOnlyDictionary<string, string>? Parents(string extraSkeletonPath)
        => Cached<string>(extraSkeletonPath, LoadParents);

    private IReadOnlyDictionary<string, T>? Cached<T>(string path, Func<string, Dictionary<string, T>?> create)
    {
        try
        {
            return (Dictionary<string, T>?)cache.GetOrCreate((path, typeof(T)), () => create(path),
                static value => ((Dictionary<string, T>)value).Keys.Sum(key => 160L + key.Length * 2));
        }
        catch (Exception ex) when (ex is not OperationCanceledException and not OutOfMemoryException)
        {
            // A missing resource or unsupported binary layout leaves the entire preview at rest.
            return null;
        }
    }

    private Dictionary<string, Matrix4x4>? LoadOffsets(string path)
    {
        if (read(path) is not { } sklb) return null;
        var tags = Open(sklb, out int model, out int header);
        var (folder, prefix, file) = (model >> 16) switch
        {
            0 => ("human", 'c', "idle"),
            1 => ("monster", 'm', "monster"),
            2 => ("demihuman", 'd', "idle"),
            _ => throw new InvalidDataException("skeleton type")
        };
        string code = $"{prefix}{model & 65535:D4}";
        string root = $"chara/{folder}/{code}";
        if (path != $"{root}/skeleton/base/b0001/skl_{code}b0001.sklb") return null;
        var body = Body(tags.Skeleton());
        string directory = $"{root}/animation/a0001/bt_common/resident/";
        var pap = read(directory + file + ".pap");
        var pose = Decode(body, pap, model, code);
        if (pose is null && prefix == 'd')
            pose = Decode(body, read(directory + "demihuman.pap"), model, code);
        if (pap is null && prefix == 'c')
            pose = MappedIdle(body, ref tags, sklb, header, model);
        if (pose is null) return null;

        var bind = World(body);
        var result = new Dictionary<string, Matrix4x4>(pose.Length, StringComparer.Ordinal);
        for (int i = 0; i < pose.Length; ++i)
        {
            if (!Matrix4x4.Invert(bind[i], out var inverse)) return null;
            var offset = inverse * pose[i];
            if (!float.IsFinite(offset.GetDeterminant()) || !float.IsFinite(offset.Translation.LengthSquared()))
                return null;
            result.Add(body.Names[i], offset);
        }
        return result;
    }

    private static int I32(ReadOnlySpan<byte> b, int i) => BinaryPrimitives.ReadInt32LittleEndian(b[i..]);
    private static int U16(ReadOnlySpan<byte> b, int i) => BinaryPrimitives.ReadUInt16LittleEndian(b[i..]);

    private static PreviewHavok Open(byte[] sklb, out int model, out int header)
    {
        if (!sklb.AsSpan().StartsWith("blks"u8)) throw new InvalidDataException("sklb");
        bool old = U16(sklb, 6) switch
        {
            0x3132 => true,
            0x3133 => false,
            _ => throw new InvalidDataException("sklb version")
        };
        int hk = old ? U16(sklb, 10) : I32(sklb, 12);
        header = old ? 12 : 20;
        model = I32(sklb, header);
        return new PreviewHavok(sklb.AsMemory(hk));
    }

    private static Skeleton Body(Item sk)
    {
        var names = (string[])((Item)sk["bones"])["name"];
        var parents = (int[])sk["parentIndices"];
        var pose = MemoryMarshal.Cast<byte, float>(((ReadOnlyMemory<byte>)sk["referencePose"]).Span);
        if (names.Length != parents.Length || pose.Length != 12 * names.Length || names.Length == 0)
            throw new InvalidDataException("bone count");
        var bind = new Matrix4x4[names.Length];
        for (int i = 0; i < bind.Length; ++i)
        {
            if (parents[i] < -1 || parents[i] >= i) throw new InvalidDataException("parent");
            var f = pose.Slice(12 * i, 12);
            bind[i] = PreviewIdleFrame.Transform(new(f[0], f[1], f[2]), new(f[4], f[5], f[6], f[7]), new(f[8], f[9], f[10]));
        }
        return new(names, parents, bind);
    }

    private static Matrix4x4[]? Decode(Skeleton body, byte[]? pap, int model, string code)
    {
        if (pap is not { Length: >= 26 } || !pap.AsSpan().StartsWith("pap "u8)
            || I32(pap, 4) != 131073 || I32(pap, 10) != model) return null;
        int count = U16(pap, 8), info = I32(pap, 14), start = I32(pap, 18), end = I32(pap, 22);
        if (count == 0 || info < 26 || (long)info + count * 40 > start || start >= end || end > pap.Length) return null;
        int idle = -1, battle = -1;
        for (int i = 0; i < count; i++)
        {
            int p = info + 40 * i;
            var name = pap.AsSpan(p, 32);
            if (name.StartsWith("cbnm_id0\0"u8)) idle = U16(pap, p + 34);
            if (name.StartsWith("cbbm_id0\0"u8)) battle = U16(pap, p + 34);
        }
        int index = idle >= 0 ? idle : battle;
        if (index < 0) return null;

        var tags = new PreviewHavok(pap.AsMemory(start, end - start));
        var (binding, motion) = tags.Motion(index);
        string original = ((string[])binding["originalSkeletonName"])[0];
        if (original[(original.LastIndexOf(':') + 1)..] != body.Names[0]
            || original.Contains(':') && !original.StartsWith("mdl:", StringComparison.Ordinal)
            && !original.StartsWith(code, StringComparison.Ordinal)) return null;
        var indices = (int[])binding["transformTrackToBoneIndices"];
        var frame = new PreviewIdleFrame(motion, indices.Length);
        var local = (Matrix4x4[])body.Bind.Clone();
        var used = new bool[local.Length];
        for (int i = 0; i < indices.Length; ++i)
        {
            int j = indices[i];
            if ((uint)j >= local.Length || used[j]) throw new InvalidDataException("track index");
            local[j] = frame.Track(i);
            used[j] = true;
        }
        frame.CheckEnd();
        return World(body, local);
    }

    private static Matrix4x4[] World(Skeleton body, Matrix4x4[]? local = null)
    {
        var pose = local ?? (Matrix4x4[])body.Bind.Clone();
        for (int i = 0; i < pose.Length; ++i)
            if (body.Parent[i] >= 0) pose[i] *= pose[body.Parent[i]];
        return pose;
    }

    private Dictionary<string, string>? LoadParents(string path)
    {
        if (read(path) is not { } sklb) return null;
        var tags = Open(sklb, out _, out _);
        var body = Body(tags.Skeleton());
        var map = new Dictionary<string, string>();
        for (int i = 0; i < body.Parent.Length; i++)
            if (body.Parent[i] >= 0) map.Add(body.Names[i], body.Names[body.Parent[i]]);
        return map;
    }
}
