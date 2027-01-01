using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using NUnit.Framework;
using Unity.Burst;
using Unity.Collections;
using Unity.Entities;
using Unity.Jobs;
using Unity.Mathematics;
using Unity.Transforms;
using UnityEditor;
using SA.Animation;
using SA.Animation.Content;
using SA.Editor;
using SA.Motion.Mechanics;
using SA.Motion.Numerics;
using SA.Motion.Unity;
using SA.Shape;
using SA.Shape.Unity;
using Hash128 = Unity.Entities.Hash128;

namespace SA.Tests
{
    public class ShapeJobTests
    {
        const int Canonical = 56;
        const int Steps = 40;
        const int PaletteSteps = 16;
        const string TraceName = "ShapeTrace.bytes";
        const string PaletteName = "ShapePalette.bytes";
        const string QuaterniusModel = "Packages/com.humanoid.clips/Models/UAL1_Standard.fbx";
        const string EvidenceDirectory = "Logs/SA.Shape";

        [TestCase("Walk_Loop")]
        [TestCase("Jog_Fwd_Loop")]
        public void FiveQuaterniusShapesPlayTheSameClipWithStableContacts(string clipName)
        {
            var mannequin = AssetDatabase.LoadAssetAtPath<UnityEngine.GameObject>(QuaterniusModel);
            if (mannequin == null)
                Assert.Ignore("Install the CC0 com.humanoid.clips package to run Quaternius runtime shape checks.");
            var character = UnityEngine.Object.Instantiate(mannequin);
            character.name = mannequin.name;
            try
            {
                Assert.IsTrue(FamilyClips.TryPlan(character, out var plan, out var error), error);
                using (plan)
                    VerifyQuaterniusShapes(plan, clipName);
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(character);
            }
        }

        static void VerifyQuaterniusShapes(FamilyRigPlan plan, string clipName)
        {
            var clip = Array.Find(AssetDatabase.LoadAllAssetsAtPath(QuaterniusModel),
                asset => asset is UnityEngine.AnimationClip && asset.name == clipName) as UnityEngine.AnimationClip;
            Assert.IsNotNull(clip);
            const float sampleRate = 60f;
            Assert.IsTrue(FamilyClips.TrySampleFixed(plan, clip, sampleRate, out var samples, out var roots, out _, out var frames,
                out var error), error);
            var duration = FamilyClips.EncodedDuration(clip, sampleRate);
            var contacts = FamilyClips.FootContacts(samples, frames, duration, true);
            Assert.That(contacts.Length, Is.EqualTo(frames * 4));
            Assert.IsTrue(SharedFamilyBake.EncodeCanonicalSamples(samples, frames, duration, true, RootPolicy.Planar, roots,
                Array.Empty<PoseMarker>(), contacts, false, out var encoded, out error), error);
            using var scene = new Shaped { Stage = new SharedFamilyJobTests.Stage { World = new World("SA.QuaterniusShape") } };
            var stage = scene.Stage;
            var manager = stage.World.EntityManager;
            Assert.AreEqual(AnimationError.None,
                RetargetFile.Encode(plan.binding, plan.canonicalParents, plan.canonicalReference, plan.rows, out var tableBytes));
            var table = FamilyClipRuntimeCheck.TableBlob(plan, tableBytes);
            stage.Tables.Add(table);
            var sharedClip = SharedFamilyBake.MakeClipBlob(encoded, duration, frames, true);
            stage.Clips.Add(sharedClip);
            var definition = QuaterniusShape(scene, plan, table.Value.Target);
            var shapeNames = new[] { "Default", "Child", "Short and wide", "Tall and thin", "Long legs" };
            var proportions = new[]
            {
                new[] { 1f, 1f, 1f, 1f, 1f, 1f },
                new[] { 0.75f, 0.86f, 0.93f, 0.91f, 0.97f, 1.23f },
                new[] { 0.86f, 1.25f, 0.98f, 0.94f, 0.96f, 1f },
                new[] { 1.17f, 0.81f, 1.05f, 1.04f, 1.04f, 0.94f },
                new[] { 1f, 1f, 1.25f, 1f, 1f, 1f }
            };
            for (var shape = 0; shape < shapeNames.Length; shape++)
                for (var repeat = 0; repeat < 2; repeat++)
                {
                    var rig = Shape(scene, SharedFamilyJobTests.Rig(stage, plan.parents, table, new[] { sharedClip }, new[] { 1f }, 0f),
                        definition, false);
                    manager.AddComponentData(rig, LocalTransform.Identity);
                    manager.AddComponentData(rig, new ShapeRootMotion { ApplyToRig = 1 });
                    manager.AddComponentData(rig, new ShapeReachTargets { PlantFeet = 1 });
                    manager.AddComponentData(rig, new ShapeReachStatus());
                    var channels = manager.GetBuffer<ShapeChannelState>(rig);
                    for (var channel = 0; channel < proportions[shape].Length; channel++)
                        Assert.IsTrue(ShapeControl.SetRequested(channels, (uint)(channel + 1), math.log(proportions[shape][channel])));
                }
            stage.System = stage.World.GetOrCreateSystemManaged<SharedFamilySystem>();
            scene.Timeline = stage.World.GetOrCreateSystemManaged<ShapeTimelineSystem>();
            var pose = new Pose[plan.BoneCount];
            var models = new RigidPose[plan.BoneCount];
            var plantedFrames = new int[shapeNames.Length];
            var maximumError = new float[shapeNames.Length];
            var leftHand = plan.boneOfCanonical[13];
            var leftShoulder = plan.boneOfCanonical[11];
            var contactSheet = clipName == "Walk_Loop" ? new List<string> { "shape,phase,bone,parent,role,x,y,z" } : null;
            if (contactSheet != null)
                Directory.CreateDirectory(EvidenceDirectory);
            for (var frame = 0; frame < frames; frame++)
            {
                scene.Step(1f / sampleRate);
                for (var shape = 0; shape < shapeNames.Length; shape++)
                {
                    var rig = stage.Rigs[2 * shape];
                    var twin = stage.Rigs[2 * shape + 1];
                    var actual = manager.GetBuffer<ShapeDisplayedPose>(rig, true);
                    var expected = manager.GetBuffer<ShapeDisplayedPose>(twin, true);
                    for (var bone = 0; bone < plan.BoneCount; bone++)
                    {
                        pose[bone] = actual[bone].Value;
                        Assert.AreEqual(expected[bone].Value, pose[bone], $"{shapeNames[shape]}, frame {frame}, bone {bone}");
                        Assert.IsTrue(RigidMath.UnitPose(pose[bone]));
                    }
                    Assert.AreEqual(AnimationError.None, RigidMath.Model(plan.parents, pose, models));
                    var reach = manager.GetComponentData<ShapeReachStatus>(rig);
                    var world = manager.GetComponentData<LocalTransform>(rig).ToMatrix();
                    var deformations = manager.GetBuffer<ShapeSkinDeformation>(rig, true);
                    CheckFoot(definition.Value.SupportA, reach.LeftFoot, models, deformations, world,
                        ref plantedFrames[shape], ref maximumError[shape]);
                    CheckFoot(definition.Value.SupportB, reach.RightFoot, models, deformations, world,
                        ref plantedFrames[shape], ref maximumError[shape]);
                    var targets = manager.GetComponentData<ShapeReachTargets>(rig);
                    if (frame == 1)
                    {
                        var target = models[leftHand].Position * 0.75f + models[leftShoulder].Position * 0.25f;
                        targets.LeftHand = new ShapeReachTarget { Enabled = 1, WorldPosition = math.transform(world, Conversions.ToUnity(target)) };
                        manager.SetComponentData(rig, targets);
                        manager.SetComponentData(twin, targets);
                    }
                    if (frame == 2)
                    {
                        Assert.That(reach.LeftHandResidual, Is.InRange(0f, 0.01f));
                        targets.LeftHand = default;
                        manager.SetComponentData(rig, targets);
                        manager.SetComponentData(twin, targets);
                    }
                    if (contactSheet != null && (frame == 4 || frame == frames / 3 || frame == frames * 2 / 3))
                    {
                        WriteMeshFrame(plan, models, deformations, shape, frame);
                        for (var bone = 0; bone < models.Length; bone++)
                        {
                            var point = models[bone].Position;
                            contactSheet.Add(FormattableString.Invariant($"{shapeNames[shape]},{frame},{bone},{plan.parents[bone]},{plan.canonicalOfBone[bone]},{point.X},{point.Y},{point.Z}"));
                        }
                    }
                }
            }
            for (var shape = 0; shape < shapeNames.Length; shape++)
            {
                Assert.That(plantedFrames[shape], Is.GreaterThan(frames / 4), shapeNames[shape]);
                TestContext.WriteLine(FormattableString.Invariant($"{clipName} {shapeNames[shape]} {plantedFrames[shape]} planted samples {maximumError[shape] * 1000f:F3} mm"));
            }
            if (contactSheet != null)
                File.WriteAllLines(Path.Combine(EvidenceDirectory, "body-shape-walk.csv"), contactSheet);
        }

        static void WriteMeshFrame(FamilyRigPlan plan, RigidPose[] models, DynamicBuffer<ShapeSkinDeformation> deformations,
            int shape, int frame)
        {
            using var output = new StreamWriter(Path.Combine(EvidenceDirectory, $"body-shape-walk-{shape}-{frame}.obj"));
            var firstVertex = 1;
            foreach (var renderer in plan.Character.GetComponentsInChildren<UnityEngine.SkinnedMeshRenderer>())
            {
                var mesh = renderer.sharedMesh;
                if (mesh == null)
                    continue;
                var bones = renderer.bones;
                var indices = Array.ConvertAll(bones, bone => Array.IndexOf(plan.bones, bone));
                if (Array.Exists(indices, index => index < 0))
                    continue;
                var bindposes = Array.ConvertAll(mesh.bindposes, AffineOf);
                var positions = new Affine[bones.Length];
                var deforms = deformations.Reinterpret<Affine>().AsNativeArray().AsReadOnlySpan();
                Assert.That(ShapeSkinUpload.BuildPalette(Affine.Identity, models, deforms, indices, bindposes,
                    new Affine[models.Length], positions, new Float3x3[bones.Length]), Is.EqualTo(AnimationError.None));
                var vertices = mesh.vertices;
                var weights = mesh.boneWeights;
                for (var vertex = 0; vertex < vertices.Length; vertex++)
                {
                    var weight = weights[vertex];
                    var source = vertices[vertex];
                    var point = new Float3(source.x, source.y, source.z);
                    var result = WeightedPoint(positions, weight.boneIndex0, weight.weight0, point)
                        + WeightedPoint(positions, weight.boneIndex1, weight.weight1, point)
                        + WeightedPoint(positions, weight.boneIndex2, weight.weight2, point)
                        + WeightedPoint(positions, weight.boneIndex3, weight.weight3, point);
                    Assert.IsTrue(result.IsFinite);
                    output.WriteLine(FormattableString.Invariant($"v {result.X} {result.Y} {result.Z}"));
                }
                var triangles = mesh.triangles;
                for (var i = 0; i < triangles.Length; i += 3)
                    output.WriteLine(FormattableString.Invariant($"f {firstVertex + triangles[i]} {firstVertex + triangles[i + 1]} {firstVertex + triangles[i + 2]}"));
                firstVertex += vertices.Length;
            }
        }

        static Float3 WeightedPoint(Affine[] palette, int bone, float weight, Float3 point)
        {
            if (weight == 0f)
                return Float3.Zero;
            var matrix = palette[bone];
            return (matrix.C0 * point.X + matrix.C1 * point.Y + matrix.C2 * point.Z + matrix.C3) * weight;
        }

        static Affine AffineOf(UnityEngine.Matrix4x4 matrix) => new Affine(
            new Float3(matrix.m00, matrix.m10, matrix.m20), new Float3(matrix.m01, matrix.m11, matrix.m21),
            new Float3(matrix.m02, matrix.m12, matrix.m22), new Float3(matrix.m03, matrix.m13, matrix.m23));

        static void CheckFoot(in ShapeMarker sole, in ShapeFootAnchor anchor, RigidPose[] models,
            DynamicBuffer<ShapeSkinDeformation> deformations, float4x4 world, ref int samples, ref float worst)
        {
            if (anchor.Planted == 0)
                return;
            Assert.IsTrue(ShapeContactUpload.MarkerPoint(models[sole.Bone], deformations[sole.Bone].Value, sole.Offset, out var point));
            var distance = math.distance(math.transform(world, Conversions.ToUnity(point)), anchor.WorldPosition);
            Assert.That(distance, Is.LessThan(0.01f));
            samples++;
            worst = math.max(worst, distance);
        }

        static BlobAssetReference<ShapeDefinitionData> QuaterniusShape(Shaped scene, FamilyRigPlan plan, AssetId target)
        {
            var channels = new ShapeChannel[6];
            for (var channel = 0; channel < channels.Length; channel++)
                channels[channel] = new ShapeChannel((uint)(channel + 1), -0.4f, 0.4f, 0f, 0f);
            var offsets = new List<OffsetEffect>();
            var skin = new List<SkinEffect>();
            for (var bone = 1; bone < plan.BoneCount; bone++)
            {
                var role = plan.canonicalOfBone[bone];
                var region = role >= 48 ? 2 : role >= 10 ? 3 : role >= 6 ? 5 : 4;
                offsets.Add(new OffsetEffect(0, bone, Float3.Zero, 1f));
                if (role == 10 || role == 29 || role == 48 || role == 52)
                    offsets.Add(new OffsetEffect(1, bone, Float3.Zero, 1f));
                if (role >= 0 && bone != plan.Hips)
                    offsets.Add(new OffsetEffect(region, bone, Float3.Zero, 1f));
                skin.Add(new SkinEffect(0, bone, Float3.One));
                skin.Add(new SkinEffect(1, bone, new Float3(1f, 0f, 1f)));
                skin.Add(new SkinEffect(region, bone, Float3.One));
            }
            var reference = new RigidPose[plan.BoneCount];
            Assert.AreEqual(AnimationError.None, RigidMath.Model(plan.parents, plan.calibration, reference));
            var left = plan.boneOfCanonical[51] > 0 ? plan.boneOfCanonical[51] : plan.boneOfCanonical[50];
            var right = plan.boneOfCanonical[55] > 0 ? plan.boneOfCanonical[55] : plan.boneOfCanonical[54];
            var leftOffset = Quaternion.Rotate(Quaternion.InverseUnit(reference[left].Rotation), new Float3(0f, -reference[left].Position.Y, 0f));
            var rightOffset = Quaternion.Rotate(Quaternion.InverseUnit(reference[right].Rotation), new Float3(0f, -reference[right].Position.Y, 0f));
            return Definition(scene, 36u, target,
                new ShapeMarker(left, leftOffset), new ShapeMarker(right, rightOffset),
                channels, offsets.ToArray(), skin.ToArray(), Array.Empty<ShapeMorph>(), Array.Empty<MorphEffect>());
        }

