using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using NUnit.Framework;
using SA.Animation;
using SA.IK;
using SA.Motion.Numerics;
using SA.Reactions;
using Unity.Burst;
using Unity.Collections;
using Unity.Collections.LowLevel.Unsafe;
using Unity.Core;
using Unity.Entities;
using Unity.Jobs;
using Unity.Mathematics;
using Unity.Transforms;
using UnityEngine;
using UnityEngine.TestTools;
using Hash128 = Unity.Entities.Hash128;
using Playback = global::SA.Playback;

namespace SA.Layers.Tests
{
    public sealed class LayersIntegrationTests
    {
        static SystemHandle CreateWarpSystem(World world)
        {
            var scheduler = UnityEditor.TypeCache.GetTypesDerivedFrom<ISystem>()
                .Single(type => type.FullName == "SA.Layers.MotionWarpSystem");
            return world.CreateSystem(scheduler);
        }

        public static void BuildSharedRigAndClips(
            int boneCount,
            int clipCount,
            int maskCount,
            out BlobAssetReference<RigBlob> skeleton,
            out ClipAsset[] clips,
            out MaskAsset[] masks,
            out BlobAssetReference<SkinBlob> skin)
        {
            using (var builder = new BlobBuilder(Allocator.Temp))
            {
                ref var rig = ref builder.ConstructRoot<RigBlob>();
                rig.Id = new Hash128(901u, (uint)boneCount, 1u, 1u);
                var bones = builder.Allocate(ref rig.Bones, boneCount);
                for (var b = 0; b < boneCount; b++)
                {
                    bones[b] = new Bone
                    {
                        Parent = b - 1,
                        Rest = new BonePose
                        {
                            Position = new float3(0f, b == 0 ? 0.96f : 0.1f, 0f),
                            Rotation = quaternion.identity,
                            Scale = new float3(1f)
                        },
                        NameHash = (uint)(100 + b)
                    };
                }
                skeleton = builder.CreateBlobAssetReference<RigBlob>(Allocator.Persistent);
            }

            const int frames = 4;
            clips = new ClipAsset[clipCount];
            for (var c = 0; c < clipCount; c++)
            {
                using var cb = new BlobBuilder(Allocator.Temp);
                ref var clip = ref cb.ConstructRoot<Clip>();
                clip.Id = new Hash128(902u, (uint)c, (uint)boneCount, 1u);
                clip.RigId = skeleton.Value.Id;
                clip.NameHash = (uint)(500 + c);
                clip.Duration = 1f;
                clip.FrameCount = frames;
                var samples = cb.Allocate(ref clip.Samples, frames * boneCount);
                for (var f = 0; f < frames; f++)
                {
                    for (var b = 0; b < boneCount; b++)
                    {
                        samples[f * boneCount + b] = new BonePose
                        {
                            Position = new float3(0f, b == 0 ? 0.96f + 0.01f * f : 0.1f, 0.02f * f),
                            Rotation = math.normalize(quaternion.EulerXYZ(0.02f * (c + 1), 0.01f * f, 0f)),
                            Scale = new float3(1f)
                        };
                    }
                }
                var reference = cb.Allocate(ref clip.Reference, boneCount);
                for (var b = 0; b < boneCount; b++)
                    reference[b] = samples[b];
                clips[c] = new ClipAsset { Value = cb.CreateBlobAssetReference<Clip>(Allocator.Persistent), NameHash = clip.NameHash };
            }

            masks = new MaskAsset[maskCount];
            string[] canonicalMaskNames = { "FullBody", "UpperBody", "ArmsOnly", "HeadFace", "SpineAndUp" };
            for (var m = 0; m < maskCount; m++)
            {
                using var mb = new BlobBuilder(Allocator.Temp);
                ref var mask = ref mb.ConstructRoot<BoneMask>();
                mask.Id = new Hash128(903u, (uint)m, (uint)boneCount, 1u);
                mask.RigId = skeleton.Value.Id;
                var maskName = m < canonicalMaskNames.Length ? canonicalMaskNames[m] : $"Mask_{m}";
                mask.NameHash = Names.Hash(new FixedString64Bytes(maskName));
                var w = mb.Allocate(ref mask.Weights, boneCount);
                for (var b = 0; b < boneCount; b++)
                    w[b] = m == 0 || b >= 4 ? 1f : 0f;
                masks[m] = new MaskAsset { Value = mb.CreateBlobAssetReference<BoneMask>(Allocator.Persistent) };
            }

            using (var sb = new BlobBuilder(Allocator.Temp))
            {
                ref var s = ref sb.ConstructRoot<SkinBlob>();
                s.Id = new Hash128(904u, (uint)boneCount, 1u, 1u);
                s.MeshFromRig = PoseAlgebra.Affine(new BonePose { Rotation = quaternion.identity, Scale = new float3(1f) });
                var skinBones = sb.Allocate(ref s.Bones, boneCount);
                var bindposes = sb.Allocate(ref s.Bindposes, boneCount);
                for (var b = 0; b < boneCount; b++)
                {
                    skinBones[b] = b;
                    bindposes[b] = PoseAlgebra.Affine(new BonePose { Position = new float3(0f, -0.05f * b, 0f), Rotation = quaternion.identity, Scale = new float3(1f) });
                }
                var inf = sb.Allocate(ref s.Influences, 4);
                for (var v = 0; v < 4; v++)
                    inf[v] = new uint4((uint)v, 0u, 65535u, 0u);
                skin = sb.CreateBlobAssetReference<SkinBlob>(Allocator.Persistent);
            }
        }

        public static void DisposeAssets(
            BlobAssetReference<RigBlob> skeleton,
            ClipAsset[] clips,
            MaskAsset[] masks,
            BlobAssetReference<SkinBlob> skin)
        {
            if (skeleton.IsCreated) skeleton.Dispose();
            if (skin.IsCreated) skin.Dispose();
            if (clips != null)
                for (var i = 0; i < clips.Length; i++)
                    if (clips[i].Value.IsCreated)
                        clips[i].Value.Dispose();
            if (masks != null)
                for (var i = 0; i < masks.Length; i++)
                    if (masks[i].Value.IsCreated)
                        masks[i].Value.Dispose();
        }

        [Test]
        public void TrajectorySystemSmoothsVelocityAndPredictsFutureHorizon()
        {
            using var world = new World("SA.Layers.Tests.Trajectory");
            var manager = world.EntityManager;
            var sys = world.CreateSystem<TrajectorySystem>();

            var entity = manager.CreateEntity(typeof(LocalTransform), typeof(MotionBlackboard));
            manager.SetComponentData(entity, LocalTransform.Identity);
            var board = MotionBlackboard.Default;
            board.MoveInput = new float2(1f, 0f);
            board.DesiredSpeed = 4f;
            board.DesiredFacingRadians = math.PI * 0.5f;
            board.HalfLifeSeconds = 0.2f;
            manager.SetComponentData(entity, board);

            const float dt = 1f / 60f;
            for (var i = 0; i < 10; i++)
            {
                world.SetTime(new TimeData((i + 1) * dt, dt));
                sys.Update(world.Unmanaged);
                manager.CompleteAllTrackedJobs();
            }

            var updated = manager.GetComponentData<MotionBlackboard>(entity);
            Assert.That(updated.PlanarVelocity.x, Is.GreaterThan(0.5f));
            Assert.That(math.abs(updated.TurnAngleRadians), Is.GreaterThan(0.01f));
            Assert.That(updated.HorizonNear.TimeOffsetSeconds, Is.EqualTo(0.2f).Within(1e-4f));
            Assert.That(updated.HorizonMid.TimeOffsetSeconds, Is.EqualTo(0.4f).Within(1e-4f));
            Assert.That(updated.HorizonFar.TimeOffsetSeconds, Is.EqualTo(0.6f).Within(1e-4f));
            Assert.That(updated.HorizonFar.LocalPosition.Z + math.abs(updated.HorizonFar.LocalPosition.X), Is.GreaterThan(0.1f));
        }

