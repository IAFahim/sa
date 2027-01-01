using System;
using System.Collections.Generic;
using NUnit.Framework;
using SA.Animation;
using SA.Motion.Numerics;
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
using Hash128 = Unity.Entities.Hash128;
using static SA.Layers.Tests.MotionMatchingV2IntegrationTests;

namespace SA.Layers.Tests
{
    public sealed class TimelineMotionMatchingV2IntegrationTests
    {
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
        public void TimelineMotionWarpOnADestroyedActorLeavesItsNeighborAndStartsAReplacementClean()
        {
            BuildMirroredHumanoidRigAndClips(out var skeleton, out var clips, out var masks, out var skin, out _);
            using var world = new World("SA.Layers.Tests.WarpRemoval");
            var manager = world.EntityManager;
            try
            {
                var bridge = world.CreateSystem<PostAnimBridgeSystem>();
                var warp = world.CreateSystem<MotionWarpSystem>();
                var time = 0f;
                Entity Warped(float at, float offset)
                {
                    var actor = manager.CreateEntity(typeof(Rig), typeof(LocalTransform), typeof(MotionBlackboard), typeof(MotionWarpTarget), typeof(TimelineMotionWarpState));
                    manager.SetComponentEnabled<MotionWarpTarget>(actor, false);
                    manager.SetComponentData(actor, new Rig { Value = skeleton });
                    manager.SetComponentData(actor, LocalTransform.FromPosition(at, 0f, 0f));
                    manager.SetComponentData(actor, MotionBlackboard.Default);
                    var cBuf = manager.AddBuffer<ClipAsset>(actor);
                    foreach (var c in clips) cBuf.Add(c);
                    var sBuf = manager.AddBuffer<ClipState>(actor);
                    sBuf.Add(new ClipState { Clip = Names.ClipAt(clips, 0), Layer = 0, Wrap = global::SA.Wrap.Clamp, Phase = 0.2f, Weight = 1f, Fade = 1f, Speed = 1f });
                    manager.SetComponentData(actor, new TimelineMotionWarpState
                    {
                        TargetLocalOffset = new float3(offset, 0f, 0f),
                        WatchLayer = 0,
                        StartPhase = 0.1f,
                        EndPhase = 1f,
                        WarpTranslation = true,
                        Active = true,
                        Version = 1
                    });
                    return actor;
                }
                void Update()
                {
                    bridge.Update(world.Unmanaged);
                    manager.CompleteAllTrackedJobs();
                }
                float Target(Entity actor) => manager.GetComponentData<MotionWarpTarget>(actor).TargetPosition.x;
                float At(Entity actor) => manager.GetComponentData<LocalTransform>(actor).Position.x;
                void Play(float phase, params Entity[] actors)
                {
                    foreach (var actor in actors)
                    {
                        var states = manager.GetBuffer<ClipState>(actor);
                        var state = states[0];
                        state.Phase = phase;
                        states[0] = state;
                    }
                    time += 0.05f;
                    world.SetTime(new Unity.Core.TimeData(time, 0.05f));
                    warp.Update(world.Unmanaged);
                    manager.CompleteAllTrackedJobs();
                }

                var first = Warped(1f, 2f);
                var neighbor = Warped(10f, 5f);
                Update();
                Assert.That(Target(first), Is.EqualTo(3f).Within(1e-4f));
                Assert.That(Target(neighbor), Is.EqualTo(15f).Within(1e-4f));

                for (var step = 2; step <= 5; step++)
                    Play(step * 0.1f, first, neighbor);
                Assert.That(At(neighbor), Is.GreaterThan(10f).And.LessThan(15f), "the neighbor is mid warp");

                manager.DestroyEntity(first);
                Update();
                Assert.That(manager.IsComponentEnabled<MotionWarpTarget>(neighbor), Is.True);
                Assert.That(Target(neighbor), Is.EqualTo(15f).Within(1e-4f));

                var replacement = Warped(20f, 2f);
                Update();
                Assert.That(Target(replacement), Is.EqualTo(22f).Within(1e-4f));
                Assert.That(Target(neighbor), Is.EqualTo(15f).Within(1e-4f));

                for (var step = 2; step <= 10; step++)
                    Play(step * 0.1f, replacement);
                for (var step = 6; step <= 10; step++)
                    Play(step * 0.1f, neighbor);
                Assert.That(At(neighbor), Is.EqualTo(15f).Within(1e-3f));
                Assert.That(At(replacement), Is.EqualTo(22f).Within(1e-3f));
            }
            finally
            {
                DisposeAssets(skeleton, clips, masks, skin);
            }
        }
    }
}
