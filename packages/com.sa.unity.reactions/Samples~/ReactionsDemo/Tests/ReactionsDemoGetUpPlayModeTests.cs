using System;
using System.Collections;
using System.Globalization;
using NUnit.Framework;
using SA;
using SA.Humanoid;
using SA.Reactions;
using Unity.Collections;
using Unity.Entities;
using Unity.Mathematics;
using Unity.Physics;
using Unity.Scenes;
using Unity.Transforms;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;
#if UNITY_EDITOR
using System.Linq;
using UnityEditor;
using UnityEditor.SceneManagement;
#endif

namespace SA.Reactions.Samples.Tests
{
    [PrebuildSetup("SA.Reactions.Samples.Tests.Editor.ReactionsDemoUalTestSetup")]
    [PostBuildCleanup("SA.Reactions.Samples.Tests.Editor.ReactionsDemoUalTestSetup")]
    public class ReactionsDemoGetUpPlayModeTests
    {
        const string ScratchKey = "SA.Reactions.Samples.GetUp.ScratchFolder";
        const string SceneName = "/ReactionsDemoUAL.unity";
        const string SubSceneName = "/ReactionsDemoUALSub.unity";
        const string PrefabName = "/UAL Ragdoll.prefab";
        const string Ual1Path = "Packages/com.humanoid.clips/Models/UAL1_Standard.fbx";
        const string Ual2Path = "Packages/com.humanoid.clips/Models/UAL2_Standard.fbx";

        static readonly Role[] LandmarkRoles =
        {
            Role.Pelvis, Role.Head, Role.HandLeft, Role.HandRight, Role.FootLeft, Role.FootRight
        };

        sealed class Session
        {
            public Scene Scene;
            public ReactionsDemo Demo;
            public EntityManager Manager;
            public Entity Rig;
#if UNITY_EDITOR
            public string Folder;
#endif
        }

        Scene loadedScene;
        Scene originalScene;
        World sessionWorld;
        Entity hostGround;
        Entity hostStep;
        Entity extraRig;
        float previousCaptureDelta;
        bool hasCaptureDelta;

        [UnityTearDown]
        public IEnumerator TearDown()
        {
            if (hasCaptureDelta)
            {
                Time.captureDeltaTime = previousCaptureDelta;
                hasCaptureDelta = false;
            }
            if (sessionWorld != null && sessionWorld.IsCreated)
            {
                var manager = sessionWorld.EntityManager;
                manager.CompleteAllTrackedJobs();
                if (manager.Exists(hostGround))
                    manager.DestroyEntity(hostGround);
                if (manager.Exists(hostStep))
                    manager.DestroyEntity(hostStep);
                if (manager.Exists(extraRig))
                    manager.DestroyEntity(extraRig);
            }
            sessionWorld = null;
            hostGround = Entity.Null;
            hostStep = Entity.Null;
            extraRig = Entity.Null;
            if (loadedScene.IsValid() && loadedScene.isLoaded)
            {
                if (originalScene.IsValid() && originalScene.isLoaded)
                    Assert.IsTrue(SceneManager.SetActiveScene(originalScene));
                var unload = SceneManager.UnloadSceneAsync(loadedScene);
                if (unload != null)
                    while (!unload.isDone)
                        yield return null;
                loadedScene = default;
            }
            for (var i = 0; i < 4; i++)
                yield return null;
        }

        [UnityTest]
        public IEnumerator DestroyingARagdollKeepsItsNeighborAndLeavesNoBodiesBehind()
        {
            Session session = null;
            yield return OpenDemo(ready => session = ready);
            var manager = session.Manager;
            var rig = session.Rig;
            var bodies = OwnedBy(manager, rig);
            Assert.Greater(bodies, Roles.Count, "The first ragdoll has its bodies and joints.");

            var neighbor = manager.Instantiate(rig);
            var transform = manager.GetComponentData<LocalTransform>(neighbor);
            transform.Position += new float3(4f, 0f, 0f);
            manager.SetComponentData(neighbor, transform);
            manager.GetBuffer<RagdollBody>(neighbor).Clear();
            var ragdoll = manager.GetComponentData<Ragdoll>(neighbor);
            ragdoll.Spawned = 0;
            manager.SetComponentData(neighbor, ragdoll);
            for (var frame = 0; frame < 120 && manager.GetComponentData<Ragdoll>(neighbor).Spawned == 0; frame++)
                yield return null;
            Assert.AreEqual(1, manager.GetComponentData<Ragdoll>(neighbor).Spawned, "The neighbor spawned.");
            for (var i = 0; i < 30; i++)
                yield return null;
            Assert.AreEqual(bodies, OwnedBy(manager, neighbor), "The neighbor has its own full set.");
            Assert.AreEqual(bodies, OwnedBy(manager, rig), "Spawning a neighbor does not touch the first set.");

            var released = OwnedColliders(manager, rig);
            Assert.AreEqual(Roles.Count, released.Length);
            manager.DestroyEntity(rig);
            for (var i = 0; i < 30; i++)
                yield return null;
            manager.CompleteAllTrackedJobs();

            Assert.AreEqual(0, OwnedBy(manager, rig), "A destroyed ragdoll leaves no bodies or joints.");
            Assert.AreEqual(bodies, OwnedBy(manager, neighbor), "The live neighbor keeps its bodies and joints.");
            Assert.AreEqual(1, manager.GetComponentData<Ragdoll>(neighbor).Spawned);
            var neighborBodies = manager.GetBuffer<RagdollBody>(neighbor, true);
            Assert.AreEqual(Roles.Count, neighborBodies.Length);
            for (var role = 0; role < neighborBodies.Length; role++)
            {
                var body = neighborBodies[role].Body;
                Assert.IsTrue(manager.Exists(body), "neighbor body " + role);
                Assert.IsTrue(manager.GetComponentData<PhysicsCollider>(body).Value.IsCreated, "neighbor collider " + role);
                Assert.IsTrue(math.all(math.isfinite(manager.GetComponentData<LocalTransform>(body).Position)), "neighbor position " + role);
            }
            Assert.AreEqual(0, Retired(manager), "Destroyed bodies left no cleanup entity.");
            foreach (var collider in released)
                Assert.Throws<InvalidOperationException>(() => _ = collider.Value.Type, "Destroyed bodies disposed their colliders.");
            manager.DestroyEntity(neighbor);
            for (var i = 0; i < 30; i++)
                yield return null;
            manager.CompleteAllTrackedJobs();
            Assert.AreEqual(0, OwnedBy(manager, neighbor));
            Assert.AreEqual(0, Retired(manager), "The last ragdoll left no cleanup entity.");
        }

