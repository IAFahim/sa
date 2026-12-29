using System;
using System.Collections.Generic;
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
using static SA.Layers.Tests.LayersIntegrationTests;

namespace SA.Layers.Tests
{
    public sealed class TimelineLayersIntegrationTests
    {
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
        public void ActiveScrubAcrossLoopDoesNotCompleteWarp()
        {
            BuildSharedRigAndClips(4, 1, 1, out var skeleton, out var clips, out var masks, out var skin);
            using var world = new World("SA.Layers.Tests.LoopWarpReverse");
            try
            {
                var manager = world.EntityManager;
                var warpSys = world.CreateSystem<MotionWarpSystem>();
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
                states.Add(new ClipState { Clip = watchClip, Layer = 0, Wrap = global::SA.Wrap.Loop, Phase = 0.99f, Weight = 1f, Fade = 1f, Speed = 1f });
                manager.AddComponentData(entity, new TimelineScrubState { Scrubbing = true, ScrubbedLayer = 0 });
                world.SetTime(new TimeData(0.3f, 0.015f));
                warpSys.Update(world.Unmanaged);
                manager.CompleteAllTrackedJobs();

                var scrubStates = manager.GetBuffer<ClipState>(entity);
                var scs = scrubStates[0];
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
