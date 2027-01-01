using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.Linq;
using NUnit.Framework;
using Unity.Burst;
using Unity.Collections;
using Unity.Core;
using Unity.Entities;
using Unity.Jobs;
using Unity.Mathematics;
using Unity.Transforms;
using SA.Editor;
using SA.Animation;
using SA.Animation.Content;
using SA.Motion.Inertialization;
using SA.Motion.Numerics;

namespace SA.Tests
{
    public class SharedFamilyJobTests
    {
        const int Canonical = 56;
        internal const int Steps = 36;
        internal const string TraceName = "SharedFamilyTrace.bytes";

        internal sealed class Stage : IDisposable
        {
            public World World;
            public SharedFamilySystem System;
            public readonly List<Entity> Rigs = new List<Entity>();
            public readonly List<BlobAssetReference<SharedClipData>> Clips = new List<BlobAssetReference<SharedClipData>>();
            public readonly List<BlobAssetReference<SharedRetargetData>> Tables = new List<BlobAssetReference<SharedRetargetData>>();
            public readonly List<BlobAssetReference<RigBlob>> Skeletons = new List<BlobAssetReference<RigBlob>>();
            public double Elapsed;

            public void Dispose()
            {
                World.Dispose();
                foreach (var blob in Clips)
                    blob.Dispose();
                foreach (var blob in Tables)
                    blob.Dispose();
                foreach (var blob in Skeletons)
                    blob.Dispose();
            }

            public void Step(float seconds)
            {
                Elapsed += seconds;
                World.SetTime(new TimeData(Elapsed, seconds));
                System.Update();
                World.EntityManager.CompleteAllTrackedJobs();
            }
        }

        static int[] SmallRoles() => new[] { 0, 1, 2, 3, 48, 49, 50 };

        internal static int[] SmallParents() => new[] { -1, 0, 1, 2, 1, 4, 5 };

        static Pose Turned(in Pose reference, Float3 axis, float radians, Float3 offset)
        {
            return new Pose
            {
                Position = reference.Position + offset,
                Rotation = Quaternion.Normalize(Quaternion.Multiply(reference.Rotation, Quaternion.AxisAngle(axis, radians))),
                Scale = Float3.One
            };
        }

        static Pose[] Motion(Pose[] reference, int frames, float bend, double phase)
        {
            var x = new Float3(1f, 0f, 0f);
            var y = new Float3(0f, 1f, 0f);
            var z = new Float3(0f, 0f, 1f);
            var samples = new Pose[frames * Canonical];
            for (var f = 0; f < frames; f++)
            {
                var angle = 2.0 * Math.PI * f / Math.Max(1, frames - 1) + phase;
                var swing = bend * (float)Math.Sin(angle);
                var lift = bend * (float)Math.Cos(angle);
                for (var c = 0; c < Canonical; c++)
                    samples[f * Canonical + c] = reference[c];
                samples[f * Canonical + 1] = Turned(reference[1], y, 0.3f * swing, new Float3(0.03f * swing, 0.05f * lift, 0.04f * swing));
                samples[f * Canonical + 2] = Turned(reference[2], x, swing, new Float3(0f, 0.01f * swing, 0f));
                samples[f * Canonical + 3] = Turned(reference[3], z, 0.5f * lift, Float3.Zero);
                samples[f * Canonical + 11] = Turned(reference[11], y, -0.5f * swing, Float3.Zero);
                samples[f * Canonical + 12] = Turned(reference[12], x, 0.7f * lift, Float3.Zero);
                samples[f * Canonical + 48] = Turned(reference[48], x, swing, Float3.Zero);
                samples[f * Canonical + 49] = Turned(reference[49], x, -0.8f * lift, Float3.Zero);
                samples[f * Canonical + 52] = Turned(reference[52], x, -swing, Float3.Zero);
                samples[f * Canonical + 53] = Turned(reference[53], z, 0.4f * lift, Float3.Zero);
            }
            return samples;
        }

        internal static BlobAssetReference<SharedClipData> Clip(Stage stage, Pose[] reference, int frames, double duration, float bend, double phase)
        {
            Assert.IsTrue(SharedFamilyBake.EncodeCanonicalSamples(Motion(reference, frames, bend, phase), frames, duration, true, out var bytes, out var error), error);
            var blob = SharedFamilyBake.MakeClipBlob(bytes, duration, frames, true);
            stage.Clips.Add(blob);
            return blob;
        }

        static BlobAssetReference<SharedRetargetData> Table(Stage stage, int[] parents, Pose[] calibration, int[] sourceMap, float heightRatio)
        {
            Assert.IsTrue(SharedFamilyBake.CompileTableBytes(parents, calibration, sourceMap, 1, 1, heightRatio, out var bytes, out var error), error);
            var blob = SharedFamilyBake.MakeTableBlob(bytes, parents, calibration, out error);
            Assert.IsTrue(blob.IsCreated, error);
            stage.Tables.Add(blob);
            return blob;
        }

        internal static BlobAssetReference<SharedRetargetData> SmallTable(Stage stage, Pose[] reference)
        {
            var roles = SmallRoles();
            var calibration = new Pose[roles.Length];
            for (var i = 0; i < roles.Length; i++)
                calibration[i] = reference[roles[i]];
            return Table(stage, SmallParents(), calibration, roles, 1f);
        }

        internal static BlobAssetReference<SharedRetargetData> FullTable(Stage stage, Pose[] reference, int[] parents)
        {
            var calibration = (Pose[])reference.Clone();
            calibration[11] = Turned(reference[11], new Float3(0f, 0f, 1f), 0.35f, Float3.Zero);
            calibration[48] = Turned(reference[48], new Float3(1f, 0f, 0f), -0.2f, Float3.Zero);
            calibration[3] = Turned(reference[3], new Float3(0f, 1f, 0f), 0.15f, Float3.Zero);
            var sourceMap = new int[Canonical];
            for (var i = 0; i < Canonical; i++)
                sourceMap[i] = i;
            return Table(stage, parents, calibration, sourceMap, 1.25f);
        }

        internal static Entity Rig(Stage stage, int[] parents, BlobAssetReference<SharedRetargetData> table, BlobAssetReference<SharedClipData>[] clips, float[] weights, float offset, bool entities = true, BonePose[] rest = null)
        {
            var manager = stage.World.EntityManager;
            var builder = new BlobBuilder(Allocator.Temp);
            ref var rig = ref builder.ConstructRoot<RigBlob>();
            rig.Id = new Hash128((uint)parents.Length, 7, 7, 7);
            var bones = builder.Allocate(ref rig.Bones, parents.Length);
            for (var i = 0; i < parents.Length; i++)
                bones[i] = new Bone { Parent = parents[i], Rest = rest != null ? rest[i] : BonePose.Identity, NameHash = (uint)(100 + i) };
            var skeleton = builder.CreateBlobAssetReference<RigBlob>(Allocator.Persistent);
            builder.Dispose();
            stage.Skeletons.Add(skeleton);
            var entity = manager.CreateEntity(typeof(Rig), typeof(SharedTimeline), typeof(SharedClock), typeof(SharedRig), typeof(SharedRetarget));
            manager.SetComponentData(entity, new Rig { Value = skeleton });
            manager.SetComponentData(entity, new SharedRig { NameHash = 7 });
            manager.SetComponentData(entity, new SharedRetarget { Value = table });
            manager.SetComponentData(entity, new SharedClock { Seconds = 0.0, Tick = 0, Continuity = 0, Transition = 0.2f, Seek = 0, Paused = 0 });
            var assets = manager.AddBuffer<SharedClipAsset>(entity);
            foreach (var clip in clips)
                assets.Add(new SharedClipAsset { Value = clip });
            var contributions = manager.AddBuffer<SharedContribution>(entity);
            for (var i = 0; i < clips.Length; i++)
                contributions.Add(new SharedContribution { Clip = i, Weight = weights[i], Layer = 0, Mask = ushort.MaxValue, Speed = 1f, Offset = offset, Sample = offset });
            if (entities)
                manager.AddBuffer<BoneEntity>(entity);
            for (var i = 0; entities && i < parents.Length; i++)
            {
                var bone = manager.CreateEntity(typeof(LocalTransform));
                manager.SetComponentData(bone, LocalTransform.FromPositionRotationScale(float3.zero, quaternion.identity, 1f));
                manager.GetBuffer<BoneEntity>(entity).Add(new BoneEntity { Value = bone });
            }
            if (entities)
            {
                var linked = manager.AddBuffer<LinkedEntityGroup>(entity);
                linked.Add(new LinkedEntityGroup { Value = entity });
                foreach (var bone in manager.GetBuffer<BoneEntity>(entity, true))
                    linked.Add(new LinkedEntityGroup { Value = bone.Value });
            }
            stage.Rigs.Add(entity);
            return entity;
        }

        struct LocalClipHalfTurnResult
        {
            public int Native;
            public quaternion Rotation;
            public uint4 OriginalBits;
        }

        [BurstCompile(CompileSynchronously = true, FloatMode = FloatMode.Strict)]
        struct LocalClipHalfTurnJob : IJob
        {
            [ReadOnly] public NativeArray<BlobAssetReference<SA.Clip>> Clips;
            public float Alpha;
            public NativeArray<LocalClipHalfTurnResult> Results;

            [BurstDiscard]
            static void Managed(ref int native) => native = 0;

            public void Execute()
            {
                for (var i = 0; i < Clips.Length; i++)
                {
                    var handle = Clips[i];
                    ref var clip = ref handle.Value;
                    var a = clip.Samples[0].Rotation;
                    var b = clip.Samples[1].Rotation;
                    var original = math.normalizesafe(new quaternion(math.lerp(a.value, PoseAlgebra.Align(b, a).value, Alpha)), quaternion.identity);
                    var result = new LocalClipHalfTurnResult
                    {
                        Native = 1,
                        Rotation = Sampling.At(ref clip, 1, 0, Alpha).Rotation,
                        OriginalBits = math.asuint(original.value)
                    };
                    Managed(ref result.Native);
                    Results[i] = result;
                }
            }
        }

