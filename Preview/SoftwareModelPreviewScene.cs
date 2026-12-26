using System.Numerics;

namespace ActorMorpher.Preview;

public readonly record struct SoftwareModelPreviewTriangle(
    Vector3 First,
    Vector3 Second,
    Vector3 Third,
    Vector2 FirstUv,
    Vector2 SecondUv,
    Vector2 ThirdUv,
    Vector3 FirstNormal,
    Vector3 SecondNormal,
    Vector3 ThirdNormal,
    Vector3 FaceNormal,
    Vector4 Color,
    string MaterialPath,
    bool ShowBackfaces,
    bool IsBodySkin,
    bool IsLowerBodyEquipment,
    Vector4 FirstColor = default,
    Vector4 SecondColor = default,
    Vector4 ThirdColor = default,
    Vector2 FirstUv2 = default,
    Vector2 SecondUv2 = default,
    Vector2 ThirdUv2 = default)
{
    public bool IsLowerBodySkin { get; init; }
    public Vector3 FirstHairFlow { get; init; }
    public Vector3 SecondHairFlow { get; init; }
    public Vector3 ThirdHairFlow { get; init; }
}

public sealed record SoftwareModelPreviewScene(
    IReadOnlyList<SoftwareModelPreviewTriangle> Triangles,
    ModelPreviewBounds Bounds,
    long SourceTriangleCount)
{
    public ModelPreviewBounds? FaceBounds { get; init; }
}

public readonly record struct SoftwareModelPreviewView(
    SoftwareModelPreviewScene Scene,
    float Yaw,
    float Pitch,
    float Zoom)
{
    public bool IsFace { get; init; }
    public ModelPreviewBounds? FaceBounds => IsFace ? Scene.FaceBounds : null;
}
