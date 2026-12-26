using System.Numerics;
using System.Runtime.InteropServices;

namespace ActorMorpher.Preview;

[StructLayout(LayoutKind.Sequential)]
internal readonly record struct PreviewVertex(Vector3 Position, Vector3 Normal, Vector2 Uv, Vector4 Color, Vector2 Uv2,
    Vector3 HairFlow);

internal readonly record struct PreviewBatch(
    uint First, uint Count, bool TwoSided, bool IsClothingGroup, float DepthOffset,
    Vector4 BaseColor, ModelPreviewTexturePayload? Material);

internal sealed class PreviewRenderData
{
    internal PreviewVertex[] Vertices { get; private set; }
    internal PreviewBatch[] Batches { get; private set; }
    internal ModelPreviewBounds Bounds { get; }
    internal PreviewShaders Shaders { get; }

    internal PreviewRenderData(SoftwareModelPreviewScene scene,
        IReadOnlyDictionary<string, ModelPreviewTexturePayload?> textures, PreviewShaders shaders, CancellationToken token)
    {
        Bounds = scene.Bounds;
        Shaders = shaders;
        var size = Bounds.Size;
        var extent = MathF.Max(MathF.Max(size.X, size.Y), size.Z);
        Vertices = new PreviewVertex[checked(scene.Triangles.Count * 3)];
        var batches = new List<PreviewBatch>();
        var index = 0;
        while (index < scene.Triangles.Count)
        {
            var first = index;
            var part = scene.Triangles[first];
            textures.TryGetValue(part.MaterialPath, out var material);
            while (index < scene.Triangles.Count)
            {
                token.ThrowIfCancellationRequested();
                var t = scene.Triangles[index];
                if (t.MaterialPath != part.MaterialPath || t.ShowBackfaces != part.ShowBackfaces
                    || t.IsBodySkin != part.IsBodySkin || t.IsLowerBodyEquipment != part.IsLowerBodyEquipment
                    || t.IsLowerBodySkin != part.IsLowerBodySkin
                    || (material is null && t.Color != part.Color))
                    break;
                Vertices[index * 3] = new(t.First, t.FirstNormal, t.FirstUv, t.FirstColor, t.FirstUv2, t.FirstHairFlow);
                Vertices[index * 3 + 1] = new(t.Second, t.SecondNormal, t.SecondUv, t.SecondColor, t.SecondUv2, t.SecondHairFlow);
                Vertices[index * 3 + 2] = new(t.Third, t.ThirdNormal, t.ThirdUv, t.ThirdColor, t.ThirdUv2, t.ThirdHairFlow);
                index++;
            }

            // Body skin and the four clothing slots share a depth priority. Headgear and accessories do not.
            var path = part.MaterialPath;
            var clothing = part.IsBodySkin || part.IsLowerBodyEquipment
                || (path.Contains("/equipment/", StringComparison.Ordinal)
                    && (path.Contains("_top_", StringComparison.OrdinalIgnoreCase)
                        || path.Contains("_glv_", StringComparison.OrdinalIgnoreCase)
                        || path.Contains("_sho_", StringComparison.OrdinalIgnoreCase)));
            // The legs and neck can share one material. Only the legs need extra clearance under the waist.
            var offset = extent * (part.IsLowerBodySkin ? 0.0275f : part.IsBodySkin ? 0.003f
                : part.IsLowerBodyEquipment ? 0.0025f : 0);
            batches.Add(new((uint)first * 3, (uint)(index - first) * 3, part.ShowBackfaces,
                clothing, offset, part.Color, material));
        }
        Batches = batches.ToArray();
    }

    internal void CompleteUpload()
    {
        Vertices = [];
        Batches = [];
    }
}