        [TestCase(.25f, false)]
        [TestCase(.5f, false)]
        [TestCase(.75f, false)]
        [TestCase(.25f, true)]
        [TestCase(.5f, true)]
        [TestCase(.75f, true)]
        public void BurstLocalClipHalfTurnIgnoresBothSigns(float alpha, bool ordinary)
        {
            using var clipStorage = new NativeArray<BlobAssetReference<SA.Clip>>(4, Allocator.TempJob);
            var clips = clipStorage;
            using var results = new NativeArray<LocalClipHalfTurnResult>(clips.Length, Allocator.TempJob);
            try
            {
                var target = ordinary ? new float4(.5f) : new float4(1f, 0f, 0f, 0f);
                for (var signs = 0; signs < clips.Length; signs++)
                {
                    using var builder = new BlobBuilder(Allocator.Temp);
                    ref var clip = ref builder.ConstructRoot<SA.Clip>();
                    clip.FrameCount = 2;
                    var samples = builder.Allocate(ref clip.Samples, clip.FrameCount);
                    samples[0] = BonePose.Identity;
                    samples[1] = BonePose.Identity;
                    samples[0].Rotation = (signs & 1) == 0 ? quaternion.identity : new quaternion(-quaternion.identity.value);
                    samples[1].Rotation = new quaternion((signs & 2) == 0 ? target : -target);
                    clips[signs] = builder.CreateBlobAssetReference<SA.Clip>(Allocator.Persistent);
                }

                new LocalClipHalfTurnJob { Clips = clips, Alpha = alpha, Results = results }.Schedule().Complete();
                var expected = math.normalize(new float4(alpha, 0f, 0f, 1f - alpha));
                for (var signs = 0; signs < clips.Length; signs++)
                {
                    var result = results[signs];
                    Assert.That(result.Native, Is.EqualTo(1), $"Burst witness for sign pair {signs}");
                    if (ordinary)
                    {
                        Assert.That(math.asuint(result.Rotation.value), Is.EqualTo(result.OriginalBits), $"Ordinary bits for sign pair {signs}");
                        continue;
                    }

                    var rotation = result.Rotation.value;
                    if (math.dot(rotation, expected) < 0f)
                        rotation = -rotation;
                    Assert.That(math.cmax(math.abs(rotation - expected)), Is.LessThanOrEqualTo(1e-5f), $"Half-turn arc for sign pair {signs}");
                }
            }
            finally
            {
                foreach (var clip in clips)
                    if (clip.IsCreated)
                        clip.Dispose();
            }
        }

        static Stage Scene()
        {
            var stage = Populate();
            stage.System = stage.World.GetOrCreateSystemManaged<SharedFamilySystem>();
            return stage;
        }

        internal static Stage Populate(bool entities = true)
        {
            var stage = new Stage { World = new World("SA.SharedFamilyJob") };
            var reference = SharedFamilyBake.CanonicalReferencePoses();
            var parents = SharedFamilyBake.CanonicalParentsArray();
            Assert.AreEqual(Canonical, reference.Length);
            var first = Clip(stage, reference, 33, 1.0, 0.4f, 0.0);
            var second = Clip(stage, reference, 41, 2.0, -0.3f, 0.7);
            var third = Clip(stage, reference, 19, 0.75, 0.25f, 1.9);
            Rig(stage, SmallParents(), SmallTable(stage, reference), new[] { first, second }, new[] { 1f, 0f }, 0f, entities);
            Rig(stage, parents, FullTable(stage, reference, parents), new[] { first, second }, new[] { 1f, 0f }, 0f, entities);
            Rig(stage, SmallParents(), SmallTable(stage, reference), new[] { first, second, third }, new[] { 0.6f, 0.4f, 0f }, 0f, entities);
            return stage;
        }

        static void Weights(Stage stage, int rig, float a, float b)
        {
            var contributions = stage.World.EntityManager.GetBuffer<SharedContribution>(stage.Rigs[rig]);
            var first = contributions[0];
            var second = contributions[1];
            first.Weight = a;
            second.Weight = b;
            contributions[0] = first;
            contributions[1] = second;
        }

        internal static void Act(Stage stage, int step)
        {
            var manager = stage.World.EntityManager;
            if (step == 10)
            {
                var contributions = manager.GetBuffer<SharedContribution>(stage.Rigs[0]);
                SharedFamilyControl.PlaySingle(ref contributions, 1);
                Weights(stage, 2, 0.2f, 0.8f);
            }
            if (step == 22 || step == 23)
            {
                var clock = manager.GetComponentData<SharedClock>(stage.Rigs[1]);
                SharedFamilyControl.Seek(ref clock, 1.5);
                manager.SetComponentData(stage.Rigs[1], clock);
            }
            if (step == 27 || step == 29)
            {
                var clock = manager.GetComponentData<SharedClock>(stage.Rigs[1]);
                SharedFamilyControl.SetPaused(ref clock, step == 27);
                manager.SetComponentData(stage.Rigs[1], clock);
            }
            if (step == 29)
            {
                var contributions = manager.GetBuffer<SharedContribution>(stage.Rigs[2]);
                var layered = contributions[2];
                layered.Weight = 0.5f;
                layered.Layer = 1;
                contributions[2] = layered;
            }
        }

        internal static float Seconds(int step)
        {
            if (step < 2 || step == 22 || step == 23)
                return 0f;
            return step == 19 ? 0.3f : 1f / 60f;
        }

        static void Record(Stage stage, List<float> trace, int sampleLimit = int.MaxValue)
        {
            var manager = stage.World.EntityManager;
            foreach (var rig in stage.Rigs)
            {
                var clock = manager.GetComponentData<SharedClock>(rig);
                trace.Add((float)clock.Seconds);
                trace.Add(clock.Tick);
                trace.Add(clock.Continuity);
                var contributions = manager.GetBuffer<SharedContribution>(rig);
                for (var i = 0; i < contributions.Length && i < sampleLimit; i++)
                    trace.Add((float)contributions[i].Sample);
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
                }
                bones.Dispose();
            }
        }

        static float[] Play()
        {
            var trace = new List<float>();
            using (var stage = Scene())
            {
                for (var step = 0; step < Steps; step++)
                {
                    Act(stage, step);
                    stage.Step(Seconds(step));
                    Record(stage, trace, sampleLimit: 2);
                }
            }
            return trace.ToArray();
        }

        sealed class MainThreadReference
        {
            readonly SharedClip[] clips;
            readonly RetargetBinding binding;
            readonly RetargetRow[] rows;
            readonly Pose[] reference = SharedFamilyBake.CanonicalReferencePoses();
            readonly int[] parents = SharedFamilyBake.CanonicalParentsArray();
            readonly BoneFrameState[] bones;
            readonly ClipContribution[] previous = new ClipContribution[SharedFamilyControl.MaxContributions];
            readonly LayerInput[] previousLayers = new LayerInput[SharedFamilyControl.MaxContributions];
            PoseFrameState frame;
            public readonly Pose[] Poses;

            public unsafe MainThreadReference(EntityManager manager, Entity rig)
            {
                var assets = manager.GetBuffer<SharedClipAsset>(rig, true);
                clips = new SharedClip[assets.Length];
                for (var i = 0; i < assets.Length; i++)
                {
                    ref var asset = ref assets[i].Value.Value;
                    Assert.AreEqual(AnimationError.None, SharedClipReader.Load(
                        new ReadOnlySpan<byte>(asset.Bytes.GetUnsafePtr(), asset.Bytes.Length), asset.Family, reference, out clips[i]));
                }
                var retarget = manager.GetComponentData<SharedRetarget>(rig).Value;
                ref var table = ref retarget.Value;
                Assert.AreEqual(AnimationError.None, RetargetFile.Load(
                    new ReadOnlySpan<byte>(table.Table.GetUnsafePtr(), table.Table.Length), table.Family, table.Target,
                    parents, reference, out binding, out rows));
                Poses = new Pose[rows.Length];
                bones = new BoneFrameState[rows.Length];
            }

            public SharedClock Step(EntityManager manager, Entity rig, float deltaTime)
            {
                var clock = manager.GetComponentData<SharedClock>(rig);
                var seek = clock.Seek != 0;
                clock.Seek = 0;
                var advance = clock.Paused == 0 && !seek ? deltaTime : 0f;
                if (advance > 0f)
                {
                    clock.Seconds += advance;
                    clock.Tick++;
                }
                var contributions = new List<ClipContribution>();
                foreach (var element in manager.GetBuffer<SharedContribution>(rig, true))
                {
                    if (element.Weight <= 0f)
                        continue;
                    var clip = clips[element.Clip];
                    var seconds = seek ? clock.Seconds + element.Offset : element.Sample + advance * element.Speed;
                    var sample = seconds % clip.Duration;
                    if (sample < 0.0)
                        sample += clip.Duration;
                    contributions.Add(new ClipContribution(new ClipHandle((uint)element.Clip, 1), sample, element.Weight, element.Layer, element.Mask));
                }
                var ordered = contributions.OrderBy(element => element.Layer).ToArray();
                var index = 0;
                var layers = ordered.GroupBy(element => element.Layer).Select(layer =>
                {
                    var count = layer.Count();
                    var input = new LayerInput(layer.Key, SA.Animation.ClipMode.Override, index, count);
                    index += count;
                    return input;
                }).ToArray();
                var decoded = new Pose[ordered.Length * Canonical];
                for (var i = 0; i < ordered.Length; i++)
                    Assert.AreEqual(AnimationError.None, clips[ordered[i].Clip.Slot].Sample(ordered[i].SampleSeconds,
                        reference, decoded.AsSpan(i * Canonical, Canonical)));
                var blended = new Pose[Canonical];
                Assert.AreEqual(AnimationError.None, CanonicalBlend.Evaluate(ordered, layers, decoded, default,
                    default, reference, blended, new int[ordered.Length]));
                var destination = new Pose[rows.Length];
                Assert.AreEqual(AnimationError.None, RetargetTable.ApplyWithTranslations(binding.Family, binding,
                    parents, blended, reference, rows, new RigidPose[Canonical], new RigidPose[rows.Length], destination));
                var changed = frame.ContributionCount != ordered.Length;
                for (var i = 0; !changed && i < ordered.Length; i++)
                    changed = !ordered[i].SameMember(previous[i]) || Math.Abs(ordered[i].Weight - previous[i].Weight) > 1e-6f;
                if (changed)
                    clock.Continuity++;
                var pausedChange = advance == 0f && changed;
                if (advance == 0f && !seek && !pausedChange && frame.Initialized != 0)
                    return clock;
                if (seek || pausedChange)
                    clock.Tick++;
                var inputFrame = new AnimationFrame(clock.Tick, 0, clock.Continuity, clock.Seconds, advance, clock.Transition,
                    seek || pausedChange ? FrameMode.Seek : FrameMode.Advance, .1f);
                Assert.AreEqual(AnimationError.None, TimelinePose.Evaluate(inputFrame, ordered, layers, true, destination,
                    new PoseVelocity[rows.Length], ref frame, bones, new BoneFrameState[rows.Length], previous, previousLayers,
                    Poses, new Pose[rows.Length], out _));
                return clock;
            }
        }

        struct HipTranslationResult
        {
            public int Native;
            public AnimationError Apply;
            public AnimationError Recompose;
            public Float3 ExpectedHips;
            public Float3 FirstPassHips;
            public Float3 LocalOutputHips;
        }

        [BurstCompile(CompileSynchronously = true, FloatMode = FloatMode.Strict)]
        struct RetargetHipTranslationJob : IJob
        {
            [ReadOnly] public NativeArray<int> Parents;
            [ReadOnly] public NativeArray<Pose> Reference;
            [ReadOnly] public NativeArray<Pose> Animated;
            [ReadOnly] public NativeArray<RetargetRow> Rows;
            public RetargetBinding Binding;
            public NativeArray<HipTranslationResult> Result;