        [Test]
        public void MotionMatchingSystemSelectsTagFilteredClipFromBlob()
        {
            BuildSharedRigAndClips(4, 3, 1, out var skeleton, out var clips, out var masks, out var skin);
            using var world = new World("SA.Layers.Tests.MotionMatch");
            BlobAssetReference<MotionDatabaseBlob> dbBlob = default;
            try
            {
            using (var builder = new BlobBuilder(Allocator.Temp))
            {
                ref var root = ref builder.ConstructRoot<MotionDatabaseBlob>();
                var features = builder.Allocate(ref root.Features, 4);
                features[0] = new MotionFeatureDescriptor
                {
                    TrajPosNear = new Float2(0f, 0.2f),
                    TrajPosMid = new Float2(0f, 0.4f),
                    TrajPosFar = new Float2(0f, 0.6f),
                    TrajDirFar = new Float2(0f, 1f),
                    PlanarVelocity = new Float2(0f, 0f),
                    Tags = (uint)MotionTagFlags.Grounded,
                    ClipIndex = 0,
                    ClipTimeSeconds = 0f,
                    NormalizedPhase = 0f
                };
                features[1] = new MotionFeatureDescriptor
                {
                    TrajPosNear = new Float2(0f, 0.8f),
                    TrajPosMid = new Float2(0f, 1.6f),
                    TrajPosFar = new Float2(0f, 2.4f),
                    TrajDirFar = new Float2(0f, 1f),
                    PlanarVelocity = new Float2(0f, 4f),
                    Tags = (uint)MotionTagFlags.Grounded,
                    ClipIndex = 1,
                    ClipTimeSeconds = 0.6f,
                    NormalizedPhase = 0.6f
                };
                features[2] = new MotionFeatureDescriptor
                {
                    TrajPosNear = new Float2(0f, 0.8f),
                    TrajPosMid = new Float2(0f, 1.6f),
                    TrajPosFar = new Float2(0f, 2.4f),
                    TrajDirFar = new Float2(0f, 1f),
                    PlanarVelocity = new Float2(0f, 4f),
                    Tags = (uint)(MotionTagFlags.Grounded | MotionTagFlags.Injured),
                    ClipIndex = 2,
                    ClipTimeSeconds = 0.1f,
                    NormalizedPhase = 0.1f
                };
                features[3] = new MotionFeatureDescriptor
                {
                    TrajPosNear = new Float2(0f, 0.8f),
                    TrajPosMid = new Float2(0f, 1.6f),
                    TrajPosFar = new Float2(0f, 3.8f),
                    TrajDirFar = new Float2(0f, 1f),
                    PlanarVelocity = new Float2(0f, 5f),
                    Tags = (uint)MotionTagFlags.Grounded,
                    ClipIndex = 1,
                    ClipTimeSeconds = 0.75f,
                    NormalizedPhase = 0.75f
                };
                dbBlob = builder.CreateBlobAssetReference<MotionDatabaseBlob>(Allocator.Persistent);
            }

            var manager = world.EntityManager;
            var matchSys = world.CreateSystem<MotionMatchingSystem>();
            var directorSys = world.CreateSystem<LayeredDirectorSystem>();
            var entity = manager.CreateEntity(typeof(Rig), typeof(MotionBlackboard), typeof(MotionDatabaseRef));
            manager.SetComponentData(entity, new Rig { Value = skeleton });
            var board = MotionBlackboard.Default;
            board.PlanarVelocity = new float2(0f, 4f);
            board.HorizonNear = new TrajectoryPoint { LocalPosition = new Float3(0f, 0f, 0.8f) };
            board.HorizonMid = new TrajectoryPoint { LocalPosition = new Float3(0f, 0f, 1.6f) };
            board.HorizonFar = new TrajectoryPoint { LocalPosition = new Float3(0f, 0f, 2.4f) };
            board.RequiredTags = (uint)MotionTagFlags.Grounded;
            board.ForbiddenTags = (uint)MotionTagFlags.Injured;
            manager.SetComponentData(entity, board);
            manager.SetComponentData(entity, new MotionDatabaseRef { Value = dbBlob, Weights = MotionFeatureWeights.Default, QueryIntervalSeconds = 0.05f });
            var clipBuf = manager.AddBuffer<ClipAsset>(entity);
            foreach (var c in clips)
                clipBuf.Add(c);
            manager.AddBuffer<ClipState>(entity);
            manager.AddBuffer<TransitionIntent>(entity);
            manager.AddBuffer<LayerCommand>(entity);

            const float dt = 1f / 60f;
            world.SetTime(new TimeData(dt, dt));
            matchSys.Update(world.Unmanaged);
            directorSys.Update(world.Unmanaged);
            manager.CompleteAllTrackedJobs();

            var commands = manager.GetBuffer<LayerCommand>(entity);
            Assert.That(commands.Length, Is.EqualTo(1));
            Assert.That(commands[0].Slot, Is.EqualTo(AnimationLayerSlot.Locomotion));
            Assert.That(commands[0].Clip.Index, Is.EqualTo((ushort)1));
            var states = manager.GetBuffer<ClipState>(entity);
            Assert.That(states.Length, Is.EqualTo(1));
            Assert.That(states[0].Phase, Is.EqualTo(0.6f).Within(1e-4f));

            var curState = states[0];
            curState.Phase = 0.1f;
            states[0] = curState;

            var board2 = manager.GetComponentData<MotionBlackboard>(entity);
            board2.PlanarVelocity = new float2(0f, 5f);
            board2.HorizonFar = new TrajectoryPoint { LocalPosition = new Float3(0f, 0f, 3.8f) };
            board2.SearchTimer = 0f;
            manager.SetComponentData(entity, board2);

            world.SetTime(new TimeData(dt * 2f, dt));
            matchSys.Update(world.Unmanaged);
            directorSys.Update(world.Unmanaged);
            manager.CompleteAllTrackedJobs();

            states = manager.GetBuffer<ClipState>(entity);
            Assert.That(states.Length, Is.EqualTo(1));
            Assert.That(states[0].Clip.Index, Is.EqualTo((ushort)1));
            Assert.That(states[0].Phase, Is.EqualTo(0.75f).Within(1e-4f));
            Assert.That(manager.GetBuffer<TransitionIntent>(entity).Length, Is.EqualTo(1));
            }
            finally
            {
                if (dbBlob.IsCreated) dbBlob.Dispose();
                DisposeAssets(skeleton, clips, masks, skin);
            }
        }