        [UnityTest]
        public IEnumerator ReopeningTheDemoBuildsTheSameRagdollOnce()
        {
            Session session = null;
            yield return OpenDemo(ready => session = ready);
            var manager = session.Manager;
            var bodies = OwnedBy(manager, session.Rig);
            var total = Owned(manager);
            Assert.AreEqual(bodies, total, "Only this ragdoll owns bodies.");
            yield return TearDown();
            manager.CompleteAllTrackedJobs();
            Assert.AreEqual(0, Owned(manager), "Closing the demo removes every body and joint.");
            Assert.AreEqual(0, Retired(manager), "Closing the demo leaves no cleanup entity.");

            yield return OpenDemo(ready => session = ready);
            Assert.AreEqual(bodies, OwnedBy(manager, session.Rig), "The second opening builds the same set.");
            Assert.AreEqual(bodies, Owned(manager), "Nothing from the first opening remains.");
        }

        [UnityTest]
        public IEnumerator ADisabledRagdollIsNotSolidAndComesBackWithItsCharacter()
        {
            Session session = null;
            yield return OpenDemo(ready => session = ready);
            var manager = session.Manager;
            var rig = session.Rig;
            var parts = OwnedBy(manager, rig);
            var neighbor = manager.Instantiate(rig);
            extraRig = neighbor;
            var transform = manager.GetComponentData<LocalTransform>(neighbor);
            transform.Position += new float3(4f, 0f, 0f);
            manager.SetComponentData(neighbor, transform);
            manager.GetBuffer<RagdollBody>(neighbor).Clear();
            var spawned = manager.GetComponentData<Ragdoll>(neighbor);
            spawned.Spawned = 0;
            manager.SetComponentData(neighbor, spawned);
            for (var i = 0; i < 60; i++)
                yield return null;
            Assert.AreEqual(1, manager.GetComponentData<Ragdoll>(neighbor).Spawned, "The neighbor spawned.");
            Assert.AreEqual(Roles.Count, InPhysics(manager, rig));

            manager.SetEnabled(rig, false);
            for (var i = 0; i < 10; i++)
                yield return null;
            Assert.AreEqual(0, InPhysics(manager, rig), "A disabled character has no solid bodies.");
            Assert.AreEqual(parts, SwitchedOff(manager, rig), "Every body and joint is off with it.");
            Assert.AreEqual(Roles.Count, InPhysics(manager, neighbor), "The neighbor stays solid.");
            Assert.AreEqual(0, SwitchedOff(manager, neighbor));

            manager.SetEnabled(rig, true);
            for (var i = 0; i < 10; i++)
                yield return null;
            Assert.AreEqual(Roles.Count, InPhysics(manager, rig), "Enabling it makes it solid again.");
            Assert.AreEqual(0, SwitchedOff(manager, rig));
            Assert.AreEqual(parts, OwnedBy(manager, rig));
            Assert.AreEqual(RagdollMode.Tracking, manager.GetComponentData<Ragdoll>(rig).Mode);
            Assert.Less(PelvisGap(manager, rig), 0.1f, "The pelvis body is on the pelvis bone.");
        }