            [BurstDiscard]
            static void Managed(ref int native) => native = 0;

            public void Execute()
            {
                var result = new HipTranslationResult { Native = 1 };
                Managed(ref result.Native);
                Span<RigidPose> sourceModel = stackalloc RigidPose[4];
                Span<RigidPose> targetModel = stackalloc RigidPose[4];
                Span<RigidPose> recomposed = stackalloc RigidPose[4];
                Span<Pose> destination = stackalloc Pose[4];
                result.Apply = RetargetTable.ApplyWithTranslations(Binding.Family, Binding, Parents.AsReadOnlySpan(),
                    Animated.AsReadOnlySpan(), Reference.AsReadOnlySpan(), Rows.AsReadOnlySpan(), sourceModel, targetModel, destination);
                if (result.Apply == AnimationError.None)
                {
                    result.Recompose = RigidMath.Model(Parents.AsReadOnlySpan(), destination, recomposed);
                    result.ExpectedHips = Binding.TargetHipReference + (sourceModel[Binding.SourceHips].Position - Binding.SourceHipReference) * Binding.HeightRatio;
                    result.FirstPassHips = targetModel[Binding.TargetHips].Position;
                    result.LocalOutputHips = recomposed[Binding.TargetHips].Position;
                }
                Result[0] = result;
            }
        }

        [TestCase(false)]
        [TestCase(true)]
        public void BurstRetargetHipsModelKeepsAnimatedAncestorTranslationOnce(bool nested)
        {
            var parents = new[] { -1, 0, 1, 2 };
            var reference = new[] { Pose.Identity, new Pose { Position = new Float3(0, .2f, 0), Rotation = Quaternion.AxisAngle(new Float3(0, 1, 0), .35f), Scale = Float3.One },
                new Pose { Position = new Float3(0, .8f, 0), Rotation = Quaternion.Identity, Scale = Float3.One },
                new Pose { Position = new Float3(.5f, 0, 0), Rotation = Quaternion.Identity, Scale = Float3.One } };
            var calibration = reference.Select(pose => new Pose { Position = pose.Position * 2f, Rotation = pose.Rotation, Scale = Float3.One }).ToArray();
            calibration[1].Rotation = Quaternion.AxisAngle(new Float3(0, 0, 1), -.25f);
            var hips = nested ? 2 : 1;
            var other = nested ? 1 : 2;
            var animated = (Pose[])reference.Clone();
            animated[other].Position.X += .1f;
            animated[hips].Position.Y -= .06f;

            var rows = new RetargetRow[4];
            Assert.AreEqual(AnimationError.None, RetargetTable.Compile(new AssetId(1, 2, 3, 4), new AssetId(5, 6, 7, 8),
                parents, reference, parents, calibration, new[] { 0, 1, 2, 3 }, hips, hips, 2f,
                new RigidPose[8], rows, out var binding));
            using var nativeParents = new NativeArray<int>(parents, Allocator.TempJob);
            using var nativeReference = new NativeArray<Pose>(reference, Allocator.TempJob);
            using var nativeAnimated = new NativeArray<Pose>(animated, Allocator.TempJob);
            using var nativeRows = new NativeArray<RetargetRow>(rows, Allocator.TempJob);
            using var result = new NativeArray<HipTranslationResult>(1, Allocator.TempJob);
            new RetargetHipTranslationJob { Parents = nativeParents, Reference = nativeReference,
                Animated = nativeAnimated, Rows = nativeRows, Binding = binding, Result = result }.Schedule().Complete();
            var actual = result[0];
            Assert.AreEqual(1, actual.Native);
            Assert.AreEqual(AnimationError.None, actual.Apply);
            Assert.AreEqual(AnimationError.None, actual.Recompose);
            Assert.LessOrEqual((actual.ExpectedHips - actual.FirstPassHips).Length, 1e-5f);
            Assert.LessOrEqual((actual.ExpectedHips - actual.LocalOutputHips).Length, 1e-5f);
        }

        struct WarpTranslationResult
        {
            public int Native;
            public MotionWarpStep Step;
        }

        [BurstCompile(CompileSynchronously = true, FloatMode = FloatMode.Strict)]
        struct AdvanceWarpJob : IJob
        {
            public Float3 Position;
            public Float3 Target;
            public NativeArray<WarpTranslationResult> Result;

            [BurstDiscard]
            static void Managed(ref int native) => native = 0;

            public void Execute()
            {
                var result = new WarpTranslationResult { Native = 1 };
                Managed(ref result.Native);
                var window = new MotionWarpWindow
                {
                    TargetPosition = Target, EndPhase = 1f, WarpTranslation = 1, MaxTranslationPerStep = 10f
                };
                result.Step = MotionWarp.EvaluateStep(Position, Quaternion.Identity, 0f, .5f, window, Float3.Zero);
                Result[0] = result;
            }
        }

        [TestCase(false)]
        [TestCase(true)]
        public void BurstAdvancingWarpCapsLargeMixedAxisCorrection(bool oppositeExtremes)
        {
            var position = oppositeExtremes ? new Float3(-.75f * float.MaxValue, -float.MaxValue, 0f) : Float3.Zero;
            var target = oppositeExtremes
                ? new Float3(.75f * float.MaxValue, float.MaxValue, 0f)
                : new Float3(3e20f, 4e20f, 0f);
            using var results = new NativeArray<WarpTranslationResult>(1, Allocator.TempJob);
            new AdvanceWarpJob { Position = position, Target = target, Result = results }.Schedule().Complete();

            var result = results[0];
            Assert.That(result.Native, Is.EqualTo(1));
            Assert.That(result.Step.Active, Is.EqualTo(1));
            Assert.That(result.Step.DeltaPosition.IsFinite, Is.True);
            Assert.That(result.Step.DeltaPosition.X, Is.EqualTo(6f).Within(1e-5f));
            Assert.That(result.Step.DeltaPosition.Y, Is.EqualTo(8f).Within(1e-5f));
            Assert.That(result.Step.DeltaPosition.Z, Is.Zero);
        }

        struct StrictWideWarpInput
        {
            public Float3 Position;
            public Float3 Root;
            public Float3 Target;
            public float Cap;
            public byte PreserveVertical;
            public float CalibrationScale;
            public float CalibrationNormal;
        }

        struct StrictWideWarpResult
        {
            public int Native;
            public MotionWarpStep Step;
            public Float3 Predicted;
            public Float3 RawError;
            public float RawLengthSquared;
            public double OrderedX;
            public double GroupedX;
            public double AlternateX;
            public double OrderedY;
            public double GroupedY;
            public double ResidualY;
            public int TargetYBits;
            public int ConsumedSubnormalBits;
            public int ProducedSubnormalBits;
        }

        [BurstCompile(CompileSynchronously = true, FloatMode = FloatMode.Strict)]
        struct StrictWideWarpJob : IJob
        {
            [ReadOnly] public NativeArray<StrictWideWarpInput> Input;
            public NativeArray<StrictWideWarpResult> Result;

            [BurstDiscard]
            static void Managed(ref int native) => native = 0;

            public void Execute()
            {
                var input = Input[0];
                var result = new StrictWideWarpResult { Native = 1 };
                Managed(ref result.Native);
                var window = new MotionWarpWindow
                {
                    TargetPosition = input.Target,
                    StartPhase = 0f,
                    EndPhase = 1f,
                    WarpTranslation = 1,
                    PreserveVerticalOffset = input.PreserveVertical,
                    MaxTranslationPerStep = input.Cap
                };
                result.RawError = input.Target - (input.Position + input.Root);
                if (input.PreserveVertical != 0)
                    result.RawError.Y = 0f;
                result.RawLengthSquared = result.RawError.LengthSquared;
                result.OrderedX = ((double)input.Target.X - input.Position.X) - input.Root.X;
                result.GroupedX = (double)input.Target.X - ((double)input.Position.X + input.Root.X);
                result.AlternateX = ((double)input.Target.X - input.Root.X) - input.Position.X;
                result.OrderedY = ((double)input.Target.Y - input.Position.Y) - input.Root.Y;
                var pairY = (double)input.Position.Y + input.Root.Y;
                result.GroupedY = (double)input.Target.Y - pairY;
                result.ResidualY = result.GroupedY + pairY;
                result.TargetYBits = BitConverter.SingleToInt32Bits(input.Target.Y);
                if (input.CalibrationScale != 0f)
                {
                    result.ConsumedSubnormalBits = BitConverter.SingleToInt32Bits(input.Target.Y * input.CalibrationScale);
                    result.ProducedSubnormalBits = BitConverter.SingleToInt32Bits(input.CalibrationNormal / input.CalibrationScale);
                }
                result.Step = MotionWarp.EvaluateStep(input.Position, Quaternion.Identity, 0f, 1f, window, input.Root);
                result.Predicted = input.Position + result.Step.DeltaPosition;
                Result[0] = result;
            }
        }

        static uint WarpSignedBits(uint magnitude, bool negative)
            => negative && magnitude != 0u ? magnitude | 0x80000000u : magnitude;

        static float WarpValue(uint magnitude, bool negative = false)
            => BitConverter.Int32BitsToSingle(unchecked((int)WarpSignedBits(magnitude, negative)));

        static uint WarpBits(float value) => unchecked((uint)BitConverter.SingleToInt32Bits(value));

        static void AssertWarpBits(Float3 actual, uint x, uint y, uint z, string label)
        {
            Assert.AreEqual(x, WarpBits(actual.X), label + ".X");
            Assert.AreEqual(y, WarpBits(actual.Y), label + ".Y");
            Assert.AreEqual(z, WarpBits(actual.Z), label + ".Z");
        }

        static StrictWideWarpResult RunStrictWideWarp(Float3 position, Float3 root, Float3 target, float cap, bool preserveVertical = false)
        {
            var data = new StrictWideWarpInput
            {
                Position = position,
                Root = root,
                Target = target,
                Cap = cap,
                PreserveVertical = preserveVertical ? (byte)1 : (byte)0,
                CalibrationScale = WarpValue(0x4b000000u),
                CalibrationNormal = WarpValue(0x00800000u, (WarpBits(target.Y) & 0x80000000u) != 0u)
            };
            using var input = new NativeArray<StrictWideWarpInput>(new[] { data }, Allocator.TempJob);
            using var output = new NativeArray<StrictWideWarpResult>(1, Allocator.TempJob);
            new StrictWideWarpJob { Input = input, Result = output }.Schedule().Complete();
            var result = output[0];
            Assert.AreEqual(1, result.Native, "This test must run the strict Burst job.");
            Assert.AreEqual((byte)1, result.Step.Active);
            Assert.AreEqual(0x3f800000u, WarpBits(result.Step.Alpha));
            Assert.AreEqual(Quaternion.Identity, result.Step.NewRotation);
            Assert.That(result.RawError.IsFinite, Is.True);
            Assert.That(float.IsPositiveInfinity(result.RawLengthSquared), Is.True, "The live inputs must take the wide translation path.");
            Assert.That(result.Step.DeltaPosition.IsFinite, Is.True);
            Assert.That(result.Predicted.IsFinite, Is.True);
            var x = (double)result.Step.DeltaPosition.X - root.X;
            var y = (double)result.Step.DeltaPosition.Y - root.Y;
            var z = (double)result.Step.DeltaPosition.Z - root.Z;
            var appliedSquared = x * x + y * y + z * z;
            Assert.That(appliedSquared, Is.GreaterThan(0d).And.LessThanOrEqualTo((double)cap * cap));
            return result;
        }