        [Test]
        public void LayeredDirectorArbitratesEightLayersAndRespectsCulling()
        {
            BuildSharedRigAndClips(8, 8, 5, out var skeleton, out var clips, out var masks, out var skin);
            using var world = new World("SA.Layers.Tests.Director");
            try
            {
                var manager = world.EntityManager;
                var director = world.CreateSystem<LayeredDirectorSystem>();
                var entity = manager.CreateEntity(typeof(Rig), typeof(MotionBlackboard));
                manager.SetComponentData(entity, new Rig { Value = skeleton });
                manager.SetComponentData(entity, MotionBlackboard.Default);
                var clipBuf = manager.AddBuffer<ClipAsset>(entity);
                foreach (var c in clips) clipBuf.Add(c);
                var maskBuf = manager.AddBuffer<MaskAsset>(entity);
                foreach (var m in masks) maskBuf.Add(m);
                manager.AddBuffer<ClipState>(entity);
                var commands = manager.AddBuffer<LayerCommand>(entity);
                for (var s = 0; s < 8; s++)
                {
                    commands.Add(new LayerCommand
                    {
                        Slot = (AnimationLayerSlot)s,
                        Clip = Names.ClipAt(clips, s),
                        MaskMode = LayerArbitration.DefaultMaskMode((AnimationLayerSlot)s),
                        Mode = (global::SA.ClipMode)LayerArbitration.DefaultBlendMode((AnimationLayerSlot)s),
                        Wrap = global::SA.Wrap.Loop,
                        Weight = s == 1 ? 0.2f : 1f,
                        BlendSeconds = 0f,
                        Speed = 1f,
                        Active = 1
                    });
                }

                world.SetTime(new TimeData(0.016f, 1f / 60f));
                director.Update(world.Unmanaged);
                manager.CompleteAllTrackedJobs();

                var states = manager.GetBuffer<ClipState>(entity);
                Assert.That(states.Length, Is.EqualTo(8));
                for (var s = 0; s < 8; s++)
                    Assert.That(Playback.IsPlaying(states, (byte)s, Names.ClipAt(clips, s)), Is.True);

                var board = manager.GetComponentData<MotionBlackboard>(entity);
                board.FullBodyActionWeight = 1f;
                manager.SetComponentData(entity, board);
                director.Update(world.Unmanaged);
                manager.CompleteAllTrackedJobs();
                states = manager.GetBuffer<ClipState>(entity);
                Assert.That(Playback.IsPlaying(states, (byte)AnimationLayerSlot.Locomotion, Names.ClipAt(clips, 0)), Is.False);

                RigControl.SetCulled(manager, entity, true);
                board.FullBodyActionWeight = 0f;
                manager.SetComponentData(entity, board);
                director.Update(world.Unmanaged);
                manager.CompleteAllTrackedJobs();
                states = manager.GetBuffer<ClipState>(entity);
                Assert.That(Playback.IsPlaying(states, (byte)AnimationLayerSlot.Locomotion, Names.ClipAt(clips, 0)), Is.False);

                RigControl.SetCulled(manager, entity, false);
                board.RagdollOverride = 1;
                manager.SetComponentData(entity, board);
                director.Update(world.Unmanaged);
                manager.CompleteAllTrackedJobs();
                states = manager.GetBuffer<ClipState>(entity);
                Assert.That(states.Length, Is.EqualTo(0));
            }
            finally
            {
                DisposeAssets(skeleton, clips, masks, skin);
            }
        }

        [TestCase(false)]
        [TestCase(true)]
        public void MotionWarpNearEndWaitsForAlphaBeforeConverging(bool advanceWithinRoundedAlpha)
        {
            BuildSharedRigAndClips(4, 1, 1, out var skeleton, out var clips, out var masks, out var skin);
            using var world = new World("SA.Layers.Tests.PausedWarp");
            try
            {
                var manager = world.EntityManager;
                var system = CreateWarpSystem(world);
                var clip = Names.ClipAt(clips, 0);
                var actor = manager.CreateEntity(typeof(LocalTransform), typeof(MotionWarpTarget));
                var original = LocalTransform.FromPosition(new float3(-1f, 0.5f, 1f));
                var destination = new float3(2f, 1f, 3f);
                var rotation = quaternion.RotateY(math.PI * 0.5f);
                manager.SetComponentData(actor, original);
                manager.SetComponentData(actor, new MotionWarpTarget
                {
                    TargetPosition = destination,
                    TargetRotation = rotation,
                    WatchLayer = 1,
                    WatchClip = clip,
                    StartPhase = 0f,
                    EndPhase = 1f,
                    WarpTranslation = 1,
                    WarpRotation = 1
                });
                var states = manager.AddBuffer<ClipState>(actor);
                const float nearEnd = .997f;
                states.Add(new ClipState
                {
                    Clip = clip, Layer = 1, Wrap = global::SA.Wrap.Clamp, Phase = nearEnd, Weight = 1f, Fade = 1f
                });

                void Step(int tick)
                {
                    world.SetTime(new TimeData(tick / 60d, 1f / 60f));
                    system.Update(world.Unmanaged);
                    manager.CompleteAllTrackedJobs();
                }

                void SetPhase(float phase)
                {
                    var current = manager.GetBuffer<ClipState>(actor);
                    var slot = current[0];
                    slot.Phase = phase;
                    current[0] = slot;
                }

                Step(1);
                if (advanceWithinRoundedAlpha)
                {
                    var next = math.asfloat(math.asuint(nearEnd) + 1u);
                    Assert.That(next, Is.GreaterThan(nearEnd));
                    Assert.That(MotionWarp.SmoothAlpha(next, 0f, 1f), Is.EqualTo(MotionWarp.SmoothAlpha(nearEnd, 0f, 1f)));
                    SetPhase(next);
                }
                for (var tick = 2; tick <= 5; tick++)
                {
                    Step(tick);
                    var held = manager.GetComponentData<LocalTransform>(actor);
                    Assert.That(held.Position, Is.EqualTo(original.Position));
                    Assert.That(held.Rotation.value, Is.EqualTo(original.Rotation.value));
                }

                SetPhase(1f);
                Step(6);
                var finished = manager.GetComponentData<LocalTransform>(actor);
                Assert.That(math.distance(finished.Position, destination), Is.LessThan(1e-5f));
                Assert.That(math.abs(math.dot(finished.Rotation, rotation)), Is.GreaterThan(0.99999f));
            }
            finally
            {
                DisposeAssets(skeleton, clips, masks, skin);
            }
        }

        struct TinyCapWarpInput
        {
            public MotionWarpWindow Window;
            public Float3 Position;
            public Float3 RootDelta;
            public uint ProbeBits;
        }

        struct TinyCapWarpResult
        {
            public SA.Animation.MotionWarpStep Step;
            public int Native;
            public uint TwiceSingle;
            public uint TwiceViaDouble;
        }

        [BurstDiscard]
        static void MarkTinyCapManaged(ref int native) => native = 0;

        static TinyCapWarpResult EvaluateTinyCap(in TinyCapWarpInput input)
        {
            var minimum = math.asfloat(input.ProbeBits);
            var result = new TinyCapWarpResult
            {
                Step = SA.Animation.MotionWarp.EvaluateStep(input.Position, SA.Motion.Numerics.Quaternion.Identity,
                    0f, .5f, input.Window, input.RootDelta),
                Native = 1,
                TwiceSingle = math.asuint(minimum + minimum),
                TwiceViaDouble = math.asuint((float)((double)minimum + minimum))
            };
            MarkTinyCapManaged(ref result.Native);
            return result;
        }

        [BurstCompile(CompileSynchronously = true, FloatMode = FloatMode.Strict)]
        struct TinyCapStrictJob : IJob
        {
            public TinyCapWarpInput Input;
            public NativeArray<TinyCapWarpResult> Output;
            public void Execute() => Output[0] = EvaluateTinyCap(Input);
        }

        [BurstCompile(CompileSynchronously = true)]
        struct TinyCapDefaultJob : IJob
        {
            public TinyCapWarpInput Input;
            public NativeArray<TinyCapWarpResult> Output;
            public void Execute() => Output[0] = EvaluateTinyCap(Input);
        }