        [UnityTest]
        public IEnumerator ARagdollDisabledMidKnockdownAndMovedResumesWhereItsCharacterIs()
        {
            Session session = null;
            yield return OpenDemo(ready => session = ready);
            var manager = session.Manager;
            var rig = session.Rig;
            session.Demo.Hit(Role.Torso, new float3(0f, 0.2f, -1f), 330f, "knockdown back");
            for (var i = 0; i < 12; i++)
                yield return null;
            Assert.AreEqual(RagdollMode.Limp, manager.GetComponentData<Ragdoll>(rig).Mode);
            manager.SetEnabled(rig, false);
            for (var i = 0; i < 3; i++)
                yield return null;
            var held = BodyPositions(manager, rig);
            for (var i = 0; i < 30; i++)
                yield return null;
            CollectionAssert.AreEqual(held, BodyPositions(manager, rig), "A disabled ragdoll does not move.");
            Assert.AreEqual(0, InPhysics(manager, rig));

            var offset = new float3(3f, 0f, 2f);
            var transform = manager.GetComponentData<LocalTransform>(rig);
            transform.Position += offset;
            manager.SetComponentData(rig, transform);
            manager.SetEnabled(rig, true);
            yield return null;
            var resumed = BodyPositions(manager, rig);
            for (var role = 0; role < resumed.Length; role++)
                Assert.Less(math.distance(held[role] + offset, resumed[role]), 0.25f, "body " + (Role)role + " keeps its place on the character");
            for (var i = 0; i < 30; i++)
                yield return null;
            var later = BodyPositions(manager, rig);
            for (var role = 0; role < later.Length; role++)
                Assert.Less(math.distance(held[role] + offset, later[role]), 1.5f, "body " + (Role)role + " was not flung or pulled back");
            Assert.Less(PelvisGap(manager, rig), 0.25f, "The pelvis bone follows the pelvis body.");
            Assert.AreEqual(Roles.Count, InPhysics(manager, rig));
        }

        [UnityTest]
        public IEnumerator DestroyingADisabledRagdollLeavesNothingBehind()
        {
            Session session = null;
            yield return OpenDemo(ready => session = ready);
            var manager = session.Manager;
            var rig = session.Rig;
            var released = OwnedColliders(manager, rig);
            manager.SetEnabled(rig, false);
            for (var i = 0; i < 10; i++)
                yield return null;
            manager.DestroyEntity(rig);
            for (var i = 0; i < 30; i++)
                yield return null;
            manager.CompleteAllTrackedJobs();
            Assert.AreEqual(0, Owned(manager), "No body or joint remains.");
            Assert.AreEqual(0, Retired(manager), "No cleanup entity remains.");
            foreach (var collider in released)
                Assert.Throws<InvalidOperationException>(() => _ = collider.Value.Type, "Destroyed bodies disposed their colliders.");
        }

        static int InPhysics(EntityManager manager, Entity rig)
        {
            manager.CompleteAllTrackedJobs();
            using var query = manager.CreateEntityQuery(ComponentType.ReadOnly<PhysicsWorldSingleton>());
            var world = query.GetSingleton<PhysicsWorldSingleton>().PhysicsWorld;
            var bodies = manager.GetBuffer<RagdollBody>(rig, true);
            var count = 0;
            for (var role = 0; role < bodies.Length; role++)
                if (world.GetRigidBodyIndex(bodies[role].Body) >= 0)
                    count++;
            return count;
        }

        static int SwitchedOff(EntityManager manager, Entity rig)
        {
            using var query = manager.CreateEntityQuery(new EntityQueryDesc
            {
                All = new[] { ComponentType.ReadOnly<RagdollOwner>(), ComponentType.ReadOnly<Disabled>() },
                Options = EntityQueryOptions.IncludeDisabledEntities
            });
            using var owners = query.ToComponentDataArray<RagdollOwner>(Allocator.Temp);
            var count = 0;
            for (var i = 0; i < owners.Length; i++)
                if (owners[i].Rig == rig)
                    count++;
            return count;
        }

        static float3[] BodyPositions(EntityManager manager, Entity rig)
        {
            manager.CompleteAllTrackedJobs();
            var bodies = manager.GetBuffer<RagdollBody>(rig, true);
            var positions = new float3[bodies.Length];
            for (var role = 0; role < bodies.Length; role++)
                positions[role] = manager.GetComponentData<LocalTransform>(bodies[role].Body).Position;
            return positions;
        }

        static float PelvisGap(EntityManager manager, Entity rig)
        {
            manager.CompleteAllTrackedJobs();
            var pelvis = manager.GetBuffer<RagdollBody>(rig, true)[(int)Role.Pelvis];
            var bone = manager.GetBuffer<BoneEntity>(rig, true)[pelvis.BoneIndex].Value;
            var position = manager.GetComponentData<LocalToWorld>(bone).Position;
            return math.distance(position, manager.GetComponentData<LocalTransform>(pelvis.Body).Position);
        }

        static BlobAssetReference<Unity.Physics.Collider>[] OwnedColliders(EntityManager manager, Entity rig)
        {
            var bodies = manager.GetBuffer<RagdollBody>(rig, true).ToNativeArray(Allocator.Temp);
            var colliders = new BlobAssetReference<Unity.Physics.Collider>[bodies.Length];
            for (var role = 0; role < bodies.Length; role++)
                colliders[role] = manager.GetComponentData<RagdollRefitTag>(bodies[role].Body).Owned;
            bodies.Dispose();
            return colliders;
        }

        static int Retired(EntityManager manager)
        {
            using var query = manager.CreateEntityQuery(new EntityQueryDesc
            {
                All = new[] { ComponentType.ReadOnly<RagdollRefitTag>() },
                None = new[] { ComponentType.ReadOnly<PhysicsCollider>() },
                Options = EntityQueryOptions.IncludeDisabledEntities
            });
            return query.CalculateEntityCount();
        }

        static int Owned(EntityManager manager)
        {
            using var query = manager.CreateEntityQuery(new EntityQueryDesc
            {
                All = new[] { ComponentType.ReadOnly<RagdollOwner>() },
                Options = EntityQueryOptions.IncludeDisabledEntities
            });
            return query.CalculateEntityCount();
        }

