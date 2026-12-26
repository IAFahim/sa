using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Text.RegularExpressions;
using NUnit.Framework;
using SA.Animation;
using SA.Editor;
using SA.IK;
using SA.Layers.Editor;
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
using Unity.Physics;
using Unity.Transforms;
using UnityEngine;
using UnityEngine.TestTools;
using Hash128 = Unity.Entities.Hash128;
using Material = UnityEngine.Material;
using Mesh = UnityEngine.Mesh;

namespace SA.Layers.Tests
{
    public sealed class MotionMatchingV2IntegrationTests
    {
        static void BuildMirroredHumanoidRigAndClips(
            out BlobAssetReference<RigBlob> skeleton,
            out ClipAsset[] clips,
            out MaskAsset[] masks,
            out BlobAssetReference<SkinBlob> skin,
            out MotionRigBones rigBones)
        {
            const int boneCount = 5;
            using (var builder = new BlobBuilder(Allocator.Temp))
            {
                ref var rig = ref builder.ConstructRoot<RigBlob>();
                rig.Id = new Hash128(771u, 1u, 2u, 3u);
                var bones = builder.Allocate(ref rig.Bones, boneCount);
                bones[0] = new Bone { Parent = -1, Rest = BonePose.Identity, NameHash = Names.Hash(new FixedString64Bytes("Root")) };
                bones[1] = new Bone { Parent = 0, Rest = new BonePose { Position = new float3(0f, 0.96f, 0f), Rotation = quaternion.identity, Scale = new float3(1f) }, NameHash = Names.Hash(new FixedString64Bytes("Hips")) };
                bones[2] = new Bone { Parent = 1, Rest = new BonePose { Position = new float3(0f, 0.45f, 0f), Rotation = quaternion.identity, Scale = new float3(1f) }, NameHash = Names.Hash(new FixedString64Bytes("Chest")) };
                bones[3] = new Bone { Parent = 1, Rest = new BonePose { Position = new float3(-0.15f, -0.90f, 0f), Rotation = quaternion.identity, Scale = new float3(1f) }, NameHash = Names.Hash(new FixedString64Bytes("LeftFoot")) };
                bones[4] = new Bone { Parent = 1, Rest = new BonePose { Position = new float3(0.15f, -0.90f, 0f), Rotation = quaternion.identity, Scale = new float3(1f) }, NameHash = Names.Hash(new FixedString64Bytes("RightFoot")) };

                var parents = new int[] { -1, 0, 1, 1, 1 };
                var rests = new BonePose[boneCount];
                var frames = new quaternion[boneCount];
                for (var b = 0; b < boneCount; b++)
                {
                    rests[b] = bones[b].Rest;
                    frames[b] = quaternion.identity;
                }
                var partners = new int[] { 0, 1, 2, 4, 3 };
                var mirrorTable = new BoneMirror[boneCount];
                Mirroring.Build(parents, rests, frames, partners, mirrorTable);
                var mirArr = builder.Allocate(ref rig.Mirror, boneCount);
                for (var b = 0; b < boneCount; b++)
                    mirArr[b] = mirrorTable[b];

                skeleton = builder.CreateBlobAssetReference<RigBlob>(Allocator.Persistent);
            }

            rigBones = new MotionRigBones
            {
                RootBone = 0,
                PelvisBone = 1,
                ChestBone = 2,
                LeftFootBone = 3,
                RightFootBone = 4
            };

            const int framesPerClip = 16;
            clips = new ClipAsset[3];
            for (var c = 0; c < 3; c++)
            {
                using var cb = new BlobBuilder(Allocator.Temp);
                ref var clip = ref cb.ConstructRoot<Clip>();
                clip.Id = new Hash128(772u, (uint)c, 5u, 1u);
                clip.RigId = skeleton.Value.Id;
                clip.NameHash = (uint)(600 + c);
                clip.Duration = 0.8f;
                clip.FrameCount = framesPerClip;
                var samples = cb.Allocate(ref clip.Samples, framesPerClip * boneCount);
                for (var f = 0; f < framesPerClip; f++)
                {
                    var phase = f / (float)(framesPerClip - 1);
                    var angle = phase * math.PI * 2f;
                    var stride = 0.35f * math.sin(angle);
                    var swingLeft = math.max(0f, 0.14f * math.cos(angle));
                    var swingRight = math.max(0f, -0.14f * math.cos(angle));
                    var chestTurn = c == 1 ? -0.35f : (c == 2 ? 0.45f : 0f);

                    samples[f * boneCount + 0] = BonePose.Identity;
                    samples[f * boneCount + 1] = new BonePose
                    {
                        Position = new float3(0f, 0.96f + 0.02f * math.sin(angle * 2f), 0f),
                        Rotation = quaternion.RotateY(chestTurn * 0.3f),
                        Scale = new float3(1f)
                    };
                    samples[f * boneCount + 2] = new BonePose
                    {
                        Position = new float3(0f, 0.45f, 0f),
                        Rotation = quaternion.RotateY(chestTurn),
                        Scale = new float3(1f)
                    };
                    samples[f * boneCount + 3] = new BonePose
                    {
                        Position = new float3(-0.15f, -0.90f + swingLeft, c == 1 ? stride + 0.08f : stride),
                        Rotation = quaternion.identity,
                        Scale = new float3(1f)
                    };
                    samples[f * boneCount + 4] = new BonePose
                    {
                        Position = new float3(0.15f, -0.90f + swingRight, -stride),
                        Rotation = quaternion.identity,
                        Scale = new float3(1f)
                    };
                }
                var reference = cb.Allocate(ref clip.Reference, boneCount);
                for (var b = 0; b < boneCount; b++)
                    reference[b] = samples[b];
                clips[c] = new ClipAsset { Value = cb.CreateBlobAssetReference<Clip>(Allocator.Persistent), NameHash = clip.NameHash };
            }

            masks = new MaskAsset[1];
            using (var mb = new BlobBuilder(Allocator.Temp))
            {
                ref var mask = ref mb.ConstructRoot<BoneMask>();
                mask.Id = new Hash128(773u, 0u, 5u, 1u);
                mask.RigId = skeleton.Value.Id;
                mask.NameHash = Names.Hash(new FixedString64Bytes("FullBody"));
                var w = mb.Allocate(ref mask.Weights, boneCount);
                for (var b = 0; b < boneCount; b++)
                    w[b] = 1f;
                masks[0] = new MaskAsset { Value = mb.CreateBlobAssetReference<BoneMask>(Allocator.Persistent) };
            }

            using (var sb = new BlobBuilder(Allocator.Temp))
            {
                ref var s = ref sb.ConstructRoot<SkinBlob>();
                s.Id = new Hash128(774u, 5u, 1u, 1u);
                s.MeshFromRig = PoseAlgebra.Affine(BonePose.Identity);
                var skinBones = sb.Allocate(ref s.Bones, boneCount);
                var bindposes = sb.Allocate(ref s.Bindposes, boneCount);
                for (var b = 0; b < boneCount; b++)
                {
                    skinBones[b] = b;
                    bindposes[b] = PoseAlgebra.Affine(new BonePose { Position = new float3(0f, -0.1f * b, 0f), Rotation = quaternion.identity, Scale = new float3(1f) });
                }
                var inf = sb.Allocate(ref s.Influences, 4);
                for (var v = 0; v < 4; v++)
                    inf[v] = new uint4((uint)(v % boneCount), 0u, 65535u, 0u);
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
        public unsafe void MotionDatabaseBuilderBakesValidV2BvhAndMatchesLinear()
        {
            BuildMirroredHumanoidRigAndClips(out var skeleton, out var clips, out var masks, out var skin, out var rigBones);
            BlobAssetReference<MotionDatabaseBlob> dbBlob = default;
            try
            {
                var specs = new[]
                {
                    new MotionClipSpec
                    {
                        ClipIndex = 0,
                        Tags = 1u,
                        AllowMirror = 1,
                        Looping = 1,
                        UseFallbackVelocity = 1,
                        FallbackPlanarVelocity = new float2(0f, 3.0f),
                        FallbackTurnRateRadians = 0f
                    },
                    new MotionClipSpec
                    {
                        ClipIndex = 1,
                        Tags = 1u,
                        AllowMirror = 1,
                        Looping = 1,
                        UseFallbackVelocity = 1,
                        FallbackPlanarVelocity = new float2(0f, 2.5f),
                        FallbackTurnRateRadians = -1.2f
                    },
                    new MotionClipSpec
                    {
                        ClipIndex = 2,
                        Tags = 2u,
                        AllowMirror = 0,
                        Looping = 0,
                        UseFallbackVelocity = 1,
                        FallbackPlanarVelocity = new float2(4.0f, 0f),
                        FallbackTurnRateRadians = 0f,
                        ExcludeStartSeconds = 0.05f,
                        ExcludeEndSeconds = 0.05f
                    }
                };

                var settings = MotionDatabaseBuildSettings.Default;
                settings.RigBones = rigBones;
                dbBlob = MotionDatabaseBuilder.Build(ref skeleton.Value, clips, specs, settings, Allocator.Persistent);

                Assert.That(dbBlob.IsCreated, Is.True);
                ref var blob = ref dbBlob.Value;
                Assert.That(blob.StandardizedFeatures.Length, Is.GreaterThan(80));
                Assert.That(blob.FrameMeta.Length, Is.EqualTo(blob.StandardizedFeatures.Length));
                Assert.That(blob.BvhNodes.Length, Is.GreaterThan(1));

                var hasMirror = false;
                var hasDoNotUse = false;
                var hasPlanted = false;
                for (var i = 0; i < blob.FrameMeta.Length; i++)
                {
                    var flags = blob.FrameMeta[i].Flags;
                    if ((flags & MotionFrameFlags.Mirrored) != 0) hasMirror = true;
                    if ((flags & MotionFrameFlags.DoNotUse) != 0) hasDoNotUse = true;
                    if ((flags & (MotionFrameFlags.LeftFootPlanted | MotionFrameFlags.RightFootPlanted)) != 0) hasPlanted = true;
                }
                Assert.That(hasMirror, Is.True);
                Assert.That(hasDoNotUse, Is.True);
                Assert.That(hasPlanted, Is.True);

                var stdSpan = new ReadOnlySpan<MotionFeature32>(UnsafeUtility.AddressOf(ref blob.StandardizedFeatures[0]), blob.StandardizedFeatures.Length);
                var metaSpan = new ReadOnlySpan<MotionFrameMeta>(UnsafeUtility.AddressOf(ref blob.FrameMeta[0]), blob.FrameMeta.Length);
                var bvhSpan = new ReadOnlySpan<MotionBvhNode>(UnsafeUtility.AddressOf(ref blob.BvhNodes[0]), blob.BvhNodes.Length);

                var rightTurnQuery = new MotionFeature32
                {
                    TrajPosNear = new Float2(0.1f, 0.48f),
                    TrajPosMid = new Float2(0.3f, 0.9f),
                    TrajPosFar = new Float2(0.65f, 1.3f),
                    TrajDirNear = TrajectoryMath.PlanarDirection(0.24f),
                    TrajDirMid = TrajectoryMath.PlanarDirection(0.48f),
                    TrajDirFar = TrajectoryMath.PlanarDirection(0.72f),
                    PlanarVelocity = new Float2(0f, 2.5f),
                    ChestDirection = new Float3(0f, 0f, 1f)
                };

                var lin = MotionDatabaseCore.SearchLinear(rightTurnQuery, stdSpan, metaSpan, blob.Mean, blob.InvStd, MotionDatabaseWeights.Default, 1u, 0u, -1, 0f);
                var bvh = MotionDatabaseCore.SearchBvh(rightTurnQuery, stdSpan, metaSpan, bvhSpan, blob.Mean, blob.InvStd, MotionDatabaseWeights.Default, 1u, 0u, -1, 0f, -1);

                Assert.That(bvh.Found, Is.EqualTo((byte)1));
                Assert.That(bvh.CandidateIndex, Is.EqualTo(lin.CandidateIndex));
                Assert.That(bvh.ClipIndex, Is.EqualTo(1));
                Assert.That((bvh.Flags & MotionFrameFlags.Mirrored) != 0, Is.True);
            }
            finally
            {
                if (dbBlob.IsCreated) dbBlob.Dispose();
                DisposeAssets(skeleton, clips, masks, skin);
            }
        }

        [Test]
        public void MotionMatchingV2SelectsMirroredTurnWithLiveGpuPoseContinuity()
        {
            BuildMirroredHumanoidRigAndClips(out var skeleton, out var clips, out var masks, out var skin, out var rigBones);
            BlobAssetReference<MotionDatabaseBlob> dbBlob = default;
            using var world = new World("SA.Layers.Tests.MMv2MirrorGpu");
            try
            {
                var specs = new[]
                {
                    new MotionClipSpec
                    {
                        ClipIndex = 0,
                        Tags = 1u,
                        AllowMirror = 1,
                        Looping = 1,
                        UseFallbackVelocity = 1,
                        FallbackPlanarVelocity = new float2(0f, 3.0f),
                        FallbackTurnRateRadians = 0f
                    },
                    new MotionClipSpec
                    {
                        ClipIndex = 1,
                        Tags = 1u,
                        AllowMirror = 1,
                        Looping = 1,
                        UseFallbackVelocity = 1,
                        FallbackPlanarVelocity = new float2(0f, 2.5f),
                        FallbackTurnRateRadians = -1.3f
                    }
                };
                var settings = MotionDatabaseBuildSettings.Default;
                settings.RigBones = rigBones;
                dbBlob = MotionDatabaseBuilder.Build(ref skeleton.Value, clips, specs, settings, Allocator.Persistent);

                var manager = world.EntityManager;
                var trajectory = world.CreateSystem<TrajectorySystem>();
                var mmSys = world.CreateSystem<MotionMatchingSystem>();
                var director = world.CreateSystem<LayeredDirectorSystem>();
                var playback = world.CreateSystem<PlaybackSystem>();
                var skinning = SystemInfo.graphicsDeviceType != UnityEngine.Rendering.GraphicsDeviceType.Null && SystemInfo.supportsComputeShaders ? world.CreateSystemManaged<SkinningSystem>() : null;

                var entity = manager.CreateEntity(
                    typeof(Rig),
                    typeof(TimeScale),
                    typeof(LocalTransform),
                    typeof(LocalToWorld),
                    typeof(Skin),
                    typeof(SkinBinding),
                    typeof(MotionBlackboard),
                    typeof(MotionDatabaseRef),
                    typeof(MotionQueryBudget));
                RigControl.EnableGpuSkinning(manager, entity);
                manager.SetComponentData(entity, new Rig { Value = skeleton });
                manager.SetComponentData(entity, new TimeScale { Value = 1f });
                manager.SetComponentData(entity, LocalTransform.Identity);
                manager.SetComponentData(entity, new LocalToWorld { Value = float4x4.identity });
                manager.SetComponentData(entity, new Skin { Value = skin, Rig = entity });

                var board = MotionBlackboard.Default;
                board.MoveInput = new float2(0f, 1f);
                board.PlanarVelocity = new float2(0f, 3.0f);
                board.DesiredSpeed = 3.0f;
                board.DesiredFacingRadians = 0f;
                board.RequiredTags = 1u;
                manager.SetComponentData(entity, board);

                manager.SetComponentData(entity, new MotionDatabaseRef
                {
                    Value = dbBlob,
                    Weights = MotionFeatureWeights.Default,
                    QueryIntervalSeconds = 0.08f,
                    DatabaseWeights = MotionDatabaseWeights.Default
                });
                manager.SetComponentData(entity, MotionQueryBudget.Default);

                var clipBuf = manager.AddBuffer<ClipAsset>(entity);
                foreach (var c in clips) clipBuf.Add(c);
                var maskBuf = manager.AddBuffer<MaskAsset>(entity);
                foreach (var m in masks) maskBuf.Add(m);
                manager.AddBuffer<ClipState>(entity);
                manager.AddBuffer<LayerCommand>(entity);
                manager.AddBuffer<TransitionIntent>(entity);

                const float dt = 1f / 60f;
                for (var frame = 0; frame < 6; frame++)
                {
                    world.SetTime(new TimeData((frame + 1) * dt, dt));
                    trajectory.Update(world.Unmanaged);
                    mmSys.Update(world.Unmanaged);
                    director.Update(world.Unmanaged);
                    playback.Update(world.Unmanaged);
                    skinning?.Update();
                    manager.CompleteAllTrackedJobs();
                }

                var afterStraight = manager.GetComponentData<MotionBlackboard>(entity);
                Assert.That(afterStraight.ActiveClipIndex, Is.EqualTo(0));

                var turnBoard = manager.GetComponentData<MotionBlackboard>(entity);
                turnBoard.MoveInput = new float2(1f, 0.3f);
                turnBoard.DesiredSpeed = 2.5f;
                turnBoard.DesiredFacingRadians = 1.15f;
                manager.SetComponentData(entity, turnBoard);

                for (var frame = 6; frame < 10; frame++)
                {
                    world.SetTime(new TimeData((frame + 1) * dt, dt));
                    trajectory.Update(world.Unmanaged);
                    mmSys.Update(world.Unmanaged);
                    director.Update(world.Unmanaged);
                    playback.Update(world.Unmanaged);
                    skinning?.Update();
                    manager.CompleteAllTrackedJobs();
                }

                var afterTurn = manager.GetComponentData<MotionBlackboard>(entity);
                Assert.That(afterTurn.ActiveClipIndex, Is.EqualTo(1));
                Assert.That(afterTurn.ActiveMirrored, Is.EqualTo((byte)1));

                var clip1 = Names.ClipAt(clips, 1);
                var states = manager.GetBuffer<ClipState>(entity);
                var playingIdx = Playback.Find(states, 0, clip1);
                Assert.That(playingIdx, Is.GreaterThanOrEqualTo(0));
                Assert.That(states[playingIdx].Mirror, Is.True);

                if (skinning != null)
                {
                    Assert.That(manager.GetComponentData<SkinBinding>(entity).MatrixBase, Is.GreaterThan(0u));
                }
            }
            finally
            {
                if (dbBlob.IsCreated) dbBlob.Dispose();
                DisposeAssets(skeleton, clips, masks, skin);
            }
        }

        [Test]
        public void MotionQueryBudgetStaggersCrowdQueriesAndTriggersImmediatelyOnTurn()
        {
            BuildMirroredHumanoidRigAndClips(out var skeleton, out var clips, out var masks, out var skin, out var rigBones);
            BlobAssetReference<MotionDatabaseBlob> dbBlob = default;
            using var world = new World("SA.Layers.Tests.Budget");
            try
            {
                var specs = new[]
                {
                    new MotionClipSpec
                    {
                        ClipIndex = 0,
                        Tags = 1u,
                        AllowMirror = 1,
                        Looping = 1,
                        UseFallbackVelocity = 1,
                        FallbackPlanarVelocity = new float2(0f, 3.0f),
                        FallbackTurnRateRadians = 0f
                    },
                    new MotionClipSpec
                    {
                        ClipIndex = 1,
                        Tags = 1u,
                        AllowMirror = 1,
                        Looping = 1,
                        UseFallbackVelocity = 1,
                        FallbackPlanarVelocity = new float2(0f, 2.5f),
                        FallbackTurnRateRadians = -1.2f
                    }
                };
                var settings = MotionDatabaseBuildSettings.Default;
                settings.RigBones = rigBones;
                dbBlob = MotionDatabaseBuilder.Build(ref skeleton.Value, clips, specs, settings, Allocator.Persistent);

                var manager = world.EntityManager;
                var trajectory = world.CreateSystem<TrajectorySystem>();
                var mmSys = world.CreateSystem<MotionMatchingSystem>();

                Entity CreateAgent(byte groupIdx)
                {
                    var e = manager.CreateEntity(
                        typeof(Rig),
                        typeof(LocalTransform),
                        typeof(MotionBlackboard),
                        typeof(MotionDatabaseRef),
                        typeof(MotionQueryBudget));
                    manager.SetComponentData(e, new Rig { Value = skeleton });
                    manager.SetComponentData(e, LocalTransform.Identity);
                    var b = MotionBlackboard.Default;
                    b.MoveInput = new float2(0f, 1f);
                    b.DesiredSpeed = 3f;
                    b.RequiredTags = 1u;
                    manager.SetComponentData(e, b);
                    manager.SetComponentData(e, new MotionDatabaseRef { Value = dbBlob, DatabaseWeights = MotionDatabaseWeights.Default });
                    manager.SetComponentData(e, new MotionQueryBudget
                    {
                        QueryIntervalSeconds = 0.5f,
                        ForceSearchTurnRadians = 0.35f,
                        ForceSearchSpeedDelta = 1.0f,
                        BudgetGroupCount = 4,
                        BudgetGroupIndex = groupIdx,
                        LastCandidateIndex = -1
                    });
                    var cBuf = manager.AddBuffer<ClipAsset>(e);
                    foreach (var c in clips) cBuf.Add(c);
                    var mBuf = manager.AddBuffer<MaskAsset>(e);
                    foreach (var m in masks) mBuf.Add(m);
                    manager.AddBuffer<ClipState>(e);
                    manager.AddBuffer<LayerCommand>(e);
                    return e;
                }

                var e0 = CreateAgent(0);
                var e3 = CreateAgent(3);

                world.SetTime(new TimeData(0.016f, 0.016f));
                trajectory.Update(world.Unmanaged);
                mmSys.Update(world.Unmanaged);
                manager.CompleteAllTrackedJobs();

                var seq0 = manager.GetComponentData<MotionBlackboard>(e0).CommandSequence;
                var seq3 = manager.GetComponentData<MotionBlackboard>(e3).CommandSequence;
                Assert.That(seq0, Is.EqualTo(1u));
                Assert.That(seq3, Is.EqualTo(1u));

                var b3 = manager.GetComponentData<MotionBlackboard>(e3);
                b3.MoveInput = new float2(1f, 0.1f);
                b3.DesiredFacingRadians = 1.2f;
                b3.DesiredSpeed = 2.5f;
                manager.SetComponentData(e3, b3);

                world.SetTime(new TimeData(0.032f, 0.016f));
                trajectory.Update(world.Unmanaged);
                mmSys.Update(world.Unmanaged);
                manager.CompleteAllTrackedJobs();

                Assert.That(manager.GetComponentData<MotionBlackboard>(e0).CommandSequence, Is.EqualTo(1u));
                Assert.That(manager.GetComponentData<MotionBlackboard>(e3).CommandSequence, Is.EqualTo(2u));
            }
            finally
            {
                if (dbBlob.IsCreated) dbBlob.Dispose();
                DisposeAssets(skeleton, clips, masks, skin);
            }
        }

        static unsafe byte[] SerializeStruct<T>(T value) where T : unmanaged
        {
            var bytes = new byte[UnsafeUtility.SizeOf<T>()];
            fixed (byte* ptr = bytes)
                UnsafeUtility.CopyStructureToPtr(ref value, ptr);
            return bytes;
        }

        [Test]
        public void TimelineMotionControlAndMotionWarpDriveAndReleaseCleanly()
        {
            BuildMirroredHumanoidRigAndClips(out var skeleton, out var clips, out var masks, out var skin, out _);
            using var world = new World("SA.Layers.Tests.TimelineMotionControl");
            var library = new TlLibrary(LibrarySettings.Default);
            var blobs = new List<BlobAssetReference<TlTimelineBlob>>();
            try
            {
                var manager = world.EntityManager;
                var catalog = LibraryBake.Kinds(new[] { typeof(TimelineMotionControlKind).Assembly });
                var manifest = LibraryBake.Manifest(Array.Empty<string>(), Array.Empty<string>(), 60);

                var tl = new TypedTimeline { Name = "motion_control_warp", Duration = 10, Loops = false };
                var ctrlTrack = new TypedTrack { Type = typeof(TlNoSettings<TimelineMotionControlClip>) };
                ctrlTrack.Clips.Add(new TypedClip
                {
                    Type = typeof(TimelineMotionControlClip),
                    Start = 0,
                    End = 5,
                    Data = SerializeStruct(new TimelineMotionControlClip
                    {
                        RequiredTags = 4u,
                        ForbiddenTags = 8u,
                        PauseMotionMatching = true,
                        FullBodyActionWeight = 0.75f
                    })
                });
                var warpTrack = new TypedTrack { Type = typeof(TlNoSettings<TimelineMotionWarpClip>) };
                warpTrack.Clips.Add(new TypedClip
                {
                    Type = typeof(TimelineMotionWarpClip),
                    Start = 0,
                    End = 5,
                    Data = SerializeStruct(new TimelineMotionWarpClip
                    {
                        TargetLocalOffset = new float3(2f, 0f, 0f),
                        TargetEulerDegrees = new float3(0f, 90f, 0f),
                        WatchLayer = 0,
                        StartPhase = 0.2f,
                        EndPhase = 1.0f,
                        WarpTranslation = true,
                        WarpRotation = true
                    })
                });
                tl.Tracks.Add(ctrlTrack);
                tl.Tracks.Add(warpTrack);

                var bytes = LibraryBake.BakeTyped(tl, manifest);
                blobs.Add(TlTimelineBlobs.Create(new Hash128(4, 0, 0, 1), 60, tl.Name, bytes,
                    LibraryBake.KindPayload(tl.Name, bytes, catalog), null, null, null));
                var errors = new List<string>();
                Assert.That(library.Add(blobs, errors), Is.True, string.Join("\n", errors));

                var published = library.Publish(manager);
                var reach = world.CreateSystem<TlKindReachSystem>();
                var tlTick = world.CreateSystem<TimelineKindTickSystem>();
                var apply = world.CreateSystem<TlKindSystem<TlAuto_SA_Tl_Jobs>>();
                var bridge = world.CreateSystem<PostAnimBridgeSystem>();
                var warpSys = world.CreateSystem<MotionWarpSystem>();

                var types = new List<ComponentType>
                {
                    typeof(Rig),
                    typeof(LocalTransform),
                    typeof(MotionBlackboard),
                    typeof(MotionWarpTarget),
                    typeof(TimelineMotionControlState),
                    typeof(TimelineMotionWarpState),
                    typeof(global::Tl.Unity.Playback),
                    typeof(TimelineRequest),
                    typeof(TimelinePlaying)
                };
                foreach (var t in TimelineMotionControlKindKind.Types)
                    if (!types.Contains(t)) types.Add(t);
                foreach (var t in TimelineMotionWarpKindKind.Types)
                    if (!types.Contains(t)) types.Add(t);

                var actor = manager.CreateEntity(types.ToArray());
                manager.SetComponentEnabled<TimelinePlaying>(actor, false);
                manager.SetComponentEnabled<MotionWarpTarget>(actor, false);
                TimelineMotionControlKindKind.Init(manager, actor);
                TimelineMotionWarpKindKind.Init(manager, actor);
                manager.SetComponentData(actor, new Rig { Value = skeleton });
                manager.SetComponentData(actor, LocalTransform.Identity);
                var initBoard = MotionBlackboard.Default;
                initBoard.RequiredTags = 1u;
                manager.SetComponentData(actor, initBoard);

                var cBuf = manager.AddBuffer<ClipAsset>(actor);
                foreach (var c in clips) cBuf.Add(c);
                var stBuf = manager.AddBuffer<ClipState>(actor);
                stBuf.Add(new ClipState { Clip = Names.ClipAt(clips, 0), Layer = 0, Wrap = global::SA.Wrap.Clamp, Phase = 0.2f, Weight = 1f, Fade = 1f, Speed = 1f });

                manager.GetBuffer<TimelineRequest>(actor).Add(TimelineRequest.Start(0, 1, 0));

                void StepAll(int tick)
                {
                    world.SetTime(new TimeData((tick + 1) / 60.0, 1f / 60f));
                    manager.SetComponentData(published, new TimelineStep { Forward = true });
                    reach.Update(world.Unmanaged);
                    tlTick.Update(world.Unmanaged);
                    apply.Update(world.Unmanaged);
                    bridge.Update(world.Unmanaged);
                    var csBuf = manager.GetBuffer<ClipState>(actor);
                    var cs = csBuf[0];
                    cs.Phase += 0.2f;
                    csBuf[0] = cs;
                    warpSys.Update(world.Unmanaged);
                    manager.CompleteAllTrackedJobs();
                }

                for (var t = 0; t <= 3; t++)
                    StepAll(t);

                var midBoard = manager.GetComponentData<MotionBlackboard>(actor);
                Assert.That(midBoard.PauseMotionMatching, Is.EqualTo((byte)1));
                Assert.That(midBoard.TimelineRequiredTags, Is.EqualTo(4u));
                Assert.That(midBoard.TimelineForbiddenTags, Is.EqualTo(8u));
                Assert.That(midBoard.TimelineFullBodyActionWeight, Is.EqualTo(0.75f).Within(1e-4f));
                Assert.That(midBoard.RequiredTags, Is.EqualTo(1u));

                Assert.That(manager.IsComponentEnabled<MotionWarpTarget>(actor), Is.True);
                var midWarp = manager.GetComponentData<MotionWarpTarget>(actor);
                Assert.That(midWarp.TargetPosition.x, Is.EqualTo(2f).Within(1e-4f));
                Assert.That(midWarp.WatchClip.Index, Is.EqualTo(0));
                Assert.That(manager.GetComponentData<LocalTransform>(actor).Position.x, Is.GreaterThan(0.1f));

                for (var t = 4; t <= 8; t++)
                    StepAll(t);

                var endBoard = manager.GetComponentData<MotionBlackboard>(actor);
                Assert.That(endBoard.PauseMotionMatching, Is.EqualTo((byte)0));
                Assert.That(endBoard.TimelineRequiredTags, Is.EqualTo(0u));
                Assert.That(endBoard.TimelineForbiddenTags, Is.EqualTo(0u));
                Assert.That(endBoard.TimelineFullBodyActionWeight, Is.EqualTo(0f));
                Assert.That(endBoard.RequiredTags, Is.EqualTo(1u));
                Assert.That(manager.IsComponentEnabled<MotionWarpTarget>(actor), Is.False);

                manager.SetComponentEnabled<MotionWarpTarget>(actor, true);
                var wsAgain = manager.GetComponentData<TimelineMotionWarpState>(actor);
                wsAgain.Version++;
                manager.SetComponentData(actor, wsAgain);
                StepAll(9);
                Assert.That(manager.IsComponentEnabled<MotionWarpTarget>(actor), Is.True);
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
        public void DisabledFootLockReleasesBothOwnedAnchorsOnceAndLeavesOtherTargetsAlone()
        {
            using var world = new World("SA.Layers.Tests.ReleaseFootLock");
            var manager = world.EntityManager;
            var system = world.CreateSystem<FootLockSystem>();
            var entity = manager.CreateEntity(typeof(Rig), typeof(LocalTransform), typeof(MotionBlackboard),
                typeof(MotionRigBones), typeof(FootLockConfig), typeof(FootLockState));
            var disabled = FootLockConfig.Default;
            disabled.Enabled = 0;
            manager.SetComponentData(entity, disabled);
            var previous = new FootLockState();
            previous.LeftAnchor.LockWeight = .5f;
            previous.RightAnchor.LockWeight = 1f;
            manager.SetComponentData(entity, previous);
            manager.AddBuffer<ClipAsset>(entity);
            manager.AddBuffer<MaskAsset>(entity);
            manager.AddBuffer<ClipState>(entity);
            var constraints = manager.AddBuffer<TwoBoneConstraint>(entity);
            constraints.Add(new TwoBoneConstraint { Weight = 1f });
            constraints.Add(new TwoBoneConstraint { Weight = 1f });
            constraints.Add(new TwoBoneConstraint { Weight = .7f });
            system.Update(world.Unmanaged);
            manager.CompleteAllTrackedJobs();
            var after = manager.GetComponentData<FootLockState>(entity);
            Assert.AreEqual(0, after.LeftAnchor.LockWeight);
            Assert.AreEqual(0, after.RightAnchor.LockWeight);
            constraints = manager.GetBuffer<TwoBoneConstraint>(entity);
            Assert.AreEqual(0, constraints[0].Weight);
            Assert.AreEqual(0, constraints[1].Weight);
            Assert.AreEqual(.7f, constraints[2].Weight);
            constraints[0] = new TwoBoneConstraint { Weight = .4f, Target = entity };
            system.Update(world.Unmanaged);
            manager.CompleteAllTrackedJobs();
            Assert.AreEqual(.4f, manager.GetBuffer<TwoBoneConstraint>(entity)[0].Weight);
        }

        [Test]
        public void FootLockSystemPinsStanceFootAndUnlocksSmoothly()
        {
            BuildMirroredHumanoidRigAndClips(out var skeleton, out var clips, out var masks, out var skin, out var rigBones);
            using var world = new World("SA.Layers.Tests.FootLock");
            try
            {
                var manager = world.EntityManager;
                var lockSys = world.CreateSystem<FootLockSystem>();

                var entity = manager.CreateEntity(
                    typeof(Rig),
                    typeof(LocalTransform),
                    typeof(MotionBlackboard),
                    typeof(MotionRigBones),
                    typeof(FootLockConfig),
                    typeof(FootLockState));
                manager.SetComponentData(entity, new Rig { Value = skeleton });
                manager.SetComponentData(entity, LocalTransform.Identity);
                var board = MotionBlackboard.Default;
                board.LeftContactWeight = 1f;
                board.RightContactWeight = 0f;
                manager.SetComponentData(entity, board);
                manager.SetComponentData(entity, rigBones);
                manager.SetComponentData(entity, FootLockConfig.Default);
                manager.SetComponentData(entity, new FootLockState());

                var cBuf = manager.AddBuffer<ClipAsset>(entity);
                foreach (var c in clips) cBuf.Add(c);
                var mBuf = manager.AddBuffer<MaskAsset>(entity);
                foreach (var m in masks) mBuf.Add(m);
                var sBuf = manager.AddBuffer<ClipState>(entity);
                sBuf.Add(new ClipState { Clip = Names.ClipAt(clips, 0), Layer = 0, Wrap = global::SA.Wrap.Loop, Phase = 0f, Weight = 1f, Fade = 1f });
                var constraints = manager.AddBuffer<TwoBoneConstraint>(entity);
                constraints.Add(new TwoBoneConstraint());
                constraints.Add(new TwoBoneConstraint());

                world.SetTime(new TimeData(1f / 60f, 1f / 60f));
                lockSys.Update(world.Unmanaged);
                manager.CompleteAllTrackedJobs();

                var initialAnchor = manager.GetBuffer<TwoBoneConstraint>(entity)[0].Position;
                Assert.That(manager.GetBuffer<TwoBoneConstraint>(entity)[0].Weight, Is.EqualTo(1f).Within(1e-4f));

                manager.SetComponentData(entity, LocalTransform.FromPosition(0.05f, 0f, 0.05f));
                world.SetTime(new TimeData(2f / 60f, 1f / 60f));
                lockSys.Update(world.Unmanaged);
                manager.CompleteAllTrackedJobs();

                var pinnedAnchor = manager.GetBuffer<TwoBoneConstraint>(entity)[0].Position;
                Assert.That(math.distance(initialAnchor, pinnedAnchor), Is.LessThan(1e-4f));
                Assert.That(manager.GetBuffer<TwoBoneConstraint>(entity)[0].Weight, Is.EqualTo(1f).Within(1e-4f));

                var releaseBoard = manager.GetComponentData<MotionBlackboard>(entity);
                releaseBoard.LeftContactWeight = 0f;
                manager.SetComponentData(entity, releaseBoard);

                world.SetTime(new TimeData(2f / 60f + 0.06f, 0.06f));
                lockSys.Update(world.Unmanaged);
                manager.CompleteAllTrackedJobs();
                var midLockState = manager.GetComponentData<FootLockState>(entity);
                var midPos = manager.GetBuffer<TwoBoneConstraint>(entity)[0].Position;
                Assert.That(midLockState.LeftAnchor.LockWeight, Is.EqualTo(0.5f).Within(1e-3f));
                Assert.That(manager.GetBuffer<TwoBoneConstraint>(entity)[0].Weight, Is.EqualTo(1f).Within(1e-4f));
                Assert.That(midPos.x, Is.EqualTo(initialAnchor.x + 0.025f).Within(1e-3f));
                Assert.That(midPos.z, Is.EqualTo(initialAnchor.z + 0.025f).Within(1e-3f));

                world.SetTime(new TimeData(2f / 60f + 0.14f, 0.08f));
                lockSys.Update(world.Unmanaged);
                manager.CompleteAllTrackedJobs();
                Assert.That(manager.GetComponentData<FootLockState>(entity).LeftAnchor.LockWeight, Is.EqualTo(0f).Within(1e-4f));
                Assert.That(manager.GetBuffer<TwoBoneConstraint>(entity)[0].Weight, Is.EqualTo(0f).Within(1e-4f));
            }
            finally
            {
                DisposeAssets(skeleton, clips, masks, skin);
            }
        }

        [Test]
        public void PoseMatchRecoverySystemSettlesLimpRagdollAndPicksMatchingGetupClip()
        {
            BuildMirroredHumanoidRigAndClips(out var skeleton, out var clips, out var masks, out var skin, out _);
            BlobAssetReference<PoseDatabaseBlob> poseDb = default;
            using var world = new World("SA.Layers.Tests.PoseRecovery");
            try
            {
                var boneIndices = new[] { 1, 2, 3, 4 };
                var specs = new[]
                {
                    new PoseClipSpec
                    {
                        ClipIndex = 0,
                        MainFlags = StandardPoseMainFlags.LyingFront,
                        LimbFlags = StandardPoseLimbFlags.Neutral,
                        EntryPointOnly = 1
                    },
                    new PoseClipSpec
                    {
                        ClipIndex = 1,
                        MainFlags = StandardPoseMainFlags.LyingBack,
                        LimbFlags = StandardPoseLimbFlags.Neutral,
                        EntryPointOnly = 1
                    }
                };
                poseDb = PoseDatabaseBuilder.Build(ref skeleton.Value, clips, specs, boneIndices, 30f, Allocator.Persistent);
                Assert.That(poseDb.IsCreated, Is.True);

                var manager = world.EntityManager;
                var recSys = world.CreateSystem<PoseMatchRecoverySystem>();

                var pelvis = manager.CreateEntity(typeof(LocalTransform), typeof(PhysicsVelocity));
                manager.SetComponentData(pelvis, LocalTransform.FromPositionRotation(new float3(0f, 12.15f, 0f), quaternion.RotateX(-math.PI * 0.5f)));
                manager.SetComponentData(pelvis, new PhysicsVelocity { Linear = new float3(0.8f, 0f, 0f), Angular = float3.zero });

                var head = manager.CreateEntity(typeof(LocalTransform));
                manager.SetComponentData(head, LocalTransform.FromPosition(0f, 12.18f, -0.6f));
                var lf = manager.CreateEntity(typeof(LocalTransform));
                manager.SetComponentData(lf, LocalTransform.FromPosition(-0.15f, 12.10f, 0.55f));
                var rf = manager.CreateEntity(typeof(LocalTransform));
                manager.SetComponentData(rf, LocalTransform.FromPosition(0.15f, 12.10f, 0.55f));

                var entity = manager.CreateEntity(typeof(Ragdoll), typeof(PoseRecoveryConfig), typeof(MotionBlackboard), typeof(PoseDatabaseRef));
                manager.SetComponentData(entity, new Ragdoll { Mode = RagdollMode.Limp, MaxStrength = 100f, Strength = 0f, Spawned = 1 });
                manager.SetComponentData(entity, new PoseRecoveryConfig
                {
                    VelToleranceSq = 0.2f,
                    AngVelToleranceSq = 0.5f,
                    MotionlessSeconds = 0.3f,
                    BlendSeconds = 0.25f,
                    TargetLayer = 0,
                    Enabled = 1
                });
                manager.SetComponentData(entity, MotionBlackboard.Default);
                manager.SetComponentData(entity, new PoseDatabaseRef
                {
                    Value = poseDb,
                    PositionWeight = 1f,
                    VelocityWeight = 0f,
                    MainFlagPenalty = 25f,
                    LimbFlagPenalty = 2f
                });
                var bodies = manager.AddBuffer<RagdollBody>(entity);
                bodies.Add(new RagdollBody { Body = lf, BoneIndex = 3 });
                bodies.Add(new RagdollBody { Body = rf, BoneIndex = 4 });
                bodies.Add(new RagdollBody { Body = pelvis, BoneIndex = 1 });
                bodies.Add(new RagdollBody { Body = head, BoneIndex = 2 });
                var cBuf = manager.AddBuffer<ClipAsset>(entity);
                foreach (var c in clips) cBuf.Add(c);
                manager.AddBuffer<ClipState>(entity);
                manager.AddBuffer<LayerCommand>(entity);

                world.SetTime(new TimeData(0.1f, 0.1f));
                recSys.Update(world.Unmanaged);
                manager.CompleteAllTrackedJobs();
                Assert.That(manager.GetComponentData<Ragdoll>(entity).Mode, Is.EqualTo(RagdollMode.Limp));

                manager.SetComponentData(pelvis, new PhysicsVelocity { Linear = float3.zero, Angular = float3.zero });
                for (var step = 0; step < 3; step++)
                {
                    world.SetTime(new TimeData(0.2f + step * 0.1f, 0.1f));
                    recSys.Update(world.Unmanaged);
                    manager.CompleteAllTrackedJobs();
                }

                Assert.That(manager.GetComponentData<Ragdoll>(entity).Mode, Is.EqualTo(RagdollMode.Tracking));
                var cmds = manager.GetBuffer<LayerCommand>(entity);
                Assert.That(cmds.Length, Is.EqualTo(1));
                Assert.That(cmds[0].Clip.Index, Is.EqualTo(1));
                Assert.That(cmds[0].SeekPhase, Is.EqualTo((byte)1));
            }
            finally
            {
                if (poseDb.IsCreated) poseDb.Dispose();
                DisposeAssets(skeleton, clips, masks, skin);
            }
        }

        [Test]
        public void TenThousandCharactersRunMotionMatchingV2BvhAndGpuSkinning()
        {
            const int crowdCount = 10000;
            BuildMirroredHumanoidRigAndClips(out var skeleton, out var clips, out var masks, out var skin, out var rigBones);
            BlobAssetReference<MotionDatabaseBlob> dbBlob = default;
            using var world = new World("SA.Layers.Tests.Crowd10kMMv2");
            var entities = new NativeArray<Entity>(crowdCount, Allocator.Temp);
            try
            {
                var specs = new[]
                {
                    new MotionClipSpec
                    {
                        ClipIndex = 0,
                        Tags = 1u,
                        AllowMirror = 1,
                        Looping = 1,
                        UseFallbackVelocity = 1,
                        FallbackPlanarVelocity = new float2(0f, 3.0f),
                        FallbackTurnRateRadians = 0f
                    },
                    new MotionClipSpec
                    {
                        ClipIndex = 1,
                        Tags = 1u,
                        AllowMirror = 1,
                        Looping = 1,
                        UseFallbackVelocity = 1,
                        FallbackPlanarVelocity = new float2(0f, 2.5f),
                        FallbackTurnRateRadians = -1.2f
                    },
                    new MotionClipSpec
                    {
                        ClipIndex = 2,
                        Tags = 2u,
                        AllowMirror = 1,
                        Looping = 1,
                        UseFallbackVelocity = 1,
                        FallbackPlanarVelocity = new float2(4.5f, 0f),
                        FallbackTurnRateRadians = 0f
                    }
                };
                var settings = MotionDatabaseBuildSettings.Default;
                settings.RigBones = rigBones;
                dbBlob = MotionDatabaseBuilder.Build(ref skeleton.Value, clips, specs, settings, Allocator.Persistent);

                var manager = world.EntityManager;
                var trajectory = world.CreateSystem<TrajectorySystem>();
                var mmSys = world.CreateSystem<MotionMatchingSystem>();
                var director = world.CreateSystem<LayeredDirectorSystem>();
                var playback = world.CreateSystem<PlaybackSystem>();
                var skinning = SystemInfo.graphicsDeviceType != UnityEngine.Rendering.GraphicsDeviceType.Null && SystemInfo.supportsComputeShaders ? world.CreateSystemManaged<SkinningSystem>() : null;

                var proto = manager.CreateEntity(
                    typeof(Rig),
                    typeof(TimeScale),
                    typeof(LocalTransform),
                    typeof(LocalToWorld),
                    typeof(Skin),
                    typeof(SkinBinding),
                    typeof(MotionBlackboard),
                    typeof(MotionDatabaseRef),
                    typeof(MotionQueryBudget));
                RigControl.EnableGpuSkinning(manager, proto);
                manager.SetComponentData(proto, new Rig { Value = skeleton });
                manager.SetComponentData(proto, new TimeScale { Value = 1f });
                manager.SetComponentData(proto, LocalTransform.Identity);
                manager.SetComponentData(proto, new LocalToWorld { Value = float4x4.identity });

                var protoBoard = MotionBlackboard.Default;
                protoBoard.MoveInput = new float2(0.25f, 0.96f);
                protoBoard.DesiredSpeed = 3.2f;
                protoBoard.DesiredFacingRadians = 0.4f;
                protoBoard.RequiredTags = 1u;
                manager.SetComponentData(proto, protoBoard);
                manager.SetComponentData(proto, new MotionDatabaseRef
                {
                    Value = dbBlob,
                    Weights = MotionFeatureWeights.Default,
                    QueryIntervalSeconds = 0.08f,
                    DatabaseWeights = MotionDatabaseWeights.Default
                });
                manager.SetComponentData(proto, new MotionQueryBudget
                {
                    QueryIntervalSeconds = 0.08f,
                    ForceSearchTurnRadians = 0.45f,
                    ForceSearchSpeedDelta = 1.5f,
                    BudgetGroupCount = 4,
                    BudgetGroupIndex = 0,
                    LastCandidateIndex = -1
                });

                var pClips = manager.AddBuffer<ClipAsset>(proto);
                foreach (var c in clips) pClips.Add(c);
                var pMasks = manager.AddBuffer<MaskAsset>(proto);
                foreach (var m in masks) pMasks.Add(m);
                manager.AddBuffer<ClipState>(proto);
                var pCmds = manager.AddBuffer<LayerCommand>(proto);
                for (var s = 1; s < 8; s++)
                {
                    pCmds.Add(new LayerCommand
                    {
                        Slot = (AnimationLayerSlot)s,
                        Clip = Names.ClipAt(clips, s % clips.Length),
                        MaskMode = LayerMaskMode.FullBody,
                        Mode = (global::SA.ClipMode)LayerArbitration.DefaultBlendMode((AnimationLayerSlot)s),
                        Wrap = global::SA.Wrap.Loop,
                        Weight = s == 1 ? 0.25f : 0.8f,
                        BlendSeconds = 0f,
                        Speed = 1f,
                        Synced = 0,
                        Active = 1
                    });
                }

                manager.Instantiate(proto, entities);
                manager.DestroyEntity(proto);
                for (var i = 0; i < crowdCount; i++)
                {
                    manager.SetComponentData(entities[i], new Skin { Value = skin, Rig = entities[i] });
                    var bgt = manager.GetComponentData<MotionQueryBudget>(entities[i]);
                    bgt.BudgetGroupIndex = (byte)(i & 3);
                    manager.SetComponentData(entities[i], bgt);
                }

                const float dt = 1f / 60f;
                var timer = new Stopwatch();
                for (var frame = 0; frame < 6; frame++)
                {
                    if (frame == 2) timer.Restart();
                    world.SetTime(new TimeData((frame + 1) * dt, dt));
                    trajectory.Update(world.Unmanaged);
                    mmSys.Update(world.Unmanaged);
                    director.Update(world.Unmanaged);
                    playback.Update(world.Unmanaged);
                    skinning?.Update();
                    manager.CompleteAllTrackedJobs();
                }
                timer.Stop();

                Assert.That(manager.GetBuffer<ClipState>(entities[0]).Length, Is.EqualTo(8));
                Assert.That(manager.GetBuffer<ClipState>(entities[9999]).Length, Is.EqualTo(8));
                if (skinning != null)
                {
                    Assert.That(manager.GetComponentData<SkinBinding>(entities[0]).MatrixBase, Is.GreaterThan(0u));
                    Assert.That(manager.GetComponentData<SkinBinding>(entities[9999]).MatrixBase, Is.GreaterThan(0u));
                }

                for (var i = 0; i < crowdCount / 2; i++)
                    RigControl.SetCulled(manager, entities[i], true);

                var culledSeq = manager.GetComponentData<MotionBlackboard>(entities[0]).CommandSequence;
                var cb0 = manager.GetComponentData<MotionBlackboard>(entities[0]);
                cb0.MoveInput = new float2(1f, 0f);
                cb0.DesiredFacingRadians = -2.0f;
                manager.SetComponentData(entities[0], cb0);

                var cb5 = manager.GetComponentData<MotionBlackboard>(entities[5000]);
                cb5.MoveInput = new float2(1f, 0f);
                cb5.DesiredFacingRadians = -2.0f;
                manager.SetComponentData(entities[5000], cb5);

                world.SetTime(new TimeData(7f * dt, dt));
                trajectory.Update(world.Unmanaged);
                mmSys.Update(world.Unmanaged);
                director.Update(world.Unmanaged);
                playback.Update(world.Unmanaged);
                skinning?.Update();
                manager.CompleteAllTrackedJobs();

                Assert.That(manager.GetComponentData<MotionBlackboard>(entities[0]).CommandSequence, Is.EqualTo(culledSeq));
                Assert.That(manager.GetComponentData<MotionBlackboard>(entities[5000]).CommandSequence, Is.GreaterThan(0u));

                var perFrameMs = timer.Elapsed.TotalMilliseconds / 4.0;
                UnityEngine.Debug.Log($"[SA.Layers.Perf] 10k_mmv2_bvh_8layers_ms={perFrameMs:F3}");
            }
            finally
            {
                if (entities.IsCreated) entities.Dispose();
                if (dbBlob.IsCreated) dbBlob.Dispose();
                DisposeAssets(skeleton, clips, masks, skin);
            }
        }

        [Test]
        public void LayeredCharacterSetupConfiguresGpuRigAndCollectsDatabaseClips()
        {
            var go = new GameObject("TestLayeredHero");
            var hips = new GameObject("Hips").transform;
            var leftFoot = new GameObject("LeftFoot").transform;
            var rightFoot = new GameObject("RightFoot").transform;
            var chest = new GameObject("Chest").transform;
            hips.SetParent(go.transform);
            leftFoot.SetParent(hips);
            rightFoot.SetParent(hips);
            chest.SetParent(hips);

            var mesh = new Mesh();
            mesh.vertices = new[] { Vector3.zero, Vector3.right, Vector3.up };
            mesh.triangles = new[] { 0, 1, 2 };
            mesh.bindposes = new[] { Matrix4x4.identity };
            var smr = go.AddComponent<SkinnedMeshRenderer>();
            smr.sharedMesh = mesh;
            smr.bones = new[] { hips };
            var mat = new Material(Shader.Find("SA/Skinned Lit") ?? Shader.Find("Standard"));
            smr.sharedMaterial = mat;

            var mmAsset = ScriptableObject.CreateInstance<MotionDatabaseAsset>();
            var walkClip = new AnimationClip { name = "Walk_Loop" };
            mmAsset.Clips.Add(new MotionDatabaseAsset.ClipEntry { Clip = walkClip, Looping = true, AllowMirror = true });

            var poseAsset = ScriptableObject.CreateInstance<PoseRecoveryAsset>();
            var getupClip = new AnimationClip { name = "Getup_Back" };
            poseAsset.Entries.Add(new PoseRecoveryAsset.PoseEntry { Clip = getupClip, MainFlags = StandardPoseMainFlags.LyingBack });

            try
            {
                var layered = LayeredCharacterSetup.Configure(go);
                layered.MotionDatabase = mmAsset;
                layered.PoseRecovery = poseAsset;
                layered.LeftFootBone = leftFoot;
                layered.RightFootBone = rightFoot;

                var rig = go.GetComponent<RigAuthoring>();
                Assert.That(rig, Is.Not.Null);
                Assert.That(rig.Engine, Is.EqualTo(Engine.Gpu));
                Assert.That(rig.Inertialize, Is.True);

                var discovered = AnimationDiscovery.Clips(rig);
                Assert.That(discovered.Contains(walkClip), Is.True);
                Assert.That(discovered.Contains(getupClip), Is.True);
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(mmAsset);
                UnityEngine.Object.DestroyImmediate(poseAsset);
                UnityEngine.Object.DestroyImmediate(walkClip);
                UnityEngine.Object.DestroyImmediate(getupClip);
                UnityEngine.Object.DestroyImmediate(mat);
                UnityEngine.Object.DestroyImmediate(mesh);
                UnityEngine.Object.DestroyImmediate(go);
            }
        }

        [Test]
        public void LayeredCharacterBakingSystemBuildsMotionAndPoseDatabasesFromBakedRig()
        {
            BuildMirroredHumanoidRigAndClips(out var skeleton, out var clips, out var masks, out var skin, out var expectedBones);
            using var world = new World("SA.Layers.Tests.BakingSystem");
            var manager = world.EntityManager;
            var entity = Entity.Null;
            try
            {
                var sys = world.GetOrCreateSystemManaged<LayeredCharacterBakingSystem>();
                entity = manager.CreateEntity(typeof(Rig), typeof(LayeredCharacterBakeData));
                manager.SetComponentData(entity, new Rig { Value = skeleton });
                manager.SetComponentData(entity, new LayeredCharacterBakeData
                {
                    RootBoneHash = Names.Hash(new FixedString64Bytes("Root")),
                    PelvisBoneHash = Names.Hash(new FixedString64Bytes("Hips")),
                    LeftFootBoneHash = Names.Hash(new FixedString64Bytes("LeftFoot")),
                    RightFootBoneHash = Names.Hash(new FixedString64Bytes("RightFoot")),
                    ChestBoneHash = Names.Hash(new FixedString64Bytes("Chest")),
                    SampleRateHz = 30f,
                    Horizons = new float3(0.2f, 0.4f, 0.6f),
                    LeafSize = 16,
                    FootLock = FootLockParams.Default,
                    DatabaseWeights = MotionDatabaseWeights.Default,
                    QueryIntervalSeconds = 0.08f,
                    PoseVelToleranceSq = 0.2f,
                    PoseAngVelToleranceSq = 0.5f,
                    PoseMotionlessSeconds = 0.4f,
                    PoseBlendSeconds = 0.25f,
                    PoseSampleRateHz = 30f,
                    PosePositionWeight = 1f,
                    PoseVelocityWeight = 0.25f,
                    PoseMainFlagPenalty = 25f,
                    PoseLimbFlagPenalty = 2f,
                    HasMotionDatabase = 1,
                    HasPoseRecovery = 1
                });

                var clipBuf = manager.AddBuffer<ClipAsset>(entity);
                foreach (var c in clips)
                    clipBuf.Add(c);

                var mmBuf = manager.AddBuffer<LayeredMotionSpecBake>(entity);
                mmBuf.Add(new LayeredMotionSpecBake
                {
                    ClipNameHash = clips[0].NameHash,
                    Tags = 1u,
                    AllowMirror = 1,
                    Looping = 1,
                    UseFallbackVelocity = 1,
                    FallbackPlanarVelocity = new float2(0f, 3f)
                });
                mmBuf.Add(new LayeredMotionSpecBake
                {
                    ClipNameHash = clips[1].NameHash,
                    Tags = 1u,
                    AllowMirror = 1,
                    Looping = 1,
                    UseFallbackVelocity = 1,
                    FallbackPlanarVelocity = new float2(0f, 2.5f),
                    FallbackTurnRateRadians = -1.2f
                });

                var poseBuf = manager.AddBuffer<LayeredPoseSpecBake>(entity);
                poseBuf.Add(new LayeredPoseSpecBake
                {
                    ClipNameHash = clips[2].NameHash,
                    MainFlags = StandardPoseMainFlags.LyingBack,
                    LimbFlags = StandardPoseLimbFlags.Neutral,
                    EntryPointOnly = 1
                });

                var poseBones = manager.AddBuffer<LayeredPoseBoneBake>(entity);
                poseBones.Add(new LayeredPoseBoneBake { BoneNameHash = Names.Hash(new FixedString64Bytes("Hips")) });
                poseBones.Add(new LayeredPoseBoneBake { BoneNameHash = Names.Hash(new FixedString64Bytes("Chest")) });
                poseBones.Add(new LayeredPoseBoneBake { BoneNameHash = Names.Hash(new FixedString64Bytes("LeftFoot")) });
                poseBones.Add(new LayeredPoseBoneBake { BoneNameHash = Names.Hash(new FixedString64Bytes("RightFoot")) });

                sys.Update();

                Assert.That(manager.HasComponent<MotionRigBones>(entity), Is.True);
                var resolved = manager.GetComponentData<MotionRigBones>(entity);
                Assert.That(resolved.RootBone, Is.EqualTo(expectedBones.RootBone));
                Assert.That(resolved.PelvisBone, Is.EqualTo(expectedBones.PelvisBone));
                Assert.That(resolved.LeftFootBone, Is.EqualTo(expectedBones.LeftFootBone));
                Assert.That(resolved.RightFootBone, Is.EqualTo(expectedBones.RightFootBone));
                Assert.That(resolved.ChestBone, Is.EqualTo(expectedBones.ChestBone));

                Assert.That(manager.HasComponent<MotionDatabaseRef>(entity), Is.True);
                var mmRef = manager.GetComponentData<MotionDatabaseRef>(entity);
                Assert.That(mmRef.Value.IsCreated, Is.True);
                Assert.That(mmRef.Value.Value.BvhNodes.Length, Is.GreaterThan(0));

                Assert.That(manager.HasComponent<PoseDatabaseRef>(entity), Is.True);
                Assert.That(manager.HasComponent<PoseRecoveryConfig>(entity), Is.True);
                var poseRef = manager.GetComponentData<PoseDatabaseRef>(entity);
                Assert.That(poseRef.Value.IsCreated, Is.True);
                Assert.That(poseRef.Value.Value.Entries.Length, Is.EqualTo(1));
            }
            finally
            {
                if (entity != Entity.Null && manager.Exists(entity))
                {
                    if (manager.HasComponent<MotionDatabaseRef>(entity))
                    {
                        var r = manager.GetComponentData<MotionDatabaseRef>(entity);
                        if (r.Value.IsCreated) r.Value.Dispose();
                    }
                    if (manager.HasComponent<PoseDatabaseRef>(entity))
                    {
                        var r = manager.GetComponentData<PoseDatabaseRef>(entity);
                        if (r.Value.IsCreated) r.Value.Dispose();
                    }
                }
                DisposeAssets(skeleton, clips, masks, skin);
            }
        }

        static float3 ComputeEntityWorldPosition(EntityManager manager, Entity entity)
        {
            var m = float4x4.identity;
            var cur = entity;
            for (var i = 0; i < 64 && cur != Entity.Null && manager.HasComponent<LocalTransform>(cur); i++)
            {
                m = math.mul(manager.GetComponentData<LocalTransform>(cur).ToMatrix(), m);
                cur = manager.HasComponent<Parent>(cur) ? manager.GetComponentData<Parent>(cur).Value : Entity.Null;
            }
            return m.c3.xyz;
        }

        [Test]
        public void SampleLivePoseFeaturesScalesNonUnitClipDurationsOnceMatchingBuilder()
        {
            BuildMirroredHumanoidRigAndClips(out var skeleton, out var clips, out var masks, out var skin, out var rigBones);
            BlobAssetReference<MotionDatabaseBlob> dbShort = default;
            BlobAssetReference<MotionDatabaseBlob> dbLong = default;
            var customClips = new ClipAsset[2];
            try
            {
                float[] durations = { 0.5f, 2.0f };
                for (var idx = 0; idx < 2; idx++)
                {
                    var dur = durations[idx];
                    const int frames = 16;
                    const int boneCount = 5;
                    using var cb = new BlobBuilder(Allocator.Temp);
                    ref var c = ref cb.ConstructRoot<Clip>();
                    c.Id = new Hash128(920u, (uint)idx, 1u, 1u);
                    c.RigId = skeleton.Value.Id;
                    c.NameHash = (uint)(800 + idx);
                    c.Duration = dur;
                    c.FrameCount = frames;
                    var samples = cb.Allocate(ref c.Samples, frames * boneCount);
                    for (var f = 0; f < frames; f++)
                    {
                        var t = dur * f / (frames - 1);
                        samples[f * boneCount + 0] = BonePose.Identity;
                        samples[f * boneCount + 1] = new BonePose { Position = new float3(0f, 0.96f, 0f), Rotation = quaternion.identity, Scale = new float3(1f) };
                        samples[f * boneCount + 2] = new BonePose { Position = new float3(0f, 0.45f, 0f), Rotation = quaternion.identity, Scale = new float3(1f) };
                        samples[f * boneCount + 3] = new BonePose { Position = new float3(-0.15f, -0.90f, 1.0f * t), Rotation = quaternion.identity, Scale = new float3(1f) };
                        samples[f * boneCount + 4] = new BonePose { Position = new float3(0.15f, -0.90f, -1.0f * t), Rotation = quaternion.identity, Scale = new float3(1f) };
                    }
                    var rRef = cb.Allocate(ref c.Reference, boneCount);
                    for (var b = 0; b < boneCount; b++)
                        rRef[b] = samples[b];
                    customClips[idx] = new ClipAsset { Value = cb.CreateBlobAssetReference<Clip>(Allocator.Persistent), NameHash = c.NameHash };
                }

                var settings = MotionDatabaseBuildSettings.Default;
                settings.RigBones = rigBones;
                settings.SampleRateHz = 30f;

                dbShort = MotionDatabaseBuilder.Build(ref skeleton.Value, customClips, new[] { MotionClipSpec.Default(0, true, false, 1u) }, settings, Allocator.Persistent);
                dbLong = MotionDatabaseBuilder.Build(ref skeleton.Value, customClips, new[] { MotionClipSpec.Default(1, true, false, 1u) }, settings, Allocator.Persistent);

                var midShortIdx = dbShort.Value.Features.Length / 2;
                var midLongIdx = dbLong.Value.Features.Length / 2;
                var midShort = dbShort.Value.BvhNodes.Length > 0 ? dbShort.Value.Features[midShortIdx] : default;
                var midLong = dbLong.Value.BvhNodes.Length > 0 ? dbLong.Value.Features[midLongIdx] : default;
                var shortLeftVelZ = dbShort.Value.Mean.LeftFootVel.Z + dbShort.Value.StandardizedFeatures[midShortIdx].LeftFootVel.Z / dbShort.Value.InvStd.LeftFootVel.Z;
                var longLeftVelZ = dbLong.Value.Mean.LeftFootVel.Z + dbLong.Value.StandardizedFeatures[midLongIdx].LeftFootVel.Z / dbLong.Value.InvStd.LeftFootVel.Z;

                for (var idx = 0; idx < 2; idx++)
                {
                    var state = new ClipState
                    {
                        Clip = Names.ClipAt(customClips, idx),
                        Layer = 0,
                        Wrap = global::SA.Wrap.Loop,
                        Phase = 0.5f,
                        Weight = 1f,
                        Fade = 1f,
                        Speed = 1f
                    };
                    MotionPoseSampler.SampleLivePoseFeatures(
                        ref skeleton.Value,
                        customClips,
                        masks,
                        new[] { state },
                        rigBones,
                        1f / 30f,
                        out _,
                        out var lVel,
                        out _,
                        out var rVel,
                        out _,
                        out _);

                    Assert.That(lVel.Z, Is.EqualTo(1.0f).Within(0.1f));
                    Assert.That(rVel.Z, Is.EqualTo(-1.0f).Within(0.1f));
                }

                Assert.That(math.length(new float2(midShort.LeftFootOffset.Z, midLong.LeftFootOffset.Z)), Is.GreaterThan(0.1f));
                Assert.That(shortLeftVelZ, Is.EqualTo(1.0f).Within(0.15f));
                Assert.That(longLeftVelZ, Is.EqualTo(1.0f).Within(0.15f));
            }
            finally
            {
                if (dbShort.IsCreated) dbShort.Dispose();
                if (dbLong.IsCreated) dbLong.Dispose();
                for (var i = 0; i < customClips.Length; i++)
                    if (customClips[i].Value.IsCreated)
                        customClips[i].Value.Dispose();
                DisposeAssets(skeleton, clips, masks, skin);
            }
        }

        [Test]
        public void AuthoredMirroringAlignsMotionAndPoseDatabaseFeaturesWithEvaluation()
        {
            BuildMirroredHumanoidRigAndClips(out var skeleton, out var clips, out var masks, out var skin, out var rigBones);
            BlobAssetReference<MotionDatabaseBlob> dbNoAllow = default;
            BlobAssetReference<MotionDatabaseBlob> dbAllow = default;
            BlobAssetReference<PoseDatabaseBlob> poseDb = default;
            var customClips = new ClipAsset[1];
            try
            {
                const int frames = 8;
                const int boneCount = 5;
                using (var cb = new BlobBuilder(Allocator.Temp))
                {
                    ref var c = ref cb.ConstructRoot<Clip>();
                    c.Id = new Hash128(930u, 1u, 1u, 1u);
                    c.RigId = skeleton.Value.Id;
                    c.NameHash = 830u;
                    c.Duration = 0.5f;
                    c.FrameCount = frames;
                    var samples = cb.Allocate(ref c.Samples, frames * boneCount);
                    for (var f = 0; f < frames; f++)
                    {
                        samples[f * boneCount + 0] = BonePose.Identity;
                        samples[f * boneCount + 1] = new BonePose { Position = new float3(0f, 0.96f, 0f), Rotation = quaternion.identity, Scale = new float3(1f) };
                        samples[f * boneCount + 2] = new BonePose { Position = new float3(0f, 0.45f, 0f), Rotation = quaternion.identity, Scale = new float3(1f) };
                        samples[f * boneCount + 3] = new BonePose { Position = new float3(-0.15f, -0.90f, 0.40f), Rotation = quaternion.identity, Scale = new float3(1f) };
                        samples[f * boneCount + 4] = new BonePose { Position = new float3(0.15f, -0.90f, -0.20f), Rotation = quaternion.identity, Scale = new float3(1f) };
                    }
                    var rRef = cb.Allocate(ref c.Reference, boneCount);
                    for (var b = 0; b < boneCount; b++)
                        rRef[b] = samples[b];
                    customClips[0] = new ClipAsset { Value = cb.CreateBlobAssetReference<Clip>(Allocator.Persistent), NameHash = c.NameHash, Mirror = true };
                }

                var settings = MotionDatabaseBuildSettings.Default;
                settings.RigBones = rigBones;
                dbNoAllow = MotionDatabaseBuilder.Build(ref skeleton.Value, customClips, new[] { MotionClipSpec.Default(0, true, false, 1u) }, settings, Allocator.Persistent);
                Assert.That(dbNoAllow.Value.Features[0].RightFootOffset.Z, Is.EqualTo(0.40f).Within(1e-4f));
                Assert.That(dbNoAllow.Value.Features[0].LeftFootOffset.Z, Is.EqualTo(-0.20f).Within(1e-4f));

                var state = new ClipState { Clip = Names.ClipAt(customClips, 0), Layer = 0, Wrap = global::SA.Wrap.Loop, Phase = 0f, Weight = 1f, Fade = 1f, Speed = 1f, Mirror = false };
                MotionPoseSampler.SampleLivePoseFeatures(ref skeleton.Value, customClips, masks, new[] { state }, rigBones, 1f / 30f, out var liveL, out _, out var liveR, out _, out _, out _);
                Assert.That(liveR.Z, Is.EqualTo(dbNoAllow.Value.Features[0].RightFootOffset.Z).Within(1e-4f));
                Assert.That(liveL.Z, Is.EqualTo(dbNoAllow.Value.Features[0].LeftFootOffset.Z).Within(1e-4f));

                dbAllow = MotionDatabaseBuilder.Build(ref skeleton.Value, customClips, new[] { MotionClipSpec.Default(0, true, true, 1u) }, settings, Allocator.Persistent);
                var sawBase = false;
                var sawMirrored = false;
                for (var i = 0; i < dbAllow.Value.FrameMeta.Length; i++)
                {
                    if ((dbAllow.Value.FrameMeta[i].Flags & MotionFrameFlags.Mirrored) == 0 && math.abs(dbAllow.Value.Features[i].RightFootOffset.Z - 0.40f) < 1e-3f)
                        sawBase = true;
                    if ((dbAllow.Value.FrameMeta[i].Flags & MotionFrameFlags.Mirrored) != 0 && math.abs(dbAllow.Value.Features[i].LeftFootOffset.Z - 0.40f) < 1e-3f)
                        sawMirrored = true;
                }
                Assert.That(sawBase, Is.True);
                Assert.That(sawMirrored, Is.True);

                poseDb = PoseDatabaseBuilder.Build(ref skeleton.Value, customClips, new[]
                {
                    new PoseClipSpec { ClipIndex = 0, MainFlags = StandardPoseMainFlags.Standing, EntryPointOnly = 1 }
                }, new[] { 1, 3, 4 }, 30f, Allocator.Persistent);
                Assert.That(poseDb.Value.Entries[0].GetPosition(1).Z, Is.EqualTo(-0.20f).Within(1e-4f));
                Assert.That(poseDb.Value.Entries[0].GetPosition(2).Z, Is.EqualTo(0.40f).Within(1e-4f));
            }
            finally
            {
                if (dbNoAllow.IsCreated) dbNoAllow.Dispose();
                if (dbAllow.IsCreated) dbAllow.Dispose();
                if (poseDb.IsCreated) poseDb.Dispose();
                if (customClips[0].Value.IsCreated) customClips[0].Value.Dispose();
                DisposeAssets(skeleton, clips, masks, skin);
            }
        }

        [Test]
        public void FootLockBakingAppendsLegChainsPreservingExistingReachesAndIkSolvesFootPosition()
        {
            const int boneCount = 12;
            var parents = new[] { -1, 0, 1, 1, 3, 4, 1, 6, 7, 2, 9, 10 };
            var rests = new BonePose[]
            {
                BonePose.Identity,
                new BonePose { Position = new float3(0f, 0.96f, 0f), Rotation = quaternion.identity, Scale = new float3(1f) },
                new BonePose { Position = new float3(0f, 0.45f, 0f), Rotation = quaternion.identity, Scale = new float3(1f) },
                new BonePose { Position = new float3(-0.12f, -0.06f, 0f), Rotation = quaternion.identity, Scale = new float3(1f) },
                new BonePose { Position = new float3(0f, -0.45f, 0.05f), Rotation = quaternion.identity, Scale = new float3(1f) },
                new BonePose { Position = new float3(0f, -0.45f, -0.05f), Rotation = quaternion.identity, Scale = new float3(1f) },
                new BonePose { Position = new float3(0.12f, -0.06f, 0f), Rotation = quaternion.identity, Scale = new float3(1f) },
                new BonePose { Position = new float3(0f, -0.45f, 0.05f), Rotation = quaternion.identity, Scale = new float3(1f) },
                new BonePose { Position = new float3(0f, -0.45f, -0.05f), Rotation = quaternion.identity, Scale = new float3(1f) },
                new BonePose { Position = new float3(-0.20f, 0f, 0f), Rotation = quaternion.identity, Scale = new float3(1f) },
                new BonePose { Position = new float3(-0.25f, 0f, 0.05f), Rotation = quaternion.identity, Scale = new float3(1f) },
                new BonePose { Position = new float3(-0.25f, 0f, 0f), Rotation = quaternion.identity, Scale = new float3(1f) }
            };
            string[] names = { "Root", "Hips", "Chest", "LeftUpperLeg", "LeftLowerLeg", "LeftFoot", "RightUpperLeg", "RightLowerLeg", "RightFoot", "LeftUpperArm", "LeftForearm", "LeftHand" };

            BlobAssetReference<RigBlob> skeleton;
            using (var builder = new BlobBuilder(Allocator.Temp))
            {
                ref var rig = ref builder.ConstructRoot<RigBlob>();
                rig.Id = new Hash128(940u, 1u, 1u, 1u);
                var bArr = builder.Allocate(ref rig.Bones, boneCount);
                for (var b = 0; b < boneCount; b++)
                    bArr[b] = new Bone { Parent = parents[b], Rest = rests[b], NameHash = Names.Hash(new FixedString64Bytes(names[b])) };
                skeleton = builder.CreateBlobAssetReference<RigBlob>(Allocator.Persistent);
            }

            var clips = new ClipAsset[1];
            using (var cb = new BlobBuilder(Allocator.Temp))
            {
                ref var clip = ref cb.ConstructRoot<Clip>();
                clip.Id = new Hash128(941u, 0u, 1u, 1u);
                clip.RigId = skeleton.Value.Id;
                clip.NameHash = 941u;
                clip.Duration = 1f;
                clip.FrameCount = 4;
                var sArr = cb.Allocate(ref clip.Samples, 4 * boneCount);
                for (var f = 0; f < 4; f++)
                    for (var b = 0; b < boneCount; b++)
                        sArr[f * boneCount + b] = rests[b];
                var rArr = cb.Allocate(ref clip.Reference, boneCount);
                for (var b = 0; b < boneCount; b++)
                    rArr[b] = rests[b];
                clips[0] = new ClipAsset { Value = cb.CreateBlobAssetReference<Clip>(Allocator.Persistent), NameHash = clip.NameHash };
            }

            var masks = new MaskAsset[1];
            using (var mb = new BlobBuilder(Allocator.Temp))
            {
                ref var mask = ref mb.ConstructRoot<BoneMask>();
                mask.Id = new Hash128(942u, 0u, 1u, 1u);
                mask.RigId = skeleton.Value.Id;
                mask.NameHash = Names.Hash(new FixedString64Bytes("FullBody"));
                var w = mb.Allocate(ref mask.Weights, boneCount);
                for (var b = 0; b < boneCount; b++)
                    w[b] = 1f;
                masks[0] = new MaskAsset { Value = mb.CreateBlobAssetReference<BoneMask>(Allocator.Persistent) };
            }

            using var world = new World("SA.Layers.Tests.FootLockIkSolve");
            try
            {
                var manager = world.EntityManager;
                var bakeSys = world.GetOrCreateSystemManaged<LayeredCharacterBakingSystem>();
                var lockSys = world.CreateSystem<FootLockSystem>();
                var ikSys = world.CreateSystem<IKSystem>();

                var entity = manager.CreateEntity(typeof(Rig), typeof(CpuEngine), typeof(LocalTransform), typeof(LocalToWorld), typeof(MotionBlackboard), typeof(LayeredCharacterBakeData));
                manager.SetComponentData(entity, new Rig { Value = skeleton });
                manager.SetComponentData(entity, LocalTransform.Identity);
                manager.SetComponentData(entity, new LocalToWorld { Value = float4x4.identity });

                var board = MotionBlackboard.Default;
                board.LeftContactWeight = 1f;
                board.RightContactWeight = 0f;
                manager.SetComponentData(entity, board);
                manager.SetComponentData(entity, new LayeredCharacterBakeData
                {
                    RootBoneHash = Names.Hash(new FixedString64Bytes("Root")),
                    PelvisBoneHash = Names.Hash(new FixedString64Bytes("Hips")),
                    LeftFootBoneHash = Names.Hash(new FixedString64Bytes("LeftFoot")),
                    RightFootBoneHash = Names.Hash(new FixedString64Bytes("RightFoot")),
                    ChestBoneHash = Names.Hash(new FixedString64Bytes("Chest")),
                    FootLock = FootLockParams.Default,
                    EnableFootLock = 1
                });

                var boneEntities = new Entity[boneCount];
                var bBuf = manager.AddBuffer<BoneEntity>(entity);
                for (var b = 0; b < boneCount; b++)
                {
                    var be = manager.CreateEntity(typeof(LocalTransform), typeof(Parent));
                    bBuf.Add(new BoneEntity { Value = be });
                    boneEntities[b] = be;
                }
                for (var b = 0; b < boneCount; b++)
                {
                    manager.SetComponentData(boneEntities[b], new LocalTransform { Position = rests[b].Position, Rotation = rests[b].Rotation, Scale = 1f });
                    manager.SetComponentData(boneEntities[b], new Parent { Value = parents[b] >= 0 ? boneEntities[parents[b]] : entity });
                }

                var armTarget = manager.CreateEntity(typeof(LocalTransform));
                manager.SetComponentData(armTarget, LocalTransform.FromPosition(-0.4f, 1.4f, 0.2f));
                var legTarget = manager.CreateEntity(typeof(LocalTransform));
                manager.SetComponentData(legTarget, LocalTransform.FromPosition(0.12f, 0.20f, 0.25f));
                var legPole = manager.CreateEntity(typeof(LocalTransform));
                manager.SetComponentData(legPole, LocalTransform.FromPosition(0.12f, 0.50f, 0.70f));
                var preConstraints = manager.AddBuffer<TwoBoneConstraint>(entity);
                preConstraints.Add(new TwoBoneConstraint
                {
                    Upper = boneEntities[9],
                    Middle = boneEntities[10],
                    End = boneEntities[11],
                    Target = armTarget,
                    Position = new float3(-0.4f, 1.4f, 0.2f),
                    PolePosition = new float3(-0.3f, 1.2f, -0.3f),
                    Weight = 1f
                });
                preConstraints.Add(new TwoBoneConstraint
                {
                    Upper = boneEntities[6],
                    Middle = boneEntities[7],
                    End = boneEntities[8],
                    Target = legTarget,
                    Pole = legPole,
                    Position = new float3(0.12f, 0.20f, 0.25f),
                    PolePosition = new float3(0.12f, 0.50f, 0.70f),
                    Weight = 1f
                });

                var cBuf = manager.AddBuffer<ClipAsset>(entity);
                cBuf.Add(clips[0]);
                var mBuf = manager.AddBuffer<MaskAsset>(entity);
                mBuf.Add(masks[0]);
                var sBuf = manager.AddBuffer<ClipState>(entity);
                sBuf.Add(new ClipState { Clip = Names.ClipAt(clips, 0), Layer = 0, Wrap = global::SA.Wrap.Loop, Phase = 0f, Weight = 1f, Fade = 1f });

                bakeSys.Update();

                var bakedConstraints = manager.GetBuffer<TwoBoneConstraint>(entity);
                Assert.That(bakedConstraints.Length, Is.EqualTo(4));
                Assert.That(bakedConstraints[0].Target, Is.EqualTo(armTarget));
                Assert.That(bakedConstraints[1].Target, Is.EqualTo(legTarget));
                Assert.That(bakedConstraints[1].Pole, Is.EqualTo(legPole));
                var lockCfg = manager.GetComponentData<FootLockConfig>(entity);
                Assert.That(lockCfg.Enabled, Is.EqualTo((byte)1));
                Assert.That(lockCfg.LeftFootConstraintIndex, Is.EqualTo(2));
                Assert.That(lockCfg.RightFootConstraintIndex, Is.EqualTo(3));

                world.SetTime(new TimeData(1f / 60f, 1f / 60f));
                lockSys.Update(world.Unmanaged);
                ikSys.Update(world.Unmanaged);
                manager.CompleteAllTrackedJobs();

                var initialLeftWorld = ComputeEntityWorldPosition(manager, boneEntities[5]);
                var initialRightReach = ComputeEntityWorldPosition(manager, boneEntities[8]);
                Assert.That(math.distance(initialRightReach, new float3(0.12f, 0.20f, 0.25f)), Is.LessThan(0.03f));

                manager.SetComponentData(entity, LocalTransform.FromPosition(0.12f, 0f, 0.08f));
                for (var b = 0; b < boneCount; b++)
                    manager.SetComponentData(boneEntities[b], new LocalTransform { Position = rests[b].Position, Rotation = rests[b].Rotation, Scale = 1f });

                world.SetTime(new TimeData(2f / 60f, 1f / 60f));
                lockSys.Update(world.Unmanaged);
                ikSys.Update(world.Unmanaged);
                manager.CompleteAllTrackedJobs();

                var solvedLeftWorld = ComputeEntityWorldPosition(manager, boneEntities[5]);
                var solvedRightReach = ComputeEntityWorldPosition(manager, boneEntities[8]);
                Assert.That(math.distance(solvedLeftWorld, initialLeftWorld), Is.LessThan(0.03f));
                Assert.That(math.distance(solvedRightReach, new float3(0.12f, 0.20f, 0.25f)), Is.LessThan(0.03f));
                var afterConstraints = manager.GetBuffer<TwoBoneConstraint>(entity);
                Assert.That(afterConstraints[0].Target, Is.EqualTo(armTarget));
                Assert.That(afterConstraints[1].Target, Is.EqualTo(legTarget));
                Assert.That(afterConstraints[1].Pole, Is.EqualTo(legPole));
                Assert.That(afterConstraints[1].Weight, Is.EqualTo(1f).Within(1e-4f));

                manager.SetComponentData(entity, LocalTransform.Identity);
                var stepTime = 2f / 60f;
                var prevRightPos = float3.zero;
                for (var tick = 0; tick < 10; tick++)
                {
                    var curBoard = manager.GetComponentData<MotionBlackboard>(entity);
                    curBoard.RightContactWeight = (tick == 0 || tick == 9) ? 1f : 0f;
                    manager.SetComponentData(entity, curBoard);
                    for (var b = 0; b < boneCount; b++)
                        manager.SetComponentData(boneEntities[b], new LocalTransform { Position = rests[b].Position, Rotation = rests[b].Rotation, Scale = 1f });

                    stepTime += 1f / 60f;
                    world.SetTime(new TimeData(stepTime, 1f / 60f));
                    lockSys.Update(world.Unmanaged);
                    ikSys.Update(world.Unmanaged);
                    manager.CompleteAllTrackedJobs();

                    var curConstraints = manager.GetBuffer<TwoBoneConstraint>(entity);
                    var curLockState = manager.GetComponentData<FootLockState>(entity);
                    Assert.That(curConstraints[3].Weight, Is.EqualTo(0f).Within(1e-5f));
                    Assert.That(curLockState.RightAnchor.LockWeight, Is.EqualTo(0f).Within(1e-5f));
                    var curRightPos = ComputeEntityWorldPosition(manager, boneEntities[8]);
                    Assert.That(math.distance(curRightPos, new float3(0.12f, 0.20f, 0.25f)), Is.LessThan(0.03f));
                    if (tick > 0)
                        Assert.That(math.distance(curRightPos, prevRightPos), Is.LessThan(1e-4f));
                    prevRightPos = curRightPos;
                }
            }
            finally
            {
                DisposeAssets(skeleton, clips, masks, default);
            }
        }

        [Test]
        public void LayeredCharacterBakingSystemWarnsAndDisablesFootLockOnGpuRig()
        {
            BuildMirroredHumanoidRigAndClips(out var skeleton, out var clips, out var masks, out var skin, out _);
            using var world = new World("SA.Layers.Tests.FootLockGpuWarn");
            try
            {
                var manager = world.EntityManager;
                var sys = world.GetOrCreateSystemManaged<LayeredCharacterBakingSystem>();
                var entity = manager.CreateEntity(typeof(Rig), typeof(LayeredCharacterBakeData));
                manager.SetComponentData(entity, new Rig { Value = skeleton });
                manager.SetComponentData(entity, new LayeredCharacterBakeData
                {
                    RootBoneHash = Names.Hash(new FixedString64Bytes("Root")),
                    PelvisBoneHash = Names.Hash(new FixedString64Bytes("Hips")),
                    LeftFootBoneHash = Names.Hash(new FixedString64Bytes("LeftFoot")),
                    RightFootBoneHash = Names.Hash(new FixedString64Bytes("RightFoot")),
                    ChestBoneHash = Names.Hash(new FixedString64Bytes("Chest")),
                    FootLock = FootLockParams.Default,
                    EnableFootLock = 1
                });
                var cBuf = manager.AddBuffer<ClipAsset>(entity);
                foreach (var c in clips) cBuf.Add(c);

                LogAssert.Expect(LogType.Warning, new Regex("EnableFootLock requires Engine\\.Cpu"));
                sys.Update();

                Assert.That(manager.HasComponent<FootLockConfig>(entity), Is.True);
                Assert.That(manager.GetComponentData<FootLockConfig>(entity).Enabled, Is.EqualTo((byte)0));
                Assert.That(manager.HasBuffer<TwoBoneConstraint>(entity), Is.False);
            }
            finally
            {
                DisposeAssets(skeleton, clips, masks, skin);
            }
        }

        [Test]
        public void PoseMatchRecoveryHoldsThroughGetupDespiteUrgentQueriesThenHandsOffToMatching()
        {
            BuildMirroredHumanoidRigAndClips(out var skeleton, out var clips, out var masks, out var skin, out var rigBones);
            var twoClips = new ClipAsset[2];
            twoClips[0] = clips[0];
            using (var cb = new BlobBuilder(Allocator.Temp))
            {
                ref var clip = ref cb.ConstructRoot<Clip>();
                clip.Id = new Hash128(950u, 1u, 1u, 1u);
                clip.RigId = skeleton.Value.Id;
                clip.NameHash = 950u;
                clip.Duration = 2.0f;
                clip.FrameCount = 8;
                var samples = cb.Allocate(ref clip.Samples, 8 * 5);
                for (var f = 0; f < 8; f++)
                {
                    samples[f * 5 + 0] = BonePose.Identity;
                    samples[f * 5 + 1] = new BonePose { Position = new float3(0f, 0.96f, 0f), Rotation = quaternion.identity, Scale = new float3(1f) };
                    samples[f * 5 + 2] = new BonePose { Position = new float3(0f, 0.45f, 0f), Rotation = quaternion.identity, Scale = new float3(1f) };
                    samples[f * 5 + 3] = new BonePose { Position = new float3(-0.15f, -0.90f, 0f), Rotation = quaternion.identity, Scale = new float3(1f) };
                    samples[f * 5 + 4] = new BonePose { Position = new float3(0.15f, -0.90f, 0f), Rotation = quaternion.identity, Scale = new float3(1f) };
                }
                var refArr = cb.Allocate(ref clip.Reference, 5);
                for (var b = 0; b < 5; b++) refArr[b] = samples[b];
                twoClips[1] = new ClipAsset { Value = cb.CreateBlobAssetReference<Clip>(Allocator.Persistent), NameHash = clip.NameHash };
            }

            BlobAssetReference<MotionDatabaseBlob> mmDb = default;
            BlobAssetReference<PoseDatabaseBlob> poseDb = default;
            using var world = new World("SA.Layers.Tests.RecoveryHandoff");
            try
            {
                var mmSettings = MotionDatabaseBuildSettings.Default;
                mmSettings.RigBones = rigBones;
                mmDb = MotionDatabaseBuilder.Build(ref skeleton.Value, twoClips, new[]
                {
                    new MotionClipSpec { ClipIndex = 0, Tags = 1u, AllowMirror = 0, Looping = 1, UseFallbackVelocity = 1, FallbackPlanarVelocity = new float2(0f, 0f) }
                }, mmSettings, Allocator.Persistent);

                poseDb = PoseDatabaseBuilder.Build(ref skeleton.Value, twoClips, new[]
                {
                    new PoseClipSpec { ClipIndex = 1, MainFlags = StandardPoseMainFlags.LyingBack, LimbFlags = StandardPoseLimbFlags.Neutral, EntryPointOnly = 1 }
                }, new[] { 1, 2, 3, 4 }, 30f, Allocator.Persistent);

                var manager = world.EntityManager;
                var recSys = world.CreateSystem<PoseMatchRecoverySystem>();
                var mmSys = world.CreateSystem<MotionMatchingSystem>();
                var director = world.CreateSystem<LayeredDirectorSystem>();
                var playback = world.CreateSystem<PlaybackSystem>();

                var pelvis = manager.CreateEntity(typeof(LocalTransform), typeof(PhysicsVelocity));
                manager.SetComponentData(pelvis, LocalTransform.FromPositionRotation(new float3(0f, 0.15f, 0f), quaternion.RotateX(-math.PI * 0.5f)));
                manager.SetComponentData(pelvis, new PhysicsVelocity { Linear = float3.zero, Angular = float3.zero });
                var head = manager.CreateEntity(typeof(LocalTransform));
                manager.SetComponentData(head, LocalTransform.FromPosition(0f, 0.18f, -0.6f));
                var lf = manager.CreateEntity(typeof(LocalTransform));
                manager.SetComponentData(lf, LocalTransform.FromPosition(-0.15f, 0.10f, 0.55f));
                var rf = manager.CreateEntity(typeof(LocalTransform));
                manager.SetComponentData(rf, LocalTransform.FromPosition(0.15f, 0.10f, 0.55f));

                var actor = manager.CreateEntity(
                    typeof(Rig),
                    typeof(TimeScale),
                    typeof(LocalTransform),
                    typeof(Ragdoll),
                    typeof(PoseRecoveryConfig),
                    typeof(MotionBlackboard),
                    typeof(MotionDatabaseRef),
                    typeof(MotionQueryBudget),
                    typeof(PoseDatabaseRef));
                manager.SetComponentData(actor, new Rig { Value = skeleton });
                manager.SetComponentData(actor, new TimeScale { Value = 1f });
                manager.SetComponentData(actor, LocalTransform.Identity);
                manager.SetComponentData(actor, new Ragdoll { Mode = RagdollMode.Limp, MaxStrength = 100f, Strength = 0f, Spawned = 1 });
                manager.SetComponentData(actor, new PoseRecoveryConfig { VelToleranceSq = 0.2f, AngVelToleranceSq = 0.5f, MotionlessSeconds = 0.2f, BlendSeconds = 0.25f, RecoveryHandoffPhase = 0.90f, TargetLayer = 0, Enabled = 1 });
                manager.SetComponentData(actor, MotionBlackboard.Default);
                manager.SetComponentData(actor, new MotionDatabaseRef { Value = mmDb, DatabaseWeights = MotionDatabaseWeights.Default });
                manager.SetComponentData(actor, MotionQueryBudget.Default);
                manager.SetComponentData(actor, new PoseDatabaseRef { Value = poseDb, PositionWeight = 1f, VelocityWeight = 0f, MainFlagPenalty = 25f, LimbFlagPenalty = 2f });

                var bodies = manager.AddBuffer<RagdollBody>(actor);
                bodies.Add(new RagdollBody { Body = pelvis, BoneIndex = 1 });
                bodies.Add(new RagdollBody { Body = head, BoneIndex = 2 });
                bodies.Add(new RagdollBody { Body = lf, BoneIndex = 3 });
                bodies.Add(new RagdollBody { Body = rf, BoneIndex = 4 });
                var cBuf = manager.AddBuffer<ClipAsset>(actor);
                foreach (var c in twoClips) cBuf.Add(c);
                var mBuf = manager.AddBuffer<MaskAsset>(actor);
                foreach (var m in masks) mBuf.Add(m);
                manager.AddBuffer<ClipState>(actor);
                manager.AddBuffer<LayerCommand>(actor);
                manager.AddBuffer<TransitionIntent>(actor);

                var idleId = Names.ClipAt(twoClips, 0);
                var getupId = Names.ClipAt(twoClips, 1);

                void Step(int stepIdx, float dt)
                {
                    world.SetTime(new TimeData((stepIdx + 1) * dt, dt));
                    recSys.Update(world.Unmanaged);
                    mmSys.Update(world.Unmanaged);
                    director.Update(world.Unmanaged);
                    playback.Update(world.Unmanaged);
                    manager.CompleteAllTrackedJobs();
                }

                for (var s = 0; s < 3; s++)
                    Step(s, 0.1f);

                Assert.That(manager.GetComponentData<MotionBlackboard>(actor).RecoveryActive, Is.EqualTo((byte)1));
                Assert.That(global::SA.Playback.IsPlaying(manager.GetBuffer<ClipState>(actor), 0, getupId), Is.True);

                for (var s = 3; s < 10; s++)
                {
                    if (s == 5)
                    {
                        var urgentBoard = manager.GetComponentData<MotionBlackboard>(actor);
                        urgentBoard.RequiredTags = 1u;
                        urgentBoard.DesiredSpeed = 5f;
                        urgentBoard.DesiredFacingRadians = 1.6f;
                        manager.SetComponentData(actor, urgentBoard);
                    }
                    Step(s, 0.1f);
                }

                Assert.That(manager.GetComponentData<MotionBlackboard>(actor).RecoveryActive, Is.EqualTo((byte)1));
                Assert.That(global::SA.Playback.IsPlaying(manager.GetBuffer<ClipState>(actor), 0, getupId), Is.True);

                for (var s = 10; s < 25; s++)
                    Step(s, 0.1f);

                var finalBoard = manager.GetComponentData<MotionBlackboard>(actor);
                Assert.That(finalBoard.RecoveryActive, Is.EqualTo((byte)0));
                Assert.That(finalBoard.ActiveClipIndex, Is.EqualTo(0));
                Assert.That(global::SA.Playback.IsPlaying(manager.GetBuffer<ClipState>(actor), 0, idleId), Is.True);
            }
            finally
            {
                if (mmDb.IsCreated) mmDb.Dispose();
                if (poseDb.IsCreated) poseDb.Dispose();
                if (twoClips[1].Value.IsCreated) twoClips[1].Value.Dispose();
                DisposeAssets(skeleton, clips, masks, skin);
            }
        }

        [Test]
        public void LayeredCharacterSetupPreservesCpuEngineOnExistingRagdoll()
        {
            var go = new GameObject("TestRagdollHero");
            var hips = new GameObject("Hips").transform;
            hips.SetParent(go.transform);
            var rig = go.AddComponent<RigAuthoring>();
            rig.Engine = Engine.Cpu;
            go.AddComponent<RagdollAuthoring>();

            try
            {
                var layered = LayeredCharacterSetup.Configure(go);
                Assert.That(layered.EnableFootLock, Is.False);
                Assert.That(go.GetComponent<RigAuthoring>().Engine, Is.EqualTo(Engine.Cpu));
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(go);
            }
        }

        [Test]
        public void MotionMatchingDrivesFootContactsFromActualPlaybackAcrossPausedAndRejectedFrames()
        {
            BuildMirroredHumanoidRigAndClips(out var skeleton, out var clips, out var masks, out var skin, out var rigBones);
            BlobAssetReference<MotionDatabaseBlob> db = default;
            var alternating = new ClipAsset[1];
            try
            {
                using (var cb = new BlobBuilder(Allocator.Temp))
                {
                    ref var c = ref cb.ConstructRoot<Clip>();
                    c.Id = new Hash128(960u, 0u, 1u, 1u);
                    c.RigId = skeleton.Value.Id;
                    c.NameHash = 960u;
                    c.Duration = 1.0f;
                    c.FrameCount = 16;
                    var s = cb.Allocate(ref c.Samples, 16 * 5);
                    for (var f = 0; f < 16; f++)
                    {
                        var firstHalf = f < 8;
                        s[f * 5 + 0] = BonePose.Identity;
                        s[f * 5 + 1] = new BonePose { Position = new float3(0f, 0.96f, 0f), Rotation = quaternion.identity, Scale = new float3(1f) };
                        s[f * 5 + 2] = new BonePose { Position = new float3(0f, 0.45f, 0f), Rotation = quaternion.identity, Scale = new float3(1f) };
                        s[f * 5 + 3] = new BonePose { Position = new float3(-0.15f, firstHalf ? -0.90f : -0.60f, 0f), Rotation = quaternion.identity, Scale = new float3(1f) };
                        s[f * 5 + 4] = new BonePose { Position = new float3(0.15f, firstHalf ? -0.60f : -0.90f, 0f), Rotation = quaternion.identity, Scale = new float3(1f) };
                    }
                    var r = cb.Allocate(ref c.Reference, 5);
                    for (var b = 0; b < 5; b++) r[b] = s[b];
                    alternating[0] = new ClipAsset { Value = cb.CreateBlobAssetReference<Clip>(Allocator.Persistent), NameHash = c.NameHash };
                }

                var settings = MotionDatabaseBuildSettings.Default;
                settings.RigBones = rigBones;
                db = MotionDatabaseBuilder.Build(ref skeleton.Value, alternating, new[]
                {
                    new MotionClipSpec { ClipIndex = 0, Tags = 1u, AllowMirror = 0, Looping = 1, UseFallbackVelocity = 1, FallbackPlanarVelocity = float2.zero }
                }, settings, Allocator.Persistent);

                using var world = new World("SA.Layers.Tests.Contacts");
                var manager = world.EntityManager;
                var mmSys = world.CreateSystem<MotionMatchingSystem>();
                var director = world.CreateSystem<LayeredDirectorSystem>();
                var playback = world.CreateSystem<PlaybackSystem>();

                var e = manager.CreateEntity(typeof(Rig), typeof(TimeScale), typeof(LocalTransform), typeof(MotionBlackboard), typeof(MotionDatabaseRef));
                manager.SetComponentData(e, new Rig { Value = skeleton });
                manager.SetComponentData(e, new TimeScale { Value = 1f });
                manager.SetComponentData(e, LocalTransform.Identity);
                var bInit = MotionBlackboard.Default;
                bInit.RequiredTags = 1u;
                manager.SetComponentData(e, bInit);
                manager.SetComponentData(e, new MotionDatabaseRef { Value = db, QueryIntervalSeconds = 0.01f, DatabaseWeights = MotionDatabaseWeights.Default });

                var cBuf = manager.AddBuffer<ClipAsset>(e);
                cBuf.Add(alternating[0]);
                var mBuf = manager.AddBuffer<MaskAsset>(e);
                mBuf.Add(masks[0]);
                manager.AddBuffer<ClipState>(e);
                manager.AddBuffer<LayerCommand>(e);

                var time = 0.02;
                world.SetTime(new TimeData(time, 0.02f));
                mmSys.Update(world.Unmanaged);
                director.Update(world.Unmanaged);
                playback.Update(world.Unmanaged);
                manager.CompleteAllTrackedJobs();

                var bStart = manager.GetComponentData<MotionBlackboard>(e);
                Assert.That(bStart.LeftContactWeight, Is.EqualTo(1f));
                Assert.That(bStart.RightContactWeight, Is.EqualTo(0f));

                void AdvanceUntilPhaseInRange(float minPhase, float maxPhase)
                {
                    for (var guard = 0; guard < 100; guard++)
                    {
                        var st = manager.GetBuffer<ClipState>(e);
                        if (st.Length > 0 && st[0].Phase >= minPhase && st[0].Phase <= maxPhase)
                        {
                            mmSys.Update(world.Unmanaged);
                            director.Update(world.Unmanaged);
                            manager.CompleteAllTrackedJobs();
                            return;
                        }
                        time += 0.02;
                        world.SetTime(new TimeData(time, 0.02f));
                        mmSys.Update(world.Unmanaged);
                        director.Update(world.Unmanaged);
                        playback.Update(world.Unmanaged);
                        manager.CompleteAllTrackedJobs();
                    }
                    Assert.Fail($"ClipState phase did not enter [{minPhase}, {maxPhase}].");
                }

                bStart.PauseMotionMatching = 1;
                manager.SetComponentData(e, bStart);
                AdvanceUntilPhaseInRange(0.60f, 0.90f);

                var bPaused = manager.GetComponentData<MotionBlackboard>(e);
                Assert.That(bPaused.LeftContactWeight, Is.EqualTo(0f));
                Assert.That(bPaused.RightContactWeight, Is.EqualTo(1f));

                bPaused.PauseMotionMatching = 0;
                bPaused.SearchTimer = 10f;
                manager.SetComponentData(e, bPaused);
                AdvanceUntilPhaseInRange(0.05f, 0.40f);

                var bBudgetSkipped = manager.GetComponentData<MotionBlackboard>(e);
                Assert.That(bBudgetSkipped.LeftContactWeight, Is.EqualTo(1f));
                Assert.That(bBudgetSkipped.RightContactWeight, Is.EqualTo(0f));

                bBudgetSkipped.SearchTimer = 10f;
                manager.SetComponentData(e, bBudgetSkipped);
                AdvanceUntilPhaseInRange(0.60f, 0.85f);

                var bBeforeSearch = manager.GetComponentData<MotionBlackboard>(e);
                bBeforeSearch.SearchTimer = 0f;
                manager.SetComponentData(e, bBeforeSearch);
                time += 0.02;
                world.SetTime(new TimeData(time, 0.02f));
                mmSys.Update(world.Unmanaged);
                director.Update(world.Unmanaged);
                manager.CompleteAllTrackedJobs();

                var bRejected = manager.GetComponentData<MotionBlackboard>(e);
                Assert.That(bRejected.LeftContactWeight, Is.EqualTo(0f));
                Assert.That(bRejected.RightContactWeight, Is.EqualTo(1f));
            }
            finally
            {
                if (db.IsCreated) db.Dispose();
                if (alternating[0].Value.IsCreated) alternating[0].Value.Dispose();
                DisposeAssets(skeleton, clips, masks, skin);
            }
        }

        [Test]
        public void PoseMatchRecoverySkipsUnmappedBoneChannelsWithoutSubstitutingBodies()
        {
            BuildMirroredHumanoidRigAndClips(out var skeleton, out var clips, out var masks, out var skin, out _);
            BlobAssetReference<PoseDatabaseBlob> poseDb = default;
            using var world = new World("SA.Layers.Tests.UnmappedChannels");
            try
            {
                using (var builder = new BlobBuilder(Allocator.Temp))
                {
                    ref var blob = ref builder.ConstructRoot<PoseDatabaseBlob>();
                    var bIdx = builder.Allocate(ref blob.BoneIndices, 4);
                    bIdx[0] = 1;
                    bIdx[1] = 2;
                    bIdx[2] = 3;
                    bIdx[3] = 4;
                    var entries = builder.Allocate(ref blob.Entries, 2);

                    var e0 = new PoseFeature14 { BoneCount = 4, MainFlags = StandardPoseMainFlags.LyingBack, LimbFlags = StandardPoseLimbFlags.Neutral, ClipIndex = 0, NormalizedPhase = 0f };
                    e0.SetPosition(0, new Float3(0f, 0f, 0f));
                    e0.SetPosition(1, new Float3(0f, 0.5f, 0f));
                    e0.SetPosition(2, new Float3(0f, 0f, 0f));
                    e0.SetPosition(3, new Float3(0f, 0f, 0f));
                    entries[0] = e0;

                    var e1 = new PoseFeature14 { BoneCount = 4, MainFlags = StandardPoseMainFlags.LyingBack, LimbFlags = StandardPoseLimbFlags.Neutral, ClipIndex = 1, NormalizedPhase = 0f };
                    e1.SetPosition(0, new Float3(0f, 0f, 0f));
                    e1.SetPosition(1, new Float3(0f, 3.0f, 0f));
                    e1.SetPosition(2, new Float3(50f, 0f, 0f));
                    e1.SetPosition(3, new Float3(50f, 0f, 0f));
                    entries[1] = e1;

                    poseDb = builder.CreateBlobAssetReference<PoseDatabaseBlob>(Allocator.Persistent);
                }

                var manager = world.EntityManager;
                var recSys = world.CreateSystem<PoseMatchRecoverySystem>();

                var pelvis = manager.CreateEntity(typeof(LocalTransform), typeof(PhysicsVelocity));
                manager.SetComponentData(pelvis, LocalTransform.FromPositionRotation(new float3(0f, 0.15f, 0f), quaternion.RotateX(-math.PI * 0.5f)));
                manager.SetComponentData(pelvis, new PhysicsVelocity { Linear = float3.zero, Angular = float3.zero });
                var chest = manager.CreateEntity(typeof(LocalTransform));
                manager.SetComponentData(chest, LocalTransform.FromPosition(0f, 0.65f, 0f));
                var decoy1 = manager.CreateEntity(typeof(LocalTransform));
                manager.SetComponentData(decoy1, LocalTransform.FromPosition(50f, 0.15f, 0f));
                var decoy2 = manager.CreateEntity(typeof(LocalTransform));
                manager.SetComponentData(decoy2, LocalTransform.FromPosition(50f, 0.15f, 0f));

                var entity = manager.CreateEntity(typeof(Ragdoll), typeof(PoseRecoveryConfig), typeof(MotionBlackboard), typeof(PoseDatabaseRef));
                manager.SetComponentData(entity, new Ragdoll { Mode = RagdollMode.Limp, MaxStrength = 100f, Strength = 0f, Spawned = 1 });
                manager.SetComponentData(entity, new PoseRecoveryConfig { VelToleranceSq = 0.2f, AngVelToleranceSq = 0.5f, MotionlessSeconds = 0.2f, BlendSeconds = 0.25f, TargetLayer = 0, Enabled = 1 });
                manager.SetComponentData(entity, MotionBlackboard.Default);
                manager.SetComponentData(entity, new PoseDatabaseRef { Value = poseDb, PositionWeight = 1f, VelocityWeight = 0f, MainFlagPenalty = 25f, LimbFlagPenalty = 2f });

                var bodies = manager.AddBuffer<RagdollBody>(entity);
                bodies.Add(new RagdollBody { Body = pelvis, BoneIndex = 1 });
                bodies.Add(new RagdollBody { Body = chest, BoneIndex = 2 });
                bodies.Add(new RagdollBody { Body = decoy1, BoneIndex = 98 });
                bodies.Add(new RagdollBody { Body = decoy2, BoneIndex = 99 });

                var cBuf = manager.AddBuffer<ClipAsset>(entity);
                foreach (var c in clips) cBuf.Add(c);
                manager.AddBuffer<ClipState>(entity);
                manager.AddBuffer<LayerCommand>(entity);

                for (var s = 0; s < 3; s++)
                {
                    world.SetTime(new TimeData((s + 1) * 0.1f, 0.1f));
                    recSys.Update(world.Unmanaged);
                    manager.CompleteAllTrackedJobs();
                }

                Assert.That(manager.GetComponentData<Ragdoll>(entity).Mode, Is.EqualTo(RagdollMode.Tracking));
                Assert.That(manager.GetBuffer<LayerCommand>(entity)[0].Clip.Index, Is.EqualTo(0));
            }
            finally
            {
                if (poseDb.IsCreated) poseDb.Dispose();
                DisposeAssets(skeleton, clips, masks, skin);
            }
        }

        [Test]
        public void TimelineMotionWarpRebindsAcrossLayerClipChangeAndYieldsToGameplayReplacement()
        {
            BuildMirroredHumanoidRigAndClips(out var skeleton, out var clips, out var masks, out var skin, out _);
            using var world = new World("SA.Layers.Tests.WarpRebindOwnership");
            var manager = world.EntityManager;
            try
            {
                var bridge = world.CreateSystem<PostAnimBridgeSystem>();
                var actor = manager.CreateEntity(typeof(Rig), typeof(LocalTransform), typeof(MotionBlackboard), typeof(MotionWarpTarget), typeof(TimelineMotionWarpState));
                manager.SetComponentEnabled<MotionWarpTarget>(actor, false);
                manager.SetComponentData(actor, new Rig { Value = skeleton });
                manager.SetComponentData(actor, LocalTransform.FromPosition(1f, 0f, 0f));
                manager.SetComponentData(actor, MotionBlackboard.Default);
                var cBuf = manager.AddBuffer<ClipAsset>(actor);
                foreach (var c in clips) cBuf.Add(c);
                var sBuf = manager.AddBuffer<ClipState>(actor);
                sBuf.Add(new ClipState { Clip = Names.ClipAt(clips, 0), Layer = 0, Wrap = global::SA.Wrap.Clamp, Phase = 0.2f, Weight = 1f, Fade = 1f, Speed = 1f });

                manager.SetComponentData(actor, new TimelineMotionWarpState
                {
                    TargetLocalOffset = new float3(2f, 0f, 0f),
                    WatchLayer = 0,
                    StartPhase = 0.1f,
                    EndPhase = 1f,
                    WarpTranslation = true,
                    Active = true,
                    Version = 1
                });
                bridge.Update(world.Unmanaged);
                manager.CompleteAllTrackedJobs();

                var warp0 = manager.GetComponentData<MotionWarpTarget>(actor);
                Assert.That(warp0.TargetPosition.x, Is.EqualTo(3f).Within(1e-4f));
                Assert.That(warp0.WatchClip.Index, Is.EqualTo(0));

                sBuf = manager.GetBuffer<ClipState>(actor);
                sBuf.Clear();
                sBuf.Add(new ClipState { Clip = Names.ClipAt(clips, 1), Layer = 0, Wrap = global::SA.Wrap.Clamp, Phase = 0.1f, Weight = 1f, Fade = 1f, Speed = 1f });
                manager.SetComponentData(actor, LocalTransform.FromPosition(10f, 0f, 0f));
                var ws = manager.GetComponentData<TimelineMotionWarpState>(actor);
                ws.Version++;
                manager.SetComponentData(actor, ws);

                bridge.Update(world.Unmanaged);
                manager.CompleteAllTrackedJobs();

                var warp1 = manager.GetComponentData<MotionWarpTarget>(actor);
                Assert.That(warp1.TargetPosition.x, Is.EqualTo(3f).Within(1e-4f));
                Assert.That(warp1.WatchClip.Index, Is.EqualTo(1));
                Assert.That(warp1.Initialized, Is.EqualTo((byte)0));

                warp1.TargetPosition = new float3(50f, 0f, 50f);
                manager.SetComponentData(actor, warp1);
                ws = manager.GetComponentData<TimelineMotionWarpState>(actor);
                ws.Version++;
                manager.SetComponentData(actor, ws);
                bridge.Update(world.Unmanaged);
                manager.CompleteAllTrackedJobs();
                Assert.That(manager.GetComponentData<MotionWarpTarget>(actor).TargetPosition.x, Is.EqualTo(50f).Within(1e-4f));

                ws = manager.GetComponentData<TimelineMotionWarpState>(actor);
                ws.TargetLocalOffset = new float3(4f, 0f, 0f);
                ws.Version++;
                manager.SetComponentData(actor, ws);
                bridge.Update(world.Unmanaged);
                manager.CompleteAllTrackedJobs();
                Assert.That(manager.GetComponentData<MotionWarpTarget>(actor).TargetPosition.x, Is.EqualTo(50f).Within(1e-4f));

                ws = manager.GetComponentData<TimelineMotionWarpState>(actor);
                ws.Version++;
                manager.SetComponentData(actor, ws);
                bridge.Update(world.Unmanaged);
                manager.CompleteAllTrackedJobs();
                Assert.That(manager.GetComponentData<MotionWarpTarget>(actor).TargetPosition.x, Is.EqualTo(50f).Within(1e-4f));

                ws = manager.GetComponentData<TimelineMotionWarpState>(actor);
                ws.Active = false;
                ws.Version++;
                manager.SetComponentData(actor, ws);
                bridge.Update(world.Unmanaged);
                manager.CompleteAllTrackedJobs();
                Assert.That(manager.IsComponentEnabled<MotionWarpTarget>(actor), Is.True);
                Assert.That(manager.GetComponentData<MotionWarpTarget>(actor).TargetPosition.x, Is.EqualTo(50f).Within(1e-4f));

                manager.SetComponentEnabled<MotionWarpTarget>(actor, false);
                ws = manager.GetComponentData<TimelineMotionWarpState>(actor);
                ws.Active = true;
                ws.TargetLocalOffset = new float3(2f, 0f, 0f);
                ws.Version++;
                manager.SetComponentData(actor, ws);
                bridge.Update(world.Unmanaged);
                manager.CompleteAllTrackedJobs();
                Assert.That(manager.IsComponentEnabled<MotionWarpTarget>(actor), Is.True);
                Assert.That(manager.GetComponentData<MotionWarpTarget>(actor).TargetPosition.x, Is.EqualTo(12f).Within(1e-4f));
            }
            finally
            {
                DisposeAssets(skeleton, clips, masks, skin);
            }
        }

        [Test]
        public void TrajectorySystemUsesCustomDatabaseHorizons()
        {
            BuildMirroredHumanoidRigAndClips(out var skeleton, out var clips, out var masks, out var skin, out var rigBones);
            BlobAssetReference<MotionDatabaseBlob> db = default;
            BlobAssetReference<MotionDatabaseBlob> dbInvalid = default;
            using var world = new World("SA.Layers.Tests.CustomHorizons");
            try
            {
                var settings = MotionDatabaseBuildSettings.Default;
                settings.RigBones = rigBones;
                settings.Horizons = new float3(0.5f, 1.0f, 1.5f);
                db = MotionDatabaseBuilder.Build(ref skeleton.Value, clips, new[]
                {
                    new MotionClipSpec { ClipIndex = 0, Tags = 1u, Looping = 1, UseFallbackVelocity = 1, FallbackPlanarVelocity = new float2(0f, 2f) }
                }, settings, Allocator.Persistent);

                var invalidSettings = MotionDatabaseBuildSettings.Default;
                invalidSettings.RigBones = rigBones;
                invalidSettings.Horizons = new float3(0f, 0.4f, 0.6f);
                dbInvalid = MotionDatabaseBuilder.Build(ref skeleton.Value, clips, new[]
                {
                    new MotionClipSpec { ClipIndex = 0, Tags = 1u, Looping = 1, UseFallbackVelocity = 1, FallbackPlanarVelocity = new float2(0f, 1f) }
                }, invalidSettings, Allocator.Persistent);

                Assert.That(dbInvalid.Value.Horizons, Is.EqualTo(new float3(0.2f, 0.4f, 0.6f)));
                Assert.That(dbInvalid.Value.Features[0].TrajPosNear.Y, Is.EqualTo(0.2f).Within(1e-3f));

                var manager = world.EntityManager;
                var trajSys = world.CreateSystem<TrajectorySystem>();
                var e = manager.CreateEntity(typeof(LocalTransform), typeof(MotionBlackboard), typeof(MotionDatabaseRef));
                manager.SetComponentData(e, LocalTransform.Identity);
                var b = MotionBlackboard.Default;
                b.MoveInput = new float2(0f, 1f);
                b.DesiredSpeed = 2f;
                b.PlanarVelocity = new float2(0f, 2f);
                manager.SetComponentData(e, b);
                manager.SetComponentData(e, new MotionDatabaseRef { Value = db });

                world.SetTime(new TimeData(1f / 60f, 1f / 60f));
                trajSys.Update(world.Unmanaged);
                manager.CompleteAllTrackedJobs();

                var outB = manager.GetComponentData<MotionBlackboard>(e);
                Assert.That(outB.HorizonNear.LocalPosition.Z, Is.EqualTo(1.0f).Within(1e-2f));
                Assert.That(outB.HorizonMid.LocalPosition.Z, Is.EqualTo(2.0f).Within(1e-2f));
                Assert.That(outB.HorizonFar.LocalPosition.Z, Is.EqualTo(3.0f).Within(1e-2f));

                var eInv = manager.CreateEntity(typeof(LocalTransform), typeof(MotionBlackboard), typeof(MotionDatabaseRef));
                manager.SetComponentData(eInv, LocalTransform.Identity);
                var bInv = MotionBlackboard.Default;
                bInv.MoveInput = new float2(0f, 1f);
                bInv.DesiredSpeed = 1f;
                bInv.PlanarVelocity = new float2(0f, 1f);
                manager.SetComponentData(eInv, bInv);
                manager.SetComponentData(eInv, new MotionDatabaseRef { Value = dbInvalid });

                world.SetTime(new TimeData(2f / 60f, 1f / 60f));
                trajSys.Update(world.Unmanaged);
                manager.CompleteAllTrackedJobs();

                var outInv = manager.GetComponentData<MotionBlackboard>(eInv);
                Assert.That(outInv.HorizonNear.LocalPosition.Z, Is.EqualTo(dbInvalid.Value.Features[0].TrajPosNear.Y).Within(1e-2f));
            }
            finally
            {
                if (db.IsCreated) db.Dispose();
                if (dbInvalid.IsCreated) dbInvalid.Dispose();
                DisposeAssets(skeleton, clips, masks, skin);
            }
        }

        [Test]
        public void NonLoopingMotionMatchingEntryClampsAtEndWhenSearchPaused()
        {
            BuildMirroredHumanoidRigAndClips(out var skeleton, out var clips, out var masks, out var skin, out var rigBones);
            BlobAssetReference<MotionDatabaseBlob> db = default;
            using var world = new World("SA.Layers.Tests.NonLoopingClamp");
            try
            {
                var settings = MotionDatabaseBuildSettings.Default;
                settings.RigBones = rigBones;
                db = MotionDatabaseBuilder.Build(ref skeleton.Value, clips, new[]
                {
                    new MotionClipSpec { ClipIndex = 0, Tags = 1u, AllowMirror = 0, Looping = 0, UseFallbackVelocity = 1, FallbackPlanarVelocity = new float2(0f, 3f) }
                }, settings, Allocator.Persistent);

                var manager = world.EntityManager;
                var mmSys = world.CreateSystem<MotionMatchingSystem>();
                var director = world.CreateSystem<LayeredDirectorSystem>();
                var playback = world.CreateSystem<PlaybackSystem>();

                var e = manager.CreateEntity(typeof(Rig), typeof(TimeScale), typeof(LocalTransform), typeof(MotionBlackboard), typeof(MotionDatabaseRef));
                manager.SetComponentData(e, new Rig { Value = skeleton });
                manager.SetComponentData(e, new TimeScale { Value = 1f });
                manager.SetComponentData(e, LocalTransform.Identity);
                var bInit = MotionBlackboard.Default;
                bInit.RequiredTags = 1u;
                manager.SetComponentData(e, bInit);
                manager.SetComponentData(e, new MotionDatabaseRef { Value = db, DatabaseWeights = MotionDatabaseWeights.Default });
                var cBuf = manager.AddBuffer<ClipAsset>(e);
                foreach (var c in clips) cBuf.Add(c);
                var mBuf = manager.AddBuffer<MaskAsset>(e);
                foreach (var m in masks) mBuf.Add(m);
                manager.AddBuffer<ClipState>(e);
                manager.AddBuffer<LayerCommand>(e);

                world.SetTime(new TimeData(0.02, 0.02f));
                mmSys.Update(world.Unmanaged);
                director.Update(world.Unmanaged);
                playback.Update(world.Unmanaged);
                manager.CompleteAllTrackedJobs();

                var stBuf = manager.GetBuffer<ClipState>(e);
                Assert.That(stBuf.Length, Is.EqualTo(1));
                Assert.That(stBuf[0].Wrap, Is.EqualTo(global::SA.Wrap.Clamp));

                var paused = manager.GetComponentData<MotionBlackboard>(e);
                paused.PauseMotionMatching = 1;
                manager.SetComponentData(e, paused);

                var clip0 = Names.ClipAt(clips, 0);
                for (var s = 1; s < 70; s++)
                {
                    world.SetTime(new TimeData(0.02 + s * 0.02, 0.02f));
                    mmSys.Update(world.Unmanaged);
                    director.Update(world.Unmanaged);
                    playback.Update(world.Unmanaged);
                    manager.CompleteAllTrackedJobs();
                }

                stBuf = manager.GetBuffer<ClipState>(e);
                Assert.That(global::SA.Playback.HasFinished(stBuf, 0, clip0), Is.True);
                Assert.That(stBuf[0].Phase, Is.EqualTo(1f).Within(1e-5f));
            }
            finally
            {
                if (db.IsCreated) db.Dispose();
                DisposeAssets(skeleton, clips, masks, skin);
            }
        }

        [Test]
        public void MotionMatchingClearsContactsWhenPlayingUnrepresentedGetupOrNoClip()
        {
            BuildMirroredHumanoidRigAndClips(out var skeleton, out var clips, out var masks, out var skin, out var rigBones);
            var idleClip = default(ClipAsset);
            var getupClip = default(ClipAsset);
            BlobAssetReference<MotionDatabaseBlob> mmDb = default;
            BlobAssetReference<PoseDatabaseBlob> poseDb = default;
            using var world = new World("SA.Layers.Tests.ClearStaleContacts");
            try
            {
                const int boneCount = 5;
                using (var cb = new BlobBuilder(Allocator.Temp))
                {
                    ref var c = ref cb.ConstructRoot<Clip>();
                    c.Id = new Hash128(970u, 0u, 1u, 1u);
                    c.RigId = skeleton.Value.Id;
                    c.NameHash = 970u;
                    c.Duration = 1f;
                    c.FrameCount = 8;
                    var s = cb.Allocate(ref c.Samples, 8 * boneCount);
                    for (var f = 0; f < 8; f++)
                    {
                        s[f * boneCount + 0] = BonePose.Identity;
                        s[f * boneCount + 1] = new BonePose { Position = new float3(0f, 0.96f, 0f), Rotation = quaternion.identity, Scale = new float3(1f) };
                        s[f * boneCount + 2] = new BonePose { Position = new float3(0f, 0.45f, 0f), Rotation = quaternion.identity, Scale = new float3(1f) };
                        s[f * boneCount + 3] = new BonePose { Position = new float3(-0.15f, -0.90f, 0f), Rotation = quaternion.identity, Scale = new float3(1f) };
                        s[f * boneCount + 4] = new BonePose { Position = new float3(0.15f, -0.60f, 0f), Rotation = quaternion.identity, Scale = new float3(1f) };
                    }
                    var r = cb.Allocate(ref c.Reference, boneCount);
                    for (var b = 0; b < boneCount; b++) r[b] = s[b];
                    idleClip = new ClipAsset { Value = cb.CreateBlobAssetReference<Clip>(Allocator.Persistent), NameHash = c.NameHash };
                }

                using (var cb = new BlobBuilder(Allocator.Temp))
                {
                    ref var c = ref cb.ConstructRoot<Clip>();
                    c.Id = new Hash128(971u, 0u, 1u, 1u);
                    c.RigId = skeleton.Value.Id;
                    c.NameHash = 971u;
                    c.Duration = 1f;
                    c.FrameCount = 8;
                    var s = cb.Allocate(ref c.Samples, 8 * boneCount);
                    for (var f = 0; f < 8; f++)
                    {
                        s[f * boneCount + 0] = BonePose.Identity;
                        s[f * boneCount + 1] = new BonePose { Position = new float3(0f, 0.25f, 0f), Rotation = quaternion.RotateX(-math.PI * 0.5f), Scale = new float3(1f) };
                        s[f * boneCount + 2] = new BonePose { Position = new float3(0f, 0.45f, 0f), Rotation = quaternion.identity, Scale = new float3(1f) };
                        s[f * boneCount + 3] = new BonePose { Position = new float3(-0.15f, -0.60f, 0.4f), Rotation = quaternion.identity, Scale = new float3(1f) };
                        s[f * boneCount + 4] = new BonePose { Position = new float3(0.15f, -0.60f, 0.4f), Rotation = quaternion.identity, Scale = new float3(1f) };
                    }
                    var r = cb.Allocate(ref c.Reference, boneCount);
                    for (var b = 0; b < boneCount; b++) r[b] = s[b];
                    getupClip = new ClipAsset { Value = cb.CreateBlobAssetReference<Clip>(Allocator.Persistent), NameHash = c.NameHash };
                }

                var twoClips = new[] { idleClip, getupClip };
                var mmSettings = MotionDatabaseBuildSettings.Default;
                mmSettings.RigBones = rigBones;
                mmDb = MotionDatabaseBuilder.Build(ref skeleton.Value, twoClips, new[]
                {
                    new MotionClipSpec { ClipIndex = 0, Tags = 1u, AllowMirror = 0, Looping = 1, UseFallbackVelocity = 1, FallbackPlanarVelocity = float2.zero }
                }, mmSettings, Allocator.Persistent);

                poseDb = PoseDatabaseBuilder.Build(ref skeleton.Value, twoClips, new[]
                {
                    new PoseClipSpec { ClipIndex = 1, MainFlags = StandardPoseMainFlags.LyingBack, LimbFlags = StandardPoseLimbFlags.Neutral, EntryPointOnly = 1 }
                }, new[] { 1, 2, 3, 4 }, 30f, Allocator.Persistent);

                void RunRecoverySwitchCase(bool useInertial)
                {
                    using var world = new World("SA.Layers.Tests.ClearStaleContacts");
                    var manager = world.EntityManager;
                    var recSys = world.CreateSystem<PoseMatchRecoverySystem>();
                    var mmSys = world.CreateSystem<MotionMatchingSystem>();
                    var director = world.CreateSystem<LayeredDirectorSystem>();
                    var playback = world.CreateSystem<PlaybackSystem>();

                    var pelvis = manager.CreateEntity(typeof(LocalTransform), typeof(PhysicsVelocity));
                    manager.SetComponentData(pelvis, LocalTransform.FromPositionRotation(new float3(0f, 0.15f, 0f), quaternion.RotateX(-math.PI * 0.5f)));
                    manager.SetComponentData(pelvis, new PhysicsVelocity { Linear = float3.zero, Angular = float3.zero });
                    var head = manager.CreateEntity(typeof(LocalTransform));
                    manager.SetComponentData(head, LocalTransform.FromPosition(0f, 0.18f, -0.6f));
                    var lf = manager.CreateEntity(typeof(LocalTransform));
                    manager.SetComponentData(lf, LocalTransform.FromPosition(-0.15f, 0.10f, 0.55f));
                    var rf = manager.CreateEntity(typeof(LocalTransform));
                    manager.SetComponentData(rf, LocalTransform.FromPosition(0.15f, 0.10f, 0.55f));

                    var actor = manager.CreateEntity(
                        typeof(Rig),
                        typeof(TimeScale),
                        typeof(LocalTransform),
                        typeof(Ragdoll),
                        typeof(PoseRecoveryConfig),
                        typeof(MotionBlackboard),
                        typeof(MotionDatabaseRef),
                        typeof(PoseDatabaseRef));
                    manager.SetComponentData(actor, new Rig { Value = skeleton });
                    manager.SetComponentData(actor, new TimeScale { Value = 1f });
                    manager.SetComponentData(actor, LocalTransform.Identity);
                    manager.SetComponentData(actor, new Ragdoll { Mode = RagdollMode.Tracking, MaxStrength = 100f, Strength = 100f, Spawned = 1 });
                    manager.SetComponentData(actor, new PoseRecoveryConfig { VelToleranceSq = 0.2f, AngVelToleranceSq = 0.5f, MotionlessSeconds = 0.1f, BlendSeconds = 0.2f, RecoveryHandoffPhase = 0.90f, TargetLayer = 0, Enabled = 1 });
                    var initBoard = MotionBlackboard.Default;
                    initBoard.RequiredTags = 1u;
                    manager.SetComponentData(actor, initBoard);
                    manager.SetComponentData(actor, new MotionDatabaseRef { Value = mmDb, DatabaseWeights = MotionDatabaseWeights.Default });
                    manager.SetComponentData(actor, new PoseDatabaseRef { Value = poseDb, PositionWeight = 1f, VelocityWeight = 0f, MainFlagPenalty = 25f, LimbFlagPenalty = 2f });

                    var bodies = manager.AddBuffer<RagdollBody>(actor);
                    bodies.Add(new RagdollBody { Body = pelvis, BoneIndex = 1 });
                    bodies.Add(new RagdollBody { Body = head, BoneIndex = 2 });
                    bodies.Add(new RagdollBody { Body = lf, BoneIndex = 3 });
                    bodies.Add(new RagdollBody { Body = rf, BoneIndex = 4 });
                    var cBuf = manager.AddBuffer<ClipAsset>(actor);
                    cBuf.Add(idleClip);
                    cBuf.Add(getupClip);
                    var mBuf = manager.AddBuffer<MaskAsset>(actor);
                    foreach (var m in masks) mBuf.Add(m);
                    manager.AddBuffer<ClipState>(actor);
                    manager.AddBuffer<LayerCommand>(actor);
                    if (useInertial)
                        manager.AddBuffer<TransitionIntent>(actor);

                    var simTime = 0.02;
                    world.SetTime(new TimeData(simTime, 0.02f));
                    mmSys.Update(world.Unmanaged);
                    director.Update(world.Unmanaged);
                    playback.Update(world.Unmanaged);
                    manager.CompleteAllTrackedJobs();

                    var plantedBoard = manager.GetComponentData<MotionBlackboard>(actor);
                    Assert.That(plantedBoard.LeftContactWeight, Is.EqualTo(1f));
                    Assert.That(plantedBoard.ActiveCandidateIndex, Is.GreaterThanOrEqualTo(0));

                    manager.SetComponentData(actor, new Ragdoll { Mode = RagdollMode.Limp, MaxStrength = 100f, Strength = 0f, Spawned = 1 });
                    var sawRecovery = false;
                    for (var s = 0; s < 4; s++)
                    {
                        simTime += 0.1;
                        world.SetTime(new TimeData(simTime, 0.1f));
                        recSys.Update(world.Unmanaged);
                        mmSys.Update(world.Unmanaged);
                        manager.CompleteAllTrackedJobs();

                        var midBoard = manager.GetComponentData<MotionBlackboard>(actor);
                        if (midBoard.RecoveryActive != 0)
                        {
                            sawRecovery = true;
                            Assert.That(midBoard.LeftContactWeight, Is.EqualTo(0f));
                            Assert.That(midBoard.RightContactWeight, Is.EqualTo(0f));
                            Assert.That(midBoard.ActiveCandidateIndex, Is.EqualTo(-1));
                        }

                        director.Update(world.Unmanaged);
                        playback.Update(world.Unmanaged);
                        manager.CompleteAllTrackedJobs();

                        var endBoard = manager.GetComponentData<MotionBlackboard>(actor);
                        if (sawRecovery)
                        {
                            Assert.That(endBoard.RecoveryActive, Is.EqualTo((byte)1));
                            Assert.That(endBoard.LeftContactWeight, Is.EqualTo(0f));
                            Assert.That(endBoard.RightContactWeight, Is.EqualTo(0f));
                            Assert.That(endBoard.ActiveCandidateIndex, Is.EqualTo(-1));
                        }
                    }

                    Assert.That(sawRecovery, Is.True);

                    manager.GetBuffer<ClipState>(actor).Clear();
                    var pauseSetup = manager.GetComponentData<MotionBlackboard>(actor);
                    pauseSetup.PauseMotionMatching = 1;
                    pauseSetup.LeftContactWeight = 1f;
                    pauseSetup.RightContactWeight = 1f;
                    pauseSetup.ActiveCandidateIndex = 2;
                    manager.SetComponentData(actor, pauseSetup);
                    simTime += 0.02;
                    world.SetTime(new TimeData(simTime, 0.02f));
                    mmSys.Update(world.Unmanaged);
                    manager.CompleteAllTrackedJobs();

                    var pausedNoClipBoard = manager.GetComponentData<MotionBlackboard>(actor);
                    Assert.That(pausedNoClipBoard.LeftContactWeight, Is.EqualTo(0f));
                    Assert.That(pausedNoClipBoard.RightContactWeight, Is.EqualTo(0f));
                    Assert.That(pausedNoClipBoard.ActiveCandidateIndex, Is.EqualTo(-1));
                }

                RunRecoverySwitchCase(false);
                RunRecoverySwitchCase(true);
            }
            finally
            {
                if (mmDb.IsCreated) mmDb.Dispose();
                if (poseDb.IsCreated) poseDb.Dispose();
                if (idleClip.Value.IsCreated) idleClip.Value.Dispose();
                if (getupClip.Value.IsCreated) getupClip.Value.Dispose();
                DisposeAssets(skeleton, clips, masks, skin);
            }
        }

        [Test]
        public void FootLockAndIkMaintainSolvedAnkleContinuityAcrossReleaseAndReplant()
        {
            const int boneCount = 7;
            var parents = new[] { -1, 0, 1, 2, 3, 1, 5 };
            var rests = new BonePose[]
            {
                BonePose.Identity,
                new BonePose { Position = new float3(0f, 0.8f, 0f), Rotation = quaternion.identity, Scale = new float3(1f) },
                BonePose.Identity,
                new BonePose { Position = new float3(0f, -0.4f, 0.24f), Rotation = quaternion.identity, Scale = new float3(1f) },
                new BonePose { Position = new float3(0f, -0.4f, -0.24f), Rotation = quaternion.identity, Scale = new float3(1f) },
                BonePose.Identity,
                new BonePose { Position = new float3(0.30f, -0.8f, 0f), Rotation = quaternion.identity, Scale = new float3(1f) }
            };
            string[] names = { "Root", "Hips", "LeftUpperLeg", "LeftLowerLeg", "LeftFoot", "RightUpperLeg", "RightFoot" };

            BlobAssetReference<RigBlob> skeleton;
            using (var builder = new BlobBuilder(Allocator.Temp))
            {
                ref var rig = ref builder.ConstructRoot<RigBlob>();
                rig.Id = new Hash128(975u, 1u, 1u, 1u);
                var bArr = builder.Allocate(ref rig.Bones, boneCount);
                for (var b = 0; b < boneCount; b++)
                    bArr[b] = new Bone { Parent = parents[b], Rest = rests[b], NameHash = Names.Hash(new FixedString64Bytes(names[b])) };
                skeleton = builder.CreateBlobAssetReference<RigBlob>(Allocator.Persistent);
            }

            var clips = new ClipAsset[1];
            using (var cb = new BlobBuilder(Allocator.Temp))
            {
                ref var clip = ref cb.ConstructRoot<Clip>();
                clip.Id = new Hash128(976u, 0u, 1u, 1u);
                clip.RigId = skeleton.Value.Id;
                clip.NameHash = 976u;
                clip.Duration = 1f;
                clip.FrameCount = 4;
                var sArr = cb.Allocate(ref clip.Samples, 4 * boneCount);
                for (var f = 0; f < 4; f++)
                    for (var b = 0; b < boneCount; b++)
                        sArr[f * boneCount + b] = rests[b];
                var rArr = cb.Allocate(ref clip.Reference, boneCount);
                for (var b = 0; b < boneCount; b++)
                    rArr[b] = rests[b];
                clips[0] = new ClipAsset { Value = cb.CreateBlobAssetReference<Clip>(Allocator.Persistent), NameHash = clip.NameHash };
            }

            var masks = new MaskAsset[1];
            using (var mb = new BlobBuilder(Allocator.Temp))
            {
                ref var mask = ref mb.ConstructRoot<BoneMask>();
                mask.Id = new Hash128(977u, 0u, 1u, 1u);
                mask.RigId = skeleton.Value.Id;
                mask.NameHash = Names.Hash(new FixedString64Bytes("FullBody"));
                var w = mb.Allocate(ref mask.Weights, boneCount);
                for (var b = 0; b < boneCount; b++)
                    w[b] = 1f;
                masks[0] = new MaskAsset { Value = mb.CreateBlobAssetReference<BoneMask>(Allocator.Persistent) };
            }

            float RunReleaseAndReplant(int releaseTicks, out float3 fullReleasePos)
            {
                using var world = new World("SA.Layers.Tests.AnkleContinuity");
                var manager = world.EntityManager;
                var lockSys = world.CreateSystem<FootLockSystem>();
                var ikSys = world.CreateSystem<IKSystem>();

                var entity = manager.CreateEntity(
                    typeof(Rig),
                    typeof(CpuEngine),
                    typeof(IKEnabled),
                    typeof(LocalTransform),
                    typeof(LocalToWorld),
                    typeof(MotionBlackboard),
                    typeof(MotionRigBones),
                    typeof(FootLockConfig),
                    typeof(FootLockState));
                manager.SetComponentData(entity, new Rig { Value = skeleton });
                manager.SetComponentData(entity, LocalTransform.Identity);
                manager.SetComponentData(entity, new LocalToWorld { Value = float4x4.identity });
                var board = MotionBlackboard.Default;
                board.LeftContactWeight = 1f;
                manager.SetComponentData(entity, board);
                manager.SetComponentData(entity, new MotionRigBones { RootBone = 0, PelvisBone = 1, LeftFootBone = 4, RightFootBone = 6, ChestBone = -1 });
                manager.SetComponentData(entity, FootLockConfig.Default);
                manager.SetComponentData(entity, new FootLockState());

                var boneEntities = new Entity[boneCount];
                var bBuf = manager.AddBuffer<BoneEntity>(entity);
                for (var b = 0; b < boneCount; b++)
                {
                    var be = manager.CreateEntity(typeof(LocalTransform), typeof(Parent));
                    bBuf.Add(new BoneEntity { Value = be });
                    boneEntities[b] = be;
                }

                void ResetBonePoseToRest()
                {
                    for (var b = 0; b < boneCount; b++)
                    {
                        manager.SetComponentData(boneEntities[b], new LocalTransform { Position = rests[b].Position, Rotation = rests[b].Rotation, Scale = 1f });
                        manager.SetComponentData(boneEntities[b], new Parent { Value = parents[b] >= 0 ? boneEntities[parents[b]] : entity });
                    }
                }

                ResetBonePoseToRest();
                var cBuf = manager.AddBuffer<ClipAsset>(entity);
                cBuf.Add(clips[0]);
                var mBuf = manager.AddBuffer<MaskAsset>(entity);
                mBuf.Add(masks[0]);
                var sBuf = manager.AddBuffer<ClipState>(entity);
                sBuf.Add(new ClipState { Clip = Names.ClipAt(clips, 0), Layer = 0, Wrap = global::SA.Wrap.Loop, Phase = 0f, Weight = 1f, Fade = 1f });

                var constraints = manager.AddBuffer<TwoBoneConstraint>(entity);
                constraints.Add(new TwoBoneConstraint { Upper = boneEntities[2], Middle = boneEntities[3], End = boneEntities[4], Weight = 0f });
                constraints.Add(new TwoBoneConstraint());

                const float dt = 1f / 60f;
                var stepIdx = 1;
                world.SetTime(new TimeData(stepIdx * dt, dt));
                lockSys.Update(world.Unmanaged);
                ikSys.Update(world.Unmanaged);
                manager.CompleteAllTrackedJobs();

                manager.SetComponentData(entity, LocalTransform.FromPosition(0.24f, 0f, 0f));
                board.LeftContactWeight = 0f;
                manager.SetComponentData(entity, board);

                var beforeReplant = float3.zero;
                for (var r = 0; r < releaseTicks; r++)
                {
                    stepIdx++;
                    ResetBonePoseToRest();
                    world.SetTime(new TimeData(stepIdx * dt, dt));
                    lockSys.Update(world.Unmanaged);
                    ikSys.Update(world.Unmanaged);
                    manager.CompleteAllTrackedJobs();
                    beforeReplant = ComputeEntityWorldPosition(manager, boneEntities[4]);
                }

                board.LeftContactWeight = 1f;
                manager.SetComponentData(entity, board);
                stepIdx++;
                ResetBonePoseToRest();
                world.SetTime(new TimeData(stepIdx * dt, dt));
                lockSys.Update(world.Unmanaged);
                ikSys.Update(world.Unmanaged);
                manager.CompleteAllTrackedJobs();
                var afterReplant = ComputeEntityWorldPosition(manager, boneEntities[4]);

                board.LeftContactWeight = 0f;
                manager.SetComponentData(entity, board);
                for (var r = 0; r < 10; r++)
                {
                    stepIdx++;
                    ResetBonePoseToRest();
                    world.SetTime(new TimeData(stepIdx * dt, dt));
                    lockSys.Update(world.Unmanaged);
                    ikSys.Update(world.Unmanaged);
                    manager.CompleteAllTrackedJobs();
                }
                fullReleasePos = ComputeEntityWorldPosition(manager, boneEntities[4]);

                return math.distance(afterReplant, beforeReplant);
            }

            try
            {
                var jump4 = RunReleaseAndReplant(4, out var release4End);
                var jump6 = RunReleaseAndReplant(6, out var release6End);
                Assert.That(jump4, Is.LessThan(1e-3f));
                Assert.That(jump6, Is.LessThan(1e-3f));
                Assert.That(math.distance(release4End, new float3(0.24f, 0f, 0f)), Is.LessThan(1e-3f));
                Assert.That(math.distance(release6End, new float3(0.24f, 0f, 0f)), Is.LessThan(1e-3f));
            }
            finally
            {
                DisposeAssets(skeleton, clips, masks, default);
            }
        }

        [Test]
        public void MotionMatchingUpdatesWrapOnSameClipTagChangeWithoutSeeking()
        {
            BuildMirroredHumanoidRigAndClips(out var skeleton, out var clips, out var masks, out var skin, out var rigBones);
            BlobAssetReference<MotionDatabaseBlob> db = default;
            using var world = new World("SA.Layers.Tests.SameClipWrapUpdate");
            try
            {
                var settings = MotionDatabaseBuildSettings.Default;
                settings.RigBones = rigBones;
                db = MotionDatabaseBuilder.Build(ref skeleton.Value, clips, new[]
                {
                    new MotionClipSpec { ClipIndex = 0, Tags = 1u, AllowMirror = 0, Looping = 1, UseFallbackVelocity = 1, FallbackPlanarVelocity = new float2(0f, 1.5f) },
                    new MotionClipSpec { ClipIndex = 0, Tags = 2u, AllowMirror = 0, Looping = 0, UseFallbackVelocity = 1, FallbackPlanarVelocity = new float2(0f, 1.5f) }
                }, settings, Allocator.Persistent);

                var manager = world.EntityManager;
                var mmSys = world.CreateSystem<MotionMatchingSystem>();
                var director = world.CreateSystem<LayeredDirectorSystem>();
                var playback = world.CreateSystem<PlaybackSystem>();

                var e = manager.CreateEntity(typeof(Rig), typeof(TimeScale), typeof(LocalTransform), typeof(MotionBlackboard), typeof(MotionDatabaseRef));
                manager.SetComponentData(e, new Rig { Value = skeleton });
                manager.SetComponentData(e, new TimeScale { Value = 1f });
                manager.SetComponentData(e, LocalTransform.Identity);
                var bInit = MotionBlackboard.Default;
                bInit.RequiredTags = 1u;
                manager.SetComponentData(e, bInit);
                manager.SetComponentData(e, new MotionDatabaseRef { Value = db, QueryIntervalSeconds = 0.01f, DatabaseWeights = MotionDatabaseWeights.Default });
                var cBuf = manager.AddBuffer<ClipAsset>(e);
                foreach (var c in clips) cBuf.Add(c);
                var mBuf = manager.AddBuffer<MaskAsset>(e);
                foreach (var m in masks) mBuf.Add(m);
                manager.AddBuffer<ClipState>(e);
                manager.AddBuffer<LayerCommand>(e);

                var time = 0.02;
                for (var s = 0; s < 40; s++)
                {
                    world.SetTime(new TimeData(time, 0.02f));
                    mmSys.Update(world.Unmanaged);
                    director.Update(world.Unmanaged);
                    playback.Update(world.Unmanaged);
                    manager.CompleteAllTrackedJobs();
                    time += 0.02;
                    var cur = manager.GetBuffer<ClipState>(e);
                    if (cur.Length == 1 && cur[0].Phase >= 0.05f && cur[0].Phase <= 0.85f)
                        break;
                }

                var stBuf = manager.GetBuffer<ClipState>(e);
                Assert.That(stBuf.Length, Is.EqualTo(1));
                Assert.That(stBuf[0].Wrap, Is.EqualTo(global::SA.Wrap.Loop));
                var phaseBeforeSwitch = stBuf[0].Phase;
                Assert.That(phaseBeforeSwitch, Is.InRange(0.05f, 0.85f));

                var switchBoard = manager.GetComponentData<MotionBlackboard>(e);
                switchBoard.RequiredTags = 2u;
                switchBoard.SearchTimer = 0f;
                manager.SetComponentData(e, switchBoard);

                world.SetTime(new TimeData(time, 0.02f));
                mmSys.Update(world.Unmanaged);
                var cmdBuf = manager.GetBuffer<LayerCommand>(e);
                var cmdWrap = global::SA.Wrap.Loop;
                for (var i = 0; i < cmdBuf.Length; i++)
                {
                    if (cmdBuf[i].Slot == AnimationLayerSlot.Locomotion)
                        cmdWrap = cmdBuf[i].Wrap;
                }
                Assert.That(cmdWrap, Is.EqualTo(global::SA.Wrap.Clamp));

                director.Update(world.Unmanaged);
                playback.Update(world.Unmanaged);
                manager.CompleteAllTrackedJobs();

                stBuf = manager.GetBuffer<ClipState>(e);
                Assert.That(stBuf[0].Wrap, Is.EqualTo(global::SA.Wrap.Clamp));
                Assert.That(stBuf[0].Phase, Is.GreaterThanOrEqualTo(phaseBeforeSwitch));

                for (var s = 0; s < 45; s++)
                {
                    time += 0.02;
                    world.SetTime(new TimeData(time, 0.02f));
                    mmSys.Update(world.Unmanaged);
                    director.Update(world.Unmanaged);
                    playback.Update(world.Unmanaged);
                    manager.CompleteAllTrackedJobs();
                }

                stBuf = manager.GetBuffer<ClipState>(e);
                var clip0 = Names.ClipAt(clips, 0);
                Assert.That(global::SA.Playback.HasFinished(stBuf, 0, clip0), Is.True);
                Assert.That(stBuf[0].Phase, Is.EqualTo(1f).Within(1e-5f));
            }
            finally
            {
                if (db.IsCreated) db.Dispose();
                DisposeAssets(skeleton, clips, masks, skin);
            }
        }
    }
}