        static TinyCapWarpInput TinyCapInput(string sample, out Float3 expected)
        {
            var cap = math.asfloat(0x32000000u);
            var input = new TinyCapWarpInput
            {
                Window = new MotionWarpWindow
                {
                    TargetPosition = new Float3(math.asfloat(0x34800000u), 0f, 0f),
                    EndPhase = 1f,
                    MaxTranslationPerStep = cap,
                    WarpTranslation = 1
                },
                ProbeBits = 1u
            };
            expected = new Float3(cap, 0f, 0f);
            switch (sample)
            {
                case "axis-positive":
                    break;
                case "axis-negative":
                    input.Window.TargetPosition.X = -input.Window.TargetPosition.X;
                    expected.X = -cap;
                    break;
                case "small-normal":
                    input.Window.MaxTranslationPerStep = math.asfloat(0x17800000u);
                    input.Window.TargetPosition.X = math.asfloat(0x1a000000u);
                    expected.X = input.Window.MaxTranslationPerStep;
                    break;
                case "subnormal":
                    input.Window.MaxTranslationPerStep = math.asfloat(1u);
                    input.Window.TargetPosition.X = math.asfloat(0x01800000u);
                    expected.X = math.asfloat(1u);
                    break;
                case "diagonal":
                    input.Window.TargetPosition = new Float3(cap * 6f, 0f, cap * 8f);
                    expected = new Float3(math.asfloat(0x31999999u), 0f, math.asfloat(0x31ccccccu));
                    break;
                case "near-axis":
                    input.Window.TargetPosition.Z = math.asfloat(0x25800000u);
                    expected = new Float3(math.asfloat(0x31fffffeu), 0f, math.asfloat(0x22fffffeu));
                    break;
                case "root-tie":
                    input.Position.X = math.asfloat(1u);
                    input.RootDelta.X = math.asfloat(0x80000001u);
                    expected.X = math.asfloat(0x31fffffeu);
                    break;
                case "vertical":
                    input.RootDelta = new Float3(cap * 2f, .25f, 0f);
                    input.Window.TargetPosition = new Float3(cap * 34f, 5f, 0f);
                    input.Window.PreserveVerticalOffset = 1;
                    expected = new Float3(cap * 3f, .25f, 0f);
                    break;
                case "legacy":
                    input.Window.TargetPosition = new Float3(2f, 18f, 0f);
                    expected = new Float3(math.asfloat(0x306229ecu), math.asfloat(0x31fe6f2au), 0f);
                    break;
                case "smaller":
                    input.Window.TargetPosition.X = cap;
                    expected.X = cap * .5f;
                    break;
                case "zero":
                    input.Window.TargetPosition.X = 0f;
                    expected = Float3.Zero;
                    break;
                case "ordinary":
                    input.Window.MaxTranslationPerStep = 0f;
                    input.Window.TargetPosition.X = 4f;
                    expected.X = 2f;
                    break;
                case "ordinary-positive":
                    input.Window.MaxTranslationPerStep = 1f;
                    input.Window.TargetPosition.X = 4f;
                    expected.X = 1f;
                    break;
                default:
                    throw new ArgumentOutOfRangeException(nameof(sample));
            }
            return input;
        }

        static uint3 TinyCapBits(Float3 value) => new uint3(math.asuint(value.X), math.asuint(value.Y), math.asuint(value.Z));

        [TestCase("axis-positive", false)]
        [TestCase("axis-positive", true)]
        [TestCase("axis-negative", false)]
        [TestCase("axis-negative", true)]
        [TestCase("small-normal", false)]
        [TestCase("small-normal", true)]
        [TestCase("subnormal", false)]
        [TestCase("subnormal", true)]
        [TestCase("diagonal", false)]
        [TestCase("diagonal", true)]
        [TestCase("near-axis", false)]
        [TestCase("near-axis", true)]
        [TestCase("root-tie", false)]
        [TestCase("root-tie", true)]
        [TestCase("vertical", false)]
        [TestCase("vertical", true)]
        [TestCase("legacy", false)]
        [TestCase("legacy", true)]
        [TestCase("smaller", false)]
        [TestCase("smaller", true)]
        [TestCase("zero", false)]
        [TestCase("zero", true)]
        [TestCase("ordinary", false)]
        [TestCase("ordinary", true)]
        [TestCase("ordinary-positive", false)]
        [TestCase("ordinary-positive", true)]
        public void TinyPositiveCapPublicKernelUsesBurst(string sample, bool strict)
        {
            var input = TinyCapInput(sample, out var expected);
            using var output = new NativeArray<TinyCapWarpResult>(1, Allocator.TempJob);
            if (strict)
                new TinyCapStrictJob { Input = input, Output = output }.Schedule().Complete();
            else
                new TinyCapDefaultJob { Input = input, Output = output }.Schedule().Complete();
            var result = output[0];
            TestContext.WriteLine($"TinyCap {sample} strict={strict} native={result.Native} single={result.TwiceSingle:x8} widened={result.TwiceViaDouble:x8} actual={TinyCapBits(result.Step.DeltaPosition)} expected={TinyCapBits(expected)}");
            Assert.AreEqual(1, result.Native, "Expected compiled Burst execution");
            if (sample == "subnormal" || sample == "root-tie")
            {
                Assert.AreEqual(2u, result.TwiceSingle, "Gradual underflow is required for this case");
                Assert.AreEqual(2u, result.TwiceViaDouble, "Subnormal conversion is required for this case");
            }
            Assert.IsTrue(result.Step.DeltaPosition.IsFinite);
            Assert.AreEqual(SA.Motion.Numerics.Quaternion.Identity, result.Step.NewRotation);
            Assert.AreEqual(.5f, result.Step.Alpha);
            Assert.AreEqual((byte)1, result.Step.Active);
            Assert.AreEqual(TinyCapBits(expected), TinyCapBits(result.Step.DeltaPosition));
            if (input.Window.MaxTranslationPerStep > 0f)
            {
                var x = (double)result.Step.DeltaPosition.X - input.RootDelta.X;
                var y = (double)result.Step.DeltaPosition.Y - input.RootDelta.Y;
                var z = (double)result.Step.DeltaPosition.Z - input.RootDelta.Z;
                var cap = (double)input.Window.MaxTranslationPerStep;
                Assert.LessOrEqual(x * x + y * y + z * z, cap * cap);
            }
        }

        [TestCase("axis-positive")]
        [TestCase("subnormal")]
        [TestCase("legacy")]
        [TestCase("ordinary")]
        [TestCase("ordinary-positive")]
        public void TinyPositiveCapReachesTheActualMotionWarpSystem(string sample)
        {
            Assert.IsTrue(BurstCompiler.IsEnabled, "Expected Burst enabled for production job");
            var input = TinyCapInput(sample, out var expected);
            Assert.AreEqual(Float3.Zero, input.Position);
            Assert.AreEqual(Float3.Zero, input.RootDelta);
            BuildSharedRigAndClips(4, 1, 1, out var skeleton, out var clips, out var masks, out var skin);
            using var world = new World("SA.Layers.Tests.TinyCapWarp");
            try
            {
                var manager = world.EntityManager;
                var warpSys = CreateWarpSystem(world);
                var watchClip = Names.ClipAt(clips, 0);
                var entity = manager.CreateEntity(typeof(LocalTransform), typeof(MotionWarpTarget));
                manager.SetComponentData(entity, LocalTransform.Identity);
                var target = input.Window.TargetPosition;
                manager.SetComponentData(entity, new MotionWarpTarget
                {
                    TargetPosition = new float3(target.X, target.Y, target.Z),
                    TargetRotation = quaternion.identity,
                    WatchLayer = 1,
                    WatchClip = watchClip,
                    EndPhase = 1f,
                    MaxTranslationPerStep = input.Window.MaxTranslationPerStep,
                    WarpTranslation = 1
                });
                manager.AddBuffer<ClipState>(entity).Add(new ClipState
                {
                    Clip = watchClip, Layer = 1, Wrap = global::SA.Wrap.Clamp, Phase = 0f, Weight = 1f, Fade = 1f
                });
                world.SetTime(new TimeData(0d, .05f));
                warpSys.Update(world.Unmanaged);
                manager.CompleteAllTrackedJobs();
                var initialized = manager.GetComponentData<MotionWarpTarget>(entity);
                Assert.AreEqual((byte)1, initialized.Initialized);
                Assert.AreEqual(0f, initialized.PreviousPhase);
                Assert.AreEqual(new uint3(0u), math.asuint(manager.GetComponentData<LocalTransform>(entity).Position));

                var states = manager.GetBuffer<ClipState>(entity);
                var state = states[0];
                state.Phase = .5f;
                states[0] = state;
                world.SetTime(new TimeData(.05d, .05f));
                warpSys.Update(world.Unmanaged);
                manager.CompleteAllTrackedJobs();
                var progressed = manager.GetComponentData<MotionWarpTarget>(entity);
                var transform = manager.GetComponentData<LocalTransform>(entity);
                TestContext.WriteLine($"TinyCap system {sample} actual={math.asuint(transform.Position)} expected={TinyCapBits(expected)} phase={progressed.PreviousPhase}");
                Assert.AreEqual((byte)1, progressed.Initialized);
                Assert.AreEqual(.5f, progressed.PreviousPhase);
                Assert.AreEqual(quaternion.identity.value, transform.Rotation.value);
                Assert.AreEqual(1f, transform.Scale);
                Assert.AreEqual(TinyCapBits(expected), math.asuint(transform.Position));
            }
            finally
            {
                DisposeAssets(skeleton, clips, masks, skin);
            }
        }