        [Test, Explicit]
        public void CpuFrameForTenThousandShapedAndDefaultRigs()
        {
            const int count = 10000;
            var neutral = CrowdFrameTimes(count, false);
            var shaped = CrowdFrameTimes(count, true);
            var machine = UnityEngine.SystemInfo.deviceName + " / " + UnityEngine.SystemInfo.processorType;
            var result = FormattableString.Invariant($"{machine}: {count} rigs × {Canonical} bones; default median {neutral.x:F3} ms, p95 {neutral.y:F3} ms; shaped median {shaped.x:F3} ms, p95 {shaped.y:F3} ms");
            TestContext.WriteLine(result);
            Directory.CreateDirectory(EvidenceDirectory);
            File.WriteAllText(Path.Combine(EvidenceDirectory, "body-shape-crowd.txt"), result);
        }

        static double2 CrowdFrameTimes(int count, bool shaped)
        {
            using var scene = new Shaped { Stage = new SharedFamilyJobTests.Stage { World = new World("SA.ShapeCrowd") } };
            var stage = scene.Stage;
            var manager = stage.World.EntityManager;
            var reference = SharedFamilyBake.CanonicalReferencePoses();
            var parents = SharedFamilyBake.CanonicalParentsArray();
            var table = SharedFamilyJobTests.FullTable(stage, reference, parents);
            var clip = SharedFamilyJobTests.Clip(stage, reference, 61, 1d, 0.4f, 0d);
            var prototype = SharedFamilyJobTests.Rig(stage, parents, table, new[] { clip }, new[] { 1f }, 0f);
            if (shaped)
            {
                Shape(scene, prototype, FullShape(scene, table), false);
                Assert.IsTrue(ShapeControl.SetRequested(manager.GetBuffer<ShapeChannelState>(prototype), 11u, 1f));
            }
            using (var entities = new NativeArray<Entity>(count - 1, Allocator.Temp))
                manager.Instantiate(prototype, entities);
            stage.System = stage.World.GetOrCreateSystemManaged<SharedFamilySystem>();
            scene.Timeline = stage.World.GetOrCreateSystemManaged<ShapeTimelineSystem>();
            const int warmup = 12;
            var samples = new double[40];
            var watch = new Stopwatch();
            for (var step = 0; step < warmup + samples.Length; step++)
            {
                watch.Restart();
                scene.Step(1f / 60f);
                watch.Stop();
                if (step >= warmup)
                    samples[step - warmup] = watch.Elapsed.TotalMilliseconds;
            }
            if (shaped)
            {
                Assert.That(ShapeTimelineSystem.LastEntityCount, Is.EqualTo(count));
                Assert.That(manager.GetComponentData<ShapePoseState>(prototype).Native, Is.EqualTo(1));
                Assert.That(manager.GetComponentData<ShapeState>(prototype).Revision, Is.GreaterThan(0));
            }
            else
                Assert.That(manager.GetComponentData<SharedPoseState>(prototype).Native, Is.EqualTo(1));
            Array.Sort(samples);
            return new double2((samples[19] + samples[20]) * 0.5d, samples[37]);
        }

        [Test]
        public void ExtractedRootUsesLegLengthAndCrossesTheLoopInBothDirections()
        {
            using var scene = new Shaped { Stage = new SharedFamilyJobTests.Stage { World = new World("SA.ShapeRoot") } };
            var stage = scene.Stage;
            var reference = SharedFamilyBake.CanonicalReferencePoses();
            var parents = SharedFamilyBake.CanonicalParentsArray();
            var table = SharedFamilyJobTests.FullTable(stage, reference, parents);
            var frames = new Pose[reference.Length * 2];
            reference.CopyTo(frames, 0);
            reference.CopyTo(frames, reference.Length);
            var roots = new[] { RigidPose.Identity, new RigidPose(new Float3(0f, 0f, 1f), Quaternion.Identity) };
            Assert.IsTrue(SharedFamilyBake.EncodeCanonicalSamples(frames, 2, 1d, true, RootPolicy.Planar, roots,
                Array.Empty<PoseMarker>(), true, out var encoded, out var error), error);
            var clip = SharedFamilyBake.MakeClipBlob(encoded, 1d, 2, true);
            stage.Clips.Add(clip);
            var definition = Definition(scene, 10u, table.Value.Target,
                new ShapeMarker(50, new Float3(0f, -0.1f, 0f)), new ShapeMarker(54, new Float3(0f, -0.1f, 0f)),
                new[] { new ShapeChannel(7u, 0f, 1f, 0f, 0f) },
                new[] { new OffsetEffect(0, 49, Float3.Zero, math.log(1.2f)), new OffsetEffect(0, 50, Float3.Zero, math.log(1.2f)),
                    new OffsetEffect(0, 53, Float3.Zero, math.log(1.2f)), new OffsetEffect(0, 54, Float3.Zero, math.log(1.2f)) },
                Array.Empty<SkinEffect>(), Array.Empty<ShapeMorph>(), Array.Empty<MorphEffect>());
            var rig = Shape(scene, SharedFamilyJobTests.Rig(stage, parents, table, new[] { clip }, new[] { 1f }, 0.9f), definition, false);
            var manager = stage.World.EntityManager;
            manager.AddComponentData(rig, LocalTransform.Identity);
            manager.AddComponentData(rig, new ShapeRootMotion { ApplyToRig = 1 });
            stage.System = stage.World.GetOrCreateSystemManaged<SharedFamilySystem>();
            scene.Timeline = stage.World.GetOrCreateSystemManaged<ShapeTimelineSystem>();

            scene.Step(0.2f);
            var neutral = manager.GetComponentData<ShapeRootMotion>(rig);
            Assert.That(neutral.StrideScale, Is.EqualTo(1f).Within(0.00001f));
            Assert.That(neutral.Delta.Position.Z, Is.EqualTo(0.2f).Within(0.00001f));
            Assert.That(manager.GetComponentData<LocalTransform>(rig).Position.z, Is.EqualTo(0.2f).Within(0.00001f));

            Assert.IsTrue(ShapeControl.SetRequested(manager.GetBuffer<ShapeChannelState>(rig), 7u, 1f));
            var contributions = manager.GetBuffer<SharedContribution>(rig);
            var reverse = contributions[0];
            reverse.Speed = -1f;
            contributions[0] = reverse;
            scene.Step(0.2f);
            var longer = manager.GetComponentData<ShapeRootMotion>(rig);
            Assert.That(longer.StrideScale, Is.EqualTo(1.2f).Within(0.00001f));
            Assert.That(longer.Delta.Position.Z, Is.EqualTo(-0.24f).Within(0.00001f));
            Assert.That(manager.GetComponentData<LocalTransform>(rig).Position.z, Is.EqualTo(-0.04f).Within(0.00001f));
            Assert.That(longer.Tick, Is.GreaterThan(neutral.Tick));

            var clock = manager.GetComponentData<SharedClock>(rig);
            SharedFamilyControl.Seek(ref clock, 0.55f);
            manager.SetComponentData(rig, clock);
            scene.Step(0.2f);
            Assert.That(manager.GetComponentData<ShapeRootMotion>(rig).Delta.Position.Length, Is.Zero);
            Assert.That(manager.GetComponentData<LocalTransform>(rig).Position.z, Is.EqualTo(-0.04f).Within(0.00001f));
        }

        internal sealed class Shaped : IDisposable
        {
            public SharedFamilyJobTests.Stage Stage;
            public ShapeTimelineSystem Timeline;
            public SkinningSystem Skinning;
            public SharedFamilyPaletteSystem Palette;
            public ShapeSkinPaletteSystem ShapePalette;
            public readonly List<BlobAssetReference<ShapeDefinitionData>> Shapes = new List<BlobAssetReference<ShapeDefinitionData>>();
            public readonly List<BlobAssetReference<SkinBlob>> Blobs = new List<BlobAssetReference<SkinBlob>>();
            public readonly List<Entity> Skins = new List<Entity>();

            public void Dispose()
            {
                Stage.Dispose();
                foreach (var blob in Shapes)
                    blob.Dispose();
                foreach (var blob in Blobs)
                    blob.Dispose();
            }

            public void Step(float seconds)
            {
                Stage.Step(seconds);
                Timeline.Update();
                Stage.World.EntityManager.CompleteAllTrackedJobs();
            }

            public void Frame(float seconds)
            {
                Step(seconds);
                Skinning.Update();
                Palette.Update();
                ShapePalette.Update();
                Stage.World.EntityManager.CompleteAllTrackedJobs();
            }
        }

        static BlobAssetReference<ShapeDefinitionData> Definition(Shaped scene, uint id, AssetId target, ShapeMarker supportA, ShapeMarker supportB,
            ShapeChannel[] channels, OffsetEffect[] offsets, SkinEffect[] skin, ShapeMorph[] morphs, MorphEffect[] effects,
            float minimumLength = .25f, float maximumLength = 4f)
        {
            var profile = new ShapeProfile(new AssetId(id, id, id, id), target, supportA, supportB,
                minimumLength: minimumLength, maximumLength: maximumLength);
            var builder = new BlobBuilder(Allocator.Temp);
            ref var root = ref builder.ConstructRoot<ShapeDefinitionData>();
            root.Definition = profile.Definition;
            root.Target = profile.Target;
            root.Grounding = profile.Grounding;
            root.SupportA = profile.SupportA;
            root.SupportB = profile.SupportB;
            root.MinimumLength = profile.MinimumLength;
            root.MaximumLength = profile.MaximumLength;
            root.MinimumSkinScale = profile.MinimumSkinScale;
            root.MaximumSkinScale = profile.MaximumSkinScale;
            var storedChannels = builder.Allocate(ref root.Channels, channels.Length);
            for (var i = 0; i < channels.Length; i++)
                storedChannels[i] = channels[i];
            var storedOffsets = builder.Allocate(ref root.Offsets, offsets.Length);
            for (var i = 0; i < offsets.Length; i++)
                storedOffsets[i] = offsets[i];
            var storedSkin = builder.Allocate(ref root.Skin, skin.Length);
            for (var i = 0; i < skin.Length; i++)
                storedSkin[i] = skin[i];
            builder.Allocate(ref root.Frames, 0);
            var storedMorphs = builder.Allocate(ref root.Morphs, morphs.Length);
            for (var i = 0; i < morphs.Length; i++)
                storedMorphs[i] = morphs[i];
            var storedEffects = builder.Allocate(ref root.MorphEffects, effects.Length);
            for (var i = 0; i < effects.Length; i++)
                storedEffects[i] = effects[i];
            var blob = builder.CreateBlobAssetReference<ShapeDefinitionData>(Allocator.Persistent);
            builder.Dispose();
            scene.Shapes.Add(blob);
            return blob;
        }

        static BlobAssetReference<ShapeDefinitionData> SmallShape(Shaped scene, BlobAssetReference<SharedRetargetData> table)
        {
            return Definition(scene, 7u, table.Value.Target,
                new ShapeMarker(2, new Float3(0f, -0.1f, 0.05f)), new ShapeMarker(5, new Float3(0f, -0.1f, 0.05f)),
                new[] { new ShapeChannel(7u, -1f, 1f, 0f, 0.05f) },
                new[] { new OffsetEffect(0, 2, new Float3(0f, 0f, 0f), 0.22314355f) },
                new[] { new SkinEffect(0, 2, new Float3(0f, 0.22314355f, 0f)) },
                Array.Empty<ShapeMorph>(), Array.Empty<MorphEffect>());
        }

        static BlobAssetReference<ShapeDefinitionData> FullShape(Shaped scene, BlobAssetReference<SharedRetargetData> table)
        {
            return Definition(scene, 9u, table.Value.Target,
                new ShapeMarker(50, new Float3(0f, -0.08f, 0.04f)), new ShapeMarker(54, new Float3(0f, -0.08f, 0.04f)),
                new[] { new ShapeChannel(11u, -1f, 1f, 0f, 0.08f), new ShapeChannel(12u, 0f, 2f, 0.5f, 0.03f) },
                new[]
                {
                    new OffsetEffect(0, 49, new Float3(0f, 0f, 0f), 0.18232156f),
                    new OffsetEffect(0, 53, new Float3(0f, 0f, 0f), 0.18232156f),
                    new OffsetEffect(1, 12, new Float3(0.01f, 0f, 0f), -0.10536052f),
                    new OffsetEffect(1, 3, new Float3(0f, 0.02f, 0f), 0f)
                },
                new[]
                {
                    new SkinEffect(0, 48, new Float3(0f, 0.18232156f, 0f)),
                    new SkinEffect(0, 52, new Float3(0f, 0.18232156f, 0f)),
                    new SkinEffect(1, 11, new Float3(0.05f, -0.10536052f, 0.05f))
                },
                new[] { new ShapeMorph(0f, 1f, 0f), new ShapeMorph(-1f, 1f, 0.2f) },
                new[] { new MorphEffect(0, 0, 0.5f), new MorphEffect(1, 1, -0.3f) });
        }