        [TestCase(false, false, false, false)]
        [TestCase(false, false, false, true)]
        [TestCase(false, false, true, false)]
        [TestCase(false, false, true, true)]
        [TestCase(false, true, false, false)]
        [TestCase(false, true, false, true)]
        [TestCase(false, true, true, false)]
        [TestCase(false, true, true, true)]
        [TestCase(true, false, false, false)]
        [TestCase(true, false, false, true)]
        [TestCase(true, false, true, false)]
        [TestCase(true, false, true, true)]
        [TestCase(true, true, false, false)]
        [TestCase(true, true, false, true)]
        [TestCase(true, true, true, false)]
        [TestCase(true, true, true, true)]
        public void BurstStrictWideWarpKeepsPairedDirectionBits(bool targetEqualsRoot, bool negative, bool threeAxes, bool aligned)
        {
            var sign = negative ? -1f : 1f;
            var large = WarpValue(0x7f000000u, negative);
            var unit = WarpValue(0x64000000u);
            var small = sign * (aligned ? 4f : 3f) * unit;
            var other = sign * (aligned ? 3f : 4f) * unit;
            var last = threeAxes ? sign * 12f * unit : 0f;
            var position = new Float3(targetEqualsRoot ? small : large, 0f, 0f);
            var root = new Float3(targetEqualsRoot ? large : -large, 0f, 0f);
            var target = new Float3(targetEqualsRoot ? large : small, other, last);
            var result = RunStrictWideWarp(position, root, target, threeAxes ? 13f : 10f);
            var paired = targetEqualsRoot ? result.AlternateX : result.GroupedX;
            Assert.AreEqual((targetEqualsRoot ? -sign : sign) * 4d * unit, result.OrderedX);
            Assert.AreEqual(targetEqualsRoot ? -(double)position.X : target.X, paired);
            Assert.AreEqual(aligned, paired == result.OrderedX);
            var expectedY = sign * (aligned ? (threeAxes ? 3f : 6f) : (threeAxes ? 4f : 8f));
            var expectedZ = threeAxes ? sign * 12f : 0f;
            AssertWarpBits(result.Step.DeltaPosition, WarpBits(root.X), WarpBits(expectedY), WarpBits(expectedZ), "stored");
            AssertWarpBits(result.Predicted, targetEqualsRoot ? WarpBits(large) : 0u, WarpBits(expectedY), WarpBits(expectedZ), "predicted");
        }

        [TestCase(false)]
        [TestCase(true)]
        public void BurstStrictWideWarpCertifiesEveryAxisBeforeRecoveringPartialPair(bool negative)
        {
            var position = new Float3(WarpValue(0x7f000000u, negative), WarpValue(0x7f000000u, negative), 0f);
            var root = new Float3(WarpValue(0x7f000000u, !negative), WarpValue(0x7effffffu, !negative), 0f);
            var target = new Float3(WarpValue(0x6f800003u, negative), WarpValue(0x64c00000u, negative), WarpValue(0x73000000u, negative));
            var result = RunStrictWideWarp(position, root, target, WarpValue(0x3f8009efu));
            var sign = negative ? 0x8000000000000000UL : 0UL;
            Assert.AreEqual(unchecked((long)(0x45f0000080000000UL ^ sign)), BitConverter.DoubleToInt64Bits(result.OrderedX));
            Assert.AreEqual(unchecked((long)(0x45f0000060000000UL ^ sign)), BitConverter.DoubleToInt64Bits(result.GroupedX));
            Assert.AreEqual(unchecked((long)(0xc65ffffffe000000UL ^ sign)), BitConverter.DoubleToInt64Bits(result.OrderedY));
            Assert.AreEqual(unchecked((long)(0xc65ffffffe800000UL ^ sign)), BitConverter.DoubleToInt64Bits(result.GroupedY));
            Assert.AreEqual((double)target.Y, result.ResidualY);
            var expectedZ = WarpSignedBits(0x3f35124au, negative);
            AssertWarpBits(result.Step.DeltaPosition, WarpBits(root.X), WarpBits(root.Y), expectedZ, "stored");
            AssertWarpBits(result.Predicted, 0u, WarpSignedBits(0x73000000u, negative), expectedZ, "predicted");
        }

        [TestCase(false, false)]
        [TestCase(true, false)]
        [TestCase(false, true)]
        [TestCase(true, true)]
        public void BurstStrictWideWarpDeclinesInexactOtherAxisUnlessVerticalIsPreserved(bool negative, bool preserveVertical)
        {
            var position = new Float3(WarpValue(0x7f000000u, negative), WarpValue(0x71800000u, negative), 0f);
            var root = new Float3(WarpValue(0x7f000000u, !negative), 0f, 0f);
            var unit = WarpValue(0x64000000u, negative);
            var target = new Float3(3f * unit, WarpValue(0x3a800000u, negative), 4f * unit);
            var result = RunStrictWideWarp(position, root, target, 10f, preserveVertical);
            Assert.AreNotEqual(result.OrderedX, result.GroupedX);
            Assert.AreEqual((double)target.X, result.GroupedX);
            Assert.AreNotEqual(0f, target.Y);
            Assert.AreEqual(0d, result.ResidualY, "The inexact binary64 sum must lose the small Y term under strict rounding.");
            var y = preserveVertical ? 0u : WarpSignedBits(0x411fffffu, !negative);
            var z = WarpSignedBits(preserveVertical ? 0x41000000u : 0x349fffffu, negative);
            AssertWarpBits(result.Step.DeltaPosition, WarpBits(root.X), y, z, "stored");
            AssertWarpBits(result.Predicted, 0u, WarpBits(position.Y), z, "predicted");
        }

        [TestCase(false)]
        [TestCase(true)]
        public void BurstStrictWideWarpDoesNotRecoverAcrossRawSubnormalInput(bool negative)
        {
            var position = new Float3(WarpValue(0x7f000000u, negative), 0f, 0f);
            var root = new Float3(WarpValue(0x7f000000u, !negative), 0f, 0f);
            var unit = WarpValue(0x64000000u, negative);
            var target = new Float3(3f * unit, WarpValue(1u, negative), 4f * unit);
            var result = RunStrictWideWarp(position, root, target, 10f, true);
            Assert.AreEqual(unchecked((int)WarpSignedBits(1u, negative)), result.TargetYBits, "Raw subnormal must reach the native job.");
            Assert.AreNotEqual(result.OrderedX, result.GroupedX);
            var consumed = unchecked((uint)result.ConsumedSubnormalBits);
            var produced = unchecked((uint)result.ProducedSubnormalBits);
            Assert.That(consumed == WarpSignedBits(0x00800000u, negative) || (consumed & 0x7fffffffu) == 0u, Is.True);
            Assert.That(produced == WarpSignedBits(1u, negative) || (produced & 0x7fffffffu) == 0u, Is.True);
            TestContext.WriteLine($"Strict subnormal bits: target={unchecked((uint)result.TargetYBits):x8} consume={consumed:x8} produce={produced:x8}");
            var z = WarpSignedBits(0x40e24630u, negative);
            AssertWarpBits(result.Step.DeltaPosition, WarpBits(root.X), 0u, z, "stored");
            AssertWarpBits(result.Predicted, 0u, 0u, z, "predicted");
        }

        [TestCase(false)]
        [TestCase(true)]
        public void BurstStrictWideWarpPreservesErasedPairRecovery(bool negative)
        {
            var position = new Float3(WarpValue(0x7f000000u, negative), 0f, 0f);
            var root = new Float3(WarpValue(0x7f000000u, !negative), 0f, 0f);
            var unit = WarpValue(0x5f800000u, negative);
            var target = new Float3(3f * unit, 4f * unit, 0f);
            var result = RunStrictWideWarp(position, root, target, 10f);
            Assert.AreEqual(0d, result.OrderedX);
            Assert.AreEqual((double)target.X, result.GroupedX);
            var y = WarpSignedBits(0x41000000u, negative);
            AssertWarpBits(result.Step.DeltaPosition, WarpBits(root.X), y, 0u, "stored");
            AssertWarpBits(result.Predicted, 0u, y, 0u, "predicted");
        }

        struct StrictTinyWarpInput
        {
            public Float3 Position;
            public Float3 Root;
            public Float3 Target;
            public float Cap;
            public float PreviousPhase;
            public float NextPhase;
            public float StartPhase;
            public float EndPhase;
            public byte PreserveVertical;
        }

        struct StrictTinyWarpResult
        {
            public int Native;
            public StrictTinyWarpInput Input;
            public Float3 Correction;
            public Float3 OldCorrection;
            public Float3 Old;
            public float PreviousAlpha;
            public float NextAlpha;
            public float Fraction;
            public float LengthSquared;
            public double CorrectionLength;
            public double RoundedSquared;
            public double Bound;
            public double TailX;
            public double TailY;
            public float Gap32;
            public float Margin32;
            public MotionWarpStep Step;
        }

        [BurstCompile(CompileSynchronously = true, FloatMode = FloatMode.Strict)]
        struct StrictTinyWarpJob : IJob
        {
            [ReadOnly] public NativeArray<StrictTinyWarpInput> Input;
            public NativeArray<StrictTinyWarpResult> Result;

            [BurstDiscard]
            static void Managed(ref int native) => native = 0;

            static double DifferenceTail(double a, double b, double difference)
            {
                var tail = difference - a;
                return (a - (difference - tail)) + (b - tail);
            }