        [Test]
        public void MotionWarpSystemConvergesTransformToTargetAcrossPhaseWindow()
        {
            BuildSharedRigAndClips(4, 1, 1, out var skeleton, out var clips, out var masks, out var skin);
            using var world = new World("SA.Layers.Tests.Warp");
            try
            {
                var manager = world.EntityManager;
                var warpSys = CreateWarpSystem(world);
                var watchClip = Names.ClipAt(clips, 0);

                var entity = manager.CreateEntity(typeof(LocalTransform), typeof(MotionWarpTarget));
                manager.SetComponentData(entity, LocalTransform.Identity);
                var targetRot = quaternion.RotateY(math.PI * 0.5f);
                manager.SetComponentData(entity, new MotionWarpTarget
                {
                    TargetPosition = new float3(3f, 0.5f, 4f),
                    TargetRotation = targetRot,
                    WatchLayer = 1,
                    WatchClip = watchClip,
                    StartPhase = 0.2f,
                    EndPhase = 0.8f,
                    WarpTranslation = 1,
                    WarpRotation = 1
                });
                var states = manager.AddBuffer<ClipState>(entity);
                states.Add(new ClipState { Clip = watchClip, Layer = 1, Wrap = global::SA.Wrap.Clamp, Phase = 0f, Weight = 1f, Fade = 1f });

                for (var step = 0; step <= 10; step++)
                {
                    var stBuf = manager.GetBuffer<ClipState>(entity);
                    var st = stBuf[0];
                    st.Phase = step * 0.1f;
                    stBuf[0] = st;
                    world.SetTime(new TimeData(step * 0.05f, 0.05f));
                    warpSys.Update(world.Unmanaged);
                    manager.CompleteAllTrackedJobs();
                }

                var xform = manager.GetComponentData<LocalTransform>(entity);
                Assert.That(xform.Position.x, Is.EqualTo(3f).Within(1e-3f));
                Assert.That(xform.Position.y, Is.EqualTo(0.5f).Within(1e-3f));
                Assert.That(xform.Position.z, Is.EqualTo(4f).Within(1e-3f));
                Assert.That(math.abs(math.dot(xform.Rotation, targetRot)), Is.GreaterThan(0.999f));
            }
            finally
            {
                DisposeAssets(skeleton, clips, masks, skin);
            }
        }

        [Test]
        public void TenThousandCharactersWithEightLayersUpdateCleanly()
        {
            const int characterCount = 10000;
            BuildSharedRigAndClips(48, 8, 5, out var skeleton, out var clips, out var masks, out var skin);
            using var world = new World("SA.Layers.Tests.10k8Layers");
            var manager = world.EntityManager;
            var entities = new NativeArray<Entity>(characterCount, Allocator.Temp);
            try
            {
                var trajectory = world.CreateSystem<TrajectorySystem>();
                var director = world.CreateSystem<LayeredDirectorSystem>();
                var playback = world.CreateSystem<PlaybackSystem>();
                var skinning = SystemInfo.graphicsDeviceType != UnityEngine.Rendering.GraphicsDeviceType.Null && SystemInfo.supportsComputeShaders ? world.CreateSystemManaged<SkinningSystem>() : null;

                var prototype = manager.CreateEntity(
                    typeof(Rig),
                    typeof(TimeScale),
                    typeof(LocalTransform),
                    typeof(LocalToWorld),
                    typeof(Skin),
                    typeof(SkinBinding),
                    typeof(MotionBlackboard));
                RigControl.EnableGpuSkinning(manager, prototype);
                manager.SetComponentData(prototype, new Rig { Value = skeleton });
                manager.SetComponentData(prototype, new TimeScale { Value = 1f });
                manager.SetComponentData(prototype, LocalTransform.Identity);
                manager.SetComponentData(prototype, new LocalToWorld { Value = float4x4.identity });

                var protoBoard = MotionBlackboard.Default;
                protoBoard.MoveInput = new float2(0.3f, 0.95f);
                protoBoard.DesiredSpeed = 4.2f;
                protoBoard.DesiredFacingRadians = 0.25f;
                manager.SetComponentData(prototype, protoBoard);

                var protoClips = manager.AddBuffer<ClipAsset>(prototype);
                foreach (var c in clips) protoClips.Add(c);
                var protoMasks = manager.AddBuffer<MaskAsset>(prototype);
                foreach (var m in masks) protoMasks.Add(m);
                manager.AddBuffer<ClipState>(prototype);
                var protoCommands = manager.AddBuffer<LayerCommand>(prototype);
                for (var s = 0; s < 8; s++)
                {
                    protoCommands.Add(new LayerCommand
                    {
                        Slot = (AnimationLayerSlot)s,
                        Clip = Names.ClipAt(clips, s),
                        MaskMode = LayerArbitration.DefaultMaskMode((AnimationLayerSlot)s),
                        Mode = (global::SA.ClipMode)LayerArbitration.DefaultBlendMode((AnimationLayerSlot)s),
                        Wrap = global::SA.Wrap.Loop,
                        Weight = s == 1 ? 0.25f : 1f,
                        BlendSeconds = 0f,
                        Speed = 1f,
                        Synced = s == 0 ? (byte)1 : (byte)0,
                        Active = 1
                    });
                }

                manager.Instantiate(prototype, entities);
                manager.DestroyEntity(prototype);
                for (var i = 0; i < characterCount; i++)
                    manager.SetComponentData(entities[i], new Skin { Value = skin, Rig = entities[i] });

                const float dt = 1f / 60f;
                var timer = new Stopwatch();
                for (var frame = 0; frame < 5; frame++)
                {
                    if (frame == 2)
                        timer.Restart();
                    world.SetTime(new TimeData((frame + 1) * dt, dt));
                    trajectory.Update(world.Unmanaged);
                    director.Update(world.Unmanaged);
                    playback.Update(world.Unmanaged);
                    skinning?.Update();
                    manager.CompleteAllTrackedJobs();
                }
                timer.Stop();

                Assert.That(manager.GetBuffer<ClipState>(entities[0]).Length, Is.EqualTo(8));
                Assert.That(manager.GetBuffer<ClipState>(entities[4999]).Length, Is.EqualTo(8));
                Assert.That(manager.GetBuffer<ClipState>(entities[9999]).Length, Is.EqualTo(8));

                if (skinning != null)
                {
                    Assert.That(manager.GetComponentData<SkinBinding>(entities[0]).MatrixBase, Is.GreaterThan(0u));
                    Assert.That(manager.GetComponentData<SkinBinding>(entities[9999]).MatrixBase, Is.GreaterThan(0u));
                }

                for (var i = 0; i < characterCount / 2; i++)
                    RigControl.SetCulled(manager, entities[i], true);

                var frozenVel = manager.GetComponentData<MotionBlackboard>(entities[0]).PlanarVelocity;
                var activeBoard = manager.GetComponentData<MotionBlackboard>(entities[5000]);
                activeBoard.MoveInput = new float2(-1f, 0f);
                activeBoard.DesiredSpeed = 6f;
                manager.SetComponentData(entities[5000], activeBoard);
                var culledBoard = manager.GetComponentData<MotionBlackboard>(entities[0]);
                culledBoard.MoveInput = new float2(-1f, 0f);
                culledBoard.DesiredSpeed = 6f;
                manager.SetComponentData(entities[0], culledBoard);

                for (var frame = 5; frame < 7; frame++)
                {
                    world.SetTime(new TimeData((frame + 1) * dt, dt));
                    trajectory.Update(world.Unmanaged);
                    director.Update(world.Unmanaged);
                    playback.Update(world.Unmanaged);
                    skinning?.Update();
                    manager.CompleteAllTrackedJobs();
                }

                Assert.That(manager.GetComponentData<MotionBlackboard>(entities[0]).PlanarVelocity.x, Is.EqualTo(frozenVel.x).Within(1e-6f));
                Assert.That(manager.GetComponentData<MotionBlackboard>(entities[5000]).PlanarVelocity.x, Is.LessThan(frozenVel.x - 0.1f));

                var perFrameMs = timer.Elapsed.TotalMilliseconds / 3.0;
                UnityEngine.Debug.Log($"[SA.Layers.Perf] 10k_8layers_ms={perFrameMs:F3}");
            }
            finally
            {
                if (entities.IsCreated) entities.Dispose();
                DisposeAssets(skeleton, clips, masks, skin);
            }
        }

