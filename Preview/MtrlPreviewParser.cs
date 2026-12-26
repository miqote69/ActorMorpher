using System.Buffers.Binary;
using System.Numerics;
using System.Text;

namespace ActorMorpher.Preview;

public sealed class MtrlPreviewParser
{
    private const int HeaderSize = 16;
    private const int AttributeSetSize = 4;
    private const int ShaderHeaderSize = 12;
    private const int ConstantSize = 8;
    private const int SamplerSize = 12;

    public MtrlPreviewData Parse(byte[] data)
    {
        ArgumentNullException.ThrowIfNull(data);
        if (data.Length < HeaderSize)
            throw new InvalidDataException("MTRL header is truncated.");

        var reader = new Reader(data);
        var version = reader.UInt32();
        var packedSizes = reader.UInt32();
        var dataSetSize = checked((int)(packedSizes >> 16));
        var stringTableSize = reader.UInt16();
        var shaderPackageOffset = reader.UInt16();
        var textureCount = reader.Byte();
        var uvSetCount = reader.Byte();
        var colorSetCount = reader.Byte();
        var additionalDataSize = reader.Byte();

        var textureOffsets = new ushort[textureCount];
        for (var index = 0; index < textureOffsets.Length; ++index)
            textureOffsets[index] = checked((ushort)(reader.UInt32() & 0xFFFF));
        reader.Skip(checked((uvSetCount + colorSetCount) * AttributeSetSize));
        var strings = reader.Bytes(stringTableSize);
        var texturePaths = textureOffsets.Select(offset => ReadString(strings, offset)).ToArray();
        var shaderPackage = ReadString(strings, shaderPackageOffset);
        var additionalData = reader.Bytes(additionalDataSize);
        var dataSet = reader.Bytes(dataSetSize);
        var tableFlags = ReadTableFlags(additionalData);
        var (isDawntrail, dyeRows) = ReadDyeRows(dataSet, tableFlags);

        var samplers = new List<MtrlPreviewSampler>();
        var constants = new List<MtrlPreviewConstant>();
        uint shaderFlags = 0;
        var facialHair = false;
        var lipMask = true;
        var compatibility = false;
        var vertexMask = false;
        var flow = false;
        if (reader.Remaining >= ShaderHeaderSize)
        {
            var shaderValueListSize = reader.UInt16();
            var shaderKeyCount = reader.UInt16();
            var constantCount = reader.UInt16();
            var samplerCount = reader.UInt16();
            shaderFlags = reader.UInt32();
            for (var index = 0; index < shaderKeyCount; ++index)
            {
                var key = reader.UInt32();
                var value = reader.UInt32();
                facialHair |= key == 0x24826489 && value == 0x6E5B8F10;
                compatibility |= key == 0xB616DC5A && value == 0x600EF9DF;
                vertexMask |= key == 0xF52CCF05 && value == 0xA7D2FF60;
                flow |= key == 0x40D1481E && value == 0x71ADA939;
                // The default face and explicit PART_FACE use normal alpha for lips.
                if ((key == 0x380CAED0 && value != 0xF5673524) || compatibility)
                    lipMask = false;
            }
            var constantHeaders = new (uint Id, ushort Offset, ushort Size)[constantCount];
            for (var index = 0; index < constantHeaders.Length; ++index)
                constantHeaders[index] = (reader.UInt32(), reader.UInt16(), reader.UInt16());
            for (var index = 0; index < samplerCount; ++index)
            {
                var samplerId = reader.UInt32();
                reader.Skip(4);
                var textureIndex = reader.Byte();
                reader.Skip(3);
                if (textureIndex < texturePaths.Length)
                    samplers.Add(new MtrlPreviewSampler(samplerId, texturePaths[textureIndex]));
            }
            var shaderValues = reader.Bytes(shaderValueListSize);
            foreach (var header in constantHeaders)
            {
                if (header.Size % sizeof(float) != 0
                    || header.Offset > shaderValues.Length - header.Size)
                    throw new InvalidDataException("MTRL constant data is invalid.");
                var values = new float[header.Size / sizeof(float)];
                for (var index = 0; index < values.Length; ++index)
                {
                    var offset = header.Offset + index * sizeof(float);
                    values[index] = BitConverter.Int32BitsToSingle(
                        BinaryPrimitives.ReadInt32LittleEndian(shaderValues.AsSpan(offset)));
                }
                constants.Add(new MtrlPreviewConstant(header.Id, values));
            }
        }

        return new MtrlPreviewData(
            version,
            shaderPackage,
            texturePaths,
            samplers,
            constants,
            isDawntrail,
            dyeRows,
            ReadDiffuseRows(dataSet))
        {
            ShaderFlags = shaderFlags,
            UsesFacialFeatureColor = facialHair,
            UsesLipMask = lipMask,
            UsesCompatibility = compatibility,
            UsesVertexMask = vertexMask,
            UsesFlow = flow,
            EquipmentRows = ReadEquipmentRows(dataSet, shaderPackage),
        };
    }