            public void Execute()
            {
                var input = Input[0];
                var result = new StrictTinyWarpResult { Native = 1, Input = input };
                Managed(ref result.Native);
                result.PreviousAlpha = MotionWarp.SmoothAlpha(input.PreviousPhase, input.StartPhase, input.EndPhase);
                result.NextAlpha = MotionWarp.SmoothAlpha(input.NextPhase, input.StartPhase, input.EndPhase);
                var remaining = 1f - result.PreviousAlpha;
                var fraction = remaining > 1e-4f ? (result.NextAlpha - result.PreviousAlpha) / remaining : 1f;
                result.Fraction = fraction < 0f ? 0f : fraction > 1f ? 1f : fraction;
                var error = input.Target - (input.Position + input.Root);
                if (input.PreserveVertical != 0)
                    error.Y = 0f;
                result.Correction = error * result.Fraction;
                result.LengthSquared = result.Correction.LengthSquared;
                double cx = result.Correction.X, cy = result.Correction.Y, cz = result.Correction.Z;
                result.CorrectionLength = Math.Sqrt(cx * cx + cy * cy + cz * cz);
                result.OldCorrection = result.Correction;
                if (result.LengthSquared > Scalar.MagnitudeEpsilon * Scalar.MagnitudeEpsilon)
                    result.OldCorrection = result.OldCorrection * (input.Cap / (float)Math.Sqrt(result.LengthSquared));
                result.Old = input.Root + result.OldCorrection;
                var x = (double)result.Old.X - input.Root.X;
                var y = (double)result.Old.Y - input.Root.Y;
                var z = (double)result.Old.Z - input.Root.Z;
                result.RoundedSquared = x * x + y * y + z * z;
                result.Bound = (double)input.Cap * input.Cap;
                result.TailX = DifferenceTail(result.Old.X, -(double)input.Root.X, x);
                result.TailY = DifferenceTail(result.Old.Y, -(double)input.Root.Y, y);
                var roundedBound = input.Cap * input.Cap;
                result.Gap32 = (result.Old - input.Root).LengthSquared - roundedBound;
                result.Margin32 = roundedBound * (1f / (1 << 19)) + 32f * 1.17549435e-38f;
                var window = new MotionWarpWindow
                {
                    TargetPosition = input.Target,
                    StartPhase = input.StartPhase,
                    EndPhase = input.EndPhase,
                    WarpTranslation = 1,
                    PreserveVerticalOffset = input.PreserveVertical,
                    MaxTranslationPerStep = input.Cap
                };
                result.Step = MotionWarp.EvaluateStep(input.Position, Quaternion.Identity,
                    input.PreviousPhase, input.NextPhase, window, input.Root);
                Result[0] = result;
            }
        }

        static System.Numerics.BigInteger TinyWarpUnits(float value)
        {
            var bits = WarpBits(value);
            var exponent = (int)((bits >> 23) & 255u);
            Assert.AreNotEqual(255, exponent);
            System.Numerics.BigInteger significand = bits & 0x007fffffu;
            if (exponent != 0)
                significand = (significand + 0x00800000) << (exponent - 1);
            return (bits & 0x80000000u) != 0 ? -significand : significand;
        }

        static System.Numerics.BigInteger TinyWarpAppliedSquared(Float3 before, Float3 after)
        {
            var x = TinyWarpUnits(after.X) - TinyWarpUnits(before.X);
            var y = TinyWarpUnits(after.Y) - TinyWarpUnits(before.Y);
            var z = TinyWarpUnits(after.Z) - TinyWarpUnits(before.Z);
            return x * x + y * y + z * z;
        }

        [TestCase(false, 0)]
        [TestCase(false, 1)]
        [TestCase(false, 2)]
        [TestCase(false, 3)]
        [TestCase(false, 4)]
        [TestCase(false, 5)]
        [TestCase(true, 0)]
        [TestCase(true, 1)]
        [TestCase(true, 2)]
        [TestCase(true, 3)]
        [TestCase(true, 4)]
        [TestCase(true, 5)]
        public void BurstStrictTinyFiniteWarpPreservesExactAppliedCap(bool negative, int row)
        {
            var root = Float3.Zero;
            uint tx, ty, tz = 0, cap, rawLength, margin, ex, ey, ez = 0;
            switch (row)
            {
                case 0:
                    tx = 0x30800000u;
                    ty = 0x12800000u;
                    cap = 0x30800000u;
                    rawLength = 0x21800000u;
                    margin = 0x18000000u;
                    ex = 0x307ffffeu;
                    ey = 0x127ffffeu;
                    break;
                case 1:
                    root = new Float3(WarpValue(0x17200000u, !negative), WarpValue(0x17c00000u, negative), 0f);
                    tx = 0x32400000u;
                    ty = 0x31a00000u;
                    cap = 0x32500000u;
                    rawLength = 0x25290000u;
                    margin = 0x1ba90000u;
                    ex = 0x323ffffeu;
                    ey = 0x319ffffeu;
                    break;
                case 2:
                case 3:
                    if (row == 3)
                        root.X = WarpValue(0x12800000u, !negative);
                    tx = 0x31400000u;
                    ty = 0x31800000u;
                    cap = 0x31a00000u;
                    rawLength = 0x23c80000u;
                    margin = 0x1a480000u;
                    ex = row == 3 ? 0x313ffffeu : tx;
                    ey = row == 3 ? 0x317ffffeu : ty;
                    break;
                case 4:
                case 5:
                    if (row == 5)
                        root.X = WarpValue(0x12800000u, !negative);
                    tx = 0x31000000u;
                    ty = 0x31400000u;
                    tz = 0x31c00000u;
                    cap = 0x31e00000u;
                    rawLength = 0x24440000u;
                    margin = 0x1ac40000u;
                    ex = row == 5 ? 0x30fffffeu : tx;
                    ey = row == 5 ? 0x313ffffeu : ty;
                    ez = row == 5 ? 0x31bffffeu : tz;
                    break;
                default:
                    throw new ArgumentOutOfRangeException(nameof(row));
            }

            var target = new Float3(WarpValue(tx, negative), WarpValue(ty, negative), WarpValue(tz, negative));
            var capValue = WarpValue(cap);
            var inputValue = new StrictTinyWarpInput
            {
                Root = root, Target = target, Cap = capValue, NextPhase = 1f, EndPhase = 1f
            };
            using var input = new NativeArray<StrictTinyWarpInput>(new[] { inputValue }, Allocator.TempJob);
            using var output = new NativeArray<StrictTinyWarpResult>(1, Allocator.TempJob);
            new StrictTinyWarpJob { Input = input, Result = output }.Schedule().Complete();
            var result = output[0];

            Assert.AreEqual(1, result.Native, "This test must run the strict Burst job.");
            AssertWarpBits(result.Input.Root, WarpBits(root.X), WarpBits(root.Y), WarpBits(root.Z), "native root");
            AssertWarpBits(result.Input.Target, WarpBits(target.X), WarpBits(target.Y), WarpBits(target.Z), "native target");
            Assert.AreEqual(cap, WarpBits(result.Input.Cap));
            AssertWarpBits(result.Correction, WarpBits(target.X), WarpBits(target.Y), WarpBits(target.Z), "native correction");
            AssertWarpBits(result.Old, WarpBits(target.X), WarpBits(target.Y), WarpBits(target.Z), "native old");
            Assert.AreEqual(rawLength, WarpBits(result.LengthSquared));
            Assert.That(result.LengthSquared > 0f && result.LengthSquared < Scalar.MagnitudeEpsilon * Scalar.MagnitudeEpsilon, Is.True);
            Assert.That(capValue > 0f && capValue < Scalar.MagnitudeEpsilon, Is.True);

            Assert.AreEqual((double)capValue, result.CorrectionLength, "Strict square-root calibration");
            Assert.AreEqual((double)capValue * capValue, result.Bound);
            Assert.AreEqual(row == 1 ? 1L : 0L,
                BitConverter.DoubleToInt64Bits(result.Bound) - BitConverter.DoubleToInt64Bits(result.RoundedSquared),
                "Strict binary64 rounding calibration");
            Assert.AreEqual(-(double)root.X, result.TailX, "Strict TwoSum X calibration");
            Assert.AreEqual(row == 1 ? (double)WarpValue(0x17000000u, negative) : 0d, result.TailY,
                "Strict TwoSum Y calibration");
            Assert.AreEqual(0u, WarpBits(result.Gap32), "Strict binary32 interval calibration");
            Assert.AreEqual(margin, WarpBits(result.Margin32));
            Assert.That(result.Margin32 > 0f && Math.Abs(result.Gap32) <= result.Margin32, Is.True);

            var capUnits = TinyWarpUnits(capValue);
            var capSquared = capUnits * capUnits;
            var oldSquared = TinyWarpAppliedSquared(root, result.Old);
            var unit = TinyWarpUnits(WarpValue(0x30800000u));
            var tail = TinyWarpUnits(WarpValue(0x12800000u));
            var expectedExcess = row == 0 ? tail * tail
                : row == 1 ? TinyWarpAppliedSquared(Float3.Zero, root)
                : row == 3 ? 6 * unit * tail + tail * tail
                : row == 5 ? 4 * unit * tail + tail * tail
                : System.Numerics.BigInteger.Zero;
            Assert.AreEqual(expectedExcess, oldSquared - capSquared);
            Assert.That(10000 * oldSquared < 10201 * capSquared, Is.True);

            TestContext.WriteLine($"Strict tiny row={row}, negative={negative}, native={result.Native}, rawLength={WarpBits(result.LengthSquared):x8}, correctionLength={BitConverter.DoubleToInt64Bits(result.CorrectionLength):x16}, gap64={BitConverter.DoubleToInt64Bits(result.Bound) - BitConverter.DoubleToInt64Bits(result.RoundedSquared)}, tailX={BitConverter.DoubleToInt64Bits(result.TailX):x16}, tailY={BitConverter.DoubleToInt64Bits(result.TailY):x16}, gap32={WarpBits(result.Gap32):x8}, margin32={WarpBits(result.Margin32):x8}, stored={WarpBits(result.Step.DeltaPosition.X):x8}/{WarpBits(result.Step.DeltaPosition.Y):x8}/{WarpBits(result.Step.DeltaPosition.Z):x8}");
            Assert.That(result.Step.DeltaPosition.IsFinite, Is.True);
            Assert.AreEqual((byte)1, result.Step.Active);
            Assert.AreEqual(0x3f800000u, WarpBits(result.Step.Alpha));
            Assert.AreEqual(Quaternion.Identity, result.Step.NewRotation);
            var appliedSquared = TinyWarpAppliedSquared(root, result.Step.DeltaPosition);
            Assert.That(appliedSquared > System.Numerics.BigInteger.Zero, Is.True);
            Assert.That(appliedSquared <= capSquared, Is.True, "The exact stored change exceeds the strict positive cap.");
            AssertWarpBits(result.Step.DeltaPosition, WarpSignedBits(ex, negative),
                WarpSignedBits(ey, negative), WarpSignedBits(ez, negative), "native stored");
        }