        static int OwnedBy(EntityManager manager, Entity rig)
        {
            using var query = manager.CreateEntityQuery(new EntityQueryDesc
            {
                All = new[] { ComponentType.ReadOnly<RagdollOwner>() },
                Options = EntityQueryOptions.IncludeDisabledEntities
            });
            using var owners = query.ToComponentDataArray<RagdollOwner>(Allocator.Temp);
            var count = 0;
            for (var i = 0; i < owners.Length; i++)
                if (owners[i].Rig == rig)
                    count++;
            return count;
        }

        IEnumerator OpenDemo(Action<Session> onReady)
        {
#if !UNITY_EDITOR
            Assert.Fail("Run the authored UAL test in Editor PlayMode.");
            yield break;
#else
            previousCaptureDelta = Time.captureDeltaTime;
            hasCaptureDelta = true;
            Time.captureDeltaTime = 1f / 60f;
            var guid = SessionState.GetString(ScratchKey, "");
            Assert.IsNotEmpty(guid, "The PlayMode fixture did not create a demo folder.");
            var folder = AssetDatabase.GUIDToAssetPath(guid);
            Assert.IsTrue(AssetDatabase.IsValidFolder(folder), "The PlayMode fixture folder is missing.");
            var world = World.DefaultGameObjectInjectionWorld;
            Assert.IsNotNull(world);
            originalScene = SceneManager.GetActiveScene();
            var scenePath = folder + SceneName;
            var load = EditorSceneManager.LoadSceneAsyncInPlayMode(scenePath, new LoadSceneParameters(LoadSceneMode.Additive));
            Assert.IsNotNull(load, "The generated demo scene could not be loaded.");
            while (!load.isDone)
                yield return null;
            loadedScene = SceneManager.GetSceneByPath(scenePath);
            var manager = world.EntityManager;
            using var query = manager.CreateEntityQuery(
                ComponentType.ReadOnly<Ragdoll>(),
                ComponentType.ReadOnly<RagdollGetUp>(),
                ComponentType.ReadOnly<Rig>(),
                ComponentType.ReadOnly<BoneEntity>(),
                ComponentType.ReadOnly<RagdollBody>());
            var demo = loadedScene.GetRootGameObjects().Single(root => root.GetComponent<ReactionsDemo>() != null).GetComponent<ReactionsDemo>();
            var sub = loadedScene.GetRootGameObjects().Single(root => root.GetComponent<SubScene>() != null).GetComponent<SubScene>();
            Assert.AreEqual(AssetDatabase.AssetPathToGUID(folder + SubSceneName), sub.SceneGUID.ToString());
            Assert.IsTrue(SceneManager.SetActiveScene(loadedScene));
            demo.Scripted = false;
            demo.WriteTelemetry = false;
            sessionWorld = world;
            PrepareHost(manager, demo);
            var rig = Entity.Null;
            for (var frame = 0; frame < 600; frame++)
            {
                if (query.CalculateEntityCount() == 1)
                {
                    using var entities = query.ToEntityArray(Allocator.Temp);
                    var candidate = entities[0];
                    if (manager.GetComponentData<Ragdoll>(candidate).Spawned == 1
                        && manager.GetBuffer<RagdollBody>(candidate, true).Length == Roles.Count)
                    {
                        rig = candidate;
                        break;
                    }
                }
                yield return null;
            }
            Assert.AreNotEqual(Entity.Null, rig, "UAL ragdoll entity streamed and spawned.");
            var scene = SceneSystem.GetSceneEntity(world.Unmanaged, sub.SceneGUID);
            Assert.AreNotEqual(Entity.Null, scene);
            var owner = manager.GetSharedComponent<SceneTag>(rig).SceneEntity;
            var sections = manager.GetBuffer<ResolvedSectionEntity>(scene, true);
            var observed = owner == scene;
            for (var index = 0; index < sections.Length; index++)
                observed |= sections[index].SectionEntity == owner;
            Assert.IsTrue(observed, "The observed rig must belong to the generated demo subscene.");
            for (var i = 0; i < 30; i++)
                yield return null;
            onReady(new Session { Scene = loadedScene, Demo = demo, Manager = manager, Rig = rig, Folder = folder });
#endif
        }

        void PrepareHost(EntityManager manager, ReactionsDemo demo)
        {
            using (var settings = manager.CreateEntityQuery(typeof(PhysicsStep)))
                Assert.IsTrue(settings.IsEmptyIgnoreFilter, "The isolated PlayMode host cannot take a project's PhysicsStep.");
            var step = PhysicsStep.Default;
            step.SubstepCount = 4;
            step.SolverIterationCount = 16;
            hostStep = manager.CreateSingleton(step);
            var visibleFloor = demo.Floor;
            Assert.IsNotNull(visibleFloor);
            Assert.AreEqual(loadedScene, visibleFloor.gameObject.scene);
            var ground = Unity.Physics.BoxCollider.Create(new BoxGeometry
            {
                Center = new float3(0, -0.5f, 0),
                Orientation = quaternion.identity,
                Size = new float3(10f * math.abs(visibleFloor.lossyScale.x), 1, 10f * math.abs(visibleFloor.lossyScale.z)),
                BevelRadius = 0
            }, CollisionFilter.Default, new Unity.Physics.Material
            {
                Friction = .9f, Restitution = 0, CollisionResponse = CollisionResponsePolicy.Collide
            });
            hostGround = manager.CreateEntity(typeof(LocalTransform), typeof(PhysicsCollider), typeof(PhysicsWorldIndex));
            manager.SetComponentData(hostGround, LocalTransform.FromPositionRotation(visibleFloor.position, visibleFloor.rotation));
            manager.SetComponentData(hostGround, new PhysicsCollider { Value = ground });
            manager.AddComponentData(hostGround, new RagdollRefitTag { Owned = ground });
        }