    private static uint ReadTableFlags(byte[] data)
    {
        uint flags = 0;
        for (var index = 0; index < Math.Min(sizeof(uint), data.Length); ++index)
            flags |= (uint)data[index] << (index * 8);
        return flags;
    }

    private static (bool IsDawntrail, IReadOnlyList<MtrlPreviewDyeRow> Rows) ReadDyeRows(
        byte[] dataSet,
        uint tableFlags)
    {
        var hasDyeTable = (tableFlags & 0x0C) == 0x0C;
        var dimensions = (byte)((tableFlags >> 4) & 0xFF);
        if (!hasDyeTable)
        {
            if (dataSet.Length != 16 * 32 + 16 * sizeof(ushort))
                return (false, Array.Empty<MtrlPreviewDyeRow>());
            dimensions = 0;
        }
        if (dimensions == 0)
        {
            const int tableSize = 16 * 32;
            if (dataSet.Length < tableSize + 16 * sizeof(ushort))
                return (false, Array.Empty<MtrlPreviewDyeRow>());
            var rows = new MtrlPreviewDyeRow[16];
            for (var index = 0; index < rows.Length; ++index)
            {
                var value = BinaryPrimitives.ReadUInt16LittleEndian(
                    dataSet.AsSpan(tableSize + index * sizeof(ushort)));
                rows[index] = new MtrlPreviewDyeRow(
                    checked((ushort)(value >> 5)),
                    0,
                    (value & 0x01) != 0);
            }
            return (false, rows);
        }
        if (dimensions == 0x53)
        {
            const int tableSize = 32 * 64;
            if (dataSet.Length < tableSize + 32 * sizeof(uint))
                return (true, Array.Empty<MtrlPreviewDyeRow>());
            var rows = new MtrlPreviewDyeRow[32];
            for (var index = 0; index < rows.Length; ++index)
            {
                var value = BinaryPrimitives.ReadUInt32LittleEndian(
                    dataSet.AsSpan(tableSize + index * sizeof(uint)));
                rows[index] = new MtrlPreviewDyeRow(
                    checked((ushort)((value >> 16) & 0x7FF)),
                    checked((byte)((value >> 27) & 0x03)),
                    (value & 0x01) != 0);
            }
            return (true, rows);
        }
        return (false, Array.Empty<MtrlPreviewDyeRow>());
    }

    private static IReadOnlyList<Vector3> ReadDiffuseRows(byte[] dataSet)
    {
        var (rowCount, rowSize) = dataSet.Length switch
        {
            >= 2048 => (32, 64),
            >= 512 => (16, 32),
            _ => (0, 0),
        };
        if (rowCount == 0)
            return Array.Empty<Vector3>();

        var rows = new Vector3[rowCount];
        for (var row = 0; row < rowCount; ++row)
        {
            var offset = row * rowSize;
            rows[row] = new Vector3(
                ReadHalf(dataSet.AsSpan(offset)),
                ReadHalf(dataSet.AsSpan(offset + 2)),
                ReadHalf(dataSet.AsSpan(offset + 4)));
        }
        return rows;
    }

    private static EquipmentRow[] ReadEquipmentRows(byte[] data, string shader)
    {
        // Reflection uses its catchlight directly, even if the MTRL also contains a table.
        if (data.Length < 16 * 32 || shader.ToLowerInvariant() is not ("characterlegacy.shpk" or "character.shpk"
            or "characterglass.shpk" or "characterinc.shpk" or "characterscroll.shpk"
            or "charactertransparency.shpk" or "characterstockings.shpk"))
            return [];

        var full = data.Length >= 32 * 64;
        var stride = full ? 64 : 32;
        var rows = new EquipmentRow[full ? 32 : 16];
        for (var i = 0; i < rows.Length; i++)
        {
            var row = data.AsSpan(i * stride, stride);
            var specular = new Vector3(ReadHalf(row[8..]), ReadHalf(row[10..]), ReadHalf(row[12..]));
            rows[i] = full
                ? new(specular, ReadHalf(row[14..]), ReadHalf(row[6..]), ReadHalf(row[32..]), ReadHalf(row[36..]))
                {
                    Tile = new((int)(ReadHalf(row[50..]) * 64), ReadHalf(row[52..]),
                        (int)ReadHalf(row[54..]), ReadHalf(row[42..])),
                    Matrix = new(ReadHalf(row[56..]), ReadHalf(row[58..]), ReadHalf(row[60..]), ReadHalf(row[62..])),
                    Scroll = new(ReadHalf(row[16..]), ReadHalf(row[18..]), ReadHalf(row[20..]), ReadHalf(row[46..])),
                }
                : new(specular, ReadHalf(row[6..]), ReadHalf(row[14..]), 0, 0);
        }
        return rows;
    }