        static Entity Shape(Shaped scene, Entity rig, BlobAssetReference<ShapeDefinitionData> shape, bool physical)
        {
            var manager = scene.Stage.World.EntityManager;
            manager.AddComponent<ShapeDriven>(rig);
            manager.AddComponentData(rig, new ShapeDefinitionRef { Value = shape });
            manager.AddComponentData(rig, new ShapeState { Revision = 0 });
            var states = manager.AddBuffer<ShapeChannelState>(rig);
            ref var definition = ref shape.Value;
            for (var i = 0; i < definition.Channels.Length; i++)
                states.Add(new ShapeChannelState { Id = definition.Channels[i].Id, Requested = definition.Channels[i].Default, Value = definition.Channels[i].Default, Velocity = 0f });
            manager.AddBuffer<ShapeSkinDeformation>(rig);
            manager.AddBuffer<ShapeMorphWeight>(rig);
            manager.AddComponentData(rig, new ShapeContactState());
            if (physical)
                manager.AddComponentData(rig, new ShapePhysical { LivePhysical = 1 });
            return rig;
        }

        static BlobAssetReference<SkinBlob> SkinBlob(Shaped scene, uint id, int rigBones, int paletteBones)
        {
            var builder = new BlobBuilder(Allocator.Temp);
            ref var skin = ref builder.ConstructRoot<SkinBlob>();
            skin.Id = new Hash128(id, 11, 11, 11);
            skin.MeshFromRig = PoseAlgebra.Affine(float4x4.TRS(new float3(0.1f, -0.2f, 0.05f), quaternion.RotateY(0.3f), new float3(1f)));
            var bones = builder.Allocate(ref skin.Bones, paletteBones);
            var bindposes = builder.Allocate(ref skin.Bindposes, paletteBones);
            for (var b = 0; b < paletteBones; b++)
            {
                bones[b] = (b * 5 + 2) % rigBones;
                bindposes[b] = PoseAlgebra.Affine(float4x4.TRS(new float3(0.01f * b, 0.02f * b, -0.01f * b), quaternion.Euler(0.05f * b, -0.03f * b, 0.02f * b), new float3(1f)));
            }
            builder.Allocate(ref skin.Influences, 1);
            var result = builder.CreateBlobAssetReference<SkinBlob>(Allocator.Persistent);
            builder.Dispose();
            scene.Blobs.Add(result);
            return result;
        }

        static void Skin(Shaped scene, Entity rig, BlobAssetReference<SkinBlob> blob)
        {
            var manager = scene.Stage.World.EntityManager;
            if (!manager.HasComponent<PoseSlot>(rig))
            {
                manager.AddBuffer<ClipState>(rig);
                manager.AddBuffer<ClipAsset>(rig);
                manager.AddBuffer<MaskAsset>(rig);
                manager.AddComponentData(rig, new PoseSlot { Base = -1 });
                manager.AddComponentData(rig, new LocalToWorld { Value = float4x4.identity });
                manager.AddComponent<CpuEngine>(rig);
            }
            var entity = manager.CreateEntity(typeof(Skin), typeof(SkinBinding));
            manager.SetComponentData(entity, new Skin { Value = blob, Rig = rig });
            scene.Skins.Add(entity);
        }

        static Shaped Scene(bool skinned)
        {
            var scene = Populate(skinned);
            var stage = scene.Stage;
            stage.System = stage.World.GetOrCreateSystemManaged<SharedFamilySystem>();
            scene.Timeline = stage.World.GetOrCreateSystemManaged<ShapeTimelineSystem>();
            if (skinned)
            {
                scene.Skinning = stage.World.GetOrCreateSystemManaged<SkinningSystem>();
                scene.Palette = stage.World.GetOrCreateSystemManaged<SharedFamilyPaletteSystem>();
                scene.ShapePalette = stage.World.GetOrCreateSystemManaged<ShapeSkinPaletteSystem>();
            }
            return scene;
        }

        internal static Shaped Populate(bool skinned)
        {
            var scene = new Shaped { Stage = new SharedFamilyJobTests.Stage { World = new World("SA.ShapeJob") } };
            var stage = scene.Stage;
            var manager = stage.World.EntityManager;
            var reference = SharedFamilyBake.CanonicalReferencePoses();
            var parents = SharedFamilyBake.CanonicalParentsArray();
            var first = SharedFamilyJobTests.Clip(stage, reference, 33, 1.0, 0.4f, 0.0);
            var second = SharedFamilyJobTests.Clip(stage, reference, 41, 2.0, -0.3f, 0.7);
            var smallTable = SharedFamilyJobTests.SmallTable(stage, reference);
            var fullTable = SharedFamilyJobTests.FullTable(stage, reference, parents);
            var small = SharedFamilyJobTests.Rig(stage, SharedFamilyJobTests.SmallParents(), smallTable, new[] { first, second }, new[] { 1f, 0f }, 0f);
            var full = SharedFamilyJobTests.Rig(stage, parents, fullTable, new[] { first, second }, new[] { 1f, 0f }, 0f);
            var locked = SharedFamilyJobTests.Rig(stage, SharedFamilyJobTests.SmallParents(), smallTable, new[] { first, second }, new[] { 0.5f, 0.5f }, 0.2f);
            Shape(scene, small, SmallShape(scene, smallTable), false);
            Shape(scene, full, FullShape(scene, fullTable), false);
            Shape(scene, locked, SmallShape(scene, smallTable), true);
            var fullBones = manager.GetBuffer<BoneEntity>(full).ToNativeArray(Allocator.Temp);
            for (var b = 0; b < fullBones.Length; b += 3)
                manager.AddComponentData(fullBones[b].Value, new PostTransformMatrix { Value = float4x4.identity });
            fullBones.Dispose();
            if (skinned)
            {
                Skin(scene, small, SkinBlob(scene, 1, 7, 7));
                Skin(scene, full, SkinBlob(scene, 2, Canonical, 50));
                Skin(scene, full, SkinBlob(scene, 3, Canonical, 20));
                Skin(scene, locked, SkinBlob(scene, 4, 7, 5));
            }
            return scene;
        }

        static void Request(Shaped scene, int rig, uint id, float value)
        {
            var channels = scene.Stage.World.EntityManager.GetBuffer<ShapeChannelState>(scene.Stage.Rigs[rig]);
            Assert.IsTrue(ShapeControl.SetRequested(channels, id, value));
        }

        static void Act(Shaped scene, int step)
        {
            var stage = scene.Stage;
            var manager = stage.World.EntityManager;
            if (step == 4)
                Request(scene, 0, 7u, 0.8f);
            if (step == 9)
            {
                var contributions = manager.GetBuffer<SharedContribution>(stage.Rigs[0]);
                SharedFamilyControl.PlaySingle(ref contributions, 1);
            }
            if (step == 12)
            {
                Request(scene, 1, 11u, -0.6f);
                Request(scene, 1, 12u, 1.7f);
                var contributions = manager.GetBuffer<SharedContribution>(stage.Rigs[1]);
                var a = contributions[0];
                var b = contributions[1];
                a.Weight = 0.3f;
                b.Weight = 0.7f;
                contributions[0] = a;
                contributions[1] = b;
            }
            if (step == 16)
                Request(scene, 2, 7u, 0.5f);
            if (step == 21)
                Request(scene, 0, 7u, 0f);
            if (step == 24 || step == 25)
            {
                var clock = manager.GetComponentData<SharedClock>(stage.Rigs[1]);
                SharedFamilyControl.Seek(ref clock, 1.5);
                manager.SetComponentData(stage.Rigs[1], clock);
            }
            if (step == 28 || step == 30)
            {
                var clock = manager.GetComponentData<SharedClock>(stage.Rigs[1]);
                SharedFamilyControl.SetPaused(ref clock, step == 28);
                manager.SetComponentData(stage.Rigs[1], clock);
            }
            if (step == 31)
            {
                var physical = manager.GetComponentData<ShapePhysical>(stage.Rigs[2]);
                physical.LivePhysical = 0;
                manager.SetComponentData(stage.Rigs[2], physical);
                Request(scene, 2, 7u, 0.5f);
            }
            if (step == 33)
                Request(scene, 1, 11u, 0.9f);
        }

        static float Seconds(int step)
        {
            if (step < 2 || step == 24 || step == 25)
                return 0f;
            return step == 19 ? 0.3f : 1f / 60f;
        }

        static void Add(List<float> trace, Float3 value)
        {
            trace.Add(value.X);
            trace.Add(value.Y);
            trace.Add(value.Z);
        }

        static void Record(Shaped scene, List<float> trace)
        {
            var manager = scene.Stage.World.EntityManager;
            foreach (var rig in scene.Stage.Rigs)
            {
                var clock = manager.GetComponentData<SharedClock>(rig);
                trace.Add((float)clock.Seconds);
                trace.Add(clock.Tick);
                trace.Add(clock.Continuity);
                trace.Add(clock.Seek);
                var contributions = manager.GetBuffer<SharedContribution>(rig);
                trace.Add((float)contributions[0].Sample);
                trace.Add((float)contributions[1].Sample);
                var channels = manager.GetBuffer<ShapeChannelState>(rig);
                trace.Add(channels.Length);
                for (var i = 0; i < channels.Length; i++)
                {
                    trace.Add(channels[i].Requested);
                    trace.Add(channels[i].Value);
                    trace.Add(channels[i].Velocity);
                }
                trace.Add(manager.GetComponentData<ShapeState>(rig).Revision);
                var bones = manager.GetBuffer<BoneEntity>(rig).ToNativeArray(Allocator.Temp);
                foreach (var bone in bones)
                {
                    var local = manager.GetComponentData<LocalTransform>(bone.Value);
                    trace.Add(local.Position.x);
                    trace.Add(local.Position.y);
                    trace.Add(local.Position.z);
                    trace.Add(local.Rotation.value.x);
                    trace.Add(local.Rotation.value.y);
                    trace.Add(local.Rotation.value.z);
                    trace.Add(local.Rotation.value.w);
                    trace.Add(local.Scale);
                    if (manager.HasComponent<PostTransformMatrix>(bone.Value))
                    {
                        var post = manager.GetComponentData<PostTransformMatrix>(bone.Value).Value;
                        trace.Add(post.c0.x);
                        trace.Add(post.c1.y);
                        trace.Add(post.c2.z);
                    }
                }
                bones.Dispose();
                var deformations = manager.GetBuffer<ShapeSkinDeformation>(rig);
                trace.Add(deformations.Length);
                for (var i = 0; i < deformations.Length; i++)
                {
                    Add(trace, deformations[i].Value.C0);
                    Add(trace, deformations[i].Value.C1);
                    Add(trace, deformations[i].Value.C2);
                    Add(trace, deformations[i].Value.C3);
                }
                var morphs = manager.GetBuffer<ShapeMorphWeight>(rig);
                trace.Add(morphs.Length);
                for (var i = 0; i < morphs.Length; i++)
                    trace.Add(morphs[i].Value);
                var contact = manager.GetComponentData<ShapeContactState>(rig);
                Add(trace, contact.SoleA);
                Add(trace, contact.SoleB);
                trace.Add(contact.HipHeight);
                trace.Add(contact.GroundY);
                trace.Add(contact.Revision);
                if (manager.HasComponent<ShapePhysical>(rig))
                {
                    var physical = manager.GetComponentData<ShapePhysical>(rig);
                    trace.Add(physical.LivePhysical);
                    trace.Add(physical.PendingRebuild);
                    trace.Add(physical.Diagnostic.Length);
                }
            }
        }

        static void RecordPalettes(Shaped scene, List<float> trace)
        {
            var manager = scene.Stage.World.EntityManager;
            foreach (var entity in scene.Skins)
            {
                var skin = manager.GetComponentData<Skin>(entity);
                var binding = manager.GetComponentData<SkinBinding>(entity);
                var count = skin.Value.Value.Bones.Length;
                Assert.Greater(binding.MatrixBase, 0u, "the skin has no place in the matrix buffer");
                var matrices = new float4x4[count];
                scene.Skinning.SkinMatrixBuffer.GetData(matrices, 0, (int)binding.MatrixBase, count);
                foreach (var matrix in matrices)
                    for (var column = 0; column < 4; column++)
                        for (var row = 0; row < 4; row++)
                            trace.Add(matrix[column][row]);
            }
        }

        static float[] Play(out string warning)
        {
            var trace = new List<float>();
            using (var scene = Scene(false))
            {
                var seen = ShapeTimelineSystem.LastWarning;
                warning = string.Empty;
                for (var step = 0; step <= Steps; step++)
                {
                    if (step < Steps)
                    {
                        Act(scene, step);
                        scene.Step(Seconds(step));
                        Record(scene, trace);
                    }
                    else
                        scene.Step(1f / 60f);
                    if (ShapeTimelineSystem.LastWarning != seen)
                    {
                        seen = ShapeTimelineSystem.LastWarning;
                        warning += "[" + step + "] " + seen + " ";
                    }
                }
            }
            return trace.ToArray();
        }

        static float[] PlayPalettes()
        {
            var trace = new List<float>();
            using (var scene = Scene(true))
            {
                for (var step = 0; step < PaletteSteps; step++)
                {
                    if (step == 3)
                    {
                        Request(scene, 0, 7u, 0.8f);
                        Request(scene, 1, 11u, -0.6f);
                        Request(scene, 1, 12u, 1.7f);
                    }
                    if (step == 8)
                    {
                        var contributions = scene.Stage.World.EntityManager.GetBuffer<SharedContribution>(scene.Stage.Rigs[1]);
                        SharedFamilyControl.PlaySingle(ref contributions, 1);
                    }
                    scene.Frame(step == 0 ? 0f : 1f / 60f);
                    RecordPalettes(scene, trace);
                }
            }
            return trace.ToArray();
        }

