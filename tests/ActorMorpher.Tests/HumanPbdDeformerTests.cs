using System.Numerics;
using System.IO;
using System.Text;
using ActorMorpher.Preview;
using Xunit;

namespace ActorMorpher.Tests;

public sealed class HumanPbdDeformerTests
{
    [Fact]
    public void AppliesTargetBoneMatrixUsingVertexWeights()
    {
        var deformer = new HumanPbdDeformer(CreatePbd());
        var vertex = new ModelPreviewSourceVertex(
            new Vector4(1, 1, 1, 1),
            Vector3.UnitZ,
            null,
            null,
            Vector4.UnitX,
            new ModelPreviewBoneIndices(0, 0, 0, 0)) { HairFlow = Vector3.UnitX };
        var source = new ModelPreviewSourceMesh(0, "material", [vertex], [0, 0, 0], ["j_head"]);

        var result = deformer.TryDeform(201, 101, [source], out var meshes);

        Assert.True(result);
        Assert.Equal(new Vector4(1, 3, 1, 1), Assert.Single(meshes).Vertices[0].Position);
        Assert.Equal(Vector3.UnitZ, meshes[0].Vertices[0].Normal);
        Assert.Equal(Vector3.UnitX, meshes[0].Vertices[0].HairFlow);
    }

    [Fact]
    public void PreservesSplitNormalsUsingInverseTransposeOfBlendedTransform()
    {
        var deformer = new HumanPbdDeformer(CreatePbd([
            3, 2, 0, 8,
            0, 1, 0, 2,
            0, 0, 1, 0,
        ]));
        var vertex = new ModelPreviewSourceVertex(
            Vector4.One, new Vector3(2, 0, 2), null, null,
            new Vector4(0.5f, 0.25f, 0, 0), new ModelPreviewBoneIndices(0, 1, 0, 0))
            { HairFlow = Vector3.UnitY };
        var source = new ModelPreviewSourceMesh(0, "material",
            [
                vertex, vertex with { UV = Vector4.One },
                vertex with { Position = Vector4.One + Vector4.UnitY },
                vertex with { Position = Vector4.One + Vector4.UnitZ },
                vertex with { Position = Vector4.One + Vector4.UnitX },
            ], [0, 2, 3, 1, 3, 4], ["j_head", "unmapped"]);

        Assert.True(deformer.TryDeform(201, 101, [source], out var meshes));

        // Unmapped weight and residual each contribute 0.25 identity, giving x' = 2x + y + 4.
        var vertices = Assert.Single(new ModelPreviewMeshBuilder().Build(meshes).Meshes).Vertices;
        Assert.Equal(new Vector3(7, 2, 1), vertices[0].Position);
        Assert.Equal(new Vector3(1, 1, 0), vertices[0].HairFlow);
        Assert.True(Vector3.Distance(Vector3.Normalize(new Vector3(1, -1, 2)), vertices[0].Normal) < 1e-6f);
        Assert.Equal(vertices[0].Normal, vertices[1].Normal);
    }

    [Fact]
    public void LeavesMissingInvalidAndSingularNormalsForRegeneration()
    {
        var deformer = new HumanPbdDeformer(CreatePbd([
            0, 0, 0, 0,
            0, 1, 0, 0,
            0, 0, 1, 0,
        ]));
        var vertex = new ModelPreviewSourceVertex(
            Vector4.One, Vector3.UnitZ, null, null, Vector4.UnitX, new ModelPreviewBoneIndices());
        var source = new ModelPreviewSourceMesh(0, "material",
            [
                vertex,
                vertex with { BoneWeights = null, Normal = null },
                vertex with { BoneWeights = null, Normal = Vector3.Zero },
                vertex with { BoneWeights = null, Normal = new Vector3(float.NaN) },
                vertex with { BoneWeights = null },
            ], [0, 1, 2], ["j_head"]);

        Assert.True(deformer.TryDeform(201, 101, [source], out var meshes));

        var vertices = Assert.Single(meshes).Vertices;
        Assert.Null(vertices[0].Normal);
        Assert.Null(vertices[1].Normal);
        Assert.Null(vertices[2].Normal);
        Assert.Null(vertices[3].Normal);
        Assert.Equal(Vector3.UnitZ, vertices[4].Normal);
    }

    [Fact]
    public void LeavesMatchingModelAndTargetCodeUntouched()
    {
        var deformer = new HumanPbdDeformer(CreatePbd());
        var sources = new[]
        {
            new ModelPreviewSourceMesh(0, "material", [], []),
        };

        Assert.True(deformer.TryDeform(101, 101, sources, out var result));
        Assert.Same(sources, result);
    }

    [Fact]
    public void RejectsUnknownDeformationPath()
    {
        var deformer = new HumanPbdDeformer(CreatePbd());

        Assert.False(deformer.TryDeform(9999, 101, [], out _));
    }

    [Fact]
    public void ReportsOnlyReachablePbdPathsAsCompatible()
    {
        var deformer = new HumanPbdDeformer(CreatePbd());

        Assert.True(deformer.CanDeform(201, 101));
        Assert.True(deformer.CanDeform(201, 201));
        Assert.False(deformer.CanDeform(101, 201));
        Assert.False(deformer.CanDeform(9999, 101));
    }

    private static byte[] CreatePbd(float[]? matrix = null)
    {
        using var stream = new MemoryStream();
        using var writer = new BinaryWriter(stream, Encoding.UTF8, true);
        writer.Write(2);
        writer.Write((ushort)101);
        writer.Write((short)0);
        writer.Write(0);
        writer.Write(1.0f);
        writer.Write((ushort)201);
        writer.Write((short)1);
        writer.Write(44);
        writer.Write(1.0f);

        writer.Write((short)-1);
        writer.Write((short)1);
        writer.Write((short)-1);
        writer.Write((short)0);
        writer.Write((short)0);
        writer.Write((short)-1);
        writer.Write((short)-1);
        writer.Write((short)1);

        writer.Write(1);
        writer.Write((ushort)56);
        writer.Write((ushort)0);
        foreach (var value in matrix ?? new float[]
                 {
                     1, 0, 0, 0,
                     0, 1, 0, 2,
                     0, 0, 1, 0,
                 })
            writer.Write(value);
        writer.Write(Encoding.UTF8.GetBytes("j_head\0"));
        writer.Flush();
        return stream.ToArray();
    }
}
