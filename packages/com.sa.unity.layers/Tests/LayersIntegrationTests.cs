using System;
using System.Collections.Generic;
using System.Diagnostics;
using NUnit.Framework;
using SA.Animation;
using SA.IK;
using SA.Motion.Numerics;
using SA.Reactions;
using SA.Tl;
using Tl;
using Tl.Gen.Tlb;
using Tl.Generated;
using Tl.Unity;
using TlUnityGenerated;
using Unity.Collections;
using Unity.Collections.LowLevel.Unsafe;
using Unity.Core;
using Unity.Entities;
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
        static void BuildSharedRigAndClips(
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

        static void DisposeAssets(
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

        [Test]
        public void MotionWarpSystemConvergesTransformToTargetAcrossPhaseWindow()
        {
            BuildSharedRigAndClips(4, 1, 1, out var skeleton, out var clips, out var masks, out var skin);
            using var world = new World("SA.Layers.Tests.Warp");
            try
            {
                var manager = world.EntityManager;
                var warpSys = world.CreateSystem<MotionWarpSystem>();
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
        public void PostAnimBridgeDrivesLookAtConstraintAndRagdollFromTimelineState()
        {
            using var world = new World("SA.Layers.Tests.Bridge");
            var manager = world.EntityManager;
            var bridge = world.CreateSystem<PostAnimBridgeSystem>();

            var entity = manager.CreateEntity(
                typeof(LocalTransform),
                typeof(MotionBlackboard),
                typeof(TimelineLookAtState),
                typeof(TimelineReactionState),
                typeof(TimelineActionMarkerState),
                typeof(Ragdoll));

            manager.SetComponentData(entity, LocalTransform.FromPosition(10f, 0f, 5f));
            manager.SetComponentData(entity, MotionBlackboard.Default);
            manager.SetComponentData(entity, new Ragdoll { Mode = RagdollMode.Tracking, MaxStrength = 100f, Strength = 100f, Spawned = 1 });
            manager.SetComponentData(entity, new TimelineLookAtState { TargetOffset = new float3(0f, 1.7f, 2f), Weight = 0.75f, MaxRadians = 1.2f, Active = true, Version = 1 });
            manager.SetComponentData(entity, new TimelineReactionState { PhysicsWeight = 0.6f, HitImpulseWeight = 0.4f, TriggerRagdoll = true, Active = true, Version = 1 });
            manager.SetComponentData(entity, new TimelineActionMarkerState { LastEventId = 9u, LastTagMask = (uint)MotionTagFlags.Aiming, LastScalar = 0.9f, FiredCount = 1 });

            var lookBuf = manager.AddBuffer<LookAtConstraint>(entity);
            lookBuf.Add(new LookAtConstraint { Forward = new float3(0f, 0f, 1f) });

            world.SetTime(new TimeData(0.016f, 1f / 60f));
            bridge.Update(world.Unmanaged);
            manager.CompleteAllTrackedJobs();

            var constraint = manager.GetBuffer<LookAtConstraint>(entity)[0];
            Assert.That(constraint.Position.x, Is.EqualTo(10f).Within(1e-4f));
            Assert.That(constraint.Position.y, Is.EqualTo(1.7f).Within(1e-4f));
            Assert.That(constraint.Position.z, Is.EqualTo(7f).Within(1e-4f));
            Assert.That(constraint.Weight, Is.EqualTo(0.75f).Within(1e-4f));

            var ragdoll = manager.GetComponentData<Ragdoll>(entity);
            Assert.That(ragdoll.Mode, Is.EqualTo(RagdollMode.Limp));
            Assert.That(ragdoll.Strength, Is.EqualTo(0f));

            var board = manager.GetComponentData<MotionBlackboard>(entity);
            Assert.That(board.RequiredTags & (uint)MotionTagFlags.Aiming, Is.Not.EqualTo(0u));
            Assert.That(board.FullBodyActionWeight, Is.EqualTo(0.9f).Within(1e-4f));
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

        [Test]
        public void LayeredDirectorResolvesReorderedMasksByNameAndWarnsWhenMissing()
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
                    MaskMode = LayerMaskMode.UpperBody,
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
                Assert.That(states[0].Mask.Index, Is.EqualTo(2));

                commands = manager.GetBuffer<LayerCommand>(entity);
                commands.Add(new LayerCommand
                {
                    Slot = AnimationLayerSlot.CoverPosture,
                    Clip = Names.ClipAt(clips, 0),
                    MaskMode = LayerMaskMode.ArmsOnly,
                    Mode = global::SA.ClipMode.Override,
                    Wrap = global::SA.Wrap.Loop,
                    Weight = 1f,
                    BlendSeconds = 0f,
                    Speed = 1f,
                    Active = 1
                });

                LogAssert.Expect(LogType.Warning, "SA: Requested LayerMaskMode mask was not found on this character rig.");
                director.Update(world.Unmanaged);
                manager.CompleteAllTrackedJobs();

                states = manager.GetBuffer<ClipState>(entity);
                Assert.That(states.Length, Is.EqualTo(1));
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
                var warpSys = world.CreateSystem<MotionWarpSystem>();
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
                var warpSys = world.CreateSystem<MotionWarpSystem>();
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

                manager.SetComponentEnabled<MotionWarpTarget>(cmdEntity, false);
                manager.AddComponentData(entity, new TimelineScrubState { Scrubbing = true, ScrubbedLayer = 0 });
                var scrubStates = manager.GetBuffer<ClipState>(entity);
                var scs = scrubStates[0];
                scs.Phase = 0.99f;
                scrubStates[0] = scs;
                warpData = manager.GetComponentData<MotionWarpTarget>(entity);
                warpData.Initialized = 0;
                manager.SetComponentData(entity, warpData);
                world.SetTime(new TimeData(0.3f, 0.015f));
                warpSys.Update(world.Unmanaged);
                manager.CompleteAllTrackedJobs();

                scrubStates = manager.GetBuffer<ClipState>(entity);
                scs = scrubStates[0];
                scs.Phase = 0.005f;
                scrubStates[0] = scs;
                world.SetTime(new TimeData(0.315f, 0.015f));
                warpSys.Update(world.Unmanaged);
                manager.CompleteAllTrackedJobs();
                Assert.That(math.length(manager.GetComponentData<LocalTransform>(entity).Position), Is.EqualTo(0f).Within(1e-5f));
            }
            finally
            {
                DisposeAssets(skeleton, clips, masks, skin);
            }
        }

        [Test]
        public void PostAnimBridgeDrivesHitImpulseWithoutOverwritingRagdollStrength()
        {
            using var world = new World("SA.Layers.Tests.HitImpulse");
            var manager = world.EntityManager;
            var bridge = world.CreateSystem<PostAnimBridgeSystem>();

            var entity = manager.CreateEntity(
                typeof(LocalTransform),
                typeof(MotionBlackboard),
                typeof(TimelineReactionState),
                typeof(Ragdoll));

            manager.SetComponentData(entity, LocalTransform.Identity);
            manager.SetComponentData(entity, MotionBlackboard.Default);
            manager.SetComponentData(entity, new Ragdoll { Mode = RagdollMode.Tracking, MaxStrength = 100f, Strength = 85f, Spawned = 1 });
            manager.SetComponentData(entity, new TimelineReactionState { PhysicsWeight = 0f, HitImpulseWeight = 0.6f, TriggerRagdoll = false, Active = true, Version = 1 });
            manager.AddBuffer<RagdollHit>(entity);

            world.SetTime(new TimeData(0.016f, 1f / 60f));
            bridge.Update(world.Unmanaged);
            manager.CompleteAllTrackedJobs();

            var ragdoll = manager.GetComponentData<Ragdoll>(entity);
            Assert.That(ragdoll.Mode, Is.EqualTo(RagdollMode.Tracking));
            Assert.That(ragdoll.Strength, Is.EqualTo(85f).Within(1e-4f));

            var board = manager.GetComponentData<MotionBlackboard>(entity);
            Assert.That(board.TimelineHitReactionWeight, Is.EqualTo(0.6f).Within(1e-4f));
            Assert.That(board.HitReactionWeight, Is.EqualTo(0f).Within(1e-4f));

            var hits = manager.GetBuffer<RagdollHit>(entity);
            Assert.That(hits.Length, Is.EqualTo(1));
            Assert.That(math.length(hits[0].Impulse), Is.EqualTo(6f).Within(1e-3f));

            manager.SetComponentData(entity, new TimelineReactionState { PhysicsWeight = 0f, HitImpulseWeight = 0f, TriggerRagdoll = false, Active = false, Version = 2, ConsumedVersion = 1 });
            world.SetTime(new TimeData(0.032f, 1f / 60f));
            bridge.Update(world.Unmanaged);
            manager.CompleteAllTrackedJobs();

            var exitRagdoll = manager.GetComponentData<Ragdoll>(entity);
            Assert.That(exitRagdoll.Mode, Is.EqualTo(RagdollMode.Tracking));
            Assert.That(exitRagdoll.Strength, Is.EqualTo(85f).Within(1e-4f));
        }

        [Test]
        public void TimelineHitSuppressionClearsOnClipExitWhilePreservingGameplayHitWeight()
        {
            BuildSharedRigAndClips(8, 2, 5, out var skeleton, out var clips, out var masks, out var skin);
            using var world = new World("SA.Layers.Tests.HitExit");
            try
            {
                var manager = world.EntityManager;
                var bridge = world.CreateSystem<PostAnimBridgeSystem>();
                var director = world.CreateSystem<LayeredDirectorSystem>();

                var entity = manager.CreateEntity(
                    typeof(Rig),
                    typeof(LocalTransform),
                    typeof(MotionBlackboard),
                    typeof(TimelineReactionState));

                manager.SetComponentData(entity, new Rig { Value = skeleton });
                manager.SetComponentData(entity, LocalTransform.Identity);
                manager.SetComponentData(entity, MotionBlackboard.Default);
                manager.SetComponentData(entity, new TimelineReactionState { PhysicsWeight = 0f, HitImpulseWeight = 0.6f, TriggerRagdoll = false, Active = true, Version = 1 });

                var clipBuf = manager.AddBuffer<ClipAsset>(entity);
                foreach (var c in clips) clipBuf.Add(c);
                var maskBuf = manager.AddBuffer<MaskAsset>(entity);
                foreach (var m in masks) maskBuf.Add(m);
                manager.AddBuffer<ClipState>(entity);
                var cmds = manager.AddBuffer<LayerCommand>(entity);
                cmds.Add(new LayerCommand
                {
                    Slot = AnimationLayerSlot.AimLookAt,
                    Clip = Names.ClipAt(clips, 1),
                    MaskMode = LayerMaskMode.UpperBody,
                    Mode = global::SA.ClipMode.Override,
                    Wrap = global::SA.Wrap.Loop,
                    Weight = 1f,
                    BlendSeconds = 0f,
                    Speed = 1f,
                    Active = 1
                });

                world.SetTime(new TimeData(0.016f, 1f / 60f));
                bridge.Update(world.Unmanaged);
                director.Update(world.Unmanaged);
                manager.CompleteAllTrackedJobs();

                Assert.That(manager.GetComponentData<MotionBlackboard>(entity).TimelineHitReactionWeight, Is.EqualTo(0.6f).Within(1e-4f));
                Assert.That(manager.GetBuffer<ClipState>(entity)[0].Weight, Is.EqualTo(0.58f).Within(1e-4f));

                var rsExit = manager.GetComponentData<TimelineReactionState>(entity);
                rsExit.HitImpulseWeight = 0f;
                rsExit.Active = false;
                rsExit.Version++;
                manager.SetComponentData(entity, rsExit);

                world.SetTime(new TimeData(0.032f, 1f / 60f));
                bridge.Update(world.Unmanaged);
                director.Update(world.Unmanaged);
                manager.CompleteAllTrackedJobs();

                var clearedBoard = manager.GetComponentData<MotionBlackboard>(entity);
                Assert.That(clearedBoard.TimelineHitReactionWeight, Is.EqualTo(0f).Within(1e-5f));
                Assert.That(manager.GetBuffer<ClipState>(entity)[0].Weight, Is.EqualTo(1f).Within(1e-4f));

                clearedBoard.HitReactionWeight = 0.5f;
                manager.SetComponentData(entity, clearedBoard);
                var rsAgain = manager.GetComponentData<TimelineReactionState>(entity);
                rsAgain.Active = false;
                rsAgain.Version++;
                manager.SetComponentData(entity, rsAgain);

                world.SetTime(new TimeData(0.048f, 1f / 60f));
                bridge.Update(world.Unmanaged);
                director.Update(world.Unmanaged);
                manager.CompleteAllTrackedJobs();

                var finalBoard = manager.GetComponentData<MotionBlackboard>(entity);
                Assert.That(finalBoard.TimelineHitReactionWeight, Is.EqualTo(0f).Within(1e-5f));
                Assert.That(finalBoard.HitReactionWeight, Is.EqualTo(0.5f).Within(1e-5f));
                Assert.That(manager.GetBuffer<ClipState>(entity)[0].Weight, Is.EqualTo(0.65f).Within(1e-4f));
            }
            finally
            {
                DisposeAssets(skeleton, clips, masks, skin);
            }
        }

        static unsafe byte[] SerializeReactionClip(TimelineReactionClip clip)
        {
            var bytes = new byte[UnsafeUtility.SizeOf<TimelineReactionClip>()];
            fixed (byte* ptr = bytes)
                UnsafeUtility.CopyStructureToPtr(ref clip, ptr);
            return bytes;
        }

        [Test]
        public void GeneratedTimelineReactionClearsSuppressionAndRespectsRagdollOwnership()
        {
            BuildSharedRigAndClips(8, 2, 5, out var skeleton, out var clips, out var masks, out var skin);
            using var world = new World("SA.Layers.Tests.GeneratedReaction");
            var library = new TlLibrary(LibrarySettings.Default);
            var blobs = new List<BlobAssetReference<TlTimelineBlob>>();
            try
            {
                var manager = world.EntityManager;
                var catalog = LibraryBake.Kinds(new[] { typeof(TimelineReactionKind).Assembly });
                var manifest = LibraryBake.Manifest(Array.Empty<string>(), Array.Empty<string>(), 60);

                var singleTl = new TypedTimeline { Name = "impulse_only", Duration = 12, Loops = false };
                var singleTrack = new TypedTrack { Type = typeof(TlNoSettings<TimelineReactionClip>) };
                singleTrack.Clips.Add(new TypedClip
                {
                    Type = typeof(TimelineReactionClip),
                    Start = 0,
                    End = 6,
                    Data = SerializeReactionClip(new TimelineReactionClip { PhysicsWeight = 0f, HitImpulseWeight = 0.6f, TriggerRagdoll = false })
                });
                singleTl.Tracks.Add(singleTrack);

                var overlapTl = new TypedTimeline { Name = "overlap_react", Duration = 14, Loops = false };
                var physicsTrack = new TypedTrack { Type = typeof(TlNoSettings<TimelineReactionClip>) };
                physicsTrack.Clips.Add(new TypedClip
                {
                    Type = typeof(TimelineReactionClip),
                    Start = 0,
                    End = 6,
                    Data = SerializeReactionClip(new TimelineReactionClip { PhysicsWeight = 0.5f, HitImpulseWeight = 0f, TriggerRagdoll = false })
                });
                var impulseTrack = new TypedTrack { Type = typeof(TlNoSettings<TimelineReactionClip>) };
                impulseTrack.Clips.Add(new TypedClip
                {
                    Type = typeof(TimelineReactionClip),
                    Start = 3,
                    End = 10,
                    Data = SerializeReactionClip(new TimelineReactionClip { PhysicsWeight = 0f, HitImpulseWeight = 0.6f, TriggerRagdoll = false })
                });
                overlapTl.Tracks.Add(physicsTrack);
                overlapTl.Tracks.Add(impulseTrack);

                var singleBytes = LibraryBake.BakeTyped(singleTl, manifest);
                var overlapBytes = LibraryBake.BakeTyped(overlapTl, manifest);
                blobs.Add(TlTimelineBlobs.Create(new Hash128(3, 0, 0, 1), 60, singleTl.Name, singleBytes,
                    LibraryBake.KindPayload(singleTl.Name, singleBytes, catalog), null, null, null));
                blobs.Add(TlTimelineBlobs.Create(new Hash128(3, 0, 0, 2), 60, overlapTl.Name, overlapBytes,
                    LibraryBake.KindPayload(overlapTl.Name, overlapBytes, catalog), null, null, null));
                var errors = new List<string>();
                Assert.That(library.Add(blobs, errors), Is.True, string.Join("\n", errors));

                var published = library.Publish(manager);
                var reach = world.CreateSystem<TlKindReachSystem>();
                var tlTick = world.CreateSystem<TimelineKindTickSystem>();
                var apply = world.CreateSystem<TlKindSystem<TlAuto_SA_Tl_Jobs>>();
                var bridge = world.CreateSystem<PostAnimBridgeSystem>();
                var director = world.CreateSystem<LayeredDirectorSystem>();

                Entity CreateActor()
                {
                    var types = new List<ComponentType>
                    {
                        typeof(Rig),
                        typeof(LocalTransform),
                        typeof(MotionBlackboard),
                        typeof(Ragdoll),
                        typeof(TimelineReactionState),
                        typeof(global::Tl.Unity.Playback),
                        typeof(TimelineRequest),
                        typeof(TimelinePlaying)
                    };
                    foreach (var t in TimelineReactionKindKind.Types)
                        if (!types.Contains(t))
                            types.Add(t);

                    var e = manager.CreateEntity(types.ToArray());
                    manager.SetComponentEnabled<TimelinePlaying>(e, false);
                    TimelineReactionKindKind.Init(manager, e);
                    manager.SetComponentData(e, new Rig { Value = skeleton });
                    manager.SetComponentData(e, LocalTransform.Identity);
                    manager.SetComponentData(e, MotionBlackboard.Default);
                    manager.SetComponentData(e, new Ragdoll { Mode = RagdollMode.Tracking, MaxStrength = 100f, Strength = 85f, Spawned = 1 });
                    manager.AddBuffer<RagdollHit>(e);
                    var clipBuf = manager.AddBuffer<ClipAsset>(e);
                    foreach (var c in clips) clipBuf.Add(c);
                    var maskBuf = manager.AddBuffer<MaskAsset>(e);
                    foreach (var m in masks) maskBuf.Add(m);
                    manager.AddBuffer<ClipState>(e);
                    var cmds = manager.AddBuffer<LayerCommand>(e);
                    cmds.Add(new LayerCommand
                    {
                        Slot = AnimationLayerSlot.AimLookAt,
                        Clip = Names.ClipAt(clips, 1),
                        MaskMode = LayerMaskMode.UpperBody,
                        Mode = global::SA.ClipMode.Override,
                        Wrap = global::SA.Wrap.Loop,
                        Weight = 1f,
                        BlendSeconds = 0f,
                        Speed = 1f,
                        Active = 1
                    });
                    return e;
                }

                var actorA = CreateActor();
                var actorB = CreateActor();

                manager.GetBuffer<TimelineRequest>(actorA).Add(TimelineRequest.Start(0, 1, 0));

                void StepAll(int step)
                {
                    world.SetTime(new TimeData((step + 1) / 60.0, 1f / 60f));
                    manager.SetComponentData(published, new TimelineStep { Forward = true });
                    reach.Update(world.Unmanaged);
                    tlTick.Update(world.Unmanaged);
                    apply.Update(world.Unmanaged);
                    bridge.Update(world.Unmanaged);
                    director.Update(world.Unmanaged);
                    manager.CompleteAllTrackedJobs();
                }

                for (var tick = 0; tick <= 4; tick++)
                    StepAll(tick);

                Assert.That(manager.GetComponentData<TimelineReactionState>(actorA).Active, Is.True);
                Assert.That(manager.GetComponentData<MotionBlackboard>(actorA).TimelineHitReactionWeight, Is.EqualTo(0.6f).Within(1e-4f));
                Assert.That(manager.GetBuffer<ClipState>(actorA)[0].Weight, Is.EqualTo(0.58f).Within(1e-4f));
                Assert.That(manager.GetComponentData<Ragdoll>(actorA).Strength, Is.EqualTo(85f).Within(1e-4f));

                for (var tick = 5; tick <= 8; tick++)
                    StepAll(tick);

                Assert.That(manager.GetComponentData<TimelineReactionState>(actorA).Active, Is.False);
                Assert.That(manager.GetComponentData<MotionBlackboard>(actorA).TimelineHitReactionWeight, Is.EqualTo(0f).Within(1e-5f));
                Assert.That(manager.GetBuffer<ClipState>(actorA)[0].Weight, Is.EqualTo(1f).Within(1e-4f));
                Assert.That(manager.GetComponentData<Ragdoll>(actorA).Strength, Is.EqualTo(85f).Within(1e-4f));

                manager.GetBuffer<TimelineRequest>(actorB).Add(TimelineRequest.Start(1, 2, 0));

                for (var tick = 9; tick <= 11; tick++)
                    StepAll(tick);
                Assert.That(manager.GetComponentData<Ragdoll>(actorB).Strength, Is.EqualTo(42.5f).Within(1e-4f));
                Assert.That(manager.GetComponentData<MotionBlackboard>(actorB).TimelineHitReactionWeight, Is.EqualTo(0f));
                Assert.That(manager.GetBuffer<ClipState>(actorB)[0].Weight, Is.EqualTo(1f).Within(1e-4f));

                for (var tick = 12; tick <= 13; tick++)
                    StepAll(tick);
                Assert.That(manager.GetComponentData<Ragdoll>(actorB).Strength, Is.EqualTo(42.5f).Within(1e-4f));
                Assert.That(manager.GetComponentData<MotionBlackboard>(actorB).TimelineHitReactionWeight, Is.EqualTo(0.6f).Within(1e-4f));
                Assert.That(manager.GetBuffer<ClipState>(actorB)[0].Weight, Is.EqualTo(0.58f).Within(1e-4f));

                for (var tick = 14; tick <= 16; tick++)
                    StepAll(tick);
                Assert.That(manager.GetComponentData<TimelineReactionState>(actorB).Active, Is.True);
                Assert.That(manager.GetComponentData<Ragdoll>(actorB).Strength, Is.EqualTo(85f).Within(1e-4f));
                Assert.That(manager.GetComponentData<MotionBlackboard>(actorB).TimelineHitReactionWeight, Is.EqualTo(0.6f).Within(1e-4f));
                Assert.That(manager.GetBuffer<ClipState>(actorB)[0].Weight, Is.EqualTo(0.58f).Within(1e-4f));

                for (var tick = 17; tick <= 20; tick++)
                    StepAll(tick);
                Assert.That(manager.GetComponentData<TimelineReactionState>(actorB).Active, Is.False);
                Assert.That(manager.GetComponentData<MotionBlackboard>(actorB).TimelineHitReactionWeight, Is.EqualTo(0f).Within(1e-5f));
                Assert.That(manager.GetBuffer<ClipState>(actorB)[0].Weight, Is.EqualTo(1f).Within(1e-4f));
                Assert.That(manager.GetComponentData<Ragdoll>(actorB).Strength, Is.EqualTo(85f).Within(1e-4f));
            }
            finally
            {
                world.EntityManager.CompleteAllTrackedJobs();
                foreach (var b in blobs)
                    if (b.IsCreated)
                        b.Dispose();
                library.Dispose();
                DisposeAssets(skeleton, clips, masks, skin);
            }
        }

        [Test]
        public void TimelinePlayClipAndLayeredRestartDoNotCompleteMotionWarp()
        {
            BuildSharedRigAndClips(4, 1, 1, out var skeleton, out var clips, out var masks, out var skin);
            using var world = new World("SA.Layers.Tests.TimelineRestartWarp");
            try
            {
                var manager = world.EntityManager;
                var tlClipSys = world.CreateSystem<TimelineClipSystem>();
                var warpSys = world.CreateSystem<MotionWarpSystem>();
                var watchClip = Names.ClipAt(clips, 0);
                var clipRef = new AnimationClipRef { AssetX = 7, AssetY = 8, AssetZ = 9, AssetW = 10, LocalId = 101, Loops = true };
                var clipSrc = new ClipSource { AssetX = 7, AssetY = 8, AssetZ = 9, AssetW = 10, LocalId = 101, Loop = true, HasLoopMetadata = true };

                var entity = manager.CreateEntity(typeof(LocalTransform), typeof(MotionWarpTarget), typeof(TimelineClip));
                manager.SetComponentData(entity, LocalTransform.Identity);
                manager.SetComponentData(entity, new TimelineClip { Clip = clipRef, BlendSeconds = 0f, Loop = true, Requests = 0u, Played = 0u });
                var clipBuf = manager.AddBuffer<ClipAsset>(entity);
                foreach (var c in clips) clipBuf.Add(c);
                var srcBuf = manager.AddBuffer<ClipSource>(entity);
                srcBuf.Add(clipSrc);
                manager.SetComponentData(entity, new MotionWarpTarget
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
                var states = manager.AddBuffer<ClipState>(entity);
                states.Add(new ClipState { Clip = watchClip, Layer = 0, Wrap = global::SA.Wrap.Loop, Phase = 0.99f, Weight = 1f, Fade = 1f, Speed = 1f });

                world.SetTime(new TimeData(0.01f, 0.01f));
                warpSys.Update(world.Unmanaged);
                manager.CompleteAllTrackedJobs();

                var tl = manager.GetComponentData<TimelineClip>(entity);
                tl.Requests = 1u;
                manager.SetComponentData(entity, tl);

                world.SetTime(new TimeData(0.02f, 0.01f));
                tlClipSys.Update(world.Unmanaged);
                warpSys.Update(world.Unmanaged);
                manager.CompleteAllTrackedJobs();

                Assert.That(manager.GetBuffer<ClipState>(entity)[0].Phase, Is.EqualTo(0f).Within(1e-4f));
                Assert.That(manager.GetComponentData<LocalTransform>(entity).Position.x, Is.EqualTo(0f).Within(1e-5f));

                var wrapStates = manager.GetBuffer<ClipState>(entity);
                var ws = wrapStates[0];
                ws.Phase = 0.99f;
                wrapStates[0] = ws;
                var warpTarget = manager.GetComponentData<MotionWarpTarget>(entity);
                warpTarget.Initialized = 0;
                manager.SetComponentData(entity, warpTarget);

                world.SetTime(new TimeData(0.03f, 0.01f));
                warpSys.Update(world.Unmanaged);
                manager.CompleteAllTrackedJobs();

                wrapStates = manager.GetBuffer<ClipState>(entity);
                var clipSpan = manager.GetBuffer<ClipAsset>(entity).AsNativeArray().AsReadOnlySpan();
                Playback.Step(ref wrapStates, clipSpan, 0.01f);
                Assert.That(wrapStates[0].Phase, Is.EqualTo(0f).Within(1e-4f));

                world.SetTime(new TimeData(0.04f, 0.01f));
                warpSys.Update(world.Unmanaged);
                manager.CompleteAllTrackedJobs();
                Assert.That(manager.GetComponentData<LocalTransform>(entity).Position.x, Is.EqualTo(2f).Within(1e-3f));

                manager.SetComponentEnabled<MotionWarpTarget>(entity, false);

                var layeredEntity = manager.CreateEntity(typeof(LocalTransform), typeof(MotionWarpTarget), typeof(TimelineLayeredClip));
                manager.SetComponentData(layeredEntity, LocalTransform.Identity);
                manager.SetComponentData(layeredEntity, new TimelineLayeredClip());
                var lClips = manager.AddBuffer<ClipAsset>(layeredEntity);
                foreach (var c in clips) lClips.Add(c);
                var lSrcs = manager.AddBuffer<ClipSource>(layeredEntity);
                lSrcs.Add(clipSrc);
                var lMasks = manager.AddBuffer<MaskAsset>(layeredEntity);
                foreach (var m in masks) lMasks.Add(m);
                manager.SetComponentData(layeredEntity, new MotionWarpTarget
                {
                    TargetPosition = new float3(2f, 0f, 0f),
                    TargetRotation = quaternion.identity,
                    WatchLayer = 1,
                    WatchClip = watchClip,
                    StartPhase = 0.8f,
                    EndPhase = 1.0f,
                    WarpTranslation = 1,
                    WarpRotation = 0
                });
                var lStates = manager.AddBuffer<ClipState>(layeredEntity);
                lStates.Add(new ClipState { Clip = watchClip, Layer = 1, Wrap = global::SA.Wrap.Loop, Phase = 0.99f, Weight = 1f, Fade = 1f, Speed = 1f });

                world.SetTime(new TimeData(0.05f, 0.01f));
                warpSys.Update(world.Unmanaged);
                manager.CompleteAllTrackedJobs();

                var layered = manager.GetComponentData<TimelineLayeredClip>(layeredEntity);
                LayeredPlayKind.Apply(LayeredClipTrack.PlayRequestOf(new LayeredClip
                {
                    Clip = clipRef,
                    Layer = 1,
                    MaskMode = LayerMaskMode.FullBody,
                    Weight = 1f,
                    BlendSeconds = 0f,
                    Speed = 1f,
                    End = ClipEnd.Loop,
                    Synced = false
                }, true), ref layered);
                manager.SetComponentData(layeredEntity, layered);

                world.SetTime(new TimeData(0.06f, 0.01f));
                tlClipSys.Update(world.Unmanaged);
                warpSys.Update(world.Unmanaged);
                manager.CompleteAllTrackedJobs();

                Assert.That(manager.GetBuffer<ClipState>(layeredEntity)[0].Phase, Is.EqualTo(0f).Within(1e-4f));
                Assert.That(manager.GetComponentData<LocalTransform>(layeredEntity).Position.x, Is.EqualTo(0f).Within(1e-5f));
            }
            finally
            {
                DisposeAssets(skeleton, clips, masks, skin);
            }
        }

        [Test]
        public void RejectedTimelineRequestsPreserveMotionWarpWrap()
        {
            BuildSharedRigAndClips(4, 1, 2, out var skeleton, out var clips, out var masks, out var skin);
            using var world = new World("SA.Layers.Tests.RejectedTimelineWarp");
            try
            {
                var manager = world.EntityManager;
                var tlClipSys = world.CreateSystem<TimelineClipSystem>();
                var warpSys = world.CreateSystem<MotionWarpSystem>();
                var watchClip = Names.ClipAt(clips, 0);
                var clipRef = new AnimationClipRef { AssetX = 7, AssetY = 8, AssetZ = 9, AssetW = 10, LocalId = 101, Loops = true };
                var missingRef = new AnimationClipRef { AssetX = 7, AssetY = 8, AssetZ = 9, AssetW = 10, LocalId = 999, Loops = true };
                var clipSrc = new ClipSource { AssetX = 7, AssetY = 8, AssetZ = 9, AssetW = 10, LocalId = 101, Loop = true, HasLoopMetadata = true };

                var layeredEntity = manager.CreateEntity(typeof(LocalTransform), typeof(MotionWarpTarget), typeof(TimelineLayeredClip));
                manager.SetComponentData(layeredEntity, LocalTransform.Identity);
                manager.SetComponentData(layeredEntity, new TimelineLayeredClip());
                var lClips = manager.AddBuffer<ClipAsset>(layeredEntity);
                foreach (var c in clips) lClips.Add(c);
                var lSrcs = manager.AddBuffer<ClipSource>(layeredEntity);
                lSrcs.Add(clipSrc);
                var lMasks = manager.AddBuffer<MaskAsset>(layeredEntity);
                foreach (var m in masks) lMasks.Add(m);
                manager.SetComponentData(layeredEntity, new MotionWarpTarget
                {
                    TargetPosition = new float3(2f, 0f, 0f),
                    TargetRotation = quaternion.identity,
                    WatchLayer = 1,
                    WatchClip = watchClip,
                    StartPhase = 0.8f,
                    EndPhase = 1.0f,
                    WarpTranslation = 1,
                    WarpRotation = 0
                });
                var lStates = manager.AddBuffer<ClipState>(layeredEntity);
                lStates.Add(new ClipState { Clip = watchClip, Layer = 1, Wrap = global::SA.Wrap.Loop, Phase = 0.99f, Weight = 1f, Fade = 1f, Speed = 1f });

                world.SetTime(new TimeData(0.01f, 0.01f));
                warpSys.Update(world.Unmanaged);
                manager.CompleteAllTrackedJobs();

                var layered = manager.GetComponentData<TimelineLayeredClip>(layeredEntity);
                LayeredPlayKind.Apply(LayeredClipTrack.PlayRequestOf(new LayeredClip
                {
                    Clip = clipRef,
                    Layer = 1,
                    MaskMode = LayerMaskMode.ArmsOnly,
                    Weight = 1f,
                    BlendSeconds = 0f,
                    Speed = 1f,
                    End = ClipEnd.Loop,
                    Synced = false
                }, true), ref layered);
                manager.SetComponentData(layeredEntity, layered);

                lStates = manager.GetBuffer<ClipState>(layeredEntity);
                var lClipSpan = manager.GetBuffer<ClipAsset>(layeredEntity).AsNativeArray().AsReadOnlySpan();
                Playback.Step(ref lStates, lClipSpan, 0.01f);
                Assert.That(lStates[0].Phase, Is.EqualTo(0f).Within(1e-4f));

                LogAssert.Expect(LogType.Warning, "SA: Requested LayerMaskMode mask was not found on this character rig.");
                world.SetTime(new TimeData(0.02f, 0.01f));
                tlClipSys.Update(world.Unmanaged);
                warpSys.Update(world.Unmanaged);
                manager.CompleteAllTrackedJobs();

                var slot1 = manager.GetComponentData<TimelineLayeredClip>(layeredEntity).Slot1;
                Assert.That(slot1.Played, Is.EqualTo(1u));
                Assert.That(slot1.AppliedRestarts, Is.EqualTo(0u));
                Assert.That(manager.GetComponentData<LocalTransform>(layeredEntity).Position.x, Is.EqualTo(2f).Within(1e-3f));

                manager.SetComponentEnabled<MotionWarpTarget>(layeredEntity, false);

                var tlEntity = manager.CreateEntity(typeof(LocalTransform), typeof(MotionWarpTarget), typeof(TimelineClip));
                manager.SetComponentData(tlEntity, LocalTransform.Identity);
                manager.SetComponentData(tlEntity, new TimelineClip());
                var tClips = manager.AddBuffer<ClipAsset>(tlEntity);
                foreach (var c in clips) tClips.Add(c);
                var tSrcs = manager.AddBuffer<ClipSource>(tlEntity);
                tSrcs.Add(clipSrc);
                manager.SetComponentData(tlEntity, new MotionWarpTarget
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
                var tStates = manager.AddBuffer<ClipState>(tlEntity);
                tStates.Add(new ClipState { Clip = watchClip, Layer = 0, Wrap = global::SA.Wrap.Loop, Phase = 0.99f, Weight = 1f, Fade = 1f, Speed = 1f });

                world.SetTime(new TimeData(0.03f, 0.01f));
                warpSys.Update(world.Unmanaged);
                manager.CompleteAllTrackedJobs();

                var tl = manager.GetComponentData<TimelineClip>(tlEntity);
                PlayClipKind.Apply(PlayClipTrack.RequestOf(new PlayClip { Clip = missingRef, End = ClipEnd.Loop }, true), ref tl);
                manager.SetComponentData(tlEntity, tl);

                tStates = manager.GetBuffer<ClipState>(tlEntity);
                var tClipSpan = manager.GetBuffer<ClipAsset>(tlEntity).AsNativeArray().AsReadOnlySpan();
                Playback.Step(ref tStates, tClipSpan, 0.01f);
                Assert.That(tStates[0].Phase, Is.EqualTo(0f).Within(1e-4f));

                LogAssert.Expect(LogType.Warning, "This character cannot play this clip yet. Add it to Rig Authoring > Animation packs.");
                world.SetTime(new TimeData(0.04f, 0.01f));
                tlClipSys.Update(world.Unmanaged);
                warpSys.Update(world.Unmanaged);
                manager.CompleteAllTrackedJobs();

                var tlAfter = manager.GetComponentData<TimelineClip>(tlEntity);
                Assert.That(tlAfter.Played, Is.EqualTo(1u));
                Assert.That(tlAfter.AppliedRestarts, Is.EqualTo(0u));
                Assert.That(manager.GetComponentData<LocalTransform>(tlEntity).Position.x, Is.EqualTo(2f).Within(1e-3f));

                manager.SetComponentEnabled<MotionWarpTarget>(tlEntity, false);

                var scrubEntity = manager.CreateEntity(typeof(LocalTransform), typeof(MotionWarpTarget), typeof(TimelineScrubState));
                manager.SetComponentData(scrubEntity, LocalTransform.Identity);
                manager.SetComponentData(scrubEntity, new TimelineScrubState());
                var sClips = manager.AddBuffer<ClipAsset>(scrubEntity);
                foreach (var c in clips) sClips.Add(c);
                var sSrcs = manager.AddBuffer<ClipSource>(scrubEntity);
                sSrcs.Add(clipSrc);
                manager.SetComponentData(scrubEntity, new MotionWarpTarget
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
                var sStates = manager.AddBuffer<ClipState>(scrubEntity);
                sStates.Add(new ClipState { Clip = watchClip, Layer = 0, Wrap = global::SA.Wrap.Loop, Phase = 0.99f, Weight = 1f, Fade = 1f, Speed = 1f });

                world.SetTime(new TimeData(0.05f, 0.01f));
                warpSys.Update(world.Unmanaged);
                manager.CompleteAllTrackedJobs();

                var scrub = manager.GetComponentData<TimelineScrubState>(scrubEntity);
                ScrubClipKind.Apply(ScrubClipTrack.SampleOf(new ScrubClip { Clip = missingRef, Layer = 0, Weight = 1f, StartPhase = 0f, EndPhase = 1f }, 0.25f), ref scrub);
                manager.SetComponentData(scrubEntity, scrub);

                sStates = manager.GetBuffer<ClipState>(scrubEntity);
                var sClipSpan = manager.GetBuffer<ClipAsset>(scrubEntity).AsNativeArray().AsReadOnlySpan();
                Playback.Step(ref sStates, sClipSpan, 0.01f);
                Assert.That(sStates[0].Phase, Is.EqualTo(0f).Within(1e-4f));

                world.SetTime(new TimeData(0.06f, 0.01f));
                tlClipSys.Update(world.Unmanaged);
                warpSys.Update(world.Unmanaged);
                manager.CompleteAllTrackedJobs();

                var scrubAfter = manager.GetComponentData<TimelineScrubState>(scrubEntity);
                Assert.That(scrubAfter.AppliedVersion, Is.EqualTo(1u));
                Assert.That(scrubAfter.AppliedScrubs, Is.EqualTo(0u));
                Assert.That(scrubAfter.Scrubbing, Is.False);
                Assert.That(manager.GetComponentData<LocalTransform>(scrubEntity).Position.x, Is.EqualTo(2f).Within(1e-3f));
            }
            finally
            {
                DisposeAssets(skeleton, clips, masks, skin);
            }
        }

        [Test]
        public void PhysicsWeightClipReconcilesInterveningGameplayStrengthLossAndRespectsZeroStrength()
        {
            using var world = new World("SA.Layers.Tests.PhysicsStrengthReconcile");
            var manager = world.EntityManager;
            var bridge = world.CreateSystem<PostAnimBridgeSystem>();

            var entityA = manager.CreateEntity(typeof(LocalTransform), typeof(MotionBlackboard), typeof(TimelineReactionState), typeof(Ragdoll));
            manager.SetComponentData(entityA, LocalTransform.Identity);
            manager.SetComponentData(entityA, MotionBlackboard.Default);
            manager.SetComponentData(entityA, new Ragdoll { Mode = RagdollMode.Tracking, MaxStrength = 100f, Strength = 85f, Spawned = 1 });
            manager.SetComponentData(entityA, new TimelineReactionState { PhysicsWeight = 0.5f, Active = true, Version = 1 });

            world.SetTime(new TimeData(0.016f, 1f / 60f));
            bridge.Update(world.Unmanaged);
            manager.CompleteAllTrackedJobs();
            Assert.That(manager.GetComponentData<Ragdoll>(entityA).Strength, Is.EqualTo(42.5f).Within(1e-4f));

            var ragdollA = manager.GetComponentData<Ragdoll>(entityA);
            ragdollA.Strength = 32.5f;
            manager.SetComponentData(entityA, ragdollA);

            var rsExitA = manager.GetComponentData<TimelineReactionState>(entityA);
            rsExitA.Active = false;
            rsExitA.PhysicsWeight = 0f;
            rsExitA.Version++;
            manager.SetComponentData(entityA, rsExitA);

            world.SetTime(new TimeData(0.032f, 1f / 60f));
            bridge.Update(world.Unmanaged);
            manager.CompleteAllTrackedJobs();
            Assert.That(manager.GetComponentData<Ragdoll>(entityA).Strength, Is.EqualTo(75f).Within(1e-4f));

            var entityB = manager.CreateEntity(typeof(LocalTransform), typeof(MotionBlackboard), typeof(TimelineReactionState), typeof(Ragdoll));
            manager.SetComponentData(entityB, LocalTransform.Identity);
            manager.SetComponentData(entityB, MotionBlackboard.Default);
            manager.SetComponentData(entityB, new Ragdoll { Mode = RagdollMode.Tracking, MaxStrength = 100f, Strength = 85f, Spawned = 1 });
            manager.SetComponentData(entityB, new TimelineReactionState { PhysicsWeight = 0.5f, Active = true, Version = 1 });

            world.SetTime(new TimeData(0.048f, 1f / 60f));
            bridge.Update(world.Unmanaged);
            manager.CompleteAllTrackedJobs();
            Assert.That(manager.GetComponentData<Ragdoll>(entityB).Strength, Is.EqualTo(42.5f).Within(1e-4f));

            var ragdollB = manager.GetComponentData<Ragdoll>(entityB);
            ragdollB.Strength = 32.5f;
            manager.SetComponentData(entityB, ragdollB);

            var rsContB = manager.GetComponentData<TimelineReactionState>(entityB);
            rsContB.Version++;
            manager.SetComponentData(entityB, rsContB);

            world.SetTime(new TimeData(0.064f, 1f / 60f));
            bridge.Update(world.Unmanaged);
            manager.CompleteAllTrackedJobs();
            Assert.That(manager.GetComponentData<Ragdoll>(entityB).Strength, Is.EqualTo(37.5f).Within(1e-4f));

            var rsExitB = manager.GetComponentData<TimelineReactionState>(entityB);
            rsExitB.Active = false;
            rsExitB.PhysicsWeight = 0f;
            rsExitB.Version++;
            manager.SetComponentData(entityB, rsExitB);

            world.SetTime(new TimeData(0.080f, 1f / 60f));
            bridge.Update(world.Unmanaged);
            manager.CompleteAllTrackedJobs();
            Assert.That(manager.GetComponentData<Ragdoll>(entityB).Strength, Is.EqualTo(75f).Within(1e-4f));

            var entityC = manager.CreateEntity(typeof(LocalTransform), typeof(MotionBlackboard), typeof(TimelineReactionState), typeof(Ragdoll));
            manager.SetComponentData(entityC, LocalTransform.Identity);
            manager.SetComponentData(entityC, MotionBlackboard.Default);
            manager.SetComponentData(entityC, new Ragdoll { Mode = RagdollMode.Tracking, MaxStrength = 100f, Strength = 85f, Spawned = 1 });
            manager.SetComponentData(entityC, new TimelineReactionState { PhysicsWeight = 0.5f, Active = true, Version = 1 });

            world.SetTime(new TimeData(0.096f, 1f / 60f));
            bridge.Update(world.Unmanaged);
            manager.CompleteAllTrackedJobs();
            Assert.That(manager.GetComponentData<Ragdoll>(entityC).Strength, Is.EqualTo(42.5f).Within(1e-4f));

            var ragdollC = manager.GetComponentData<Ragdoll>(entityC);
            ragdollC.Strength = 0f;
            manager.SetComponentData(entityC, ragdollC);

            var rsExitC = manager.GetComponentData<TimelineReactionState>(entityC);
            rsExitC.Active = false;
            rsExitC.PhysicsWeight = 0f;
            rsExitC.Version++;
            manager.SetComponentData(entityC, rsExitC);

            world.SetTime(new TimeData(0.112f, 1f / 60f));
            bridge.Update(world.Unmanaged);
            manager.CompleteAllTrackedJobs();
            Assert.That(manager.GetComponentData<Ragdoll>(entityC).Strength, Is.EqualTo(0f).Within(1e-5f));

            var entityZero = manager.CreateEntity(typeof(LocalTransform), typeof(MotionBlackboard), typeof(TimelineReactionState), typeof(Ragdoll));
            manager.SetComponentData(entityZero, LocalTransform.Identity);
            manager.SetComponentData(entityZero, MotionBlackboard.Default);
            manager.SetComponentData(entityZero, new Ragdoll { Mode = RagdollMode.Tracking, MaxStrength = 100f, Strength = 0f, Spawned = 1 });
            manager.SetComponentData(entityZero, new TimelineReactionState { PhysicsWeight = 0.5f, Active = true, Version = 1 });

            world.SetTime(new TimeData(0.128f, 1f / 60f));
            bridge.Update(world.Unmanaged);
            manager.CompleteAllTrackedJobs();
            Assert.That(manager.GetComponentData<Ragdoll>(entityZero).Strength, Is.EqualTo(0f).Within(1e-5f));

            var rsExitZero = manager.GetComponentData<TimelineReactionState>(entityZero);
            rsExitZero.Active = false;
            rsExitZero.PhysicsWeight = 0f;
            rsExitZero.Version++;
            manager.SetComponentData(entityZero, rsExitZero);

            world.SetTime(new TimeData(0.144f, 1f / 60f));
            bridge.Update(world.Unmanaged);
            manager.CompleteAllTrackedJobs();
            Assert.That(manager.GetComponentData<Ragdoll>(entityZero).Strength, Is.EqualTo(0f).Within(1e-5f));
        }
    }
}