        static void Compare(string label, string name, float[] actual, int steps)
        {
            var expected = TraceFixtures.Load(name);
            Assert.AreEqual(expected.Length, actual.Length, "trace length");
            var worst = 0f;
            var worstIndex = -1;
            var exact = 0;
            var moved = 0f;
            var stride = steps > 0 ? expected.Length / steps : 0;
            for (var i = 0; i < expected.Length; i++)
            {
                var gap = Math.Abs(expected[i] - actual[i]);
                if (gap == 0f || float.IsNaN(expected[i]) && float.IsNaN(actual[i]))
                    exact++;
                else if (float.IsNaN(gap))
                    gap = float.MaxValue;
                if (gap > worst)
                {
                    worst = gap;
                    worstIndex = i;
                }
                if (stride > 0 && stride * steps == expected.Length)
                    moved = Math.Max(moved, Math.Abs(actual[i] - actual[i % stride]));
            }
            TestContext.WriteLine(label + " values " + expected.Length + " exact " + exact + " worst " + worst.ToString("R", CultureInfo.InvariantCulture) + " at " + worstIndex);
            if (stride > 0 && stride * steps == expected.Length)
                Assert.Greater(moved, 0.01f, "nothing changed over the scene");
            Assert.LessOrEqual(worst, 2e-5f, "value " + worstIndex + " of " + expected.Length + " differs from the recording");
        }

        [TestCase(false)]
        [TestCase(true)]
        public void BurstAndManagedEvaluationProduceIdenticalBits(bool palettes)
        {
            if (palettes)
                TestRigs.RequireGpu();
            var options = BurstCompiler.Options;
            var enabled = options.EnableBurstCompilation;
            try
            {
                options.EnableBurstCompilation = false;
                var managed = palettes ? PlayPalettes() : Play(out _);
                options.EnableBurstCompilation = true;
                var burst = palettes ? PlayPalettes() : Play(out _);
                Assert.AreEqual(managed.Length, burst.Length);
                for (var i = 0; i < managed.Length; i++)
                    Assert.AreEqual(BitConverter.SingleToInt32Bits(managed[i]), BitConverter.SingleToInt32Bits(burst[i]), "value " + i);
            }
            finally
            {
                options.EnableBurstCompilation = enabled;
            }
        }

        [Test]
        [Explicit(TraceFixtures.RecordReason)]
        public void RecordTheShapeTraceFromTheCurrentSystem()
        {
            var trace = Play(out var warning);
            TestContext.WriteLine("warnings: " + warning);
            TraceFixtures.Record(TraceName, trace);
        }

        [Test]
        [Explicit(TraceFixtures.RecordReason)]
        public void RecordTheShapePalettesFromTheCurrentSystem()
        {
            TestRigs.RequireGpu();
            TraceFixtures.Record(PaletteName, PlayPalettes());
        }

        [Test]
        public void TheShapeSystemReproducesTheTraceRecordedFromTheMainThreadSystem()
        {
            var trace = Play(out var warning);
            TestContext.WriteLine("warnings: " + warning);
            Compare("ShapeTraceGap", TraceName, trace, Steps);
        }

        [Test]
        public void TheShapePalettesMatchTheOnesRecordedFromTheMainThreadSystem()
        {
            TestRigs.RequireGpu();
            Compare("ShapePaletteGap", PaletteName, PlayPalettes(), PaletteSteps);
        }

        [Test]
        public void TheShapeJobRunsAsBurstCode()
        {
            using (var scene = Scene(false))
            {
                scene.Step(0f);
                scene.Step(1f / 60f);
                foreach (var rig in scene.Stage.Rigs)
                    Assert.AreEqual(1, scene.Stage.World.EntityManager.GetComponentData<ShapePoseState>(rig).Native, "the shape job fell back to managed code");
            }
        }

        [TestCase(1, 0x3fffffff)]
        [TestCase(-1, 0x3f000000)]
        [TestCase(0, 0x3f800000)]
        [TestCase(2, 0x3f800000)]
        [TestCase(3, 0x3f800000)]
        [TestCase(4, 0x3fd3094c)]
        [TestCase(-4, 0x3f1b4598)]
        public void AuthoredLengthBoundsCommitInTheBurstShapeJob(int sign, int expectedBits)
        {
            const int bone = 49;
            using var scene = new Shaped { Stage = new SharedFamilyJobTests.Stage { World = new World("SA.ShapeLengthBounds") } };
            var stage = scene.Stage;
            var reference = SharedFamilyBake.CanonicalReferencePoses();
            var parents = SharedFamilyBake.CanonicalParentsArray();
            var table = SharedFamilyJobTests.FullTable(stage, reference, parents);
            var clip = SharedFamilyJobTests.Clip(stage, reference, 9, 1d, 0f, 0d);
            var q = BitConverter.Int32BitsToSingle(0x3f097214);
            var b = BitConverter.Int32BitsToSingle(0x3d00000a);
            var cancelling = BitConverter.Int32BitsToSingle(0x3d000018);
            var neutralCase = sign == 0 || sign == 2 || sign == 3;
            var m = float.MaxValue;
            var wide = sign == 4 || sign == -4;
            var limit = wide ? BitConverter.Int32BitsToSingle(0x7f000000) : 1f;
            var request = sign == -4 ? -limit : limit;
            var start = wide ? -request : 0f;
            var logs = wide ? new[] { BitConverter.Int32BitsToSingle(0x00900000), -BitConverter.Int32BitsToSingle(0x00800000) }
                : sign == 2 ? new[] { m, m, -m, -m }
                : sign == 3 ? new[] { 1e10f, -256f, -1e10f, 256f }
                : sign == 0 ? new[] { 1f, cancelling, cancelling, cancelling, cancelling, -1f, -4f * cancelling }
                : new[] { sign * q, sign * b, sign * b, sign * b, sign * b, sign * b };
            var effects = new OffsetEffect[logs.Length];
            for (var i = 0; i < logs.Length; i++)
                effects[i] = new OffsetEffect(0, bone, Float3.Zero, logs[i]);
            var definition = Definition(scene, 37u, table.Value.Target,
                new ShapeMarker(50, new Float3(0f, -0.1f, 0f)), new ShapeMarker(54, new Float3(0f, -0.1f, 0f)),
                new[] { new ShapeChannel(7u, wide ? -limit : 0f, limit, start, 0f) }, effects, Array.Empty<SkinEffect>(),
                Array.Empty<ShapeMorph>(), Array.Empty<MorphEffect>(), neutralCase ? 1f : .5f, neutralCase ? 1f : 2f);
            var rig = Shape(scene, SharedFamilyJobTests.Rig(stage, parents, table, new[] { clip }, new[] { 1f }, 0f), definition, false);
            var manager = stage.World.EntityManager;
            stage.System = stage.World.GetOrCreateSystemManaged<SharedFamilySystem>();
            scene.Timeline = stage.World.GetOrCreateSystemManaged<ShapeTimelineSystem>();

            scene.Step(0f);
            scene.Step(1f / 60f);
            var initial = manager.GetComponentData<ShapePoseState>(rig);
            Assert.AreEqual(1, initial.Native, "the shape job fell back to managed code");
            Assert.AreEqual(1, initial.HasGeometry);
            Assert.AreEqual(AnimationError.None, initial.Smooth);
            Assert.AreEqual(0UL, manager.GetComponentData<ShapeState>(rig).Revision);
            Assert.AreEqual(start, manager.GetBuffer<ShapeChannelState>(rig, true)[0].Value);
            Assert.AreEqual(1f, manager.GetBuffer<ShapeScalar>(rig, true)[bone].Value);
            var initialOffsets = new Float3[Canonical];
            var initialScales = new int[Canonical];
            for (var i = 0; i < Canonical; i++)
            {
                initialOffsets[i] = manager.GetBuffer<ShapeBoneOffset>(rig, true)[i].Value;
                initialScales[i] = BitConverter.SingleToInt32Bits(manager.GetBuffer<ShapeScalar>(rig, true)[i].Value);
            }

            Assert.IsTrue(ShapeControl.SetRequested(manager.GetBuffer<ShapeChannelState>(rig), 7u, request));
            scene.Step(1f / 60f);
            var actual = manager.GetComponentData<ShapePoseState>(rig);
            Assert.AreEqual(1, actual.Native, "the bound resolution did not execute as native code");
            Assert.AreEqual(1, actual.HasGeometry);
            Assert.AreEqual(AnimationError.None, actual.Smooth);
            Assert.AreEqual(1UL, manager.GetComponentData<ShapeState>(rig).Revision);
            var channel = manager.GetBuffer<ShapeChannelState>(rig, true)[0];
            Assert.AreEqual(request, channel.Value);
            Assert.AreEqual(0f, channel.Velocity);
            Assert.AreEqual(expectedBits, BitConverter.SingleToInt32Bits(manager.GetBuffer<ShapeScalar>(rig, true)[bone].Value));
            if (neutralCase)
            {
                for (var i = 0; i < Canonical; i++)
                {
                    Assert.AreEqual(initialOffsets[i], manager.GetBuffer<ShapeBoneOffset>(rig, true)[i].Value);
                    Assert.AreEqual(initialScales[i], BitConverter.SingleToInt32Bits(manager.GetBuffer<ShapeScalar>(rig, true)[i].Value));
                }
                Assert.AreEqual(initial.Geometry.Retarget.HeightRatio, actual.Geometry.Retarget.HeightRatio);
                Assert.AreEqual(initial.Geometry.Retarget.HipReference, actual.Geometry.Retarget.HipReference);
                Assert.AreEqual(initial.Geometry.BaseHipHeight, actual.Geometry.BaseHipHeight);
                Assert.AreEqual(initial.Geometry.HipHeight, actual.Geometry.HipHeight);
                Assert.AreEqual(initial.Geometry.GroundY, actual.Geometry.GroundY);
                Assert.AreEqual(initial.Geometry.GroundShift, actual.Geometry.GroundShift);
            }
            scene.Step(1f / 60f);
            Assert.AreEqual(1UL, manager.GetComponentData<ShapeState>(rig).Revision);
            Assert.AreEqual(1, manager.GetComponentData<ShapePoseState>(rig).Native);
            Assert.AreEqual(expectedBits, BitConverter.SingleToInt32Bits(manager.GetBuffer<ShapeScalar>(rig, true)[bone].Value));
        }

        const int WideGuardBone = 49;
        const int WideGuardHeader = 14;

        [BurstCompile(CompileSynchronously = true, FloatMode = FloatMode.Strict, FloatPrecision = FloatPrecision.High)]
        unsafe struct WideGuardProbeJob : IJob
        {
            [ReadOnly] public NativeArray<BlobAssetReference<ShapeDefinitionData>> Definitions;
            [ReadOnly] public NativeArray<RetargetRow> Rows;
            public RetargetBinding Binding;
            [ReadOnly] public NativeArray<uint> Calibration;
            public NativeArray<uint> Receipt;
            public float Request;

            [BurstDiscard]
            static void MarkManaged(ref byte native) => native = 0;

            static ReadOnlySpan<T> View<T>(ref BlobArray<T> array) where T : unmanaged
                => new ReadOnlySpan<T>(array.GetUnsafePtr(), array.Length);

            public void Execute()
            {
                byte native = 1;
                MarkManaged(ref native);
                Receipt[0] = native;
                for (var i = 0; i < 4; i++)
                    Receipt[1 + i] = Calibration[i];
                Receipt[5] = math.asuint(math.asfloat(Calibration[0]) * math.asfloat(Calibration[1]));
                Receipt[6] = math.asuint(math.asfloat(Calibration[2]) * math.asfloat(Calibration[3]));

                var definitionRef = Definitions[0];
                ref var blob = ref definitionRef.Value;
                var channels = View(ref blob.Channels);
                var effects = View(ref blob.Offsets);
                Receipt[7] = math.asuint(Request);
                Receipt[8] = math.asuint(Request - channels[0].Default);
                Receipt[9] = (uint)effects.Length;
                for (var i = 0; i < effects.Length; i++)
                {
                    var effect = effects[i];
                    var at = WideGuardHeader + i * 4;
                    Receipt[at] = math.asuint(effect.Delta.X);
                    Receipt[at + 1] = math.asuint(effect.Delta.Y);
                    Receipt[at + 2] = math.asuint(effect.Delta.Z);
                    Receipt[at + 3] = math.asuint(effect.LogLength);
                }
                var profile = new ShapeProfile(blob.Definition, blob.Target, blob.SupportA, blob.SupportB, blob.Grounding,
                    blob.MinimumLength, blob.MaximumLength, blob.MinimumSkinScale, blob.MaximumSkinScale);
                var definition = new ShapeDefinition(profile, channels, effects, View(ref blob.Skin), View(ref blob.Frames));
                var rows = Rows.AsReadOnlySpan();
                var n = rows.Length;
                Span<float> values = stackalloc float[1];
                values[0] = Request;
                Span<Float3> offsets = stackalloc Float3[n];
                Span<float> lengths = stackalloc float[n];
                Span<float> motion = stackalloc float[n];
                Span<Float3> skin = stackalloc Float3[n];
                Span<Affine> deformation = stackalloc Affine[n];
                Span<RigidPose> models = stackalloc RigidPose[n];
                var workspace = new ShapeWorkspace(offsets, lengths, motion, skin, deformation, models);
                var error = ShapeRig.Evaluate(definition, Binding, rows, values, 77UL, workspace, out var geometry);
                Receipt[10] = (uint)error;
                Receipt[11] = geometry.Definition.IsEmpty ? 0u : 1u;
                Receipt[12] = geometry.Revision == 77UL ? 1u : geometry.Revision == 0UL ? 0u : 2u;
                Receipt[13] = error == AnimationError.None ? math.asuint(lengths[WideGuardBone]) : uint.MaxValue;
            }
        }

        static uint WideGuardBits(float value) => unchecked((uint)BitConverter.SingleToInt32Bits(value));

        static float WideGuardFloat(uint bits)
        {
            var value = BitConverter.Int32BitsToSingle(unchecked((int)bits));
            Assert.AreEqual(bits, WideGuardBits(value));
            return value;
        }