        [TestCase(false)]
        [TestCase(true)]
        public void LayeredDirectorResolvesReorderedMasksByNameAndWarnsWhenMissing(bool seek)
        {
            BuildSharedRigAndClips(8, 2, 5, out var skeleton, out var clips, out var masks, out var skin);
            using var world = new World("SA.Layers.Tests.Masks");
            try
            {
                var manager = world.EntityManager;
                var director = world.CreateSystem<LayeredDirectorSystem>();
                var entity = manager.CreateEntity(typeof(Rig), typeof(MotionBlackboard));
                manager.SetComponentData(entity, new Rig { Value = skeleton });
                manager.SetComponentData(entity, MotionBlackboard.Default);
                var clipBuf = manager.AddBuffer<ClipAsset>(entity);
                foreach (var c in clips) clipBuf.Add(c);
                var maskBuf = manager.AddBuffer<MaskAsset>(entity);
                maskBuf.Add(masks[3]);
                maskBuf.Add(masks[0]);
                maskBuf.Add(masks[1]);
                manager.AddBuffer<ClipState>(entity);
                var commands = manager.AddBuffer<LayerCommand>(entity);
                commands.Add(new LayerCommand
                {
                    Slot = AnimationLayerSlot.UpperBody,
                    Clip = Names.ClipAt(clips, 1),
                    MaskMode = LayerMaskMode.FullBody,
                    Mode = global::SA.ClipMode.Override,
                    Wrap = global::SA.Wrap.Loop,
                    Weight = 1f,
                    BlendSeconds = 0f,
                    Speed = 1f,
                    Active = 1
                });

                world.SetTime(new TimeData(0.016f, 1f / 60f));
                director.Update(world.Unmanaged);
                manager.CompleteAllTrackedJobs();

                var states = manager.GetBuffer<ClipState>(entity);
                Assert.That(states.Length, Is.EqualTo(1));
                Assert.That(states[0].Mask.Is(MaskId.Full), Is.True);
                var playing = states[0];
                playing.Phase = .25f;
                states[0] = playing;
                commands = manager.GetBuffer<LayerCommand>(entity);
                var update = commands[0];
                update.MaskMode = LayerMaskMode.UpperBody;
                update.Mode = global::SA.ClipMode.Additive;
                update.SeekPhase = (byte)(seek ? 1 : 0);
                update.CommandToken = 1;
                update.TargetPhase = .75f;
                commands[0] = update;
                var fresh = manager.Instantiate(entity);
                manager.GetBuffer<ClipState>(fresh).Clear();
                director.Update(world.Unmanaged);
                manager.CompleteAllTrackedJobs();

                var started = manager.GetBuffer<ClipState>(fresh);
                Assert.That(started.Length, Is.EqualTo(1));
                Assert.That(started[0].Mask.Index, Is.EqualTo(2));
                states = manager.GetBuffer<ClipState>(entity);
                Assert.That(states.Length, Is.EqualTo(1));
                Assert.That(states[0].Mask.Index, Is.EqualTo(started[0].Mask.Index));
                Assert.That(states[0].Mode, Is.EqualTo(started[0].Mode));
                Assert.That(states[0].Mode, Is.EqualTo(global::SA.ClipMode.Additive));
                Assert.That(states[0].Phase, Is.EqualTo(seek ? started[0].Phase : .25f));
                Assert.That(started[0].Phase, Is.EqualTo(seek ? .75f : 0f));
                manager.DestroyEntity(fresh);
                commands = manager.GetBuffer<LayerCommand>(entity);
                update.MaskMode = LayerMaskMode.ArmsOnly;
                commands[0] = update;
                LogAssert.Expect(LogType.Warning, "SA: Requested LayerMaskMode mask was not found on this character rig.");
                director.Update(world.Unmanaged);
                manager.CompleteAllTrackedJobs();

                states = manager.GetBuffer<ClipState>(entity);
                Assert.That(states.Length, Is.Zero);
            }
            finally
            {
                DisposeAssets(skeleton, clips, masks, skin);
            }
        }

        [TestCase(false, false)]
        [TestCase(true, false)]
        [TestCase(false, true)]
        [TestCase(true, true)]
        public void ForwardLoopMotionWarpKeepsStrictTinyStoredCapAndBothOrdinarySubsteps(bool negative, bool ordinary)
        {
            Assert.IsTrue(Unity.Burst.BurstCompiler.IsEnabled, "Expected Burst enabled for production job");
            const float deltaTime = .05f;
            var sign = negative ? 0x80000000u : 0u;
            var cap = ordinary ? 1f : math.asfloat(0x30800000u);
            var target = ordinary
                ? new float3(math.asfloat(sign | 0x40000000u), 0f, 0f)
                : new float3(math.asfloat(sign | 0x30800000u), math.asfloat(sign | 0x12800000u), 0f);
            var expected = ordinary
                ? new uint3(sign | 0x3f940000u, 0u, 0u)
                : new uint3(sign | 0x307ffffeu, sign | 0x127ffffeu, 0u);

            BuildSharedRigAndClips(4, 1, 1, out var skeleton, out var clips, out var masks, out var skin);
            try
            {
                using var world = new World("SA.Layers.Tests.TinyCapForwardLoop");
                var manager = world.EntityManager;
                try
                {
                    var warpSys = CreateWarpSystem(world);
                    var watchClip = Names.ClipAt(clips, 0);
                    Assert.AreEqual(1f, clips[0].Value.Value.Duration);
                    var actor = manager.CreateEntity(typeof(LocalTransform), typeof(MotionWarpTarget));
                    manager.SetComponentData(actor, LocalTransform.Identity);
                    var clipBuf = manager.AddBuffer<ClipAsset>(actor);
                    foreach (var clip in clips)
                        clipBuf.Add(clip);
                    manager.SetComponentData(actor, new MotionWarpTarget
                    {
                        TargetPosition = target,
                        TargetRotation = quaternion.identity,
                        WatchLayer = 0,
                        WatchClip = watchClip,
                        StartPhase = 0f,
                        EndPhase = 1f,
                        MaxTranslationPerStep = cap,
                        WarpTranslation = 1,
                        WarpRotation = 0
                    });
                    manager.AddBuffer<ClipState>(actor).Add(new ClipState
                    {
                        Clip = watchClip, Layer = 0, Wrap = global::SA.Wrap.Loop,
                        Phase = .75f, Weight = 1f, Fade = 1f, Speed = 10f
                    });

                    world.SetTime(new TimeData(0d, deltaTime));
                    warpSys.Update(world.Unmanaged);
                    manager.CompleteAllTrackedJobs();
                    var initial = manager.GetComponentData<MotionWarpTarget>(actor);
                    Assert.AreEqual((byte)1, initial.Initialized);
                    Assert.AreEqual(0x3f400000u, math.asuint(initial.PreviousPhase));
                    Assert.AreEqual(0x3f000000u, math.asuint(initial.PreviousStepAdvance));
                    Assert.AreEqual(new uint3(0u), math.asuint(manager.GetComponentData<LocalTransform>(actor).Position));

                    {
                        var states = manager.GetBuffer<ClipState>(actor);
                        var clipSpan = manager.GetBuffer<ClipAsset>(actor).AsNativeArray().AsReadOnlySpan();
                        Assert.AreEqual(10f, Playback.Rate(clipSpan, states[0]));
                        Playback.Step(ref states, clipSpan, deltaTime);
                        Assert.AreEqual(1, states.Length);
                        Assert.AreEqual(0x3e800000u, math.asuint(states[0].Phase));
                    }

                    world.SetTime(new TimeData(.05d, deltaTime));
                    warpSys.Update(world.Unmanaged);
                    manager.CompleteAllTrackedJobs();

                    var progressed = manager.GetComponentData<MotionWarpTarget>(actor);
                    var transform = manager.GetComponentData<LocalTransform>(actor);
                    var actual = math.asuint(transform.Position);
                    TestContext.WriteLine($"TinyLoopWrap negative={negative} ordinary={ordinary} actual={actual} expected={expected}");
                    Assert.AreEqual((byte)1, progressed.Initialized);
                    Assert.AreEqual(0x3e800000u, math.asuint(progressed.PreviousPhase));
                    Assert.AreEqual(0x3f000000u, math.asuint(progressed.PreviousStepAdvance));
                    Assert.AreEqual(0x3e800000u, math.asuint(manager.GetBuffer<ClipState>(actor)[0].Phase));
                    Assert.AreEqual(quaternion.identity.value, transform.Rotation.value);
                    Assert.AreEqual(1f, transform.Scale);
                    Assert.AreEqual(expected, actual, "Expected the exact outgoing correction followed by the next-cycle substep.");
                    if (ordinary)
                        Assert.That(math.abs(transform.Position.x), Is.GreaterThan(cap));
                }
                finally
                {
                    manager.CompleteAllTrackedJobs();
                }
            }
            finally
            {
                DisposeAssets(skeleton, clips, masks, skin);
            }
        }

