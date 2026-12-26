using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Numerics;
using System.Threading;
using ActorMorpher.Appearance;
using ActorMorpher.Interop;
using ActorMorpher.Preview;
using Xunit;

namespace ActorMorpher.Tests;

public sealed class SoftwareModelPreviewTests
{
    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(5);

    private static void SelectAndWait(SoftwareModelPreviewBackend backend, ModelSearchEntry entry)
    {
        backend.Select(entry);
        Assert.True(SpinWait.SpinUntil(() =>
        {
            backend.Process();
            return backend.Snapshot.State != ModelPreviewState.Loading;
        }, Timeout));
    }

    [Fact]
    public void BackendReselectionReusesGeometryWithoutChangingScene()
    {
        var cache = new PreviewResourceCache<(string, byte, ushort, byte), ModelPreviewCpuModel>();
        var loads = 0;
        var a = AssetEntry();
        var b = a with { SourceId = a.SourceId + 1 };
        var assets = new ModelPreviewAssetReport(a.ModelId, a.Category, ModelPreviewReadiness.AssetsComplete,
            [new(ModelPreviewAssetKind.Model, "Body", "body.mdl", true)]);
        using var backend = new SoftwareModelPreviewBackend(_ => assets,
            (path, variant, target, features) => cache.GetOrCreate((path, variant, target, features),
                () => { loads++; return Model([0, 1, 2]); }, _ => 256));
        SelectAndWait(backend, a);
        var original = backend.GetView()!.Value.Scene.Triangles.ToArray();
        SelectAndWait(backend, b);
        SelectAndWait(backend, a);
        Assert.Equal(1, loads);
        Assert.Equal(original, backend.GetView()!.Value.Scene.Triangles.ToArray());
        Assert.Equal(ModelPreviewState.Ready, backend.Snapshot.State);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void MatchingIdleMovesBodyAndAttachedHairTogetherOrKeepsTheWholeBindPose(bool matchHair)
    {
        const string skeleton = "chara/human/c0101/skeleton/base/b0001/skl_c0101b0001.sklb";
        const string hair = "c0101h0001_hir.mdl";
        var entry = AssetEntry() with { Category = ModelCategory.Human };
        var assets = new ModelPreviewAssetReport(entry.ModelId, entry.Category, ModelPreviewReadiness.AssetsComplete,
            [new(ModelPreviewAssetKind.Skeleton, "Base", skeleton, true),
             new(ModelPreviewAssetKind.Model, "Body", "body.mdl", true),
             new(ModelPreviewAssetKind.Model, "Hair", hair, true)], 101);
        var pose = new PreviewPose(
            path => path == "chara/xls/charadb/hairskeletontemplate.est"
                ? [1, 0, 0, 0, 1, 0, 101, 0, 2, 0] : null,
            path => path == skeleton ? new Dictionary<string, Matrix4x4>
            {
                ["root"] = Matrix4x4.Identity,
                ["head"] = Matrix4x4.CreateScale(5, 1, 1) * Matrix4x4.CreateTranslation(4, 0, 0),
            } : null,
            path => matchHair && path == "chara/human/c0101/skeleton/hair/h0002/skl_c0101h0002.sklb"
                ? new Dictionary<string, string> { ["hair"] = "head" } : null);
        var source = Model([0, 1, 2]);
        var mesh = source.Meshes[0];
        var normal = Vector3.Normalize(new Vector3(1, 0, 1));
        mesh.Vertices[1] = mesh.Vertices[1] with { Normal = normal, HairFlow = Vector3.UnitX };
        // A quarter of the body weight comes from the eighth influence.
        var blend = new ModelPreviewSkin(new(0.75f, 0, 0, 0), new(0, 0, 0, 0, W2: 1), new(0, 0, 0, 0.25f));
        var rigid = new ModelPreviewSkin(Vector4.UnitX, default);
        var bodyModel = source with
        {
            Meshes = [mesh with { Bones = ["root", "head"], Skin = [blend, blend, blend, default] }],
        };
        var hairModel = source with
        {
            SourcePath = hair,
            Meshes = [mesh with { Bones = ["hair"], Skin = [rigid, rigid, rigid, default] }],
        };
        using var backend = new SoftwareModelPreviewBackend(_ => assets,
            (path, _, _, _) => path == hair ? hairModel : bodyModel, applyPose: pose.Apply);

        SelectAndWait(backend, entry);

        var data = Assert.IsType<PreviewRenderData>(backend.RenderData);
        Assert.Equal(new Vector3(matchHair ? 3 : 1, -1, 0), data.Vertices[1].Position);
        Assert.Equal(new Vector3(matchHair ? 9 : 1, -1, 0), data.Vertices[4].Position);
        Assert.Equal(Vector3.UnitX * (matchHair ? 2 : 1), data.Vertices[1].HairFlow);
        Assert.Equal(Vector3.UnitX * (matchHair ? 5 : 1), data.Vertices[4].HairFlow);
        var expectedNormal = matchHair ? Vector3.Normalize(new Vector3(1, 0, 2)) : normal;
        Assert.True(Vector3.Distance(expectedNormal, data.Vertices[1].Normal) < 1e-5f);
        Assert.Equal(matchHair ? 9f : 1f, data.Bounds.Max.X);
        Assert.Equal(new Vector3(1, -1, 0), mesh.Vertices[1].Position);
        Assert.Equal(normal, mesh.Vertices[1].Normal);
    }

    [Fact]
    public void SharedHairUsesWearerParentsBeforeFillingMissingBonesFromTheHairModel()
    {
        const string hair = "chara/human/c0101/obj/hair/h0202/model/c0101h0202_hir.mdl";
        var assets = new ModelPreviewAssetReport(100, ModelCategory.Human, ModelPreviewReadiness.AssetsComplete,
            [new(ModelPreviewAssetKind.Skeleton, "Base", "chara/human/c0104/skeleton/base/b0001/skl_c0104b0001.sklb", true),
             new(ModelPreviewAssetKind.Model, "Hair", hair, true)], 104);
        var pose = new PreviewPose(
            path => path == "chara/xls/charadb/hairskeletontemplate.est"
                ? [2, 0, 0, 0, 202, 0, 101, 0, 202, 0, 104, 0, 203, 0, 7, 0] : null,
            _ => new Dictionary<string, Matrix4x4>
            {
                ["j_kao"] = Matrix4x4.CreateTranslation(16, 0, 0),
                ["j_ago"] = Matrix4x4.CreateTranslation(2, 0, 0),
                ["j_kubi"] = Matrix4x4.CreateTranslation(6, 0, 0),
            },
            path => path switch
            {
                "chara/human/c0104/skeleton/hair/h0007/skl_c0104h0007.sklb"
                    => new Dictionary<string, string> { ["shared"] = "j_ago" },
                "chara/human/c0101/skeleton/hair/h0203/skl_c0101h0203.sklb"
                    => new Dictionary<string, string> { ["shared"] = "j_kubi", ["sourceOnly"] = "j_kubi" },
                _ => null,
            });
        var model = Model([0, 1, 2]);
        var shared = new ModelPreviewSkin(Vector4.UnitX, default);
        var sourceOnly = new ModelPreviewSkin(Vector4.UnitX, new(1, 0, 0, 0));
        var mesh = model.Meshes[0] with { Bones = ["shared", "sourceOnly"], Skin = [shared, sourceOnly, shared, default] };

        var result = pose.Apply(assets, [model with { SourcePath = hair, Meshes = [mesh] }]);

        var vertices = result[0].Meshes[0].Vertices;
        Assert.Equal(1f, vertices[0].Position.X);
        Assert.Equal(7f, vertices[1].Position.X);
    }

    [Theory]
    [InlineData("Hair", "chara/human/c0101/obj/hair/h0001/model/c0101h0001_hir.mdl", "skeleton", true)]
    [InlineData("Face", "chara/human/c0101/obj/face/f0248/model/c0101f0248_fac.mdl", "j_f_lip_l", true)]
    [InlineData("Head", "chara/equipment/e9262/model/c0101e9262_met.mdl", "j_ex_met_va", true)]
    [InlineData("Body", "chara/equipment/e9174/model/c0101e9174_top.mdl", "j_ex_met_va", true)]
    [InlineData("Body", "chara/equipment/e9174/model/c0101e9174_top.mdl", "j_ex_top_a", false)]
    [InlineData("Hair", "chara/human/c0101/obj/hair/h0001/model/c0101h0001_hir.mdl", "skeleton", false, true)]
    public void OnlyHeadAttachmentsWithPositiveWeightsCanRecoverMissingBones(
        string slot, string path, string unknown, bool shouldPose, bool weightless = false)
    {
        var assets = new ModelPreviewAssetReport(100, ModelCategory.Human, ModelPreviewReadiness.AssetsComplete,
            [new(ModelPreviewAssetKind.Skeleton, "Base", "chara/human/c0101/skeleton/base/b0001/skl_c0101b0001.sklb", true),
             new(ModelPreviewAssetKind.Model, slot, path, true)], 101);
        var parentReads = 0;
        var pose = new PreviewPose(
            file => file == "chara/xls/charadb/hairskeletontemplate.est"
                ? [1, 0, 0, 0, 1, 0, 101, 0, 1, 0] : null,
            _ => new Dictionary<string, Matrix4x4>
            {
                ["j_kao"] = Matrix4x4.CreateTranslation(16, 0, 0),
                ["j_kubi"] = Matrix4x4.CreateTranslation(4, 0, 0),
                ["j_sebo_c"] = Matrix4x4.CreateTranslation(8, 0, 0),
            },
            _ => { parentReads++; return null; });
        var model = Model([0, 1, 2]);
        var mixed = new ModelPreviewSkin(new(0.125f, 0.375f, 0.5f, 0), new(0, 1, 2, 0));
        var unresolved = new ModelPreviewSkin(Vector4.UnitX, new(3, 0, 0, 0));
        var mesh = model.Meshes[0] with
        {
            Bones = ["j_kubi", "j_sebo_c", unknown, unknown + "_b"],
            Skin = [mixed, weightless ? default : unresolved, mixed, default],
        };
        var original = mesh.Vertices.ToArray();

        var result = pose.Apply(assets, [model with { SourcePath = path, Meshes = [mesh] }]);

        Assert.Equal(original, mesh.Vertices);
        var vertices = result[0].Meshes[0].Vertices;
        if (!shouldPose)
        {
            Assert.Equal(original, vertices);
            return;
        }
        // Retained weights 1:3 move by 7. Only the vertex without a usable influence follows the head.
        Assert.Equal(6f, vertices[0].Position.X);
        Assert.Equal(17f, vertices[1].Position.X);
        Assert.Equal(8f, vertices[2].Position.X);
        if (slot == "Hair")
            Assert.Equal(1, parentReads);
    }

    [Fact]
    public void SceneBuilderPreservesEveryTriangle()
    {
        const int triangleCount = 10_001;
        var indices = Enumerable.Range(0, triangleCount)
            .SelectMany(static _ => new ushort[] { 0, 1, 2 })
            .ToArray();
        var model = Model(indices);

        var scene = new SoftwareModelPreviewSceneBuilder().Build([model]);

        Assert.Equal(triangleCount, scene.Triangles.Count);
        Assert.Equal(triangleCount, scene.SourceTriangleCount);
    }

    [Fact]
    public void SceneBuilderRejectsInsteadOfCreatingHolesBeyondLimit()
    {
        var indices = Enumerable.Range(0, SoftwareModelPreviewSceneBuilder.MaximumTriangleCount + 1)
            .SelectMany(static _ => new ushort[] { 0, 1, 2 })
            .ToArray();

        Assert.Throws<InvalidDataException>(() => new SoftwareModelPreviewSceneBuilder().Build([Model(indices)]));
    }

    [Fact]
    public void SceneBuilderKeepsSmallFaceAndHairTriangles()
    {
        var vertices = new[]
        {
            Vertex(0, 0, 0),
            Vertex(0.0001f, 0, 0),
            Vertex(0, 0.0001f, 0),
        };
        var bounds = new ModelPreviewBounds(new Vector3(-1), new Vector3(1));
        var mesh = new ModelPreviewCpuMesh(0, "face", vertices, [0, 1, 2], bounds);
        var model = new ModelPreviewCpuModel([mesh], Array.Empty<ModelPreviewMeshIssue>(), bounds);

        var scene = new SoftwareModelPreviewSceneBuilder().Build([model]);

        Assert.Single(scene.Triangles);
    }

    [Fact]
    public void PreparedBatchesKeepSurfaceAttributesSidednessAndClothingDepthPriority()
    {
        var model = Model([0, 1, 2, 0, 2, 3]);
        var mesh = model.Meshes[0];
        var vertex = mesh.Vertices[2] with
        {
            Normal = Vector3.UnitY,
            UV = new Vector2(0.3f, 0.7f),
            UV2 = new Vector2(0.81f, 0.24f),
            HairFlow = Vector3.UnitZ,
            Color = new Vector4(0.2f, 0.3f, 0.4f, 0.5f),
        };
        mesh.Vertices[2] = vertex;
        using var backend = new SoftwareModelPreviewBackend(BodyAssets,
            (_, _, _, _) => model with
            {
                Meshes = [mesh with { MaterialPath = "skin" }, mesh with { MaterialPath = "lower" }, mesh],
            }, showBackfaces: path => path == "material",
            isBodySkin: path => path == "skin", isLowerBodyEquipment: path => path == "lower");

        SelectAndWait(backend, AssetEntry());

        var data = Assert.IsType<PreviewRenderData>(backend.RenderData);
        Assert.Equal(18, data.Vertices.Length);
        Assert.Equal(3, data.Batches.Length);
        var skin = data.Batches[0];
        var lower = data.Batches[1];
        var outer = data.Batches[2];
        Assert.False(skin.TwoSided);
        Assert.True(outer.TwoSided);
        Assert.True(skin.DepthOffset > lower.DepthOffset && lower.DepthOffset > outer.DepthOffset);
        Assert.Equal(12u, outer.First);
        Assert.Equal(6u, outer.Count);
        var expected = new PreviewVertex(vertex.Position, vertex.Normal, vertex.UV, vertex.Color, vertex.UV2, vertex.HairFlow);
        Assert.Equal(expected, data.Vertices[2]);
        Assert.Equal(expected, data.Vertices[16]);
    }

    [Fact]
    public void PreservesEyeChannelsAndSecondaryUvIncludingMissingAndOutOfRangeValues()
    {
        var model = new ModelPreviewMeshBuilder().Build([new(0, "face",
            [
                new(Vector4.UnitW, null, new Vector4(0, 0, 0.8f, 0.3f), Vector4.UnitX),
                new(Vector4.UnitX, null, new Vector4(1, 0, -1, 2), Vector4.UnitY),
                new(Vector4.UnitY, null, null, null),
            ], [0, 1, 2])]);
        using var backend = new SoftwareModelPreviewBackend(BodyAssets, (_, _, _, _) => model);
        SelectAndWait(backend, AssetEntry());

        var vertices = Assert.IsType<PreviewRenderData>(backend.RenderData).Vertices;
        Assert.Equal(Vector4.UnitX, vertices[0].Color);
        Assert.Equal(Vector4.UnitY, vertices[1].Color);
        Assert.Equal(new Vector2(0.8f, 0.3f), vertices[0].Uv2);
        Assert.Equal(new Vector2(-1, 2), vertices[1].Uv2);
        Assert.True(vertices[2].Uv2.X < 0);
    }

    [Fact]
    public void OnlyBodySkinAndClothingShareDepthPriority()
    {
        var model = Model([0, 1, 2]);
        string[] paths =
        [
            "chara/human/obj/body/skin", "chara/equipment/mt_top_a", "chara/equipment/mt_glv_a",
            "chara/equipment/mt_dwn_a", "chara/equipment/mt_sho_a",
            "chara/human/obj/hair/hair", "chara/human/obj/face/skin", "chara/equipment/mt_met_a",
            "chara/accessory/mt_nek_a", "chara/monster/mt_top_a",
        ];
        using var backend = new SoftwareModelPreviewBackend(BodyAssets,
            (_, _, _, _) => model with
            {
                Meshes = paths.Select(path => model.Meshes[0] with { MaterialPath = path }).ToArray(),
            }, isBodySkin: path => path == paths[0], isLowerBodyEquipment: path => path == paths[3]);

        SelectAndWait(backend, AssetEntry());

        var batches = Assert.IsType<PreviewRenderData>(backend.RenderData).Batches;
        Assert.Equal(paths.Length, batches.Length);
        Assert.All(batches[..5], batch => Assert.True(batch.IsClothingGroup));
        Assert.All(batches[5..], batch => Assert.False(batch.IsClothingGroup));
        Assert.Equal(0.006f, batches[0].DepthOffset);
        Assert.Equal(0, batches[1].DepthOffset);
        Assert.Equal(0.005f, batches[3].DepthOffset);
        // The nearest measured back collar was 4.266% of the model height behind the neck.
        var collarGap = model.Bounds.Size.Y * 0.04266f;
        Assert.True(batches[0].DepthOffset < collarGap + batches[1].DepthOffset);
    }

    [Fact]
    public void SharedSkinMaterialSeparatesLegsAtTheWaistFromNeckSkin()
    {
        var entry = AssetEntry() with { Category = ModelCategory.Human };
        var report = new ModelPreviewAssetReport(entry.ModelId, entry.Category, ModelPreviewReadiness.AssetsComplete,
        [
            new(ModelPreviewAssetKind.Model, "Body", "body_top.mdl", true),
            new(ModelPreviewAssetKind.Model, "Legs", "legs_dwn.mdl", true),
        ]);
        var model = Model([0, 1, 2]);
        var skin = model.Meshes[0] with { MaterialPath = "chara/human/obj/body/skin" };
        var lower = skin with { MaterialPath = "chara/equipment/mt_dwn_a" };
        var texture = ModelPreviewTexturePayload.FromBgra(1, 1, [1, 2, 3, 255]);
        using var backend = new SoftwareModelPreviewBackend(_ => report,
            (path, _, _, _) => model with { SourcePath = path, Meshes = path == "body_top.mdl" ? [skin] : [skin, lower] },
            isBodySkin: path => path == skin.MaterialPath, isLowerBodyEquipment: path => path == lower.MaterialPath,
            loadTexture: (_, _, _) => texture);

        SelectAndWait(backend, entry);

        var batches = Assert.IsType<PreviewRenderData>(backend.RenderData).Batches;
        Assert.Equal(3, batches.Length);
        Assert.Same(batches[0].Material, batches[1].Material);
        var height = model.Bounds.Size.Y;
        Assert.Equal(0.0275f * height, batches[1].DepthOffset);
        Assert.Equal(0.025f * height, batches[1].DepthOffset - batches[2].DepthOffset, 6);
        Assert.Equal(0.0005f * height, batches[0].DepthOffset - batches[2].DepthOffset, 6);
        // The exposed leg skin was 1.947% of model height in front of the sash.
        Assert.True(batches[1].DepthOffset > height * 0.01947f);
    }

    [Fact]
    public void BackendPublishesReadySceneAndUpdatesCamera()
    {
        var entry = AssetEntry();
        var assets = new ModelPreviewAssetReport(
            entry.ModelId,
            entry.Category,
            ModelPreviewReadiness.AssetsPartial,
            [new(ModelPreviewAssetKind.Model, "Body", "body.mdl", true)]);
        using var backend = new SoftwareModelPreviewBackend(_ => assets, (_, _, _, _) => Model([0, 1, 2]));

        SelectAndWait(backend, entry);
        var initial = Assert.IsType<SoftwareModelPreviewView>(backend.GetView());
        var prepared = Assert.IsType<PreviewRenderData>(backend.RenderData);
        Assert.True(ModelPreviewCameraFraming.TryCalculate(prepared.Bounds, 1, out var square));
        Assert.True(ModelPreviewCameraFraming.TryCalculate(prepared.Bounds, 0.5f, out var narrow));
        Assert.Equal(prepared.Bounds.Center, narrow.Target);
        Assert.True(narrow.Distance > square.Distance);
        backend.Orbit(10, -5);
        backend.AdjustZoom(2);
        var adjusted = Assert.IsType<SoftwareModelPreviewView>(backend.GetView());

        Assert.Equal(ModelPreviewState.Ready, backend.Snapshot.State);
        Assert.NotEqual(initial.Yaw, adjusted.Yaw);
        Assert.NotEqual(initial.Pitch, adjusted.Pitch);
        Assert.True(adjusted.Zoom > initial.Zoom);
        backend.ResetCamera();
        Assert.Equal(initial, backend.GetView()!.Value);
        Assert.Same(prepared, backend.RenderData);
        backend.Select(null);
        Assert.Null(backend.RenderData);
    }

    [Fact]
    public void FaceViewFramesPosedFaceWithoutFittingHairOrHeadgearAndReturnsToFullModel()
    {
        var entry = AssetEntry() with { Category = ModelCategory.Human };
        var report = new ModelPreviewAssetReport(entry.ModelId, entry.Category, ModelPreviewReadiness.AssetsPartial,
        [
            new(ModelPreviewAssetKind.Model, "Face", "face.mdl", true),
            new(ModelPreviewAssetKind.Model, "Hands", "missing.mdl", true, false),
            new(ModelPreviewAssetKind.Model, "Hair", "hair.mdl", true, false),
            new(ModelPreviewAssetKind.Model, "Body", "body.mdl", true),
            new(ModelPreviewAssetKind.Model, "Head", "head.mdl", true, false),
        ]);
        using var backend = new SoftwareModelPreviewBackend(_ => report,
            (path, _, _, _) => path == "missing.mdl" ? null : Model([0, 1, 2]) with { SourcePath = path },
            applyPose: (_, models, _) => models.Select(model => model with
            {
                Bounds = model.SourcePath switch
                {
                    "face.mdl" => new(new(-1, 8, -1), new(1, 10, 2)),
                    "hair.mdl" => new(new(-3, 9, -2), new(3, 11, 1)),
                    "head.mdl" => new(new(-2, 10, -1), new(2, 12, 1)),
                    _ => new(new(-5, 0, -4), new(5, 9, 4)),
                },
            }).ToArray());
        SelectAndWait(backend, entry);
        var full = backend.GetView()!.Value;
        var data = backend.RenderData;
        var face = new ModelPreviewBounds(new(-1, 8, -1), new(1, 10, 2));
        Assert.Null(full.FaceBounds);
        Assert.Equal(face, full.Scene.FaceBounds);
        Assert.Equal(4, full.Scene.Triangles.Count);
        var tangent = MathF.Tan(17.5f * MathF.PI / 180);
        Assert.Equal(2 / tangent * 1.25f + 1.5f, ModelPreviewCameraFraming.FaceDistance(face, 0.5f), 4);
        Assert.Equal(1 / tangent * 1.25f + 1.5f, ModelPreviewCameraFraming.FaceDistance(face, 2), 4);

        backend.FocusFace();
        var front = backend.GetView()!.Value;
        Assert.Equal(face, front.FaceBounds);
        Assert.Equal((0f, -0.12f), (front.Yaw, front.Pitch));
        backend.Orbit(6, -3);
        var rotated = backend.GetView()!.Value;
        Assert.Equal(face, rotated.FaceBounds);
        Assert.NotEqual(front.Yaw, rotated.Yaw);
        Assert.NotEqual(front.Pitch, rotated.Pitch);
        backend.FocusFace();
        Assert.Equal(front, backend.GetView()!.Value);
        backend.ResetCamera();
        Assert.Equal(full, backend.GetView()!.Value);
        Assert.Same(data, backend.RenderData);
        backend.FocusFace();
        SelectAndWait(backend, entry with { SourceId = entry.SourceId + 1 });
        Assert.Null(backend.GetView()!.Value.FaceBounds);
    }

    [Fact]
    public void FaceViewUsesIndependentDemihumanHeadButNotHumanHeadgear()
    {
        var head = new ModelPreviewBounds(new(-1, 7, -1), new(1, 9, 1));
        using var backend = new SoftwareModelPreviewBackend(entry =>
            new(entry.ModelId, entry.Category, ModelPreviewReadiness.AssetsComplete,
            [
                new(ModelPreviewAssetKind.Model, "Body", "body.mdl", true),
                new(ModelPreviewAssetKind.Model, "Head", "head.mdl", true),
            ]), (path, _, _, _) => Model([0, 1, 2]) with
            {
                SourcePath = path, Bounds = path == "head.mdl" ? head : new(new(-3), new(3)),
            });
        SelectAndWait(backend, AssetEntry() with { Category = ModelCategory.Demihuman });
        backend.FocusFace();
        Assert.Equal(head, backend.GetView()!.Value.FaceBounds);
        SelectAndWait(backend, AssetEntry() with { Category = ModelCategory.Human });
        Assert.Null(backend.GetView()!.Value.Scene.FaceBounds);
    }

    [Fact]
    public void BackendUsesSoftwareGeometryForHumanModels()
    {
        var entry = AssetEntry() with { Category = ModelCategory.Human };
        var assets = new ModelPreviewAssetReport(
            entry.ModelId,
            entry.Category,
            ModelPreviewReadiness.AssetsComplete,
            [new(ModelPreviewAssetKind.Model, "Body", "body.mdl", true)]);
        using var backend = new SoftwareModelPreviewBackend(_ => assets, (_, _, _, _) => Model([0, 1, 2]));

        SelectAndWait(backend, entry);

        Assert.Equal(ModelPreviewState.Ready, backend.Snapshot.State);
        var full = Assert.IsType<SoftwareModelPreviewView>(backend.GetView());
        Assert.Null(full.Scene.FaceBounds);
        backend.FocusFace();
        Assert.Equal(full, backend.GetView()!.Value);
    }

    [Fact]
    public void BackendDoesNotPublishFloatingOptionalPartsWhenRequiredBodyFails()
    {
        var entry = AssetEntry() with { Category = ModelCategory.Human };
        var assets = new ModelPreviewAssetReport(
            entry.ModelId,
            entry.Category,
            ModelPreviewReadiness.AssetsComplete,
            [
                new(ModelPreviewAssetKind.Model, "Body", "body.mdl", true),
                new(ModelPreviewAssetKind.Model, "Hair", "hair.mdl", true, false),
            ]);
        using var backend = new SoftwareModelPreviewBackend(
            _ => assets,
            (path, _, _, _) => path == "body.mdl" ? throw new InvalidDataException("PBD failed") : Model([0, 1, 2]));

        SelectAndWait(backend, entry);

        Assert.Equal(ModelPreviewState.Failed, backend.Snapshot.State);
        Assert.Null(backend.GetView());
    }

    [Fact]
    public void BackendPassesSelectedHumanFacialFeaturesToFaceParser()
    {
        var customize = new byte[26];
        customize[12] = 0x10;
        var entry = AssetEntry() with
        {
            Category = ModelCategory.Human,
            HumanAppearance = new HumanAppearance(customize, new ulong[10], 0, 0, false),
        };
        var assets = new ModelPreviewAssetReport(
            entry.ModelId,
            entry.Category,
            ModelPreviewReadiness.AssetsComplete,
            [new(ModelPreviewAssetKind.Model, "Face", "face.mdl", true)],
            1201);
        byte passedFeatures = 0;
        using var backend = new SoftwareModelPreviewBackend(
            _ => assets,
            (_, _, _, features) =>
            {
                passedFeatures = features;
                return Model([0, 1, 2]);
            });

        SelectAndWait(backend, entry);

        Assert.Equal((byte)0x10, passedFeatures);
        Assert.Equal(ModelPreviewState.Ready, backend.Snapshot.State);
    }

    public enum SelectionChange { OtherSource, BackToFirst, Reopen, Territory }

    [Theory]
    [InlineData(SelectionChange.OtherSource)]
    [InlineData(SelectionChange.BackToFirst)]
    [InlineData(SelectionChange.Reopen)]
    [InlineData(SelectionChange.Territory)]
    public void BlockedTextureDoesNotBlockUpdatesOrPublishAnObsoletePreview(SelectionChange change)
    {
        using var reading = new ManualResetEventSlim();
        using var release = new ManualResetEventSlim();
        var caller = Environment.CurrentManagedThreadId;
        var readOnCaller = false;
        var released = false;
        var oldToken = CancellationToken.None;
        var inspections = 0;
        var textures = 0;
        var latest = ModelPreviewTexturePayload.FromBgra(1, 1, [4, 5, 6, 255]);
        var published = new List<(ModelSource Source, string Path, long Triangles, int Thread)>();
        var first = AssetEntry() with { Category = ModelCategory.Human, Source = ModelSource.BattleNpc };
        var other = first with { Source = ModelSource.EventNpc };
        var context = new PreviewContext();
        var now = DateTimeOffset.UnixEpoch;
        var backend = new SoftwareModelPreviewBackend(BodyAssets,
            (_, _, _, _) =>
            {
                readOnCaller |= Environment.CurrentManagedThreadId == caller;
                return inspections == 1 ? Model([0, 1, 2]) : Model([0, 1, 2, 0, 2, 3]);
            },
            geometryInspector: new ModelPreviewGeometryInspector(_ =>
            {
                readOnCaller |= Environment.CurrentManagedThreadId == caller;
                return new(1, 4, 3 * Interlocked.Increment(ref inspections), 1, new(-Vector3.One, Vector3.One));
            }),
            publishGeometry: (entry, report) => published.Add((entry.Source, report.Parts.Single().Path,
                report.TriangleCount, Environment.CurrentManagedThreadId)),
            createContext: _ => ModelPreviewTextureContext.Default,
            loadTexture: (_, _, token) =>
            {
                readOnCaller |= Environment.CurrentManagedThreadId == caller;
                if (Interlocked.Increment(ref textures) == 1)
                {
                    oldToken = token;
                    reading.Set();
                    released = release.Wait(Timeout);
                    return ModelPreviewTexturePayload.FromBgra(1, 1, [1, 2, 3, 255]);
                }
                return latest;
            });
        using var controller = new ModelPreviewController(backend, context, getNow: () => now);
        void Dispatch()
        {
            now += ModelPreviewController.SelectionDebounce;
            controller.Process();
        }

        try
        {
            controller.SetActive(true);
            controller.Select(first);
            Dispatch();
            Assert.True(reading.Wait(Timeout));
            controller.Process();
            Assert.Equal(ModelPreviewState.Loading, controller.Snapshot.State);
            if (change == SelectionChange.Reopen)
            {
                controller.SetActive(false);
                Assert.Equal(ModelPreviewState.Suspended, controller.Snapshot.State);
                controller.SetActive(true);
            }
            else if (change == SelectionChange.Territory)
            {
                context.TerritoryId++;
                controller.Process();
            }
            else
            {
                controller.Select(other);
                if (change == SelectionChange.BackToFirst)
                {
                    Dispatch();
                    controller.Select(first);
                }
            }
            Dispatch();
            Assert.True(oldToken.IsCancellationRequested);
            Assert.Equal(ModelPreviewState.Loading, controller.Snapshot.State);
            Assert.Null(backend.GetView());
            Assert.Null(backend.RenderData);
            Assert.Empty(published);
            Assert.Equal(1, Volatile.Read(ref inspections));
        }
        finally
        {
            release.Set();
        }

        Assert.True(SpinWait.SpinUntil(() =>
        {
            controller.Process();
            return controller.Snapshot.State != ModelPreviewState.Loading;
        }, Timeout));
        Assert.True(released);
        Assert.False(readOnCaller);
        Assert.Equal(ModelPreviewState.Ready, controller.Snapshot.State);
        var expected = change == SelectionChange.OtherSource ? other : first;
        Assert.Equal((expected.Source, $"{expected.Source}.mdl", 2L, caller), Assert.Single(published));
        Assert.Equal(2, backend.GetView()!.Value.Scene.Triangles.Count);
        Assert.Equal(2, textures);
        var batch = Assert.Single(backend.RenderData!.Batches);
        Assert.Same(latest, batch.Material);
        Assert.Equal(6u, batch.Count);
    }

    [Fact]
    public void DisposeCancelsAndDrainsActiveTexturePreparation()
    {
        using var reading = new ManualResetEventSlim();
        var cancelled = false;
        var backend = new SoftwareModelPreviewBackend(BodyAssets, (_, _, _, _) => Model([0, 1, 2]),
            createContext: _ => ModelPreviewTextureContext.Default,
            loadTexture: (_, _, token) =>
            {
                reading.Set();
                cancelled = token.WaitHandle.WaitOne(Timeout);
                token.ThrowIfCancellationRequested();
                return null;
            });
        using (backend)
        {
            backend.Select(AssetEntry());
            Assert.True(reading.Wait(Timeout));
        }

        Assert.True(cancelled);
        Assert.Null(backend.GetView());
    }

    [Fact]
    public void SceneFailureStillPublishesTheGeometryInspection()
    {
        ModelPreviewGeometryReport? published = null;
        using var backend = new SoftwareModelPreviewBackend(BodyAssets, (_, _, _, _) => Model([0, 0, 0]),
            geometryInspector: new ModelPreviewGeometryInspector(_ => new(1, 4, 3, 1, new(-Vector3.One, Vector3.One))),
            publishGeometry: (_, report) => published = report);

        SelectAndWait(backend, AssetEntry());

        Assert.Equal(ModelPreviewState.Failed, backend.Snapshot.State);
        Assert.Null(backend.GetView());
        Assert.Equal(ModelPreviewGeometryState.Ready, published?.State);
    }

    [Fact]
    public void BrokenMaterialIsTriedOnceAndDoesNotSuppressOtherTextures()
    {
        var model = Model([0, 1, 2, 0, 2, 3]);
        var mesh = model.Meshes[0];
        var attempts = 0;
        var valid = ModelPreviewTexturePayload.FromBgra(1, 1, [3, 2, 1, 255]);
        using var backend = new SoftwareModelPreviewBackend(BodyAssets,
            (_, _, _, _) => model with { Meshes = [mesh, mesh with { MaterialPath = "valid" }] },
            loadTexture: (path, _, _) =>
            {
                if (path == "valid")
                    return valid;
                attempts++;
                throw new InvalidDataException("Broken material");
            });

        SelectAndWait(backend, AssetEntry());

        Assert.Equal(ModelPreviewState.Ready, backend.Snapshot.State);
        Assert.Equal(1, attempts);
        Assert.Collection(backend.RenderData!.Batches,
            first => Assert.Null(first.Material),
            second => Assert.Same(valid, second.Material));
    }

    private sealed class PreviewContext : IClientContext
    {
        public uint TerritoryId { get; set; } = 1;
        public bool IsLoggedIn => true;
        public bool IsGPosing => false;
    }

    private static ModelPreviewAssetReport BodyAssets(ModelSearchEntry entry)
        => new(entry.ModelId, entry.Category, ModelPreviewReadiness.AssetsComplete,
            [new(ModelPreviewAssetKind.Model, "Body", $"{entry.Source}.mdl", true)]);

    private static ModelPreviewCpuModel Model(ushort[] indices)
    {
        var vertices = new[]
        {
            Vertex(-1, -1, 0),
            Vertex(1, -1, 0),
            Vertex(1, 1, 0),
            Vertex(-1, 1, 0),
        };
        var bounds = new ModelPreviewBounds(new Vector3(-1, -1, 0), new Vector3(1, 1, 0.1f));
        var mesh = new ModelPreviewCpuMesh(0, "material", vertices, indices, bounds);
        return new ModelPreviewCpuModel([mesh], Array.Empty<ModelPreviewMeshIssue>(), bounds);
    }

    private static ModelPreviewVertex Vertex(float x, float y, float z)
        => new(new Vector3(x, y, z), Vector3.UnitZ, Vector2.Zero, Vector4.One);

    private static ModelSearchEntry AssetEntry()
        => new(
            100,
            ModelCategory.Monster,
            ModelSource.ModelChara,
            100,
            "Monster",
            3,
            1,
            1,
            1,
            0,
            0,
            0,
            null,
            AppearanceCompleteness.ModelOnly,
            null);
}