        static OffsetEffect[] WideGuardEffects(int kind, uint raw)
        {
            var a = WideGuardFloat(0x00900000u);
            var b = WideGuardFloat(0x80800000u);
            var first = new OffsetEffect(0, WideGuardBone, Float3.Zero, a);
            var second = new OffsetEffect(0, WideGuardBone, Float3.Zero, b);
            Assert.AreEqual(0x00900000u, WideGuardBits(first.LogLength));
            Assert.AreEqual(0x80800000u, WideGuardBits(second.LogLength));
            if (kind == 0)
            {
                var zero = WideGuardFloat(0x80000000u);
                var effects = new[]
                {
                    new OffsetEffect(0, WideGuardBone, new Float3(zero, 0f, zero), a),
                    second,
                    new OffsetEffect(0, WideGuardBone, Float3.Zero, zero),
                    new OffsetEffect(0, WideGuardBone, new Float3(0f, zero, 0f), 0f)
                };
                Assert.AreEqual(0x80000000u, WideGuardBits(effects[0].Delta.X));
                Assert.AreEqual(0u, WideGuardBits(effects[0].Delta.Y));
                Assert.AreEqual(0x80000000u, WideGuardBits(effects[0].Delta.Z));
                Assert.AreEqual(0x80000000u, WideGuardBits(effects[2].LogLength));
                Assert.AreEqual(0x80000000u, WideGuardBits(effects[3].Delta.Y));
                Assert.AreEqual(0u, WideGuardBits(effects[3].LogLength));
                return effects;
            }
            var tiny = WideGuardFloat(raw);
            if (kind >= 1 && kind <= 3)
            {
                var delta = kind == 1 ? new Float3(tiny, 0f, 0f) :
                    kind == 2 ? new Float3(0f, tiny, 0f) : new Float3(0f, 0f, tiny);
                var additive = new OffsetEffect(0, WideGuardBone, delta, a);
                Assert.AreEqual(raw, WideGuardBits(kind == 1 ? additive.Delta.X : kind == 2 ? additive.Delta.Y : additive.Delta.Z));
                return new[] { additive, second };
            }
            var length = new OffsetEffect(0, WideGuardBone, Float3.Zero, tiny);
            Assert.AreEqual(raw, WideGuardBits(length.LogLength));
            if (kind == 4) return new[] { first, second, length };
            Assert.AreEqual(5, kind);
            var opposite = new OffsetEffect(0, WideGuardBone, Float3.Zero, WideGuardFloat(raw ^ 0x80000000u));
            Assert.AreEqual(raw ^ 0x80000000u, WideGuardBits(opposite.LogLength));
            return new[] { first, second, length, opposite };
        }

        static BlobAssetReference<ShapeDefinitionData> WideGuardDefinition(Shaped scene, BlobAssetReference<SharedRetargetData> table,
            uint id, float start, OffsetEffect[] effects)
        {
            var limit = WideGuardFloat(0x7f000000u);
            var blob = Definition(scene, id, table.Value.Target,
                new ShapeMarker(50, new Float3(0f, -0.1f, 0f)), new ShapeMarker(54, new Float3(0f, -0.1f, 0f)),
                new[] { new ShapeChannel(7u, -limit, limit, start, 0f) }, effects,
                Array.Empty<SkinEffect>(), Array.Empty<ShapeMorph>(), Array.Empty<MorphEffect>(), .5f, 2f);
            ref var stored = ref blob.Value;
            Assert.AreEqual(1, stored.Channels.Length);
            Assert.AreEqual(WideGuardBits(start), WideGuardBits(stored.Channels[0].Default));
            Assert.AreEqual(0xff000000u, WideGuardBits(stored.Channels[0].Minimum));
            Assert.AreEqual(0x7f000000u, WideGuardBits(stored.Channels[0].Maximum));
            Assert.AreEqual(effects.Length, stored.Offsets.Length);
            for (var i = 0; i < effects.Length; i++)
            {
                var actual = stored.Offsets[i];
                Assert.AreEqual(effects[i].Channel, actual.Channel);
                Assert.AreEqual(effects[i].Bone, actual.Bone);
                Assert.AreEqual(WideGuardBits(effects[i].Delta.X), WideGuardBits(actual.Delta.X));
                Assert.AreEqual(WideGuardBits(effects[i].Delta.Y), WideGuardBits(actual.Delta.Y));
                Assert.AreEqual(WideGuardBits(effects[i].Delta.Z), WideGuardBits(actual.Delta.Z));
                Assert.AreEqual(WideGuardBits(effects[i].LogLength), WideGuardBits(actual.LogLength));
            }
            return blob;
        }

        static StreamWriter WideGuardReceipt(string name)
        {
            var root = Directory.GetParent(global::UnityEngine.Application.dataPath).FullName;
            var folder = Path.Combine(root, EvidenceDirectory, "WideSubnormal");
            Directory.CreateDirectory(folder);
            return new StreamWriter(new FileStream(Path.Combine(folder, name + ".txt"), FileMode.CreateNew,
                FileAccess.Write, FileShare.Read), new System.Text.UTF8Encoding(false)) { AutoFlush = true };
        }

        static void WideGuardLog(StreamWriter log, string text)
        {
            log.WriteLine(text);
            TestContext.WriteLine(text);
        }

        static string WideGuardWords(ReadOnlySpan<uint> words)
        {
            var text = new System.Text.StringBuilder(words.Length * 9);
            for (var i = 0; i < words.Length; i++)
                text.Append(words[i].ToString("x8")).Append(',');
            return text.ToString();
        }

        [TestCase(1)]
        [TestCase(-1)]
        public unsafe void WideSubnormalKernelBitGuardRunsNativelyWithObservedDenormalArithmetic(int sign)
        {
            Assert.IsTrue(BurstCompiler.Options.EnableBurstCompilation);
            using var log = WideGuardReceipt("kernel-" + sign);
            using var scene = new Shaped { Stage = new SharedFamilyJobTests.Stage { World = new World("SA.WideGuardProbe") } };
            var reference = SharedFamilyBake.CanonicalReferencePoses();
            var parents = SharedFamilyBake.CanonicalParentsArray();
            var table = SharedFamilyJobTests.FullTable(scene.Stage, reference, parents);
            ref var encoded = ref table.Value;
            Assert.AreEqual(AnimationError.None, RetargetFile.Load(
                new ReadOnlySpan<byte>(encoded.Table.GetUnsafePtr(), encoded.Table.Length), encoded.Family, encoded.Target,
                parents, reference, out var binding, out var rows));
            Assert.AreEqual(Canonical, rows.Length);
            using var nativeRows = new NativeArray<RetargetRow>(rows, Allocator.TempJob);
            var signed = sign < 0 ? 0x80000000u : 0u;
            var start = WideGuardFloat((signed ^ 0x80000000u) | 0x7f000000u);
            var end = WideGuardFloat(signed | 0x7f000000u);
            uint id = 401;
            var calls = 0;
            Check("signed-zero", 0, signed | 1u);
            foreach (var magnitude in new[] { 1u, 0x007fffffu })
                for (var axis = 1; axis <= 3; axis++)
                    Check("offset-" + axis + "-" + magnitude.ToString("x8"), axis, signed | magnitude);
            Check("length-min", 4, signed | 1u);
            Check("length-cancel-max", 5, signed | 0x007fffffu);
            Assert.AreEqual(54, calls);
            WideGuardLog(log, $"SA94_NATIVE_BITGUARD_COMPLETE sign={sign} calls={calls}");

            void Check(string label, int kind, uint bits)
            {
                var effects = WideGuardEffects(kind, bits);
                var blob = WideGuardDefinition(scene, table, id++, start, effects);
                var calibration = new[] { bits, 0x7e800000u, signed | 0x00800000u, 0x3f000000u };
                using var definitions = new NativeArray<BlobAssetReference<ShapeDefinitionData>>(new[] { blob }, Allocator.TempJob);
                using var input = new NativeArray<uint>(calibration, Allocator.TempJob);
                using var receipt = new NativeArray<uint>(WideGuardHeader + effects.Length * 4, Allocator.TempJob);
                var job = new WideGuardProbeJob { Definitions = definitions, Rows = nativeRows, Binding = binding, Calibration = input, Receipt = receipt };
                for (var endpoint = 0; endpoint <= 1; endpoint++)
                {
                    job.Request = endpoint == 0 ? start : end;
                    var expected = endpoint == 0 || kind == 0 ? AnimationError.None : AnimationError.InvalidFrame;
                    var expectedScale = endpoint == 0 ? 0x3f800000u : sign > 0 ? 0x3fd3094cu : 0x3f1b4598u;
                    for (var mode = 0; mode <= 2; mode++)
                    {
                        receipt.AsSpan().Fill(0xdeadbeefu);
                        if (mode == 0) job.Execute();
                        else if (mode == 1) job.Run();
                        else job.Schedule().Complete();
                        WideGuardLog(log, $"SA94_NATIVE_BITGUARD sign={sign} case={label} endpoint={endpoint} mode={mode} raw={WideGuardWords(receipt.AsReadOnlySpan())}");
                        Assert.AreEqual(mode == 0 ? 0u : 1u, receipt[0], "SA94_BITGUARD_NATIVE");
                        for (var i = 0; i < 4; i++) Assert.AreEqual(calibration[i], receipt[1 + i], "SA94_BITGUARD_CAL_INPUT");
                        var dazExpected = signed | ((bits & 0x7fffffffu) == 1u ? 0x34000000u : 0x3f7ffffeu);
                        var ftzExpected = signed | 0x00400000u;
                        var dazZero = (receipt[5] & 0x7fffffffu) == 0u;
                        var ftzZero = (receipt[6] & 0x7fffffffu) == 0u;
                        Assert.IsTrue(receipt[5] == dazExpected || dazZero, "SA94_BITGUARD_DAZ_UNCLASSIFIED");
                        Assert.IsTrue(receipt[6] == ftzExpected || ftzZero, "SA94_BITGUARD_FTZ_UNCLASSIFIED");
                        WideGuardLog(log, $"SA94_DENORMAL_OBSERVED sign={sign} case={label} endpoint={endpoint} mode={mode} dazZero={dazZero} ftzZero={ftzZero}");
                        Assert.AreEqual(WideGuardBits(job.Request), receipt[7]);
                        if (endpoint == 0) Assert.AreEqual(0u, receipt[8] & 0x7fffffffu);
                        else Assert.AreEqual(signed | 0x7f800000u, receipt[8]);
                        Assert.AreEqual((uint)effects.Length, receipt[9]);
                        for (var i = 0; i < effects.Length; i++)
                        {
                            var at = WideGuardHeader + i * 4;
                            Assert.AreEqual(WideGuardBits(effects[i].Delta.X), receipt[at], "SA94_BITGUARD_RAW_DELTA_X");
                            Assert.AreEqual(WideGuardBits(effects[i].Delta.Y), receipt[at + 1], "SA94_BITGUARD_RAW_DELTA_Y");
                            Assert.AreEqual(WideGuardBits(effects[i].Delta.Z), receipt[at + 2], "SA94_BITGUARD_RAW_DELTA_Z");
                            Assert.AreEqual(WideGuardBits(effects[i].LogLength), receipt[at + 3], "SA94_BITGUARD_RAW_LOG");
                        }
                        Assert.AreEqual((uint)expected, receipt[10], "SA94_BITGUARD_POLICY");
                        var success = expected == AnimationError.None;
                        Assert.AreEqual(success ? 1u : 0u, receipt[11]);
                        Assert.AreEqual(success ? 1u : 0u, receipt[12]);
                        Assert.AreEqual(success ? expectedScale : uint.MaxValue, receipt[13]);
                        calls++;
                    }
                }
            }
        }

