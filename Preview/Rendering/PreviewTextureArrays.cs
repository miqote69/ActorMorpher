using Lumina;
using Lumina.Data;
using Lumina.Data.Files;
using Lumina.Data.Structs;
using TerraFX.Interop.DirectX;
using static System.Runtime.InteropServices.Marshal;

namespace ActorMorpher.Preview;

// Shared by the material payloads of a single preview worker.
internal sealed unsafe class PreviewTextureArrays
{
    private sealed record Source(TexFile.TexHeader Header, byte[] Bytes);
    private Source? normal, orb, sphere;
    private bool loaded;

    internal void Load(GameData game, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        if (loaded)
            return;
        normal = Read("tile_norm_array");
        orb = Read("tile_orb_array");
        sphere = Read("sphere_d_array");
        token.ThrowIfCancellationRequested();
        loaded = true;

        Source? Read(string name)
        {
            token.ThrowIfCancellationRequested();
            try
            {
                var path = GameData.ParseFilePath($"chara/common/texture/{name}.tex")!;
                var category = Repository.CategoryNameToIdMap[path.Category];
                foreach (var chunk in game.Repositories[path.Repository].Categories[category])
                {
                    if (!chunk.TryGetFileDatOffset(path, out var id, out var offset))
                        continue;
                    using var reader = new ArrayReader(chunk.DatFiles[id].File);
                    return reader.Read(offset, token);
                }
            }
            catch (Exception error) when (error is not OperationCanceledException && !token.IsCancellationRequested)
            {
                // An unreadable detail map must not discard the base material.
            }
            return null;
        }
    }

    // Lumina's texture loop uses a byte index. These arrays have 448 or 288
    // mip/slice entries. Keep its block decoder and walk the full directory.
    private sealed class ArrayReader(FileInfo file) : SqPackStream(file)
    {
        private readonly record struct Entry(uint Offset, uint PackedSize, uint Size, uint FirstBlock, uint BlockCount);

        internal Source Read(long offset, CancellationToken token)
        {
            var info = GetFileMetadata(offset);
            var entries = Reader.ReadStructuresAsSpan<Entry>(checked((int)info.NumberOfBlocks));
            var lengths = BaseStream.Position;
            var start = offset + info.Size;
            BaseStream.Position = start;
            var header = Reader.ReadStructure<TexFile.TexHeader>();
            if (info.Type != FileType.Texture || (header.Type & TexFile.Attribute.TextureTypeMask) != TexFile.Attribute.TextureType2DArray
                || header.Format is not (TexFile.TextureFormat.BC1 or TexFile.TextureFormat.BC7)
                || header.MipCount is < 1 or > 13 || header.ArraySize == 0
                || entries.Length != header.ArraySize * header.MipCount)
                throw new InvalidDataException("Invalid preview texture array.");

            var bytes = new byte[info.RawFileSize];
            using var output = new MemoryStream(bytes);
            for (var i = 0; i < entries.Length; i++)
            {
                token.ThrowIfCancellationRequested();
                var entry = entries[i];
                var level = i / header.ArraySize;
                var size = checked(Pitch(header, level) * Rows(header.Height, level));
                var position = header.OffsetToSurface[level] + (long)(i % header.ArraySize) * size;
                if (entry.Size != size || position + size > bytes.Length)
                    throw new InvalidDataException("Invalid preview texture array slice.");
                output.Position = position;
                BaseStream.Position = lengths + entry.FirstBlock * sizeof(ushort);
                var block = start + entry.Offset;
                for (var j = 0; j < entry.BlockCount; j++)
                {
                    ReadFileBlock(block, output, bytes, resetPosition: true);
                    block += Reader.ReadUInt16();
                }
                if (output.Position != position + size)
                    throw new InvalidDataException("Truncated preview texture array slice.");
            }
            return new(header, bytes);
        }
    }

    private static int Rows(int dimension, int mip) => Math.Max(1, ((dimension >> mip) + 3) / 4);
    private static int Pitch(TexFile.TexHeader header, int mip)
        => Rows(header.Width, mip) * (header.Format == TexFile.TextureFormat.BC7 ? 16 : 8);

    // The pipeline owns the views across model changes. All three native
    // compressed arrays together occupy about 2 MiB, including every mip.
    internal sealed class Gpu
    {
        internal ID3D11ShaderResourceView* Normal, Orb, Sphere;

        internal (int Tile, int Sphere) Upload(ID3D11Device* device, PreviewResources resources,
            PreviewTextureArrays source, int tileLayer, int sphereLayer)
        {
            if (source.normal is { } n && source.orb is { } o
                && (uint)tileLayer < n.Header.ArraySize && tileLayer < o.Header.ArraySize)
            {
                if (Normal == null)
                    Normal = Create(device, resources, n);
                if (Orb == null)
                    Orb = Create(device, resources, o);
            }
            else
                tileLayer = -1;
            if (source.sphere is { } s && (uint)sphereLayer < s.Header.ArraySize)
            {
                if (Sphere == null)
                    Sphere = Create(device, resources, s);
            }
            else
                sphereLayer = -1;
            return (tileLayer, sphereLayer);
        }

        private static ID3D11ShaderResourceView* Create(ID3D11Device* device, PreviewResources resources, Source source)
        {
            var h = source.Header;
            var desc = new D3D11_TEXTURE2D_DESC
            {
                Width = h.Width, Height = h.Height, MipLevels = (uint)h.MipCount, ArraySize = h.ArraySize,
                Format = (DXGI_FORMAT)TexFile.GetDxgiFormatFromTextureFormat(h.Format).Item1,
                SampleDesc = new DXGI_SAMPLE_DESC { Count = 1 }, Usage = D3D11_USAGE.D3D11_USAGE_IMMUTABLE,
                BindFlags = (uint)D3D11_BIND_FLAG.D3D11_BIND_SHADER_RESOURCE,
            };
            ID3D11Texture2D* texture = null;
            var initial = stackalloc D3D11_SUBRESOURCE_DATA[h.MipCount * h.ArraySize];
            fixed (byte* pixels = source.Bytes)
            {
                // TEX groups slices by mip, D3D11 groups mips by slice.
                for (var level = 0; level < h.MipCount; level++)
                {
                    var pitch = Pitch(h, level);
                    var size = pitch * Rows(h.Height, level);
                    for (var layer = 0; layer < h.ArraySize; layer++)
                        initial[layer * h.MipCount + level] = new()
                        {
                            pSysMem = pixels + h.OffsetToSurface[level] + layer * size, SysMemPitch = (uint)pitch,
                        };
                }
                ThrowExceptionForHR(device->CreateTexture2D(&desc, initial, &texture).Value);
            }
            try
            {
                ID3D11ShaderResourceView* view = null;
                ThrowExceptionForHR(device->CreateShaderResourceView((ID3D11Resource*)texture, null, &view).Value);
                return resources.Own(view);
            }
            finally { texture->Release(); }
        }
    }
}