        [TestCase(3)]
        [TestCase(19)]
        public void BurstStrictTinyCohortRowsPreserveClearIntervalDecisions(int ordinal)
        {
            if (ordinal != 3 && ordinal != 19)
                throw new ArgumentOutOfRangeException(nameof(ordinal));
            var outside = ordinal == 19;
            var data = new StrictTinyWarpInput
            {
                Position = outside
                    ? new Float3(WarpValue(0x418534fcu), WarpValue(0x3edbf6ebu), WarpValue(0x41416b50u))
                    : new Float3(WarpValue(0xc0564b50u), WarpValue(0x3fb88ffbu), WarpValue(0x418374d4u)),
                Root = outside
                    ? new Float3(WarpValue(0xbc413864u), WarpValue(0x3c11c75au), WarpValue(0x3bbfda90u))
                    : new Float3(WarpValue(0xb9fd9180u), WarpValue(0x3be4729cu), WarpValue(0x3d256dc1u)),
                Target = outside
                    ? new Float3(WarpValue(0x4193a865u), WarpValue(0x3f057a73u), WarpValue(0x416d9d79u))
                    : new Float3(WarpValue(0xbfadb68au), WarpValue(0x40198ec4u), WarpValue(0x4191c431u)),
                PreviousPhase = WarpValue(outside ? 0x3ed71104u : 0x3eaa0be4u),
                NextPhase = WarpValue(outside ? 0x3ee14e75u : 0x3eb44955u),
                StartPhase = WarpValue(0x3dcccccdu),
                EndPhase = WarpValue(0x3f666666u),
                Cap = WarpValue(0x3089705fu),
                PreserveVertical = 1
            };
            using var input = new NativeArray<StrictTinyWarpInput>(new[] { data }, Allocator.TempJob);
            using var output = new NativeArray<StrictTinyWarpResult>(1, Allocator.TempJob);
            new StrictTinyWarpJob { Input = input, Result = output }.Schedule().Complete();
            var result = output[0];

            Assert.AreEqual(1, result.Native, "This test must run the strict Burst job.");
            AssertWarpBits(result.Input.Position, WarpBits(data.Position.X), WarpBits(data.Position.Y),
                WarpBits(data.Position.Z), "native position");
            AssertWarpBits(result.Input.Root, WarpBits(data.Root.X), WarpBits(data.Root.Y),
                WarpBits(data.Root.Z), "native root");
            AssertWarpBits(result.Input.Target, WarpBits(data.Target.X), WarpBits(data.Target.Y),
                WarpBits(data.Target.Z), "native target");
            Assert.AreEqual(WarpBits(data.PreviousPhase), WarpBits(result.Input.PreviousPhase));
            Assert.AreEqual(WarpBits(data.NextPhase), WarpBits(result.Input.NextPhase));
            Assert.AreEqual(WarpBits(data.StartPhase), WarpBits(result.Input.StartPhase));
            Assert.AreEqual(WarpBits(data.EndPhase), WarpBits(result.Input.EndPhase));
            Assert.AreEqual(WarpBits(data.Cap), WarpBits(result.Input.Cap));
            Assert.AreEqual((byte)1, result.Input.PreserveVertical);
            Assert.AreEqual(outside ? 0x3eb4458bu : 0x3e509976u, WarpBits(result.PreviousAlpha));
            Assert.AreEqual(outside ? 0x3ec6e16bu : 0x3e710265u, WarpBits(result.NextAlpha));
            Assert.AreEqual(outside ? 0x3d65c5b9u : 0x3d22cdf9u, WarpBits(result.Fraction));
            AssertWarpBits(result.Correction, outside ? 0x3dd0e13cu : 0x3da220f4u, 0u,
                outside ? 0x3e1e55edu : 0x3d8e521fu, "native correction");
            Assert.AreEqual(outside ? 0x3d0c89e0u : 0x3c35cceeu, WarpBits(result.LengthSquared));
            Assert.That(Scalar.IsFinite(result.LengthSquared)
                && result.LengthSquared > Scalar.MagnitudeEpsilon * Scalar.MagnitudeEpsilon, Is.True);
            Assert.That(data.Cap > 0f && data.Cap < Scalar.MagnitudeEpsilon, Is.True);
            AssertWarpBits(result.OldCorrection, outside ? 0x30175a26u : 0x304e93bfu, 0u,
                outside ? 0x306574ecu : 0x303556b8u, "native legacy correction");
            AssertWarpBits(result.Old, outside ? 0xbc413863u : 0xb9fd9166u,
                WarpBits(data.Root.Y), outside ? 0x3bbfda92u : 0x3d256dc1u, "native old");
            Assert.AreEqual(outside ? 0x3c40000000000000L : 0x3c25200000000000L,
                BitConverter.DoubleToInt64Bits(result.RoundedSquared));
            Assert.AreEqual(0x3c32725dc050d040L, BitConverter.DoubleToInt64Bits(result.Bound));
            Assert.AreEqual(0d, result.TailX);
            Assert.AreEqual(0d, result.TailY);
            Assert.AreEqual(outside ? 0x2158da24u : 0xa0fc4bb8u, WarpBits(result.Gap32));
            Assert.AreEqual(0x181392eeu, WarpBits(result.Margin32));
            Assert.That(result.Margin32 > 0f && Math.Abs(result.Gap32) > result.Margin32, Is.True);
            Assert.AreEqual(outside, result.Gap32 > 0f);

            var capUnits = TinyWarpUnits(data.Cap);
            var capSquared = capUnits * capUnits;
            var oldSquared = TinyWarpAppliedSquared(data.Root, result.Old);
            Assert.That(oldSquared > System.Numerics.BigInteger.Zero, Is.True);
            Assert.AreEqual(outside, oldSquared > capSquared);

            TestContext.WriteLine($"Strict tiny cohort ordinal={ordinal}, native={result.Native}, gap32={WarpBits(result.Gap32):x8}, margin32={WarpBits(result.Margin32):x8}, old={WarpBits(result.Old.X):x8}/{WarpBits(result.Old.Y):x8}/{WarpBits(result.Old.Z):x8}, stored={WarpBits(result.Step.DeltaPosition.X):x8}/{WarpBits(result.Step.DeltaPosition.Y):x8}/{WarpBits(result.Step.DeltaPosition.Z):x8}");
            Assert.That(result.Step.DeltaPosition.IsFinite, Is.True);
            Assert.AreEqual((byte)1, result.Step.Active);
            Assert.AreEqual(WarpBits(result.NextAlpha), WarpBits(result.Step.Alpha));
            Assert.AreEqual(Quaternion.Identity, result.Step.NewRotation);
            var appliedSquared = TinyWarpAppliedSquared(data.Root, result.Step.DeltaPosition);
            Assert.That(appliedSquared > System.Numerics.BigInteger.Zero, Is.True);
            Assert.That(appliedSquared <= capSquared, Is.True, "The exact stored change exceeds the strict positive cap.");
            AssertWarpBits(result.Step.DeltaPosition, outside ? 0xbc413864u : 0xb9fd9166u,
                WarpBits(data.Root.Y), outside ? 0x3bbfda91u : 0x3d256dc1u, "native stored");
        }

        struct RigEpochResult
        {
            public int Native;
            public AnimationError Original;
            public AnimationError SameEpoch;
            public AnimationError Waiting;
            public AnimationError Replaced;
            public FrameAction Action;
            public uint WaitingEpoch;
            public uint RigEpoch;
            public uint HistoryCount;
            public float OriginalX;
            public float ReplacementX;
        }

        [BurstCompile(CompileSynchronously = true, FloatMode = FloatMode.Strict)]
        struct ReplaceRigEpochJob : IJob
        {
            public NativeArray<RigEpochResult> Result;

            [BurstDiscard]
            static void Managed(ref int native) => native = 0;

            public void Execute()
            {
                var result = new RigEpochResult { Native = 1 };
                Managed(ref result.Native);
                Span<ClipContribution> previous = stackalloc ClipContribution[2];
                Span<ClipContribution> clips = stackalloc ClipContribution[2];
                Span<LayerInput> previousLayers = stackalloc LayerInput[2];
                Span<LayerInput> layers = stackalloc LayerInput[2];
                Span<BoneFrameState> bones = stackalloc BoneFrameState[2];
                Span<BoneFrameState> scratch = stackalloc BoneFrameState[2];
                Span<Pose> destination = stackalloc Pose[2];
                Span<Pose> committed = stackalloc Pose[2];
                Span<Pose> work = stackalloc Pose[2];
                clips[0] = new ClipContribution(new ClipHandle(0, 1), 0, 1);
                clips[1] = new ClipContribution(new ClipHandle(1, 1), 0, 1, 1);
                layers[0] = new LayerInput(0, SA.Animation.ClipMode.Override, 0, 1);
                layers[1] = new LayerInput(1, SA.Animation.ClipMode.Override, 1, 1);
                destination[0] = new Pose { Position = new Float3(2, 0, 0), Rotation = Quaternion.Identity, Scale = Float3.One };
                destination[1] = Pose.Identity;
                var oldFrame = new AnimationFrame(4, 1, 1, .04, .01f);
                var state = default(PoseFrameState);
                result.Original = TimelinePose.Evaluate(oldFrame, clips, layers, true, destination, default, ref state, bones, scratch,
                    previous, previousLayers, committed, work, out _);

                var incomingClips = clips.Slice(0, 1);
                incomingClips[0] = new ClipContribution(new ClipHandle(2, 1), 0, 1);
                var incomingLayers = layers.Slice(0, 1);
                var sameEpoch = new AnimationFrame(5, 1, 2, .05, .01f);
                result.SameEpoch = TimelinePose.Evaluate(sameEpoch, incomingClips, incomingLayers, true, destination, default,
                    ref state, bones, scratch, previous.Slice(0, 1), previousLayers.Slice(0, 1), committed, work, out _);

                var replacement = new AnimationFrame(0, 2, 1, 0, .01f);
                var newBones = bones.Slice(0, 1);
                var newScratch = scratch.Slice(0, 1);
                var newPrevious = previous.Slice(0, 1);
                var newPreviousLayers = previousLayers.Slice(0, 1);
                var newCommitted = committed.Slice(0, 1);
                var newWork = work.Slice(0, 1);
                result.Waiting = TimelinePose.Evaluate(replacement, incomingClips, incomingLayers, false, default, default, ref state,
                    newBones, newScratch, newPrevious, newPreviousLayers, newCommitted, newWork, out _);
                result.WaitingEpoch = state.LastFrame.RigEpoch;
                result.OriginalX = newCommitted[0].Position.X;

                var newDestination = destination.Slice(0, 1);
                newDestination[0] = new Pose { Position = new Float3(9, 0, 0), Rotation = Quaternion.Identity, Scale = Float3.One };
                result.Replaced = TimelinePose.Evaluate(replacement, incomingClips, incomingLayers, true, newDestination, default, ref state,
                    newBones, newScratch, newPrevious, newPreviousLayers, newCommitted, newWork, out result.Action);
                result.RigEpoch = state.LastFrame.RigEpoch;
                result.ReplacementX = newCommitted[0].Position.X;
                result.HistoryCount = newBones[0].History.Count;
                Result[0] = result;
            }
        }