        [TestCase(1, false)]
        [TestCase(-1, false)]
        [TestCase(1, true)]
        [TestCase(-1, true)]
        public void WideSubnormalRequestRejectionKeepsTheCommittedShape(int sign, bool cancellingLength)
        {
            Assert.IsTrue(BurstCompiler.Options.EnableBurstCompilation);
            using var log = WideGuardReceipt("commit-" + sign + "-" + (cancellingLength ? "log" : "offset"));
            using var scene = new Shaped { Stage = new SharedFamilyJobTests.Stage { World = new World("SA.WideGuardCommit") } };
            var stage = scene.Stage;
            var reference = SharedFamilyBake.CanonicalReferencePoses();
            var parents = SharedFamilyBake.CanonicalParentsArray();
            var table = SharedFamilyJobTests.FullTable(stage, reference, parents);
            var clip = SharedFamilyJobTests.Clip(stage, reference, 9, 1d, 0f, 0d);
            var signed = sign < 0 ? 0x80000000u : 0u;
            var start = WideGuardFloat((signed ^ 0x80000000u) | 0x7f000000u);
            var end = WideGuardFloat(signed | 0x7f000000u);
            var near = WideGuardFloat((signed ^ 0x80000000u) | 0x7effffffu);
            var effects = WideGuardEffects(cancellingLength ? 5 : 1, signed | (cancellingLength ? 0x007fffffu : 1u));
            var definition = WideGuardDefinition(scene, table, 430u, start, effects);
            var rig = Shape(scene, SharedFamilyJobTests.Rig(stage, parents, table, new[] { clip }, new[] { 1f }, 0f), definition, false);
            var manager = stage.World.EntityManager;
            stage.System = stage.World.GetOrCreateSystemManaged<SharedFamilySystem>();
            scene.Timeline = stage.World.GetOrCreateSystemManaged<ShapeTimelineSystem>();
            scene.Step(0f);
            scene.Step(1f / 60f);
            var initial = manager.GetComponentData<ShapePoseState>(rig);
            Assert.AreEqual(1, initial.Native);
            Assert.AreEqual(1, initial.HasGeometry);
            Assert.AreEqual(AnimationError.None, initial.Smooth);
            Assert.AreEqual(0UL, manager.GetComponentData<ShapeState>(rig).Revision);
            Assert.AreEqual(WideGuardBits(start), WideGuardBits(manager.GetBuffer<ShapeChannelState>(rig, true)[0].Value));
            Assert.AreEqual(0x3f800000u, WideGuardBits(manager.GetBuffer<ShapeScalar>(rig, true)[WideGuardBone].Value));
            var committed = CommittedWords();
            WideGuardLog(log, $"SA94_NATIVE_BITGUARD_BEFORE sign={sign} cancellingLength={cancellingLength} stamp={initial.Stamp} revision={initial.Geometry.Revision} raw={WideGuardWords(committed)}");

            const string warning = "SA: shape geometry failed (InvalidFrame). Check that the definition targets this rig.";
            global::UnityEngine.TestTools.LogAssert.Expect(global::UnityEngine.LogType.Warning, warning);
            Assert.IsTrue(ShapeControl.SetRequested(manager.GetBuffer<ShapeChannelState>(rig), 7u, end));
            scene.Step(1f / 60f);
            Assert.AreEqual(warning, ShapeTimelineSystem.LastWarning);
            var rejected = manager.GetComponentData<ShapePoseState>(rig);
            Assert.AreEqual(initial.Stamp, rejected.Stamp, "rejected geometry advanced pose stamp");
            Assert.AreEqual(initial.Geometry.Definition, rejected.Geometry.Definition);
            Assert.AreEqual(initial.Geometry.Retarget.Target, rejected.Geometry.Retarget.Target);
            Assert.AreEqual(initial.Geometry.Revision, rejected.Geometry.Revision);
            Assert.AreEqual(1, rejected.HasGeometry);
            Assert.AreEqual(0UL, manager.GetComponentData<ShapeState>(rig).Revision);
            var channel = manager.GetBuffer<ShapeChannelState>(rig, true)[0];
            Assert.AreEqual(WideGuardBits(end), WideGuardBits(channel.Requested));
            Assert.AreEqual(WideGuardBits(start), WideGuardBits(channel.Value));
            Assert.AreEqual(0u, WideGuardBits(channel.Velocity));
            var stillCommitted = CommittedWords();
            WideGuardLog(log, $"SA94_NATIVE_BITGUARD_REJECTED sign={sign} cancellingLength={cancellingLength} stamp={rejected.Stamp} revision={rejected.Geometry.Revision} requested={WideGuardBits(channel.Requested):x8} value={WideGuardBits(channel.Value):x8} velocity={WideGuardBits(channel.Velocity):x8} raw={WideGuardWords(stillCommitted)}");
            CollectionAssert.AreEqual(committed, stillCommitted);

            Assert.IsTrue(ShapeControl.SetRequested(manager.GetBuffer<ShapeChannelState>(rig), 7u, near));
            scene.Step(1f / 60f);
            var recovered = manager.GetComponentData<ShapePoseState>(rig);
            Assert.AreEqual(1, recovered.Native);
            Assert.AreEqual(1, recovered.HasGeometry);
            Assert.AreEqual(AnimationError.None, recovered.Smooth);
            Assert.Greater(recovered.Stamp, initial.Stamp);
            Assert.AreEqual(1UL, manager.GetComponentData<ShapeState>(rig).Revision);
            Assert.AreEqual(1UL, recovered.Geometry.Revision);
            channel = manager.GetBuffer<ShapeChannelState>(rig, true)[0];
            Assert.AreEqual(WideGuardBits(near), WideGuardBits(channel.Value));
            Assert.AreEqual(0u, WideGuardBits(channel.Velocity));
            global::UnityEngine.TestTools.LogAssert.NoUnexpectedReceived();
            WideGuardLog(log, $"SA94_NATIVE_BITGUARD_COMMIT_COMPLETE sign={sign} cancellingLength={cancellingLength} rejected=InvalidFrame recoveredRevision={recovered.Geometry.Revision} recoveredValue={WideGuardBits(channel.Value):x8} native={recovered.Native}");

            uint[] CommittedWords()
            {
                var state = manager.GetComponentData<ShapePoseState>(rig);
                var data = new List<uint>();
                void Add(float f) => data.Add(WideGuardBits(f));
                void Add3(Float3 v) { Add(v.X); Add(v.Y); Add(v.Z); }
                Add3(state.Geometry.Retarget.HipReference);
                Add(state.Geometry.Retarget.HeightRatio);
                Add(state.Geometry.BaseHipHeight);
                Add(state.Geometry.HipHeight);
                Add(state.Geometry.GroundY);
                Add(state.Geometry.GroundShift);
                var contacts = manager.GetComponentData<ShapeContactState>(rig);
                Add3(contacts.SoleA);
                Add3(contacts.SoleB);
                Add(contacts.HipHeight);
                Add(contacts.GroundY);
                data.Add(unchecked((uint)contacts.Revision));
                data.Add((uint)(contacts.Revision >> 32));
                var offsets = manager.GetBuffer<ShapeBoneOffset>(rig, true);
                var scales = manager.GetBuffer<ShapeScalar>(rig, true);
                var deforms = manager.GetBuffer<ShapeSkinDeformation>(rig, true);
                Assert.AreEqual(Canonical, offsets.Length);
                Assert.AreEqual(Canonical + 1, scales.Length);
                Assert.AreEqual(Canonical, deforms.Length);
                for (var i = 0; i < offsets.Length; i++) Add3(offsets[i].Value);
                for (var i = 0; i < scales.Length; i++) Add(scales[i].Value);
                for (var i = 0; i < deforms.Length; i++)
                {
                    var a = deforms[i].Value;
                    Add3(a.C0);
                    Add3(a.C1);
                    Add3(a.C2);
                    Add3(a.C3);
                }
                return data.ToArray();
            }
        }

        const int IdentityProbeCount = 9;
        const int IdentityProbeHeader = 32;
        const int IdentityProbeWords = 27;
        const uint IdentityProbePoison = 0x7fc00123u;

        [BurstCompile(CompileSynchronously = true, FloatMode = FloatMode.Strict, FloatPrecision = FloatPrecision.High)]
        struct IdentityFrameProbeJob : IJob
        {
            [ReadOnly] public NativeArray<RetargetRow> Rows;
            [ReadOnly] public NativeArray<ShapeChannel> Channels;
            [ReadOnly] public NativeArray<SkinEffect> Skin;
            [ReadOnly] public NativeArray<SkinFrame> Frames;
            [ReadOnly] public NativeArray<uint> Calibration;
            public ShapeProfile Profile;
            public RetargetBinding Binding;
            public int Authored;
            public NativeArray<uint> Receipt;

            [BurstDiscard]
            static void MarkManaged(ref byte native) => native = 0;

            void Words(ref int at, Float3 value)
            {
                Receipt[at++] = math.asuint(value.X);
                Receipt[at++] = math.asuint(value.Y);
                Receipt[at++] = math.asuint(value.Z);
            }

            public void Execute()
            {
                byte native = 1;
                MarkManaged(ref native);
                Receipt[0] = native;
                ReadOnlySpan<SkinFrame> frames = Authored == 0 ? ReadOnlySpan<SkinFrame>.Empty : Frames.AsReadOnlySpan();
                Receipt[2] = (uint)frames.Length;
                var log = Skin[0].LogScale;
                Receipt[3] = math.asuint(1f);
                Receipt[4] = math.asuint(Profile.MinimumSkinScale);
                Receipt[5] = math.asuint(Profile.MaximumSkinScale);
                var at = 6;
                Words(ref at, log);
                for (var i = 0; i < Calibration.Length; i++) Receipt[9 + i] = Calibration[i];
                Receipt[14] = math.asuint(math.asfloat(Calibration[0]) * math.asfloat(Calibration[4]));
                Receipt[15] = math.asuint(math.asfloat(Calibration[1]) * math.asfloat(Calibration[2]));
                Receipt[16] = math.asuint(math.asfloat(Calibration[3]) * math.asfloat(Calibration[4]));
                Receipt[17] = math.asfloat(Calibration[3]) > 0f ? 1u : 0u;
                at = 18;
                Words(ref at, Float3.Exp(log));
                var definition = new ShapeDefinition(Profile, Channels.AsReadOnlySpan(), ReadOnlySpan<OffsetEffect>.Empty, Skin.AsReadOnlySpan(), frames);
                Span<float> values = stackalloc float[1];
                values[0] = 1f;
                Span<Float3> offsets = stackalloc Float3[IdentityProbeCount];
                Span<float> lengths = stackalloc float[IdentityProbeCount];
                Span<float> motion = stackalloc float[IdentityProbeCount];
                Span<Float3> scales = stackalloc Float3[IdentityProbeCount];
                Span<Affine> deforms = stackalloc Affine[IdentityProbeCount];
                Span<RigidPose> models = stackalloc RigidPose[IdentityProbeCount];
                var nan = math.asfloat(IdentityProbePoison);
                var poison = new Float3(nan, nan, nan);
                for (var i = 0; i < IdentityProbeCount; i++)
                {
                    offsets[i] = scales[i] = poison;
                    lengths[i] = motion[i] = nan;
                    deforms[i] = new Affine(poison, poison, poison, poison);
                    models[i] = new RigidPose(poison, new Quaternion(nan, nan, nan, nan));
                }
                var work = new ShapeWorkspace(offsets, lengths, motion, scales, deforms, models);
                var error = ShapeRig.Evaluate(definition, Binding, Rows.AsReadOnlySpan(), values, 73UL, work, out var geometry);
                Receipt[1] = (uint)error;
                Receipt[21] = geometry.Definition.IsEmpty ? 0u : geometry.Definition == Profile.Definition ? 1u : 2u;
                Receipt[22] = geometry.Retarget.Target.IsEmpty ? 0u : geometry.Retarget.Target == Profile.Target ? 1u : 2u;
                Receipt[23] = geometry.Revision == 0UL ? 0u : geometry.Revision == 73UL ? 1u : 2u;
                at = 24;
                Words(ref at, geometry.Retarget.HipReference);
                Receipt[at++] = math.asuint(geometry.Retarget.HeightRatio);
                Receipt[at++] = math.asuint(geometry.BaseHipHeight);
                Receipt[at++] = math.asuint(geometry.HipHeight);
                Receipt[at++] = math.asuint(geometry.GroundY);
                Receipt[at++] = math.asuint(geometry.GroundShift);
                if (error != AnimationError.None) return;
                for (var i = 0; i < IdentityProbeCount; i++)
                {
                    Words(ref at, offsets[i]);
                    Receipt[at++] = math.asuint(lengths[i]);
                    Receipt[at++] = math.asuint(motion[i]);
                    Words(ref at, scales[i]);
                    Words(ref at, deforms[i].C0);
                    Words(ref at, deforms[i].C1);
                    Words(ref at, deforms[i].C2);
                    Words(ref at, deforms[i].C3);
                    Words(ref at, models[i].Position);
                    Receipt[at++] = math.asuint(models[i].Rotation.X);
                    Receipt[at++] = math.asuint(models[i].Rotation.Y);
                    Receipt[at++] = math.asuint(models[i].Rotation.Z);
                    Receipt[at++] = math.asuint(models[i].Rotation.W);
                }
            }
        }

        static uint IdentityWord(float value) => unchecked((uint)BitConverter.SingleToInt32Bits(value));
        static float IdentityFloat(uint bits) => BitConverter.Int32BitsToSingle(unchecked((int)bits));
        static bool IdentityFinite(uint bits) => (bits & 0x7f800000u) != 0x7f800000u;
        static bool IdentityPositiveNormal(uint bits) => bits >= 0x00800000u && bits <= 0x7f7fffffu;

        static StreamWriter IdentityEvidence(string name, uint[] implicitWords, uint[] authoredWords)
        {
            var a = string.Join(" ", Array.ConvertAll(implicitWords, value => value.ToString("x8", CultureInfo.InvariantCulture)));
            var b = string.Join(" ", Array.ConvertAll(authoredWords, value => value.ToString("x8", CultureInfo.InvariantCulture)));
            TestContext.WriteLine("implicit " + name + " " + a);
            TestContext.WriteLine("authored " + name + " " + b);
            var token = Environment.GetEnvironmentVariable("SA94_IDENTITY_EVIDENCE_TOKEN");
            if (string.IsNullOrEmpty(token)) return null;
            if (token.Length > 48) throw new InvalidOperationException("Invalid SA94 identity evidence token");
            foreach (var ch in token)
                if (!(ch >= '0' && ch <= '9' || ch >= 'A' && ch <= 'Z' || ch >= 'a' && ch <= 'z' || ch == '-' || ch == '_'))
                    throw new InvalidOperationException("Invalid SA94 identity evidence token");
            var root = Directory.GetParent(global::UnityEngine.Application.dataPath).FullName;
            var folder = Path.Combine(root, EvidenceDirectory, "IdentitySpecialization", token);
            Directory.CreateDirectory(folder);
            var writer = new StreamWriter(new FileStream(Path.Combine(folder, name + ".txt"), FileMode.CreateNew, FileAccess.Write, FileShare.Read));
            try
            {
                writer.WriteLine("implicit " + name + " " + a);
                writer.WriteLine("authored " + name + " " + b);
                writer.Flush();
                return writer;
            }
            catch
            {
                writer.Dispose();
                throw;
            }
        }

        static RetargetRow[] IdentityProbeRows(AssetId family, AssetId target, out RetargetBinding binding)
        {
            int[] parents = { -1, 0, 1, 2, 3, 1, 5, 6, 1 };
            Float3[] rest = { Float3.Zero, new Float3(0, 1, 0), new Float3(-.11f, -.02f, 0), new Float3(0, -.45f, 0),
                new Float3(0, -.45f, 0), new Float3(.11f, -.02f, 0), new Float3(0, -.45f, 0),
                new Float3(0, -.45f, 0), new Float3(0, .2f, .15f) };
            var poses = new Pose[IdentityProbeCount];
            var map = new int[IdentityProbeCount];
            var rows = new RetargetRow[IdentityProbeCount];
            for (var i = 0; i < poses.Length; i++)
            {
                map[i] = i;
                poses[i] = new Pose { Position = rest[i], Rotation = Quaternion.Identity, Scale = Float3.One };
            }
            Assert.AreEqual(AnimationError.None, RetargetTable.Compile(family, target, parents, poses, parents, poses, map, 1, 1, 1f,
                new RigidPose[IdentityProbeCount * 2], rows, out binding));
            return rows;
        }