        static float3[] SampleLandmarks(EntityManager manager, Entity rig)
        {
            var bodies = manager.GetBuffer<RagdollBody>(rig, true);
            var bones = manager.GetBuffer<BoneEntity>(rig, true);
            var positions = new float3[LandmarkRoles.Length];
            for (var i = 0; i < LandmarkRoles.Length; i++)
            {
                var boneIndex = bodies[(int)LandmarkRoles[i]].BoneIndex;
                positions[i] = manager.GetComponentData<LocalToWorld>(bones[boneIndex].Value).Position;
            }
            return positions;
        }

        static float3[] RawLandmarks(EntityManager manager, Entity rig, ClipId clip, float phase)
        {
            var skeleton = manager.GetComponentData<Rig>(rig).Value;
            ref var blob = ref skeleton.Value;
            var bodies = manager.GetBuffer<RagdollBody>(rig, true);
            var assets = manager.GetBuffer<ClipAsset>(rig, true).AsNativeArray().AsReadOnlySpan();
            var state = new ClipState { Clip = clip, Phase = phase, Wrap = Wrap.Clamp };
            var root = manager.GetComponentData<LocalTransform>(rig);
            var points = new float3[LandmarkRoles.Length];
            for (var i = 0; i < points.Length; i++)
            {
                var bone = bodies[(int)LandmarkRoles[i]].BoneIndex;
                var point = float3.zero;
                for (var b = bone; b >= 0; b = blob.Bones[b].Parent)
                {
                    var local = Evaluation.Sample(ref blob, assets, state, b);
                    point = local.Position + math.rotate(local.Rotation, point * local.Scale);
                }
                points[i] = root.TransformPoint(point);
            }
            return points;
        }

        static float[] StepDeltas(float3[] previous, float3[] current, out float maxStep)
        {
            var deltas = new float[LandmarkRoles.Length];
            maxStep = 0f;
            for (var i = 0; i < LandmarkRoles.Length; i++)
            {
                deltas[i] = math.distance(previous[i], current[i]);
                maxStep = math.max(maxStep, deltas[i]);
            }
            return deltas;
        }

        static string FormatVec(float3 v) =>
            string.Format(CultureInfo.InvariantCulture, "({0:F4},{1:F4},{2:F4})", v.x, v.y, v.z);

        static string FormatSteps(float[] d, float maxStep) =>
            string.Format(CultureInfo.InvariantCulture,
                "max={0:F4} pelvis={1:F4} head={2:F4} handL={3:F4} handR={4:F4} footL={5:F4} footR={6:F4}",
                maxStep, d[0], d[1], d[2], d[3], d[4], d[5]);

#if UNITY_EDITOR
        static string AssetId(UnityEngine.Object asset) =>
            asset != null && AssetDatabase.TryGetGUIDAndLocalFileIdentifier(asset, out string guid, out long localId)
                ? guid + ":" + localId.ToString(CultureInfo.InvariantCulture)
                : "missing";

        static AnimationClip LoadClip(string modelPath, string clipName)
        {
            foreach (var asset in AssetDatabase.LoadAllAssetsAtPath(modelPath))
                if (asset is AnimationClip clip && clip.name == clipName)
                    return clip;
            return null;
        }
#endif

        static ClipId FindClip(EntityManager manager, Entity rig, uint name)
        {
            var clips = manager.GetBuffer<ClipAsset>(rig, true);
            return Names.Clip(clips.AsNativeArray().AsReadOnlySpan(), name);
        }

        static string ReadBakedGetUp(EntityManager manager, Entity rig, ClipId clip, uint name, out float duration)
        {
            var clips = manager.GetBuffer<ClipAsset>(rig, true).AsNativeArray().AsReadOnlySpan();
            ref var baked = ref clips[clip.Index].Value.Value;
            Assert.AreEqual(name, baked.NameHash);
            Assert.Greater(baked.Duration, 0.8f);
            Assert.GreaterOrEqual(baked.FrameCount, 2);
            duration = baked.Duration;
            return string.Format(CultureInfo.InvariantCulture,
                "SA_GETUP_RECEIPT| BAKED_CLIP id={0} rigId={1} nameHash={2} duration={3:F4}s frames={4}",
                baked.Id, baked.RigId, baked.NameHash, duration, baked.FrameCount);
        }