        [Test]
        public void BurstTimelinePoseReplacesLargerHistoryOnANewRigEpoch()
        {
            using var result = new NativeArray<RigEpochResult>(1, Allocator.TempJob);
            new ReplaceRigEpochJob { Result = result }.Schedule().Complete();
            var actual = result[0];
            Assert.AreEqual(1, actual.Native);
            Assert.AreEqual(AnimationError.None, actual.Original);
            Assert.AreEqual(AnimationError.InvalidFrame, actual.SameEpoch);
            Assert.AreEqual(AnimationError.NeedsData, actual.Waiting);
            Assert.AreEqual(1u, actual.WaitingEpoch);
            Assert.AreEqual(2f, actual.OriginalX);
            Assert.AreEqual(AnimationError.None, actual.Replaced);
            Assert.AreEqual(FrameAction.Initialized, actual.Action);
            Assert.AreEqual(2u, actual.RigEpoch);
            Assert.AreEqual(9f, actual.ReplacementX);
            Assert.AreEqual(1u, actual.HistoryCount);
        }

        [Test]
        public void WorkerPosesMatchTheCurrentMainThreadLawsBitForBit()
        {
            using (var stage = Scene())
            {
                var manager = stage.World.EntityManager;
                var references = stage.Rigs.Select(rig => new MainThreadReference(manager, rig)).ToArray();
                var clocks = new SharedClock[references.Length];
                for (var step = 0; step < Steps; step++)
                {
                    Act(stage, step);
                    for (var i = 0; i < references.Length; i++)
                        clocks[i] = references[i].Step(manager, stage.Rigs[i], Seconds(step));
                    stage.Step(Seconds(step));
                    for (var i = 0; i < references.Length; i++)
                    {
                        var rig = stage.Rigs[i];
                        var actual = manager.GetComponentData<SharedClock>(rig);
                        Assert.AreEqual(clocks[i].Tick, actual.Tick);
                        Assert.AreEqual(clocks[i].Continuity, actual.Continuity);
                        Assert.AreEqual(BitConverter.DoubleToInt64Bits(clocks[i].Seconds), BitConverter.DoubleToInt64Bits(actual.Seconds));
                        var poses = manager.GetBuffer<SharedCommittedPose>(rig, true).Reinterpret<Pose>().AsNativeArray().AsReadOnlySpan();
                        Assert.IsTrue(System.Runtime.InteropServices.MemoryMarshal.AsBytes(poses).SequenceEqual(
                            System.Runtime.InteropServices.MemoryMarshal.AsBytes((ReadOnlySpan<Pose>)references[i].Poses)),
                            "step " + step + ", rig " + i);
                    }
                }
            }
        }

        static float[] PlayLoopOverrides(bool encodedLoop, bool burstEnabled)
        {
            const int frames = 33;
            const double duration = 1.0;
            using var stage = new Stage { World = new World("SA.SharedFamilyJob.LoopOverrides") };
            var reference = SharedFamilyBake.CanonicalReferencePoses();
            var motion = Motion(reference, frames, 0.4f, 0.0);
            motion[(frames - 1) * Canonical + 1].Position += new Float3(0f, 0.25f, 0f);
            Assert.IsTrue(SharedFamilyBake.EncodeCanonicalSamples(motion, frames, duration, false, out var nonLooping, out var error), error);
            var encoded = nonLooping;
            if (encodedLoop)
                Assert.IsTrue(SharedFamilyBake.EncodeCanonicalSamples(motion, frames, duration, true, out encoded, out error), error);

            var parents = SmallParents();
            var table = SmallTable(stage, reference);
            Entity AddRig(byte[] bytes, bool loop, float sample)
            {
                var clip = SharedFamilyBake.MakeClipBlob(bytes, duration, frames, loop);
                stage.Clips.Add(clip);
                return Rig(stage, parents, table, new[] { clip }, new[] { 1f }, sample);
            }

            var looping = AddRig(encoded, true, 0.25f);
            var clamped = AddRig(encoded, false, 0.25f);
            var end = AddRig(nonLooping, false, 1f);
            stage.System = stage.World.GetOrCreateSystemManaged<SharedFamilySystem>();
            var manager = stage.World.EntityManager;
            float3 Hips(Entity rig) => manager.GetComponentData<LocalTransform>(manager.GetBuffer<BoneEntity>(rig, true)[1].Value).Position;

            var trace = new List<float>();
            stage.Step(0f);
            var quarter = Hips(looping);
            var last = Hips(end);
            Assert.AreNotEqual(quarter, last);
            Record(stage, trace);
            for (var i = 0; i < 16; i++)
                stage.Step(1f / 16f);
            Assert.AreEqual(0.25, manager.GetBuffer<SharedContribution>(looping, true)[0].Sample);
            Assert.AreEqual(duration, manager.GetBuffer<SharedContribution>(clamped, true)[0].Sample);
            Assert.AreEqual(quarter, Hips(looping));
            Assert.AreEqual(last, Hips(clamped));
            Assert.AreEqual((encodedLoop ? 2 : 1, 1), stage.System.CachedLayouts);
            foreach (var rig in stage.Rigs)
                Assert.AreEqual(burstEnabled ? 1 : 0, manager.GetComponentData<SharedPoseState>(rig).Native);
            Record(stage, trace);
            return trace.ToArray();
        }