        [TestCase(0, 0x80000000u, 0u, 0x80000000u)]
        [TestCase(1, 0x3e19999au, 0xbe99999au, 0x80000000u)]
        [TestCase(2, 0xc2aeac4fu, 0x3a83126fu, 0x42b17217u)]
        [TestCase(3, 0xc2aeac50u, 0x3a83126fu, 0x42b00000u)]
        [TestCase(4, 0xc2ce8ed0u, 0xc2b40000u, 0xc2c80000u)]
        [TestCase(5, 0xc2d00000u, 0u, 0u)]
        [TestCase(6, 0x42b17218u, 0u, 0u)]
        public void WideSubnormalAndImplicitSkinIdentityMatchesAuthoredInStrictBurst(int sample, uint x, uint y, uint z)
        {
            var family = new AssetId(101, 102, 103, 104);
            var target = new AssetId(105, 106, 107, 108);
            bool subnormal = sample == 3 || sample == 4;
            var minimum = subnormal ? IdentityFloat(1u) : IdentityFloat(0x00800000u);
            var profile = new ShapeProfile(new AssetId(109, 110, 111, 112), target,
                new ShapeMarker(4, new Float3(0f, -.1f, .05f)), new ShapeMarker(7, new Float3(0f, -.1f, .05f)),
                ShapeGrounding.Free, minimumSkinScale: minimum, maximumSkinScale: float.MaxValue);
            using var rows = new NativeArray<RetargetRow>(IdentityProbeRows(family, target, out var binding), Allocator.TempJob);
            using var channels = new NativeArray<ShapeChannel>(new[] { new ShapeChannel(7u, -1f, 1f, 0f, 0f) }, Allocator.TempJob);
            using var skin = new NativeArray<SkinEffect>(new[] { new SkinEffect(0, 8, new Float3(IdentityFloat(x), IdentityFloat(y), IdentityFloat(z))) }, Allocator.TempJob);
            var frameValues = new SkinFrame[IdentityProbeCount];
            for (var i = 0; i < frameValues.Length; i++) frameValues[i] = SkinFrame.Identity;
            using var frames = new NativeArray<SkinFrame>(frameValues, Allocator.TempJob);
            uint[] calibrationBits = { 0x80000000u, 0x00800000u, 0x3f000000u, 1u, 0x40000000u };
            using var calibration = new NativeArray<uint>(calibrationBits, Allocator.TempJob);
            var poisonWords = new uint[IdentityProbeHeader + IdentityProbeCount * IdentityProbeWords];
            for (var i = 0; i < poisonWords.Length; i++) poisonWords[i] = IdentityProbePoison;
            using var a = new NativeArray<uint>(poisonWords, Allocator.TempJob);
            using var b = new NativeArray<uint>(poisonWords, Allocator.TempJob);
            var job = new IdentityFrameProbeJob { Rows = rows, Channels = channels, Skin = skin, Frames = frames,
                Calibration = calibration, Profile = profile, Binding = binding, Authored = 1, Receipt = b };
            job.Schedule().Complete();
            job.Authored = 0;
            job.Receipt = a;
            job.Schedule().Complete();
            var first = a.ToArray();
            var reference = b.ToArray();
            using var evidence = IdentityEvidence("strict-" + sample.ToString(CultureInfo.InvariantCulture), first, reference);
            Assert.AreEqual(1u, first[0], "implicit managed fallback");
            Assert.AreEqual(1u, reference[0], "authored managed fallback");
            Assert.AreEqual(0u, first[2]);
            Assert.AreEqual((uint)IdentityProbeCount, reference[2]);
            Assert.AreEqual(0x3f800000u, reference[3]);
            Assert.AreEqual(subnormal ? 1u : 0x00800000u, reference[4]);
            Assert.AreEqual(0x7f7fffffu, reference[5]);
            Assert.AreEqual(x, reference[6]);
            Assert.AreEqual(y, reference[7]);
            Assert.AreEqual(z, reference[8]);
            for (var i = 0; i < calibrationBits.Length; i++) Assert.AreEqual(calibrationBits[i], reference[9 + i]);
            Assert.AreEqual(0x80000000u, reference[14]);
            Assert.That(reference[15], Is.EqualTo(0u).Or.EqualTo(0x00400000u));
            Assert.That(reference[16], Is.EqualTo(0u).Or.EqualTo(2u));
            Assert.That(reference[17], Is.EqualTo(0u).Or.EqualTo(1u));
            for (var i = 0; i < first.Length; i++)
                if (i != 2) Assert.AreEqual(reference[i], first[i], "same-mode raw word " + i);
            var expected = AnimationError.None;
            if (sample == 5 || sample == 6) expected = AnimationError.InvalidFrame;
            else if (subnormal)
            {
                if (reference[17] == 0u) expected = AnimationError.InvalidTable;
                else if (reference[18] == 0u || reference[19] == 0u || reference[20] == 0u) expected = AnimationError.InvalidFrame;
            }
            Assert.AreEqual((uint)expected, reference[1]);
            if (expected != AnimationError.None)
            {
                for (var i = 21; i < IdentityProbeHeader; i++) Assert.AreEqual(0u, first[i]);
                for (var i = IdentityProbeHeader; i < first.Length; i++) Assert.AreEqual(IdentityProbePoison, first[i]);
            }
            else
            {
                for (var i = 21; i < 24; i++) Assert.AreEqual(1u, first[i]);
                for (var i = 24; i < first.Length; i++) Assert.IsTrue(IdentityFinite(first[i]), "uninitialized or nonfinite word " + i);
                int bone = IdentityProbeHeader + 8 * IdentityProbeWords;
                for (var i = 0; i < 3; i++) Assert.AreEqual(reference[18 + i], first[bone + 5 + i]);
                if (!subnormal)
                {
                    for (var i = 0; i < 3; i++) Assert.IsTrue(IdentityPositiveNormal(first[bone + 5 + i]));
                    for (var i = 0; i < 12; i++)
                        Assert.AreEqual(i == 0 ? first[bone + 5] : i == 4 ? first[bone + 6] : i == 8 ? first[bone + 7] : 0u,
                            first[bone + 8 + i], "diagonal raw word " + i);
                    if (sample == 0)
                        for (var i = 0; i < 3; i++) Assert.AreEqual(0x3f800000u, first[bone + 5 + i]);
                    else
                        Assert.IsTrue(first[bone + 5] != 0x3f800000u || first[bone + 6] != 0x3f800000u || first[bone + 7] != 0x3f800000u);
                }
                for (var i = 0; i < 8; i++)
                {
                    var at = IdentityProbeHeader + i * IdentityProbeWords;
                    for (var k = 0; k < 3; k++) Assert.AreEqual(0x3f800000u, first[at + 5 + k]);
                    for (var k = 0; k < 12; k++) Assert.AreEqual(k == 0 || k == 4 || k == 8 ? 0x3f800000u : 0u, first[at + 8 + k]);
                }
            }
            evidence?.WriteLine("COMPLETE");
        }

        static BlobAssetReference<ShapeDefinitionData> IdentityEcsDefinition(Shaped scene, AssetId target, uint id, bool authored)
        {
            var builder = new BlobBuilder(Allocator.Temp);
            try
            {
                ref var root = ref builder.ConstructRoot<ShapeDefinitionData>();
                var profile = new ShapeProfile(new AssetId(id, id, id, id), target,
                    new ShapeMarker(50, new Float3(0f, -.1f, 0f)), new ShapeMarker(54, new Float3(0f, -.1f, 0f)));
                root.Definition = profile.Definition;
                root.Target = profile.Target;
                root.Grounding = profile.Grounding;
                root.SupportA = profile.SupportA;
                root.SupportB = profile.SupportB;
                root.MinimumLength = profile.MinimumLength;
                root.MaximumLength = profile.MaximumLength;
                root.MinimumSkinScale = profile.MinimumSkinScale;
                root.MaximumSkinScale = profile.MaximumSkinScale;
                var channels = builder.Allocate(ref root.Channels, 1);
                channels[0] = new ShapeChannel(7u, 0f, 1f, 0f, 0f);
                var offsets = builder.Allocate(ref root.Offsets, 1);
                offsets[0] = new OffsetEffect(0, 49, new Float3(0f, .005f, 0f), .02f);
                var skin = builder.Allocate(ref root.Skin, 2);
                skin[0] = new SkinEffect(0, 49, new Float3(.15f, IdentityFloat(0x80000000u), -.3f));
                skin[1] = new SkinEffect(0, 12, new Float3(-.1f, .2f, .05f));
                var frames = builder.Allocate(ref root.Frames, authored ? Canonical : 0);
                for (var i = 0; i < frames.Length; i++) frames[i] = SkinFrame.Identity;
                builder.Allocate(ref root.Morphs, 0);
                builder.Allocate(ref root.MorphEffects, 0);
                var blob = builder.CreateBlobAssetReference<ShapeDefinitionData>(Allocator.Persistent);
                scene.Shapes.Add(blob);
                Assert.AreEqual(0x80000000u, IdentityWord(blob.Value.Skin[0].LogScale.Y));
                Assert.AreEqual(authored ? Canonical : 0, blob.Value.Frames.Length);
                return blob;
            }
            finally
            {
                builder.Dispose();
            }
        }

        static void IdentityEcsPut(List<uint> words, Float3 v)
        {
            words.Add(IdentityWord(v.X)); words.Add(IdentityWord(v.Y)); words.Add(IdentityWord(v.Z));
        }

        static uint[] IdentityEcsWords(EntityManager manager, Entity rig, AssetId definition, AssetId target, ulong revision)
        {
            var state = manager.GetComponentData<ShapePoseState>(rig);
            Assert.AreEqual(1, state.Native, "production ShapeRigJob fell back");
            Assert.AreEqual(1, state.HasGeometry);
            Assert.AreEqual(AnimationError.None, state.Smooth);
            Assert.AreEqual(revision, manager.GetComponentData<ShapeState>(rig).Revision);
            Assert.AreEqual(definition, state.Geometry.Definition);
            Assert.AreEqual(target, state.Geometry.Retarget.Target);
            Assert.AreEqual(revision, state.Geometry.Revision);
            var channel = manager.GetBuffer<ShapeChannelState>(rig, true)[0];
            Assert.AreEqual(revision == 0UL ? 0f : 1f, channel.Value);
            Assert.AreEqual(0f, channel.Velocity);
            var offsets = manager.GetBuffer<ShapeBoneOffset>(rig, true);
            var motion = manager.GetBuffer<ShapeScalar>(rig, true);
            var deforms = manager.GetBuffer<ShapeSkinDeformation>(rig, true);
            Assert.AreEqual(Canonical, offsets.Length);
            Assert.AreEqual(Canonical + 1, motion.Length);
            Assert.AreEqual(Canonical, deforms.Length);
            Assert.AreEqual(revision == 0UL ? 0u : 0x3f800000u, IdentityWord(motion[Canonical].Value));
            var words = new List<uint>(9 + Canonical * 16);
            IdentityEcsPut(words, state.Geometry.Retarget.HipReference);
            words.Add(IdentityWord(state.Geometry.Retarget.HeightRatio));
            words.Add(IdentityWord(state.Geometry.BaseHipHeight));
            words.Add(IdentityWord(state.Geometry.HipHeight));
            words.Add(IdentityWord(state.Geometry.GroundY));
            words.Add(IdentityWord(state.Geometry.GroundShift));
            for (var i = 0; i < Canonical; i++)
            {
                IdentityEcsPut(words, offsets[i].Value);
                words.Add(IdentityWord(motion[i].Value));
                var d = deforms[i].Value;
                IdentityEcsPut(words, d.C0); IdentityEcsPut(words, d.C1); IdentityEcsPut(words, d.C2); IdentityEcsPut(words, d.C3);
            }
            words.Add(IdentityWord(motion[Canonical].Value));
            return words.ToArray();
        }

