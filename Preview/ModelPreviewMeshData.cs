using System.Numerics;

namespace ActorMorpher.Preview;

public readonly record struct ModelPreviewSourceVertex(
    Vector4? Position,
    Vector3? Normal,
    Vector4? UV,
    Vector4? Color,
    Vector4? BoneWeights = null,
    ModelPreviewBoneIndices? BoneIndices = null,
    Vector4 ExtraBoneWeights = default)
{
    public Vector3 HairFlow { get; init; }
    public ModelPreviewSkin Skin => BoneWeights is { } weights && BoneIndices is { } indices
        ? new(weights, indices, ExtraBoneWeights)
        : default;
}

public readonly record struct ModelPreviewBoneIndices(
    ushort X, ushort Y, ushort Z, ushort W, ushort X2 = 0, ushort Y2 = 0, ushort Z2 = 0, ushort W2 = 0)
{
    public ushort this[int index]
        => index switch
        {
            0 => X,
            1 => Y,
            2 => Z,
            3 => W,
            4 => X2,
            5 => Y2,
            6 => Z2,
            7 => W2,
            _ => throw new ArgumentOutOfRangeException(nameof(index)),
        };
}

public readonly record struct ModelPreviewSkin(
    Vector4 Weights, ModelPreviewBoneIndices Indices, Vector4 ExtraWeights = default)
{
    public int Count => ExtraWeights == Vector4.Zero ? 4 : 8;
    public float Weight(int index) => index < 4 ? Weights[index] : ExtraWeights[index - 4];
}

public sealed record ModelPreviewSourceMesh(
    int SourceIndex,
    string MaterialPath,
    ModelPreviewSourceVertex[] Vertices,
    ushort[] Indices,
    IReadOnlyList<string>? Bones = null);

public readonly record struct ModelPreviewVertex(
    Vector3 Position,
    Vector3 Normal,
    Vector2 UV,
    Vector4 Color)
{
    public Vector2 UV2 { get; init; } = new(-1);
    public Vector3 HairFlow { get; init; }
}

public sealed record ModelPreviewCpuMesh(
    int SourceIndex,
    string MaterialPath,
    ModelPreviewVertex[] Vertices,
    ushort[] Indices,
    ModelPreviewBounds Bounds,
    IReadOnlyList<string>? Bones = null,
    ModelPreviewSkin[]? Skin = null);

public enum ModelPreviewMeshIssueKind
{
    Empty,
    LimitExceeded,
    InvalidIndexCount,
    MissingPosition,
    NonFinitePosition,
    IndexOutOfRange,
}

public sealed record ModelPreviewMeshIssue(int SourceIndex, ModelPreviewMeshIssueKind Kind);

public sealed record ModelPreviewCpuModel(
    IReadOnlyList<ModelPreviewCpuMesh> Meshes,
    IReadOnlyList<ModelPreviewMeshIssue> Issues,
    ModelPreviewBounds Bounds,
    int LodCount = 1)
{
    public string? SourcePath { get; init; }
    public long VertexCount => Meshes.Sum(static mesh => (long)mesh.Vertices.Length);
    public long IndexCount => Meshes.Sum(static mesh => (long)mesh.Indices.Length);
}
