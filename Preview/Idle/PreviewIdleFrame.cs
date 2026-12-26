using System.Buffers.Binary;
using System.Numerics;

namespace ActorMorpher.Preview;

internal ref struct PreviewIdleFrame
{
    private ReadOnlySpan<byte> data;
    private int pos;
    private readonly int end;
    private ReadOnlySpan<byte> Take(int length)
    {
        var bytes = data.Slice(pos, length);
        pos += length;
        return bytes;
    }
    private int U16() => BinaryPrimitives.ReadUInt16LittleEndian(Take(2));
    private float Float() => BinaryPrimitives.ReadSingleLittleEndian(Take(4));
    private void Align(int alignment = 4) => pos = (pos + alignment - 1) & -alignment;

    internal PreviewIdleFrame(PreviewHavok.Item animation, int tracks)
    {
        if (animation.Int("numberOfTransformTracks") != tracks || tracks <= 0 || animation.Int("numFrames") <= 0
            || animation.Int("endian") != 0)
            throw new InvalidDataException("tracks");
        int offset = ((int[])animation["blockOffsets"])[0];
        end = ((int[])animation["floatBlockOffsets"])[0];
        data = ((ReadOnlyMemory<byte>)animation["data"]).Span.Slice(offset, end);
        pos = animation.Int("maskAndQuantizationSize");
        if (pos < checked(4 * tracks) || pos > end) throw new InvalidDataException("mask");
    }

    // For a clamped spline, frame zero is exactly its first control point.
    private int ControlCount()
    {
        int count = U16() + 1, degree = Take(1)[0];
        var knots = Take(count + degree + 1);
        if (degree >= count || knots[..(degree + 1)].ContainsAnyExcept((byte)0))
            throw new InvalidDataException("knots");
        return count;
    }

    private Vector3 Vector(int flags, int format, float initial)
    {
        int points = (flags & 0x70) != 0 ? ControlCount() : 0;
        Align();
        Vector3 v = new(initial), high = default;
        for (int axis = 0; axis < 3; axis++)
        {
            if ((flags & (0x11 << axis)) != 0) v[axis] = Float();
            if ((flags & (0x10 << axis)) != 0) high[axis] = Float();
        }
        if (points != 0)
        {
            int start = pos;
            for (int axis = 0; axis < 3; axis++)
            {
                if ((flags & (0x10 << axis)) == 0) continue;
                float fraction = format switch
                {
                    0 => Take(1)[0] / 255f,
                    1 => U16() / 65535f,
                    _ => throw new InvalidDataException("vector format")
                };
                v[axis] += (high[axis] - v[axis]) * fraction;
            }
            Take((pos - start) * (points - 1));
        }
        Align();
        return v;
    }

    private static Quaternion Polar(uint bits)
    {
        int angles = (int)(bits & 0x3ffff);
        int ring = (int)MathF.Sqrt(angles);
        float phi = ring * (MathF.PI / 1022);
        float theta = ring == 0 ? 0 : (angles - ring * ring) * (MathF.PI / 4) / ring;
        float d = (bits >> 18 & 1023) / 1023f;
        float w = 1 - d * d, radius = MathF.Sqrt(1 - w * w);
        float xy = radius * MathF.Sin(phi);
        var v = new Vector4(xy * MathF.Cos(theta), xy * MathF.Sin(theta), radius * MathF.Cos(phi), w);
        for (int i = 0; i < 4; i++) if (((bits >> (28 + i)) & 1) != 0) v[i] = -v[i];
        return new(v.X, v.Y, v.Z, v.W);
    }

    private static Quaternion ThreeComponents(ulong bits, bool wide)
    {
        int omitted = wide ? (int)((bits >> 15 & 1) | (bits >> 30 & 2)) : (int)(bits >> 36 & 3);
        int center = wide ? 16383 : 2047, step = wide ? 16 : 12;
        var v = new Vector4();
        for (int i = 0, component = 0; i < 4; i++)
        {
            if (i == omitted) continue;
            int n = (int)(bits >> (component++ * step)) & (2 * center + 1);
            v[i] = (n - center) * (0.7071067811865476f / center);
        }
        v[omitted] = MathF.Sqrt(1 - v.LengthSquared());
        if ((bits & (1UL << (wide ? 47 : 38))) != 0) v[omitted] = -v[omitted];
        return new(v.X, v.Y, v.Z, v.W);
    }

    private Quaternion Rotation(int flags, int format)
    {
        if (flags == 0) return Quaternion.Identity;
        int count = flags >= 16 ? ControlCount() : 1;
        (int size, int align) = format switch
        {
            0 => (4, 4), 1 => (5, 1), 2 => (6, 2),
            _ => throw new InvalidDataException("rotation format " + format)
        };
        Align(align);
        var bytes = Take(count * size);
        ulong bits = BinaryPrimitives.ReadUInt32LittleEndian(bytes);
        if (size >= 5) bits |= (ulong)bytes[4] << 32;
        if (size == 6) bits |= (ulong)bytes[5] << 40;
        Align();
        return format == 0 ? Polar((uint)bits) : ThreeComponents(bits, size == 6);
    }

    internal Matrix4x4 Track(int i)
    {
        var mask = data.Slice(4 * i, 4);
        var translation = Vector(mask[1], mask[0] & 3, 0);
        var rotation = Rotation(mask[2], mask[0] >> 2 & 15);
        var scale = Vector(mask[3], mask[0] >> 6, 1);
        return Transform(translation, rotation, scale);
    }

    internal static Matrix4x4 Transform(Vector3 t, Quaternion q, Vector3 s)
        => Matrix4x4.CreateScale(s) * Matrix4x4.CreateFromQuaternion(Quaternion.Normalize(q))
           * Matrix4x4.CreateTranslation(t);

    internal readonly void CheckEnd()
    {
        if (pos != end) throw new InvalidDataException($"pose length {pos}/{end}");
    }
}