        [Test]
        public void WideSubnormalAndImplicitSkinIdentityCommitsTheSameGeometryInTheBurstShapeJob()
        {
            using var scene = new Shaped { Stage = new SharedFamilyJobTests.Stage { World = new World("SA.ShapeIdentity") } };
            var stage = scene.Stage;
            var reference = SharedFamilyBake.CanonicalReferencePoses();
            var parents = SharedFamilyBake.CanonicalParentsArray();
            var table = SharedFamilyJobTests.FullTable(stage, reference, parents);
            var clip = SharedFamilyJobTests.Clip(stage, reference, 9, 1d, 0f, 0d);
            var implicitDefinition = IdentityEcsDefinition(scene, table.Value.Target, 81u, false);
            var authoredDefinition = IdentityEcsDefinition(scene, table.Value.Target, 82u, true);
            var a = Shape(scene, SharedFamilyJobTests.Rig(stage, parents, table, new[] { clip }, new[] { 1f }, 0f), implicitDefinition, false);
            var b = Shape(scene, SharedFamilyJobTests.Rig(stage, parents, table, new[] { clip }, new[] { 1f }, 0f), authoredDefinition, false);
            var manager = stage.World.EntityManager;
            stage.System = stage.World.GetOrCreateSystemManaged<SharedFamilySystem>();
            scene.Timeline = stage.World.GetOrCreateSystemManaged<ShapeTimelineSystem>();
            scene.Step(0f);
            scene.Step(1f / 60f);
            var initialA = IdentityEcsWords(manager, a, implicitDefinition.Value.Definition, table.Value.Target, 0UL);
            var initialB = IdentityEcsWords(manager, b, authoredDefinition.Value.Definition, table.Value.Target, 0UL);
            using var initial = IdentityEvidence("ecs-neutral", initialA, initialB);
            CollectionAssert.AreEqual(initialB, initialA);
            initial?.WriteLine("COMPLETE");
            Assert.IsTrue(ShapeControl.SetRequested(manager.GetBuffer<ShapeChannelState>(a), 7u, 1f));
            Assert.IsTrue(ShapeControl.SetRequested(manager.GetBuffer<ShapeChannelState>(b), 7u, 1f));
            scene.Step(1f / 60f);
            var changedA = IdentityEcsWords(manager, a, implicitDefinition.Value.Definition, table.Value.Target, 1UL);
            var changedB = IdentityEcsWords(manager, b, authoredDefinition.Value.Definition, table.Value.Target, 1UL);
            using var changed = IdentityEvidence("ecs-shaped", changedA, changedB);
            CollectionAssert.AreEqual(changedB, changedA);
            foreach (var word in changedA) Assert.IsTrue(IdentityFinite(word));
            int deformation = 8 + 49 * 16 + 4;
            Assert.AreEqual(0x3f800000u, initialA[deformation]);
            Assert.AreNotEqual(initialA[deformation], changedA[deformation]);
            Assert.AreEqual(0x3f800000u, changedA[deformation + 4]);
            Assert.AreNotEqual(0x3f800000u, changedA[deformation + 8]);
            for (var i = 0; i < 12; i++)
                if (i != 0 && i != 4 && i != 8) Assert.AreEqual(0u, changedA[deformation + i]);
            scene.Step(1f / 60f);
            CollectionAssert.AreEqual(changedA, IdentityEcsWords(manager, a, implicitDefinition.Value.Definition, table.Value.Target, 1UL));
            CollectionAssert.AreEqual(changedB, IdentityEcsWords(manager, b, authoredDefinition.Value.Definition, table.Value.Target, 1UL));
            changed?.WriteLine("COMPLETE");
        }

        [Test]
        public void TheShapePaletteStagingHoldsOnlyShapedSkins()
        {
            TestRigs.RequireGpu();
            using (var scene = Scene(true))
            {
                scene.Frame(0f);
                scene.Frame(1f / 60f);
                const int shaped = 7 + 50 + 20 + 5;
                Assert.AreEqual(shaped, scene.ShapePalette.StagedMatrices);
                Assert.LessOrEqual(scene.ShapePalette.StagingCapacity, 2 * shaped);
                Assert.That(scene.ShapePalette.UploadCalls, Is.InRange(1, 4));
                Assert.AreEqual(0, scene.Palette.StagedMatrices, "the shared palette system staged a shaped skin");
            }
        }

        [Test]
        public void ARigThatStopsBeingShapedDropsItsShapeState()
        {
            using (var scene = Scene(false))
            {
                var manager = scene.Stage.World.EntityManager;
                var rig = scene.Stage.Rigs[0];
                for (var step = 0; step < 4; step++)
                    scene.Step(step == 0 ? 0f : 1f / 60f);
                Assert.IsTrue(manager.HasComponent<ShapePoseState>(rig));
                Assert.AreEqual(3, ShapeTimelineSystem.TrackedRigCount);
                manager.RemoveComponent<ShapeDriven>(rig);
                scene.Step(1f / 60f);
                Assert.IsFalse(manager.HasComponent<ShapePoseState>(rig), "shape state stayed on a rig that is no longer shaped");
                Assert.AreEqual(2, ShapeTimelineSystem.TrackedRigCount);
                var before = manager.GetComponentData<LocalTransform>(manager.GetBuffer<BoneEntity>(rig)[2].Value).Rotation;
                scene.Step(1f / 60f);
                scene.Step(1f / 60f);
                var after = manager.GetComponentData<LocalTransform>(manager.GetBuffer<BoneEntity>(rig)[2].Value).Rotation;
                Assert.Greater(math.length(after.value - before.value), 1e-5f, "the unshaped rig stopped animating");
            }
        }

        [Test]
        public void ShapeUpdatesFromItsReferencePoseWithoutAnActiveClip()
        {
            using (var scene = Scene(false))
            {
                var manager = scene.Stage.World.EntityManager;
                var rig = scene.Stage.Rigs[0];
                var contributions = manager.GetBuffer<SharedContribution>(rig);
                contributions.Clear();
                scene.Step(0f);
                var initial = manager.GetBuffer<ShapeSkinDeformation>(rig, true)[2].Value;
                Request(scene, 0, 7u, 0.8f);
                scene.Step(1f / 60f);
                Assert.Greater(manager.GetComponentData<ShapeState>(rig).Revision, 0UL);
                var shape = manager.GetBuffer<ShapeSkinDeformation>(rig, true)[2].Value;
                Assert.AreNotEqual(initial.C1.Y, shape.C1.Y);
                Assert.AreEqual(0, manager.GetComponentData<ShapePoseState>(rig).Active);
            }
        }

        [Test]
        public void AShapeRigWithTheWrongChannelCountSaysSo()
        {
            using (var scene = Scene(false))
            {
                var manager = scene.Stage.World.EntityManager;
                manager.GetBuffer<ShapeChannelState>(scene.Stage.Rigs[0]).Add(new ShapeChannelState { Id = 99u });
                scene.Step(0f);
                Assert.AreEqual("SA: shape rig has 2 channel states for 1 definition channels.", ShapeTimelineSystem.LastWarning);
            }
        }

        [Test]
        public void NewOwnedRigsInSeveralChunksPrepareAndEvaluateTheSamePose()
        {
            using var scene = Scene(false);
            var manager = scene.Stage.World.EntityManager;
            var source = scene.Stage.Rigs[1];
            using var copies = new NativeArray<Entity>(200, Allocator.Temp);
            manager.Instantiate(source, copies);
            scene.Step(0f);
            using var expected = manager.GetBuffer<ShapeDisplayedPose>(source, true).ToNativeArray(Allocator.Temp);
            Assert.AreEqual(Canonical, expected.Length);
            foreach (var copy in copies)
            {
                Assert.IsFalse(scene.Timeline.UsesSerialBoneWrites(copy));
                Assert.AreEqual(1, manager.GetComponentData<ShapePoseState>(copy).Frame.Motion.Initialized);
                var actual = manager.GetBuffer<ShapeDisplayedPose>(copy, true);
                for (var bone = 0; bone < expected.Length; bone++)
                    Assert.AreEqual(expected[bone].Value, actual[bone].Value);
            }
        }

        [Test]
        public void AReenabledShapedRigResolvesTheClipReplacedWhileDisabled()
        {
            using var scene = Scene(false);
            var manager = scene.Stage.World.EntityManager;
            var rig = scene.Stage.Rigs[0];
            scene.Step(0f);
            var previous = manager.GetBuffer<SharedClipLayoutRef>(rig, true)[0].Value;
            manager.SetEnabled(rig, false);
            var next = SharedFamilyJobTests.Clip(scene.Stage, SharedFamilyBake.CanonicalReferencePoses(), 25, 1.5, 0.9f, 2.4);
            var clips = manager.GetBuffer<SharedClipAsset>(rig);
            clips[0] = new SharedClipAsset { Value = next };
            for (var i = 0; i < 3; i++)
                scene.Step(1f / 60f);
            Assert.AreEqual(previous, manager.GetBuffer<SharedClipLayoutRef>(rig, true)[0].Value);
            manager.SetEnabled(rig, true);
            scene.Step(1f / 60f);
            var current = manager.GetBuffer<SharedClipLayoutRef>(rig, true)[0].Value;
            Assert.AreNotEqual(previous, current);
            Assert.AreEqual(1.5, current.Value.Duration);
        }

        [Test]
        public void ShapedRigsThatShareBonesUseSerialEvaluation()
        {
            using var scene = Scene(false);
            var manager = scene.Stage.World.EntityManager;
            var owner = scene.Stage.Rigs[0];
            var independent = scene.Stage.Rigs[1];
            var borrower = scene.Stage.Rigs[2];
            scene.Step(0f);
            var bone = manager.GetBuffer<BoneEntity>(owner, true)[2];
            var bones = manager.GetBuffer<BoneEntity>(borrower);
            bones[2] = bone;
            scene.Step(1f / 60f);
            Assert.IsTrue(scene.Timeline.UsesSerialBoneWrites(owner));
            Assert.IsTrue(scene.Timeline.UsesSerialBoneWrites(borrower));
            Assert.IsFalse(scene.Timeline.UsesSerialBoneWrites(independent));
            Assert.AreEqual(1, manager.GetComponentData<ShapePoseState>(borrower).Frame.Motion.Initialized);
        }

        [Test]
        public void SharedLayoutsSurviveUntilTheirLastShapedConsumerUnloads()
        {
            using var scene = Scene(false);
            var manager = scene.Stage.World.EntityManager;
            var shared = scene.Stage.Rigs[0];
            var shaped = scene.Stage.Rigs[2];
            manager.RemoveComponent<ShapeDriven>(shared);
            scene.Step(0f);
            Assert.AreEqual((2, 2), scene.Stage.System.CachedLayouts);
            Assert.AreEqual(manager.GetBuffer<SharedClipLayoutRef>(shared, true)[0].Value,
                manager.GetBuffer<SharedClipLayoutRef>(shaped, true)[0].Value);
            manager.DestroyEntity(shared);
            scene.Step(1f / 60f);
            Assert.AreEqual((2, 2), scene.Stage.System.CachedLayouts);
            manager.DestroyEntity(shaped);
            scene.Step(1f / 60f);
            Assert.AreEqual((2, 1), scene.Stage.System.CachedLayouts);
            manager.DestroyEntity(scene.Stage.Rigs[1]);
            scene.Step(1f / 60f);
            Assert.AreEqual((0, 0), scene.Stage.System.CachedLayouts);
        }

        [Test]
        [Explicit("Prints the cost of ShapeTimelineSystem and ShapeSkinPaletteSystem for 300 shaped rigs of 56 bones")]
        public void CostOfTheShapeSystemsPerRig()
        {
            TestRigs.RequireGpu();
            const int count = 300;
            const int warm = 20;
            const int measured = 60;
            using (var scene = new Shaped { Stage = new SharedFamilyJobTests.Stage { World = new World("SA.ShapeJob.Cost") } })
            {
                var stage = scene.Stage;
                var reference = SharedFamilyBake.CanonicalReferencePoses();
                var parents = SharedFamilyBake.CanonicalParentsArray();
                var first = SharedFamilyJobTests.Clip(stage, reference, 33, 1.0, 0.4f, 0.0);
                var second = SharedFamilyJobTests.Clip(stage, reference, 41, 2.0, -0.3f, 0.7);
                var table = SharedFamilyJobTests.FullTable(stage, reference, parents);
                var shape = FullShape(scene, table);
                var skin = SkinBlob(scene, 5, Canonical, Canonical);
                for (var i = 0; i < count; i++)
                {
                    var rig = SharedFamilyJobTests.Rig(stage, parents, table, new[] { first, second }, new[] { 1f, 0f }, i * 0.001f);
                    Shape(scene, rig, shape, false);
                    Skin(scene, rig, skin);
                }
                stage.System = stage.World.GetOrCreateSystemManaged<SharedFamilySystem>();
                scene.Timeline = stage.World.GetOrCreateSystemManaged<ShapeTimelineSystem>();
                scene.Skinning = stage.World.GetOrCreateSystemManaged<SkinningSystem>();
                scene.Palette = stage.World.GetOrCreateSystemManaged<SharedFamilyPaletteSystem>();
                scene.ShapePalette = stage.World.GetOrCreateSystemManaged<ShapeSkinPaletteSystem>();
                for (var step = 0; step < warm; step++)
                    scene.Frame(1f / 60f);
                var timeline = new double[measured];
                var palette = new double[measured];
                var watch = new Stopwatch();
                for (var step = 0; step < measured; step++)
                {
                    if (step % 10 == 0)
                        for (var i = 0; i < count; i++)
                            Request(scene, i, 11u, (step / 10 % 2 == 0 ? 0.5f : -0.5f) + i * 0.0001f);
                    stage.Step(1f / 60f);
                    watch.Restart();
                    scene.Timeline.Update();
                    stage.World.EntityManager.CompleteAllTrackedJobs();
                    watch.Stop();
                    timeline[step] = watch.Elapsed.TotalMilliseconds;
                    scene.Skinning.Update();
                    scene.Palette.Update();
                    watch.Restart();
                    scene.ShapePalette.Update();
                    stage.World.EntityManager.CompleteAllTrackedJobs();
                    watch.Stop();
                    palette[step] = watch.Elapsed.TotalMilliseconds;
                }
                Array.Sort(timeline);
                Array.Sort(palette);
                var report = "{\n  \"Rigs\": " + count + ",\n  \"Bones\": " + Canonical
                    + ",\n  \"ShapeTimelineMedianMsPerFrame\": " + timeline[measured / 2].ToString("F4", CultureInfo.InvariantCulture)
                    + ",\n  \"ShapeTimelineP95MsPerFrame\": " + timeline[(int)(measured * 0.95)].ToString("F4", CultureInfo.InvariantCulture)
                    + ",\n  \"ShapePaletteMedianMsPerFrame\": " + palette[measured / 2].ToString("F4", CultureInfo.InvariantCulture)
                    + ",\n  \"ShapePaletteP95MsPerFrame\": " + palette[(int)(measured * 0.95)].ToString("F4", CultureInfo.InvariantCulture)
                    + ",\n  \"Workers\": " + Unity.Jobs.LowLevel.Unsafe.JobsUtility.JobWorkerCount
                    + ",\n  \"Gpu\": \"" + UnityEngine.SystemInfo.graphicsDeviceName + "\",\n  \"Api\": \"" + UnityEngine.SystemInfo.graphicsDeviceType + "\"\n}\n";
                TestContext.WriteLine(report);
                Assert.Greater(timeline[measured / 2], 0.0);
            }
        }
    }
}