        [Test]
        public void LoopingMotionWarpCompletesOutgoingWindowBeforeNewCycle()
        {
            BuildSharedRigAndClips(4, 1, 1, out var skeleton, out var clips, out var masks, out var skin);
            using var world = new World("SA.Layers.Tests.LoopWarp");
            try
            {
                var manager = world.EntityManager;
                var warpSys = CreateWarpSystem(world);
                var watchClip = Names.ClipAt(clips, 0);

                var entity = manager.CreateEntity(typeof(LocalTransform), typeof(MotionWarpTarget));
                manager.SetComponentData(entity, LocalTransform.Identity);
                var clipBuf = manager.AddBuffer<ClipAsset>(entity);
                foreach (var c in clips) clipBuf.Add(c);
                var targetRot = quaternion.RotateY(math.PI * 0.5f);
                manager.SetComponentData(entity, new MotionWarpTarget
                {
                    TargetPosition = new float3(2f, 0f, 3f),
                    TargetRotation = targetRot,
                    WatchLayer = 0,
                    WatchClip = watchClip,
                    StartPhase = 0.2f,
                    EndPhase = 1.0f,
                    WarpTranslation = 1,
                    WarpRotation = 1
                });
                var states = manager.AddBuffer<ClipState>(entity);
                states.Add(new ClipState { Clip = watchClip, Layer = 0, Wrap = global::SA.Wrap.Loop, Phase = 0.2f, Weight = 1f, Fade = 1f, Speed = 1f });

                world.SetTime(new TimeData(0.05f, 0.05f));
                warpSys.Update(world.Unmanaged);
                manager.CompleteAllTrackedJobs();

                for (var step = 1; step <= 17; step++)
                {
                    var stBuf = manager.GetBuffer<ClipState>(entity);
                    var clipSpan = manager.GetBuffer<ClipAsset>(entity).AsNativeArray().AsReadOnlySpan();
                    Playback.Step(ref stBuf, clipSpan, 0.05f);
                    world.SetTime(new TimeData((step + 1) * 0.05f, 0.05f));
                    warpSys.Update(world.Unmanaged);
                    manager.CompleteAllTrackedJobs();
                }

                var xform = manager.GetComponentData<LocalTransform>(entity);
                Assert.That(xform.Position.x, Is.EqualTo(2f).Within(1e-3f));
                Assert.That(xform.Position.z, Is.EqualTo(3f).Within(1e-3f));
                Assert.That(math.abs(math.dot(xform.Rotation, targetRot)), Is.GreaterThan(0.999f));

                var fastEntity = manager.CreateEntity(typeof(LocalTransform), typeof(MotionWarpTarget));
                manager.SetComponentData(fastEntity, LocalTransform.Identity);
                var fastClips = manager.AddBuffer<ClipAsset>(fastEntity);
                foreach (var c in clips) fastClips.Add(c);
                manager.SetComponentData(fastEntity, new MotionWarpTarget
                {
                    TargetPosition = new float3(2f, 0f, 0f),
                    TargetRotation = quaternion.identity,
                    WatchLayer = 0,
                    WatchClip = watchClip,
                    StartPhase = 0.75f,
                    EndPhase = 1.0f,
                    WarpTranslation = 1,
                    WarpRotation = 0
                });
                var fastStates = manager.AddBuffer<ClipState>(fastEntity);
                fastStates.Add(new ClipState { Clip = watchClip, Layer = 0, Wrap = global::SA.Wrap.Loop, Phase = 0.75f, Weight = 1f, Fade = 1f, Speed = 12f });

                manager.SetComponentEnabled<MotionWarpTarget>(entity, false);
                world.SetTime(new TimeData(0.05f, 0.05f));
                warpSys.Update(world.Unmanaged);
                manager.CompleteAllTrackedJobs();

                var fsBuf = manager.GetBuffer<ClipState>(fastEntity);
                var fsClips = manager.GetBuffer<ClipAsset>(fastEntity).AsNativeArray().AsReadOnlySpan();
                Playback.Step(ref fsBuf, fsClips, 0.05f);
                Assert.That(fsBuf[0].Phase, Is.EqualTo(0.35f).Within(1e-4f));

                world.SetTime(new TimeData(0.10f, 0.05f));
                warpSys.Update(world.Unmanaged);
                manager.CompleteAllTrackedJobs();
                Assert.That(manager.GetComponentData<LocalTransform>(fastEntity).Position.x, Is.EqualTo(2f).Within(1e-3f));
                manager.SetComponentEnabled<MotionWarpTarget>(fastEntity, false);

                var playbackSys = world.CreateSystem<PlaybackSystem>();
                var ecsEntity = manager.CreateEntity(typeof(Rig), typeof(TimeScale), typeof(LocalTransform), typeof(MotionWarpTarget));
                manager.SetComponentData(ecsEntity, new Rig { Value = skeleton });
                manager.SetComponentData(ecsEntity, new TimeScale { Value = 1f });
                manager.SetComponentData(ecsEntity, LocalTransform.Identity);
                var ecsClips = manager.AddBuffer<ClipAsset>(ecsEntity);
                foreach (var c in clips) ecsClips.Add(c);
                manager.SetComponentData(ecsEntity, new MotionWarpTarget
                {
                    TargetPosition = new float3(2f, 0f, 3f),
                    TargetRotation = quaternion.identity,
                    WatchLayer = 0,
                    WatchClip = watchClip,
                    StartPhase = 0.90f,
                    EndPhase = 1.0f,
                    WarpTranslation = 1,
                    WarpRotation = 0
                });
                var ecsStates = manager.AddBuffer<ClipState>(ecsEntity);
                ecsStates.Add(new ClipState { Clip = watchClip, Layer = 0, Wrap = global::SA.Wrap.Loop, Phase = 0.91f, Weight = 1f, Fade = 1f, Speed = 1f });

                world.SetTime(new TimeData(0.05f, 0.05f));
                warpSys.Update(world.Unmanaged);
                playbackSys.Update(world.Unmanaged);
                manager.CompleteAllTrackedJobs();

                world.SetTime(new TimeData(0.10f, 0.05f));
                warpSys.Update(world.Unmanaged);
                playbackSys.Update(world.Unmanaged);
                manager.CompleteAllTrackedJobs();

                world.SetTime(new TimeData(0.12f, 0.02f));
                warpSys.Update(world.Unmanaged);
                manager.CompleteAllTrackedJobs();

                var ecsPos = manager.GetComponentData<LocalTransform>(ecsEntity).Position;
                Assert.That(ecsPos.x, Is.EqualTo(2f).Within(1e-3f));
                Assert.That(ecsPos.z, Is.EqualTo(3f).Within(1e-3f));
            }
            finally
            {
                DisposeAssets(skeleton, clips, masks, skin);
            }
        }