        static void AssertBurstAndManagedBits(Func<bool, float[]> play)
        {
            var options = BurstCompiler.Options;
            var enabled = options.EnableBurstCompilation;
            try
            {
                options.EnableBurstCompilation = false;
                var managed = play(false);
                options.EnableBurstCompilation = true;
                var burst = play(true);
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
        public void BurstAndManagedEvaluationProduceIdenticalBits() => AssertBurstAndManagedBits(_ => Play());

        [TestCase(false)]
        [TestCase(true)]
        public void BurstAndManagedHonorLoopOverridesForTheSameEncodedClip(bool encodedLoop) =>
            AssertBurstAndManagedBits(burstEnabled => PlayLoopOverrides(encodedLoop, burstEnabled));

        [Test]
        [Explicit(TraceFixtures.RecordReason)]
        public void RecordTheTraceFromTheCurrentSystem()
        {
            TraceFixtures.Record(TraceName, Play());
        }

        [Test]
        public void TheSystemReproducesTheTraceRecordedFromTheMainThreadSystem()
        {
            var expected = TraceFixtures.Load(TraceName);
            var actual = Play();
            Assert.AreEqual(expected.Length, actual.Length, "trace length");
            var worst = 0f;
            var worstIndex = -1;
            var exact = 0;
            for (var i = 0; i < expected.Length; i++)
            {
                var gap = Math.Abs(expected[i] - actual[i]);
                if (gap == 0f)
                    exact++;
                if (gap > worst)
                {
                    worst = gap;
                    worstIndex = i;
                }
            }
            TestContext.WriteLine("TraceGap values " + expected.Length + " exact " + exact + " worst " + worst.ToString("R", CultureInfo.InvariantCulture) + " at " + worstIndex);
            Assert.LessOrEqual(worst, 2e-5f, "value " + worstIndex + " of " + expected.Length + " differs from the recorded trace");
        }

        [Test]
        public void ManyRigsWithTheSameInputsEndOnTheSamePose()
        {
            const int count = 300;
            using (var stage = new Stage { World = new World("SA.SharedFamilyJob.Many") })
            {
                var reference = SharedFamilyBake.CanonicalReferencePoses();
                var parents = SharedFamilyBake.CanonicalParentsArray();
                var first = Clip(stage, reference, 33, 1.0, 0.4f, 0.0);
                var second = Clip(stage, reference, 41, 2.0, -0.3f, 0.7);
                var table = FullTable(stage, reference, parents);
                for (var i = 0; i < count; i++)
                    Rig(stage, parents, table, new[] { first, second }, new[] { 1f, 0f }, 0f);
                stage.System = stage.World.GetOrCreateSystemManaged<SharedFamilySystem>();
                var manager = stage.World.EntityManager;
                for (var step = 0; step < 24; step++)
                {
                    if (step == 12)
                        foreach (var rig in stage.Rigs)
                        {
                            var contributions = manager.GetBuffer<SharedContribution>(rig);
                            SharedFamilyControl.PlaySingle(ref contributions, 1);
                        }
                    stage.Step(step == 0 ? 0f : 1f / 60f);
                }
                var expected = manager.GetBuffer<BoneEntity>(stage.Rigs[0]).ToNativeArray(Allocator.Temp);
                for (var i = 1; i < count; i++)
                {
                    Assert.IsFalse(stage.System.UsesSerialBoneWrites(stage.Rigs[i]));
                    var bones = manager.GetBuffer<BoneEntity>(stage.Rigs[i]).ToNativeArray(Allocator.Temp);
                    for (var b = 0; b < bones.Length; b++)
                    {
                        var a = manager.GetComponentData<LocalTransform>(expected[b].Value);
                        var c = manager.GetComponentData<LocalTransform>(bones[b].Value);
                        Assert.IsTrue(a.Position.Equals(c.Position) && a.Rotation.value.Equals(c.Rotation.value) && a.Scale == c.Scale, "rig " + i + " bone " + b + " differs from rig 0");
                    }
                    bones.Dispose();
                }
                expected.Dispose();
            }
        }

        [Test]
        public void TheRigJobRunsAsBurstCode()
        {
            using (var stage = Scene())
            {
                stage.Step(0f);
                stage.Step(1f / 60f);
                foreach (var rig in stage.Rigs)
                    Assert.AreEqual(1, stage.World.EntityManager.GetComponentData<SharedPoseState>(rig).Native, "the rig job fell back to managed code");
            }
        }

        [Test]
        public void AClipAddedToARunningRigPlaysOnTheNextUpdate()
        {
            using (var stage = Scene())
            {
                var manager = stage.World.EntityManager;
                var rig = stage.Rigs[1];
                for (var step = 0; step < 6; step++)
                    stage.Step(step == 0 ? 0f : 1f / 60f);
                var before = manager.GetComponentData<LocalTransform>(manager.GetBuffer<BoneEntity>(rig)[2].Value).Rotation;
                var added = Clip(stage, SharedFamilyBake.CanonicalReferencePoses(), 25, 1.5, 0.9f, 2.4);
                var clips = manager.GetBuffer<SharedClipAsset>(rig);
                var index = clips.Length;
                clips.Add(new SharedClipAsset { Value = added });
                var contributions = manager.GetBuffer<SharedContribution>(rig);
                contributions.Add(new SharedContribution { Clip = index, Weight = 1f, Layer = 0, Mask = ushort.MaxValue, Speed = 1f, Offset = 0f, Sample = 0.0 });
                SharedFamilyControl.PlaySingle(ref contributions, index);
                for (var step = 0; step < 30; step++)
                    stage.Step(1f / 60f);
                Assert.AreEqual(1, manager.GetComponentData<SharedPoseState>(rig).Active);
                var layouts = manager.GetBuffer<SharedClipLayoutRef>(rig);
                Assert.AreEqual(index + 1, layouts.Length);
                Assert.IsTrue(layouts[index].Value.IsCreated, "the added clip was not resolved");
                Assert.Greater(manager.GetBuffer<SharedContribution>(rig)[index].Sample, 0.4);
                var after = manager.GetComponentData<LocalTransform>(manager.GetBuffer<BoneEntity>(rig)[2].Value).Rotation;
                var turned = math.degrees(2f * math.acos(math.min(1f, math.abs(math.dot(before.value, after.value)))));
                Assert.Greater(turned, 1f, "the added clip did not move the spine");
            }
        }

        [Test]
        public void AReenabledRigResolvesTheClipReplacedWhileDisabled()
        {
            using var stage = Scene();
            var manager = stage.World.EntityManager;
            var rig = stage.Rigs[0];
            stage.Step(0f);
            var previous = manager.GetBuffer<SharedClipLayoutRef>(rig, true)[0].Value;
            manager.SetEnabled(rig, false);
            var replacement = Clip(stage, SharedFamilyBake.CanonicalReferencePoses(), 25, 1.5, 0.9f, 2.4);
            var clips = manager.GetBuffer<SharedClipAsset>(rig);
            clips[0] = new SharedClipAsset { Value = replacement };
            for (var i = 0; i < 3; i++)
                stage.Step(1f / 60f);
            Assert.AreEqual(previous, manager.GetBuffer<SharedClipLayoutRef>(rig, true)[0].Value);
            manager.SetEnabled(rig, true);
            stage.Step(1f / 60f);
            var current = manager.GetBuffer<SharedClipLayoutRef>(rig, true)[0].Value;
            Assert.AreNotEqual(previous, current);
            Assert.AreEqual(1.5, current.Value.Duration);
        }

        [Test]
        public void BorrowersAndOwnersOfSharedBonesUseSerialEvaluation()
        {
            using var stage = Scene();
            var manager = stage.World.EntityManager;
            var owner = stage.Rigs[0];
            var independent = stage.Rigs[1];
            var borrower = stage.Rigs[2];
            stage.Step(0f);
            var owned = manager.GetBuffer<BoneEntity>(owner, true)[2];
            var original = manager.GetBuffer<BoneEntity>(borrower, true)[2];
            var borrowerBones = manager.GetBuffer<BoneEntity>(borrower);
            borrowerBones[2] = owned;
            var detached = manager.Instantiate(owner);
            manager.GetBuffer<LinkedEntityGroup>(detached).ResizeUninitialized(1);
            stage.Step(1f / 60f);
            Assert.IsTrue(stage.System.UsesSerialBoneWrites(owner));
            Assert.IsTrue(stage.System.UsesSerialBoneWrites(borrower));
            Assert.IsTrue(stage.System.UsesSerialBoneWrites(detached));
            Assert.IsFalse(stage.System.UsesSerialBoneWrites(independent));
            var pose = manager.GetComponentData<LocalTransform>(owned.Value);
            var ownerPose = manager.GetBuffer<SharedCommittedPose>(owner, true)[2].Value;
            var borrowerPose = manager.GetBuffer<SharedCommittedPose>(borrower, true)[2].Value;
            Assert.AreNotEqual(ownerPose.Rotation, borrowerPose.Rotation);
            Assert.IsTrue(pose.Rotation.value.Equals(new float4(ownerPose.Rotation.X, ownerPose.Rotation.Y, ownerPose.Rotation.Z, ownerPose.Rotation.W))
                || pose.Rotation.value.Equals(new float4(borrowerPose.Rotation.X, borrowerPose.Rotation.Y, borrowerPose.Rotation.Z, borrowerPose.Rotation.W)));
            borrowerBones = manager.GetBuffer<BoneEntity>(borrower);
            borrowerBones[2] = original;
            stage.Step(1f / 60f);
            Assert.IsFalse(stage.System.UsesSerialBoneWrites(owner));
            Assert.IsFalse(stage.System.UsesSerialBoneWrites(borrower));
            Assert.IsTrue(stage.System.UsesSerialBoneWrites(detached));
        }

        [Test]
        public void AValidReplacementCanReuseTheArtifactIdOfARejectedClip()
        {
            using var stage = Scene();
            var manager = stage.World.EntityManager;
            var rig = stage.Rigs[0];
            var valid = Clip(stage, SharedFamilyBake.CanonicalReferencePoses(), 25, 1.5, 0.9f, 2.4);
            using var builder = new BlobBuilder(Allocator.Temp);
            ref var invalid = ref builder.ConstructRoot<SharedClipData>();
            invalid.Artifact = valid.Value.Artifact;
            invalid.Family = valid.Value.Family;
            invalid.BoneCount = Canonical;
            builder.Allocate(ref invalid.Bytes, 1)[0] = 0;
            var rejected = builder.CreateBlobAssetReference<SharedClipData>(Allocator.Persistent);
            stage.Clips.Add(rejected);
            var clips = manager.GetBuffer<SharedClipAsset>(rig);
            clips[0] = new SharedClipAsset { Value = rejected };
            stage.Step(0f);
            Assert.IsFalse(manager.GetBuffer<SharedClipLayoutRef>(rig, true)[0].Value.IsCreated);
            Assert.AreEqual(0, manager.GetComponentData<SharedPoseState>(rig).Frame.Initialized);
            clips = manager.GetBuffer<SharedClipAsset>(rig);
            clips[0] = new SharedClipAsset { Value = valid };
            stage.Step(1f / 60f);
            Assert.IsTrue(manager.GetBuffer<SharedClipLayoutRef>(rig, true)[0].Value.IsCreated);
            Assert.AreEqual(1, manager.GetComponentData<SharedPoseState>(rig).Frame.Initialized);
        }

        [Test]
        public void LayoutsOutliveIndividualConsumersAndAreReleasedAfterTheLastOne()
        {
            using var stage = Scene();
            var manager = stage.World.EntityManager;
            stage.Step(0f);
            var shared = manager.GetBuffer<SharedClipLayoutRef>(stage.Rigs[0], true)[0].Value;
            Assert.AreEqual(shared, manager.GetBuffer<SharedClipLayoutRef>(stage.Rigs[2], true)[0].Value);
            Assert.AreEqual((3, 2), stage.System.CachedLayouts);
            manager.DestroyEntity(stage.Rigs[0]);
            stage.Step(1f / 60f);
            Assert.AreEqual((3, 2), stage.System.CachedLayouts);
            Assert.AreEqual(shared, manager.GetBuffer<SharedClipLayoutRef>(stage.Rigs[2], true)[0].Value);
            manager.DestroyEntity(stage.Rigs[2]);
            stage.Step(1f / 60f);
            Assert.AreEqual((2, 1), stage.System.CachedLayouts);
            manager.DestroyEntity(stage.Rigs[1]);
            stage.Step(1f / 60f);
            Assert.AreEqual((0, 0), stage.System.CachedLayouts);
        }

        [TestCase(false)]
        [TestCase(true)]
        public void ADetachedRetargetStopsLayoutReadersUntilItIsRestored(bool culled)
        {
            using var stage = Scene();
            var manager = stage.World.EntityManager;
            var rig = stage.Rigs[2];
            stage.Step(0f);
            var retarget = manager.GetComponentData<SharedRetarget>(rig);
            Assert.AreEqual((3, 2), stage.System.CachedLayouts);
            SharedFamilyControl.SetCulled(manager, rig, culled);
            stage.Step(1f / 60f);
            var clock = manager.GetComponentData<SharedClock>(rig);
            manager.RemoveComponent<SharedRetarget>(rig);
            var state = manager.GetComponentData<SharedPoseState>(rig);
            state.BoneCount = 0;
            manager.SetComponentData(rig, state);

            stage.Step(1f / 60f);
            Assert.AreEqual(clock.Seconds, manager.GetComponentData<SharedClock>(rig).Seconds);
            Assert.AreEqual(0, manager.GetComponentData<SharedPoseState>(rig).BoneCount);
            Assert.AreEqual((2, 2), stage.System.CachedLayouts);
            manager.DestroyEntity(stage.Rigs[0]);
            stage.Step(1f / 60f);
            Assert.AreEqual((2, 1), stage.System.CachedLayouts);
            Assert.AreEqual(clock.Seconds, manager.GetComponentData<SharedClock>(rig).Seconds);

            manager.AddComponentData(rig, retarget);
            SharedFamilyControl.SetCulled(manager, rig, false);
            stage.Step(1f / 60f);
            Assert.AreEqual((3, 2), stage.System.CachedLayouts);
            Assert.Greater(manager.GetComponentData<SharedClock>(rig).Seconds, clock.Seconds);
            Assert.AreEqual(7, manager.GetComponentData<SharedPoseState>(rig).BoneCount);
        }

        [Test]
        [Explicit("Prints the cost of SharedFamilySystem for 1000 rigs of 56 bones")]
        public void CostOfTheSharedFamilySystemPerRig()
        {
            const int count = 1000;
            const int warm = 30;
            const int measured = 120;
            using (var stage = new Stage { World = new World("SA.SharedFamilyJob.Cost") })
            {
                var reference = SharedFamilyBake.CanonicalReferencePoses();
                var parents = SharedFamilyBake.CanonicalParentsArray();
                var first = Clip(stage, reference, 33, 1.0, 0.4f, 0.0);
                var second = Clip(stage, reference, 41, 2.0, -0.3f, 0.7);
                var table = FullTable(stage, reference, parents);
                for (var i = 0; i < count; i++)
                    Rig(stage, parents, table, new[] { first, second }, new[] { 1f, 0f }, i * 0.001f);
                stage.System = stage.World.GetOrCreateSystemManaged<SharedFamilySystem>();
                for (var step = 0; step < warm; step++)
                    stage.Step(1f / 60f);
                var samples = new double[measured];
                var watch = new Stopwatch();
                for (var step = 0; step < measured; step++)
                {
                    watch.Restart();
                    stage.Step(1f / 60f);
                    watch.Stop();
                    samples[step] = watch.Elapsed.TotalMilliseconds;
                }
                Array.Sort(samples);
                var total = 0.0;
                foreach (var sample in samples)
                    total += sample;
                var mean = total / measured;
                var median = samples[measured / 2];
                var report = "{\n  \"Rigs\": " + count + ",\n  \"Bones\": " + Canonical
                    + ",\n  \"MeanMsPerFrame\": " + mean.ToString("F4", CultureInfo.InvariantCulture)
                    + ",\n  \"MedianMsPerFrame\": " + median.ToString("F4", CultureInfo.InvariantCulture)
                    + ",\n  \"P95MsPerFrame\": " + samples[(int)(measured * 0.95)].ToString("F4", CultureInfo.InvariantCulture)
                    + ",\n  \"MedianMicrosecondsPerRig\": " + (median * 1000.0 / count).ToString("F3", CultureInfo.InvariantCulture)
                    + ",\n  \"Workers\": " + Unity.Jobs.LowLevel.Unsafe.JobsUtility.JobWorkerCount
                    + ",\n  \"Cpu\": \"" + UnityEngine.SystemInfo.processorType + "\"\n}\n";
                TestContext.WriteLine(report);
                Assert.Greater(median, 0.0);
            }
        }
    }
}