        [UnityTest]
        public IEnumerator BackDownKnockdownCompletesGetUpWithContinuousWorldHandoffAndNoIdleInterruption()
        {
            Session session = null;
            yield return OpenDemo(s => session = s);
            if (session == null)
                yield break;

            var manager = session.Manager;
            var rig = session.Rig;
            var demo = session.Demo;

            var getUp = manager.GetComponentData<RagdollGetUp>(rig);
            var layHash = Names.Hash(new FixedString64Bytes("LayToIdle"));
            var idleHash = Names.Hash(new FixedString64Bytes("Idle_Loop"));
            Assert.AreEqual(layHash, getUp.Clip, "Baked RagdollGetUp.Clip hash matches LayToIdle.");
            Assert.AreEqual(idleHash, getUp.Stand, "Baked RagdollGetUp.Stand hash matches Idle_Loop.");
            var layId = FindClip(manager, rig, getUp.Clip);
            var idleId = FindClip(manager, rig, getUp.Stand);
            Assert.IsFalse(layId.IsNone, "Baked rig contains LayToIdle.");
            Assert.IsFalse(idleId.IsNone, "Baked rig contains Idle_Loop.");
            var bakedReceipt = ReadBakedGetUp(manager, rig, layId, layHash, out var bakedDuration);

#if UNITY_EDITOR
            var layToIdle = LoadClip(Ual2Path, "LayToIdle");
            var idleLoop = LoadClip(Ual1Path, "Idle_Loop");
            Assert.IsNotNull(layToIdle, "LayToIdle source clip exists in UAL2_Standard.");
            Assert.IsNotNull(idleLoop, "Idle_Loop source clip exists in UAL1_Standard.");
            Assert.IsFalse(layToIdle.isLooping, "Source LayToIdle must be non-looping.");
            Assert.IsTrue(idleLoop.isLooping, "Source Idle_Loop must be looping.");
            Assert.LessOrEqual(math.abs(bakedDuration - layToIdle.length), 0.05f);

            var prefabPath = session.Folder + PrefabName;
            var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(prefabPath);
            var authoredRagdoll = prefab.GetComponent<RagdollAuthoring>();
            Assert.AreEqual(layToIdle, authoredRagdoll.GetUpFromBack, "Prefab GetUpFromBack is LayToIdle.");
            Assert.AreEqual(idleLoop, authoredRagdoll.StandAfterGetUp, "Prefab StandAfterGetUp is Idle_Loop.");

            Debug.Log(string.Format(CultureInfo.InvariantCulture,
                "SA_GETUP_RECEIPT| PINS ual1={0} ual2={1} layToIdle={2} idleLoop={3} prefab={4} scene={5} subscene={6} layDuration={7:F4}s layFps={8:F1} layLoop={9}",
                AssetDatabase.AssetPathToGUID(Ual1Path),
                AssetDatabase.AssetPathToGUID(Ual2Path),
                AssetId(layToIdle),
                AssetId(idleLoop),
                AssetDatabase.AssetPathToGUID(prefabPath),
                AssetDatabase.AssetPathToGUID(session.Folder + SceneName),
                AssetDatabase.AssetPathToGUID(session.Folder + SubSceneName),
                layToIdle.length,
                layToIdle.frameRate,
                layToIdle.isLooping));
#endif

            Debug.Log(bakedReceipt);

            Assert.AreEqual(4f, getUp.MaxRootMove);
            Assert.AreEqual(0.25f, getUp.MaxPelvisHeightError);
            Assert.AreEqual(math.cos(math.radians(50f)), getUp.MinUpAgreement, 1e-5f);
            Assert.AreEqual(0, manager.GetBuffer<RagdollHit>(rig, true).Length);
            demo.Hit(Role.Torso, new float3(0f, 0.2f, -1f), 330f, "knockdown back");
            var queued = manager.GetBuffer<RagdollHit>(rig, true);
            Assert.AreEqual(1, queued.Length, "The demo queued a hit on the observed rig.");
            Assert.AreEqual((int)Role.Torso, queued[0].Role);
            Debug.Log($"SA_GETUP_RECEIPT| HIT scene={session.Scene.path} rig={rig} impulse={FormatVec(queued[0].Impulse)}");
            var lastMode = RagdollMode.Tracking;
            var lastDecision = GetUpDecision.None;
            var sawLimp = false;
            var enteredGetUp = false;
            var finishedGetUp = false;
            var getUpFrames = 0;
            var idleInterruptions = 0;
            var maxPhase = 0f;
            var maxStepDuringGetUp = 0f;
            var peaks = new float[LandmarkRoles.Length];
            var peakFrames = new int[LandmarkRoles.Length];
            var rawHistory = new float3[LandmarkRoles.Length];
            var blendFramesLogged = 0;
            var rootBefore = manager.GetComponentData<LocalTransform>(rig);
            var prevLandmarks = SampleLandmarks(manager, rig);

            for (var frame = 0; frame < 600; frame++)
            {
                yield return null;
                var ragdoll = manager.GetComponentData<Ragdoll>(rig);
                getUp = manager.GetComponentData<RagdollGetUp>(rig);
                var currentRoot = manager.GetComponentData<LocalTransform>(rig);
                var landmarks = SampleLandmarks(manager, rig);
                var deltas = StepDeltas(prevLandmarks, landmarks, out var maxStep);
                var states = manager.GetBuffer<ClipState>(rig, true);

                if (lastMode != ragdoll.Mode || lastDecision != getUp.Decision)
                {
                    Debug.Log(FormattableString.Invariant($"SA_GETUP_RECEIPT| DECISION frame={frame} mode={ragdoll.Mode} timer={ragdoll.Timer:F4} decision={getUp.Decision} up={getUp.UpAgreement:F4} root={getUp.RootMove:F4} pelvis={getUp.PelvisHeightError:F4}"));
                    lastMode = ragdoll.Mode;
                    lastDecision = getUp.Decision;
                }
                if (!enteredGetUp)
                {
                    if (ragdoll.Mode == RagdollMode.Limp)
                        sawLimp = true;
                    if (ragdoll.Mode == RagdollMode.GetUp)
                    {
                        enteredGetUp = true;
                        getUpFrames = 1;
                        Assert.IsTrue(sawLimp, "Character entered Limp before GetUp.");
                        Assert.AreEqual(GetUpDecision.GettingUp, getUp.Decision);
                        Assert.GreaterOrEqual(getUp.UpAgreement, getUp.MinUpAgreement);
                        Assert.LessOrEqual(getUp.RootMove, getUp.MaxRootMove);
                        Assert.LessOrEqual(getUp.PelvisHeightError, getUp.MaxPelvisHeightError);
                        Debug.Log(string.Format(CultureInfo.InvariantCulture,
                            "SA_GETUP_RECEIPT| HANDOFF rootMove={0:F4}m turn={1:F2}deg pelvisErr={2:F4}m upAgree={3:F4} rootBefore={4} rootAfter={5}",
                            getUp.RootMove, getUp.Turn, getUp.PelvisHeightError, getUp.UpAgreement,
                            FormatVec(rootBefore.Position), FormatVec(currentRoot.Position)));
                        Debug.Log("SA_GETUP_RECEIPT| HANDOFF_TICK " + FormatSteps(deltas, maxStep));
                        for (var i = 0; i < deltas.Length; i++)
                            Assert.Less(deltas[i], 0.05f, "Handoff tick discontinuity on " + LandmarkRoles[i]);
                    }
                }
                else if (ragdoll.Mode == RagdollMode.GetUp)
                {
                    getUpFrames++;
                    maxStepDuringGetUp = math.max(maxStepDuringGetUp, maxStep);
                    for (var i = 0; i < deltas.Length; i++)
                    {
                        if (deltas[i] <= peaks[i])
                            continue;
                        peaks[i] = deltas[i];
                        peakFrames[i] = getUpFrames - 1;
                    }
                    if (blendFramesLogged < 5)
                    {
                        blendFramesLogged++;
                        Debug.Log(string.Format(CultureInfo.InvariantCulture,
                            "SA_GETUP_RECEIPT| BLEND_FRAME n={0} phase={1:F4} {2}",
                            blendFramesLogged, Playback.NormalizedTime(states, 0, layId), FormatSteps(deltas, maxStep)));
                        Assert.Less(maxStep, 0.08f, "Blended frame step exceeded 8 cm.");
                    }
                }
                if (ragdoll.Mode == RagdollMode.GetUp)
                {
                    var phase = Playback.NormalizedTime(states, 0, layId);
                    var raw = RawLandmarks(manager, rig, layId, phase);
                    if (getUpFrames > 1)
                    {
                        var rawSteps = StepDeltas(rawHistory, raw, out var rawMax);
                        Debug.Log(string.Format(CultureInfo.InvariantCulture,
                            "SA_GETUP_RECEIPT| MOTION frame={0} phase={1:F6} live={2} raw={3} handR={4} authoredR={5}",
                            getUpFrames - 1, phase, FormatSteps(deltas, maxStep), FormatSteps(rawSteps, rawMax), FormatVec(landmarks[3]), FormatVec(raw[3])));
                    }
                    rawHistory = raw;
                    var layer0Count = 0;
                    for (var s = 0; s < states.Length; s++)
                    {
                        if (states[s].Layer != 0)
                            continue;
                        layer0Count++;
                        if (!states[s].Clip.Is(layId) || states[s].Mode != ClipMode.Override || states[s].Wrap != Wrap.Clamp)
                            idleInterruptions++;
                    }
                    if (layer0Count != 1)
                        idleInterruptions++;
                    maxPhase = math.max(maxPhase, Playback.NormalizedTime(states, 0, layId));
                }
                else if (enteredGetUp)
                {
                    finishedGetUp = true;
                    Assert.AreEqual(RagdollMode.Tracking, ragdoll.Mode);
                    Assert.AreEqual(GetUpDecision.Finished, getUp.Decision);
                    Debug.Log("SA_GETUP_RECEIPT| STAND_HANDOFF_TICK " + FormatSteps(deltas, maxStep));
                    for (var i = 0; i < deltas.Length; i++)
                        Assert.Less(deltas[i], 0.05f, "Stand handoff tick discontinuity on " + LandmarkRoles[i]);
                    prevLandmarks = landmarks;
                    break;
                }

                rootBefore = currentRoot;
                prevLandmarks = landmarks;
            }

            for (var i = 0; i < peaks.Length; i++)
                Debug.Log(FormattableString.Invariant($"SA_GETUP_RECEIPT| PEAK role={LandmarkRoles[i]} frame={peakFrames[i]} step={peaks[i]:F6}m"));
            Assert.IsTrue(enteredGetUp, $"Back-down knockdown failed. Saw Limp={sawLimp}, decision={getUp.Decision}, up={getUp.UpAgreement}, min={getUp.MinUpAgreement}, root={getUp.RootMove}, pelvisError={getUp.PelvisHeightError}.");
            Assert.AreEqual(5, blendFramesLogged);
            Assert.IsTrue(finishedGetUp, "Character completed LayToIdle and returned to Tracking.");
            Assert.AreEqual(0, idleInterruptions, "Idle never interrupted LayToIdle during GetUp.");
            Assert.Greater(getUpFrames / 60f, 0.9f, "GetUp held sole base-layer ownership past the 0.7 s blend.");
            Assert.GreaterOrEqual(maxPhase, 0.95f, "LayToIdle ran to completion.");

            for (var frame = 0; frame < 150; frame++)
            {
                yield return null;
                var ragdoll = manager.GetComponentData<Ragdoll>(rig);
                if (frame < 5)
                {
                    var landmarks = SampleLandmarks(manager, rig);
                    var deltas = StepDeltas(prevLandmarks, landmarks, out var maxStep);
                    Debug.Log("SA_GETUP_RECEIPT| STAND_BLEND_FRAME " + FormatSteps(deltas, maxStep));
                    Assert.Less(maxStep, 0.08f, "Stand blended frame step exceeded 8 cm.");
                    prevLandmarks = landmarks;
                }
                if (ragdoll.BlendLeft <= 0f && frame >= 60)
                    break;
            }

            var finalStates = manager.GetBuffer<ClipState>(rig, true);
            Assert.IsTrue(Playback.IsPlaying(finalStates, 0, idleId), "Idle_Loop plays on layer 0 after stand handoff.");
            var finalLandmarks = SampleLandmarks(manager, rig);
            var finalRoot = manager.GetComponentData<LocalTransform>(rig);
            Assert.Greater(finalLandmarks[0].y, 0.65f, "Pelvis stands upright after recovery.");
            Assert.Greater(finalLandmarks[1].y, 1.25f, "Head stands upright after recovery.");

            Debug.Log(string.Format(CultureInfo.InvariantCulture,
                "SA_GETUP_RECEIPT| COMPLETED getUpFrames={0} getUpSeconds={1:F3}s maxPhase={2:F4} maxStepDuringGetUp={3:F4}m idleInterruptions={4} standRoot={5} pelvisY={6:F4}m headY={7:F4}m",
                getUpFrames, getUpFrames / 60f, maxPhase, maxStepDuringGetUp, idleInterruptions,
                FormatVec(finalRoot.Position), finalLandmarks[0].y, finalLandmarks[1].y));
        }