        [Test]
        public void LoopingMotionWarpIgnoresReversePlaybackAndBackwardSeeks()
        {
            BuildSharedRigAndClips(4, 1, 1, out var skeleton, out var clips, out var masks, out var skin);
            using var world = new World("SA.Layers.Tests.LoopWarpReverse");
            try
            {
                var manager = world.EntityManager;
                var warpSys = CreateWarpSystem(world);
                var directorSys = world.CreateSystem<LayeredDirectorSystem>();
                var watchClip = Names.ClipAt(clips, 0);

                var entity = manager.CreateEntity(typeof(LocalTransform), typeof(MotionWarpTarget), typeof(TimeScale));
                manager.SetComponentData(entity, LocalTransform.Identity);
                manager.SetComponentData(entity, new TimeScale { Value = 1f });
                var clipBuf = manager.AddBuffer<ClipAsset>(entity);
                foreach (var c in clips) clipBuf.Add(c);
                manager.SetComponentData(entity, new MotionWarpTarget
                {
                    TargetPosition = new float3(2f, 0f, 0f),
                    TargetRotation = quaternion.RotateY(math.PI * 0.5f),
                    WatchLayer = 0,
                    WatchClip = watchClip,
                    StartPhase = 0.8f,
                    EndPhase = 1.0f,
                    WarpTranslation = 1,
                    WarpRotation = 1
                });
                var states = manager.AddBuffer<ClipState>(entity);
                states.Add(new ClipState { Clip = watchClip, Layer = 0, Wrap = global::SA.Wrap.Loop, Phase = 0.85f, Weight = 1f, Fade = 1f, Speed = -1f });

                world.SetTime(new TimeData(1f / 60f, 1f / 60f));
                warpSys.Update(world.Unmanaged);
                manager.CompleteAllTrackedJobs();

                var reverseStates = manager.GetBuffer<ClipState>(entity);
                var rev = reverseStates[0];
                rev.Phase = 0.75f;
                reverseStates[0] = rev;
                world.SetTime(new TimeData(2f / 60f, 1f / 60f));
                warpSys.Update(world.Unmanaged);
                manager.CompleteAllTrackedJobs();
                Assert.That(math.length(manager.GetComponentData<LocalTransform>(entity).Position), Is.EqualTo(0f).Within(1e-5f));

                manager.SetComponentData(entity, new TimeScale { Value = -1f });
                var negScaleStates = manager.GetBuffer<ClipState>(entity);
                var nss = negScaleStates[0];
                nss.Speed = 1f;
                nss.Phase = 0.99f;
                negScaleStates[0] = nss;
                var warpData = manager.GetComponentData<MotionWarpTarget>(entity);
                warpData.Initialized = 0;
                manager.SetComponentData(entity, warpData);
                world.SetTime(new TimeData(3f / 60f, 1f / 60f));
                warpSys.Update(world.Unmanaged);
                manager.CompleteAllTrackedJobs();

                negScaleStates = manager.GetBuffer<ClipState>(entity);
                nss = negScaleStates[0];
                nss.Phase = 0.005f;
                negScaleStates[0] = nss;
                world.SetTime(new TimeData(4f / 60f, 1f / 60f));
                warpSys.Update(world.Unmanaged);
                manager.CompleteAllTrackedJobs();
                Assert.That(math.length(manager.GetComponentData<LocalTransform>(entity).Position), Is.EqualTo(0f).Within(1e-5f));
                manager.SetComponentData(entity, new TimeScale { Value = 1f });

                foreach (var seekDt in new[] { 0.05f, 1f / 60f })
                {
                    var seekStates = manager.GetBuffer<ClipState>(entity);
                    var sk = seekStates[0];
                    sk.Speed = 1f;
                    sk.Phase = 0.99f;
                    seekStates[0] = sk;
                    warpData = manager.GetComponentData<MotionWarpTarget>(entity);
                    warpData.Initialized = 0;
                    manager.SetComponentData(entity, warpData);
                    world.SetTime(new TimeData(0.1f, seekDt));
                    warpSys.Update(world.Unmanaged);
                    manager.CompleteAllTrackedJobs();

                    seekStates = manager.GetBuffer<ClipState>(entity);
                    sk = seekStates[0];
                    sk.Phase = 0.005f;
                    seekStates[0] = sk;
                    world.SetTime(new TimeData(0.1f + seekDt, seekDt));
                    warpSys.Update(world.Unmanaged);
                    manager.CompleteAllTrackedJobs();
                    Assert.That(math.length(manager.GetComponentData<LocalTransform>(entity).Position), Is.EqualTo(0f).Within(1e-5f));
                }

                var cmdEntity = manager.CreateEntity(typeof(Rig), typeof(MotionBlackboard), typeof(LocalTransform), typeof(MotionWarpTarget));
                manager.SetComponentData(cmdEntity, new Rig { Value = skeleton });
                manager.SetComponentData(cmdEntity, MotionBlackboard.Default);
                manager.SetComponentData(cmdEntity, LocalTransform.Identity);
                var cmdClips = manager.AddBuffer<ClipAsset>(cmdEntity);
                foreach (var c in clips) cmdClips.Add(c);
                var cmdMasks = manager.AddBuffer<MaskAsset>(cmdEntity);
                foreach (var m in masks) cmdMasks.Add(m);
                manager.SetComponentData(cmdEntity, new MotionWarpTarget
                {
                    TargetPosition = new float3(2f, 0f, 0f),
                    TargetRotation = quaternion.identity,
                    WatchLayer = 0,
                    WatchClip = watchClip,
                    StartPhase = 0.8f,
                    EndPhase = 1.0f,
                    WarpTranslation = 1,
                    WarpRotation = 0
                });
                var cmdStates = manager.AddBuffer<ClipState>(cmdEntity);
                cmdStates.Add(new ClipState { Clip = watchClip, Layer = 0, Wrap = global::SA.Wrap.Loop, Phase = 0.99f, Weight = 1f, Fade = 1f, Speed = 1f });
                var cmds = manager.AddBuffer<LayerCommand>(cmdEntity);
                cmds.Add(new LayerCommand
                {
                    Slot = AnimationLayerSlot.Locomotion,
                    Clip = watchClip,
                    MaskMode = LayerMaskMode.FullBody,
                    Mode = global::SA.ClipMode.Override,
                    Wrap = global::SA.Wrap.Loop,
                    Weight = 1f,
                    BlendSeconds = 0f,
                    Speed = 1f,
                    Active = 1
                });

                world.SetTime(new TimeData(0.2f, 0.015f));
                directorSys.Update(world.Unmanaged);
                warpSys.Update(world.Unmanaged);
                manager.CompleteAllTrackedJobs();

                var seekCmdBuf = manager.GetBuffer<LayerCommand>(cmdEntity);
                var seekCmd = seekCmdBuf[0];
                seekCmd.SeekPhase = 1;
                seekCmd.TargetPhase = 0.005f;
                seekCmd.CommandToken = 2;
                seekCmdBuf[0] = seekCmd;

                world.SetTime(new TimeData(0.215f, 0.015f));
                directorSys.Update(world.Unmanaged);
                warpSys.Update(world.Unmanaged);
                manager.CompleteAllTrackedJobs();
                Assert.That(manager.GetBuffer<ClipState>(cmdEntity)[0].Phase, Is.EqualTo(0.005f).Within(1e-4f));
                Assert.That(manager.GetComponentData<LocalTransform>(cmdEntity).Position.x, Is.EqualTo(0f).Within(1e-5f));
            }
            finally
            {
                DisposeAssets(skeleton, clips, masks, skin);
            }
        }
    }
}