    private static float ReadHalf(ReadOnlySpan<byte> data)
        => (float)BitConverter.UInt16BitsToHalf(BinaryPrimitives.ReadUInt16LittleEndian(data));

    private static string ReadString(byte[] strings, int offset)
    {
        if (offset < 0 || offset >= strings.Length)
            return string.Empty;
        var end = Array.IndexOf(strings, (byte)0, offset);
        var length = end < 0 ? strings.Length - offset : end - offset;
        return Encoding.UTF8.GetString(strings, offset, length);
    }

    private sealed class Reader(byte[] data)
    {
        private int position;
        public int Remaining => data.Length - position;
        public byte Byte() => Span(1)[0];
        public ushort UInt16() => BinaryPrimitives.ReadUInt16LittleEndian(Span(2));
        public uint UInt32() => BinaryPrimitives.ReadUInt32LittleEndian(Span(4));
        public byte[] Bytes(int count) => Span(count).ToArray();
        public void Skip(int count) => Span(count);
        private ReadOnlySpan<byte> Span(int count)
        {
            if (count < 0 || position > data.Length - count)
                throw new EndOfStreamException("MTRL data is truncated.");
            var result = data.AsSpan(position, count);
            position += count;
            return result;
        }
    }
}

public sealed record MtrlPreviewData(
    uint Version,
    string ShaderPackage,
    IReadOnlyList<string> TexturePaths,
    IReadOnlyList<MtrlPreviewSampler> Samplers,
    IReadOnlyList<MtrlPreviewConstant> Constants,
    bool IsDawntrail,
    IReadOnlyList<MtrlPreviewDyeRow> DyeRows,
    IReadOnlyList<Vector3> DiffuseRows)
{
    public uint ShaderFlags { get; init; }
    internal bool UsesFacialFeatureColor { get; init; }
    internal bool UsesLipMask { get; init; } = true;
    internal bool UsesCompatibility { get; init; }
    internal bool UsesVertexMask { get; init; }
    internal bool UsesFlow { get; init; }
    internal EquipmentRow[] EquipmentRows { get; init; } = [];
    public bool ShowBackfaces => (ShaderFlags & 0x1u) == 0;

    public string? FindTexture(uint samplerId, params string[] suffixes)
        => Samplers.FirstOrDefault(sampler => sampler.SamplerId == samplerId)?.TexturePath
            ?? TexturePaths.FirstOrDefault(path => suffixes.Any(suffix => path.EndsWith(suffix, StringComparison.OrdinalIgnoreCase))
                && !Samplers.Any(s => s.TexturePath.Equals(path, StringComparison.OrdinalIgnoreCase)));

    internal float Scalar(uint id, float fallback)
        => Constants.FirstOrDefault(c => c.ConstantId == id)?.Values is { Count: > 0 } values
            && float.IsFinite(values[0]) ? values[0] : fallback;

    public bool TryGetConstantVector3(uint constantId, out Vector3 value)
    {
        var values = Constants.FirstOrDefault(constant => constant.ConstantId == constantId)?.Values;
        if (values is not { Count: >= 3 })
        {
            value = default;
            return false;
        }
        value = new Vector3(values[0], values[1], values[2]);
        return float.IsFinite(value.X) && float.IsFinite(value.Y) && float.IsFinite(value.Z);
    }
}

public sealed record MtrlPreviewSampler(uint SamplerId, string TexturePath);
internal readonly record struct EquipmentRow(Vector3 Specular, float Strength, float Gloss, float Roughness, float Metalness)
{
    internal Vector4 Tile { get; init; } // tile index, influence, sphere index, sphere strength
    internal Vector4 Matrix { get; init; }
    internal Vector4 Scroll { get; init; } // emissive, effect selector
}
public sealed record MtrlPreviewConstant(uint ConstantId, IReadOnlyList<float> Values);
public readonly record struct MtrlPreviewDyeRow(ushort Template, byte Channel, bool DiffuseColor);