        [UnityTest]
        public IEnumerator FaceDownKnockdownIsRejectedWithoutEnteringGetUpOrMutatingRoot()
        {
            Session session = null;
            yield return OpenDemo(s => session = s);
            if (session == null)
                yield break;

            var manager = session.Manager;
            var rig = session.Rig;
            var demo = session.Demo;

            var ragdoll = manager.GetComponentData<Ragdoll>(rig);
            var getUp = manager.GetComponentData<RagdollGetUp>(rig);
            var layId = FindClip(manager, rig, getUp.Clip);
            Assert.IsFalse(layId.IsNone);

            demo.Hit(Role.Torso, new float3(0f, 0.1f, 1f), 330f, "knockdown face-down");
            for (var i = 0; i < 10; i++)
            {
                yield return null;
                if (manager.GetComponentData<Ragdoll>(rig).Mode == RagdollMode.Limp)
                    break;
            }
            ragdoll = manager.GetComponentData<Ragdoll>(rig);
            Assert.AreEqual(RagdollMode.Limp, ragdoll.Mode, "Forward hit knocked character limp.");

            var initialRoot = manager.GetComponentData<LocalTransform>(rig);
            var totalFrames = Mathf.CeilToInt((ragdoll.LimpSeconds + 1.5f) * 60f);
            for (var frame = 0; frame < totalFrames; frame++)
            {
                yield return null;
                ragdoll = manager.GetComponentData<Ragdoll>(rig);
                Assert.AreEqual(RagdollMode.Limp, ragdoll.Mode, "Face-down ragdoll never leaves Limp.");
                var currentRoot = manager.GetComponentData<LocalTransform>(rig);
                Assert.IsTrue(math.all(currentRoot.Position == initialRoot.Position), "Root position was not mutated.");
                Assert.IsTrue(math.all(currentRoot.Rotation.value == initialRoot.Rotation.value), "Root rotation was not mutated.");
                var states = manager.GetBuffer<ClipState>(rig, true);
                Assert.Less(Playback.Find(states, 0, layId), 0, "LayToIdle was never started.");
            }

            getUp = manager.GetComponentData<RagdollGetUp>(rig);
            var tiltDeg = math.degrees(math.acos(math.clamp(getUp.UpAgreement, -1f, 1f)));
            Assert.AreEqual(GetUpDecision.FaceDown, getUp.Decision);
            Assert.Less(getUp.UpAgreement, 0f);
            Assert.AreEqual((byte)1, getUp.Warned);

            Debug.Log(string.Format(CultureInfo.InvariantCulture,
                "SA_GETUP_RECEIPT| FACEDOWN_CONTROL decision={0} upAgreement={1:F4} tiltDeg={2:F1} warned={3} rootMutated=false framesObserved={4}",
                getUp.Decision, getUp.UpAgreement, tiltDeg, getUp.Warned, totalFrames));
        }
    }
}
