using System;
using System.Collections;
using System.IO;
using System.Linq;
using NUnit.Framework;
using Tl.Generated;
using Tl.Unity;
using Tl.Unity.Editor;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Playables;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;
using UnityEngine.Timeline;
using Object = UnityEngine.Object;

namespace SA.Tl.Reactions.Tests
{
    public sealed class ReactionDriveTests
    {
        static GameObject Spawn(Scene scene, string name, Transform parent = null)
        {
            var item = new GameObject(name);
            SceneManager.MoveGameObjectToScene(item, scene);
            Assert.That(item.scene, Is.EqualTo(scene));
            if (parent != null)
                item.transform.SetParent(parent, false);
            return item;
        }

        static (Rigidbody body, ConfigurableJoint joint) Rig(Scene scene, Transform root)
        {
            var body = Spawn(scene, "Pelvis", root).AddComponent<Rigidbody>();
            body.useGravity = false;
            body.mass = 2f;
            body.linearDamping = 0f;
            body.angularDamping = 0f;
            var point = Spawn(scene, "Hit point", body.transform).transform;
            point.localPosition = Vector3.up;
            var joint = body.gameObject.AddComponent<ConfigurableJoint>();
            joint.xMotion = joint.yMotion = joint.zMotion = ConfigurableJointMotion.Free;
            joint.angularXMotion = joint.angularYMotion = joint.angularZMotion = ConfigurableJointMotion.Free;
            joint.rotationDriveMode = RotationDriveMode.Slerp;
            joint.slerpDrive = new JointDrive { positionSpring = 80, positionDamper = 6, maximumForce = 100 };

            Bind(root.gameObject, body, point, joint);
            return (body, joint);
        }

        static GameObjectReactionDrive Bind(GameObject actor, Rigidbody body, Transform point, ConfigurableJoint joint)
        {
            var receiver = actor.AddComponent<GameObjectReactionDrive>();
            using var inspector = new SerializedObject(receiver);
            inspector.FindProperty("hitBody").objectReferenceValue = body;
            inspector.FindProperty("hitPoint").objectReferenceValue = point;
            inspector.FindProperty("fullHitImpulse").floatValue = 4f;
            var joints = inspector.FindProperty("drives");
            joints.arraySize = 1;
            joints.GetArrayElementAtIndex(0).objectReferenceValue = joint;
            inspector.ApplyModifiedPropertiesWithoutUndo();
            return receiver;
        }

        static (PlayableDirector player, TlDirector director) Director(GameObject host, TimelineAsset timeline)
        {
            var player = host.AddComponent<PlayableDirector>();
            player.playOnAwake = false;
            player.timeUpdateMode = DirectorUpdateMode.GameTime;
            player.playableAsset = timeline;
            return (player, host.AddComponent<TlDirector>());
        }

        static TlTrack Add(TimelineAsset timeline, PlayableDirector player, GameObject actor, string name,
            double from, double duration, SA_Tl_TimelineReactionClip_TlData data)
        {
            var track = timeline.CreateTrack<TlTrack>(null, name);
            track.Template = new SA_Tl_TimelineReactionClip_TlData();
            var item = track.CreateClip<TlClip>();
            item.start = from;
            item.duration = duration;
            ((TlClip)item.asset).Data = data;
            EditorUtility.SetDirty(item.asset);
            EditorUtility.SetDirty(track);
            EditorUtility.SetDirty(timeline);
            player.SetGenericBinding(track, actor);
            return track;
        }

        [UnityTest]
        public IEnumerator ARealReactionOnlyHitsOnLiveTicksAndRebindsToTheSelectedRig()
        {
            yield return new EnterPlayMode();
            var stage = SceneManager.CreateScene("Reaction Physics " + Guid.NewGuid().ToString("N"),
                new CreateSceneParameters(LocalPhysicsMode.Physics3D));
            var host = Spawn(stage, "Director");
            var timeline = ScriptableObject.CreateInstance<TimelineAsset>();
            try
            {
                var first = Spawn(stage, "Runner", host.transform);
                var neighbor = Spawn(stage, "Neighbor", host.transform);
                neighbor.transform.localPosition = Vector3.right * 20f;
                var (runnerBody, runnerJoint) = Rig(stage, first.transform);
                var (neighborBody, neighborJoint) = Rig(stage, neighbor.transform);
                var (player, director) = Director(host, timeline);
                var soft = Add(timeline, player, first, "Soften", .2, .75, new SA_Tl_TimelineReactionClip_TlData { PhysicsWeight = .5f });
                var hit = Add(timeline, player, first, "Hit", .35, .5, new SA_Tl_TimelineReactionClip_TlData
                {
                    HitImpulseWeight = .5f, UseEnvelope = true,
                    Envelope = new AnimationCurve(new Keyframe(0, 0), new Keyframe(.5f, 0), new Keyframe(.6f, 1), new Keyframe(1, 1))
                });
                var limp = Add(timeline, player, first, "Limp", 1.2, .45, new SA_Tl_TimelineReactionClip_TlData { TriggerRagdoll = true });
                var physics = stage.GetPhysicsScene();
                Assert.That(physics.IsValid(), Is.True);
                director.Seek(.75);
                yield return new WaitForFixedUpdate();
                physics.Simulate(Time.fixedDeltaTime);
                Assert.That(director.BindingError, Is.Null);
                Assert.That(runnerJoint.slerpDrive.positionSpring, Is.EqualTo(40f));
                Assert.That(runnerBody.linearVelocity, Is.EqualTo(Vector3.zero));
                Assert.That(neighborJoint.slerpDrive.positionSpring, Is.EqualTo(80f));

                director.Seek(.05);
                yield return new WaitForFixedUpdate();
                Assert.That(runnerJoint.slerpDrive.positionSpring, Is.EqualTo(80f));
                director.Play();
                float deadline = Time.realtimeSinceStartup + 5f;
                while (runnerBody.linearVelocity.z == 0 && Time.realtimeSinceStartup < deadline)
                {
                    yield return null;
                    physics.Simulate(Time.fixedDeltaTime);
                }
                Assert.That(player.time, Is.GreaterThanOrEqualTo(.55));
                Assert.That(runnerBody.linearVelocity.z, Is.LessThan(-0.01f));
                Assert.That(runnerBody.angularVelocity.x, Is.LessThan(0f));
                Assert.That(neighborBody.linearVelocity, Is.EqualTo(Vector3.zero));
                director.Stop();
                Assert.That(runnerJoint.slerpDrive.positionSpring, Is.EqualTo(80f));
                var oldVelocity = runnerBody.linearVelocity;

                foreach (var track in new[] { soft, hit, limp })
                    player.SetGenericBinding(track, neighbor);
                player.RebuildGraph();
                director.Play();
                deadline = Time.realtimeSinceStartup + 5f;
                while (neighborJoint.slerpDrive.positionSpring > 0 && Time.realtimeSinceStartup < deadline)
                {
                    yield return null;
                    physics.Simulate(Time.fixedDeltaTime);
                }
                Assert.That(neighborBody.linearVelocity.z, Is.LessThan(-0.01f));
                Assert.That(neighborJoint.slerpDrive.positionSpring, Is.Zero);
                Assert.That(runnerBody.linearVelocity.z, Is.EqualTo(oldVelocity.z).Within(.001f));
                Assert.That(runnerJoint.slerpDrive.positionSpring, Is.EqualTo(80f));
                director.Stop();
                Assert.That(neighborJoint.slerpDrive.positionSpring, Is.Zero);
            }
            finally
            {
                Object.DestroyImmediate(host);
                Object.DestroyImmediate(timeline);
            }
            yield return SceneManager.UnloadSceneAsync(stage);
        }

        [UnityTest]
        public IEnumerator TheLatestSampleIsConsumedOnceAndTheWarmReceiverDoesNotAllocate()
        {
            yield return new EnterPlayMode();
            var stage = SceneManager.CreateScene("Reaction Queue " + Guid.NewGuid().ToString("N"),
                new CreateSceneParameters(LocalPhysicsMode.Physics3D));
            var actor = Spawn(stage, "Runner");
            try
            {
                var (body, joint) = Rig(stage, actor.transform);
                var binding = actor.GetComponent<GameObjectReactionDrive>();
                var owner = actor.AddComponent<TlDirector>();
                Assert.That(binding.TryBeginTicks(owner, 60), Is.True);
                var physics = stage.GetPhysicsScene();
                binding.QueueSample(new ReactionSample { HitImpulseWeight = .25f }, true);
                binding.QueueSample(new ReactionSample { HitImpulseWeight = .5f }, true);
                binding.FixedUpdate();
                physics.Simulate(Time.fixedDeltaTime);
                Assert.That(body.linearVelocity.z, Is.EqualTo(-1f).Within(.001f));
                binding.FixedUpdate();
                physics.Simulate(Time.fixedDeltaTime);
                Assert.That(body.linearVelocity.z, Is.EqualTo(-1f).Within(.001f));

                binding.QueueSample(new ReactionSample { HitImpulseWeight = 1f }, true);
                binding.QueueSample(new ReactionSample { PhysicsWeight = .25f, HitImpulseWeight = 1f, TriggerRagdoll = true }, false);
                binding.FixedUpdate();
                physics.Simulate(Time.fixedDeltaTime);
                Assert.That(body.linearVelocity.z, Is.EqualTo(-1f).Within(.001f));
                Assert.That(joint.slerpDrive.positionSpring, Is.EqualTo(60f));

                binding.QueueSample(new ReactionSample { PhysicsWeight = 2f, HitImpulseWeight = 3f }, true);
                binding.FixedUpdate();
                physics.Simulate(Time.fixedDeltaTime);
                Assert.That(body.linearVelocity.z, Is.EqualTo(-3f).Within(.001f));
                Assert.That(joint.slerpDrive.positionSpring, Is.Zero);

                var sample = new ReactionSample { PhysicsWeight = .5f, HitImpulseWeight = .25f };
                binding.QueueSample(sample, true);
                binding.FixedUpdate();
                long start = GC.GetAllocatedBytesForCurrentThread();
                for (var i = 0; i < 64; i++)
                {
                    binding.QueueSample(sample, true);
                    binding.FixedUpdate();
                }
                Assert.That(GC.GetAllocatedBytesForCurrentThread() - start, Is.Zero);
                physics.Simulate(Time.fixedDeltaTime);
                var velocity = body.linearVelocity;
                var external = joint.slerpDrive;
                external.positionSpring = 123f;
                joint.slerpDrive = external;
                binding.QueueSample(new ReactionSample { PhysicsWeight = 1f, HitImpulseWeight = 1f }, true);
                binding.ReleaseTicks(owner);
                binding.FixedUpdate();
                physics.Simulate(Time.fixedDeltaTime);
                Assert.That(body.linearVelocity, Is.EqualTo(velocity));
                Assert.That(joint.slerpDrive.positionSpring, Is.EqualTo(123f));
            }
            finally
            {
                Object.DestroyImmediate(actor);
            }
            yield return SceneManager.UnloadSceneAsync(stage);
        }

        [UnityTest]
        public IEnumerator AnotherActorsBodyIsRejectedBeforeChangingEitherRig()
        {
            yield return new EnterPlayMode();
            var stage = SceneManager.CreateScene("Reaction Owners " + Guid.NewGuid().ToString("N"),
                new CreateSceneParameters(LocalPhysicsMode.Physics3D));
            var host = Spawn(stage, "Director");
            try
            {
                var actor = Spawn(stage, "Runner", host.transform);
                var neighbor = Spawn(stage, "Neighbor", host.transform);
                var (body, joint) = Rig(stage, actor.transform);
                var (other, otherJoint) = Rig(stage, neighbor.transform);
                var binding = actor.GetComponent<GameObjectReactionDrive>();
                using (var properties = new SerializedObject(binding))
                {
                    properties.FindProperty("hitBody").objectReferenceValue = other;
                    properties.ApplyModifiedPropertiesWithoutUndo();
                }
                var director = host.AddComponent<TlDirector>();
                Assert.That(binding.TryBeginTicks(director, 60), Is.True);
                binding.QueueSample(new ReactionSample { PhysicsWeight = .5f, HitImpulseWeight = 1f, TriggerRagdoll = true }, true);
                LogAssert.Expect(LogType.Warning, "Runner: assign this actor's dynamic Hit Body and Hit Point and its existing dynamic Slerp Drives.");
                binding.FixedUpdate();
                stage.GetPhysicsScene().Simulate(Time.fixedDeltaTime);
                Assert.That(body.linearVelocity, Is.EqualTo(Vector3.zero));
                Assert.That(other.linearVelocity, Is.EqualTo(Vector3.zero));
                Assert.That(joint.slerpDrive.positionSpring, Is.EqualTo(80f));
                Assert.That(otherJoint.slerpDrive.positionSpring, Is.EqualTo(80f));
            }
            finally
            {
                Object.DestroyImmediate(host);
            }
            yield return SceneManager.UnloadSceneAsync(stage);
        }

        [UnityTest]
        public IEnumerator NestedReceiverTakesTheRigBeforeTheOuterReceiverTicks() => NestedReceiverTakesAndReturnsTheRig(true);

        [UnityTest]
        public IEnumerator NestedReceiverTakesTheRigAfterTheOuterReceiverTicks() => NestedReceiverTakesAndReturnsTheRig(false);

        static IEnumerator NestedReceiverTakesAndReturnsTheRig(bool nestedFirst)
        {
            yield return new EnterPlayMode();
            var stage = SceneManager.CreateScene("Reaction Handoff " + Guid.NewGuid().ToString("N"),
                new CreateSceneParameters(LocalPhysicsMode.Physics3D));
            var host = Spawn(stage, "Director");
            AsyncOperation unload = null;
            try
            {
                var actor = Spawn(stage, "Runner", host.transform);
                var neighbor = Spawn(stage, "Neighbor", host.transform);
                var nested = Spawn(stage, "Nested Actor", actor.transform);
                var (body, joint) = Rig(stage, actor.transform);
                var point = body.transform.Find("Hit point");
                var (neighborBody, neighborJoint) = Rig(stage, neighbor.transform);
                var owner = host.AddComponent<TlDirector>();
                var outer = actor.GetComponent<GameObjectReactionDrive>();
                Assert.That(outer.TryBeginTicks(owner, 60), Is.True);
                outer.QueueSample(new ReactionSample { PhysicsWeight = .5f }, true);
                outer.FixedUpdate();
                Assert.That(joint.slerpDrive.positionSpring, Is.EqualTo(40f));

                body.transform.SetParent(nested.transform);
                var inner = Bind(nested, body, point, joint);
                Assert.That(inner.TryBeginTicks(owner, 60), Is.True);
                outer.QueueSample(new ReactionSample { PhysicsWeight = .75f, HitImpulseWeight = .5f }, true);
                inner.QueueSample(new ReactionSample { PhysicsWeight = .25f, HitImpulseWeight = .5f }, true);

                if (nestedFirst)
                    inner.FixedUpdate();
                else
                    LogAssert.Expect(LogType.Warning, "Runner: assign this actor's dynamic Hit Body and Hit Point and its existing dynamic Slerp Drives.");
                outer.FixedUpdate();
                if (!nestedFirst)
                    inner.FixedUpdate();

                var physics = stage.GetPhysicsScene();
                physics.Simulate(Time.fixedDeltaTime);
                Assert.That(joint.slerpDrive.positionSpring, Is.EqualTo(60f));
                Assert.That(body.linearVelocity.z, Is.EqualTo(-1f).Within(.001f));
                Assert.That(neighborJoint.slerpDrive.positionSpring, Is.EqualTo(80f));
                Assert.That(neighborBody.linearVelocity, Is.EqualTo(Vector3.zero));

                var gameplayDrive = joint.slerpDrive;
                gameplayDrive.positionSpring = 120f;
                joint.slerpDrive = gameplayDrive;
                outer.ReleaseTicks(owner);
                Assert.That(joint.slerpDrive.positionSpring, Is.EqualTo(120f));
                inner.QueueSample(new ReactionSample { HitImpulseWeight = 1f }, true);
                inner.enabled = false;
                Assert.That(joint.slerpDrive.positionSpring, Is.EqualTo(120f));
                inner.FixedUpdate();

                Assert.That(outer.TryBeginTicks(owner, 60), Is.True);
                outer.QueueSample(new ReactionSample { PhysicsWeight = .5f }, true);
                outer.FixedUpdate();
                Assert.That(joint.slerpDrive.positionSpring, Is.EqualTo(60f));
                outer.ReleaseTicks(owner);
                Assert.That(joint.slerpDrive.positionSpring, Is.EqualTo(120f));
                physics.Simulate(Time.fixedDeltaTime);
                Assert.That(body.linearVelocity.z, Is.EqualTo(-1f).Within(.001f));
            }
            finally
            {
                Object.DestroyImmediate(host);
                unload = SceneManager.UnloadSceneAsync(stage);
            }
            yield return unload;
        }

        [UnityTest]
        public IEnumerator RestoringBeforeAnUnrelatedMovePreservesTheAuthoredDriveBaseline()
        {
            yield return new EnterPlayMode();
            var stage = SceneManager.CreateScene("Reaction Move " + Guid.NewGuid().ToString("N"),
                new CreateSceneParameters(LocalPhysicsMode.Physics3D));
            var host = Spawn(stage, "Director");
            AsyncOperation unload = null;
            try
            {
                var first = Spawn(stage, "Runner", host.transform);
                var second = Spawn(stage, "Receiver", host.transform);
                var (body, joint) = Rig(stage, first.transform);
                var owner = host.AddComponent<TlDirector>();
                var oldReceiver = first.GetComponent<GameObjectReactionDrive>();
                Assert.That(oldReceiver.TryBeginTicks(owner, 60), Is.True);
                oldReceiver.QueueSample(new ReactionSample { PhysicsWeight = 1f, HitImpulseWeight = 1f }, true);
                oldReceiver.FixedUpdate();
                stage.GetPhysicsScene().Simulate(Time.fixedDeltaTime);
                Assert.That(joint.slerpDrive.positionSpring, Is.Zero);
                Assert.That(body.linearVelocity.z, Is.EqualTo(-2f).Within(.001f));

                oldReceiver.QueueSample(new ReactionSample { PhysicsWeight = 1f, HitImpulseWeight = 1f }, true);
                oldReceiver.RestoreControl();
                Assert.That(joint.slerpDrive.positionSpring, Is.EqualTo(80f));
                body.transform.SetParent(second.transform);
                var newReceiver = Bind(second, body, body.transform.Find("Hit point"), joint);
                Assert.That(newReceiver.TryBeginTicks(owner, 60), Is.True);
                newReceiver.QueueSample(new ReactionSample { PhysicsWeight = .25f }, true);
                newReceiver.FixedUpdate();
                oldReceiver.FixedUpdate();
                oldReceiver.ReleaseTicks(owner);
                stage.GetPhysicsScene().Simulate(Time.fixedDeltaTime);
                Assert.That(joint.slerpDrive.positionSpring, Is.EqualTo(60f));
                Assert.That(body.linearVelocity.z, Is.EqualTo(-2f).Within(.001f));
                newReceiver.ReleaseTicks(owner);
                Assert.That(joint.slerpDrive.positionSpring, Is.EqualTo(80f));
            }
            finally
            {
                Object.DestroyImmediate(host);
                unload = SceneManager.UnloadSceneAsync(stage);
            }
            yield return unload;
        }

        [UnityTest]
        public IEnumerator AnOverflowingTorqueDoesNotDeliverEvenTheFinitePartOfTheImpulse()
        {
            yield return new EnterPlayMode();
            var stage = SceneManager.CreateScene("Reaction Torque " + Guid.NewGuid().ToString("N"),
                new CreateSceneParameters(LocalPhysicsMode.Physics3D));
            var actor = Spawn(stage, "Runner");
            AsyncOperation unload = null;
            try
            {
                var (body, _) = Rig(stage, actor.transform);
                var point = body.transform.Find("Hit point");
                var receiver = actor.GetComponent<GameObjectReactionDrive>();
                Assert.That(receiver.TryBeginTicks(actor.AddComponent<TlDirector>(), 60), Is.True);
                var request = new ReactionSample { HitImpulseWeight = 1f };
                var physics = stage.GetPhysicsScene();
                point.localPosition = Vector3.up * 1e38f;
                Assert.That(point.position.y, Is.EqualTo(1e38f));
                Assert.That(float.IsInfinity(Vector3.Cross(point.position - body.worldCenterOfMass, Vector3.back * 4f).x), Is.True);
                receiver.QueueSample(request, true);
                receiver.FixedUpdate();
                physics.Simulate(Time.fixedDeltaTime);
                Assert.That(body.linearVelocity, Is.EqualTo(Vector3.zero));
                Assert.That(body.angularVelocity, Is.EqualTo(Vector3.zero));

                point.localPosition = Vector3.up;
                receiver.QueueSample(request, true);
                receiver.FixedUpdate();
                physics.Simulate(Time.fixedDeltaTime);
                Assert.That(body.linearVelocity.z, Is.EqualTo(-2f).Within(.001f));
                Assert.That(body.angularVelocity.x, Is.LessThan(0f));
            }
            finally
            {
                Object.DestroyImmediate(actor);
                unload = SceneManager.UnloadSceneAsync(stage);
            }
            yield return unload;
        }

        [UnityTest]
        public IEnumerator ADestroyedReceiverPutsItsDriveBackAndLeavesTheNeighborDriven()
        {
            yield return new EnterPlayMode();
            var stage = SceneManager.CreateScene("Reaction Removal " + Guid.NewGuid().ToString("N"),
                new CreateSceneParameters(LocalPhysicsMode.Physics3D));
            var host = Spawn(stage, "Director");
            AsyncOperation unload = null;
            try
            {
                var actor = Spawn(stage, "Runner", host.transform);
                var neighbor = Spawn(stage, "Neighbor", host.transform);
                var (_, joint) = Rig(stage, actor.transform);
                var (_, neighborJoint) = Rig(stage, neighbor.transform);
                var owner = host.AddComponent<TlDirector>();
                var removed = actor.GetComponent<GameObjectReactionDrive>();
                var kept = neighbor.GetComponent<GameObjectReactionDrive>();
                foreach (var receiver in new[] { removed, kept })
                {
                    Assert.That(receiver.TryBeginTicks(owner, 60), Is.True);
                    receiver.QueueSample(new ReactionSample { PhysicsWeight = .5f }, true);
                    receiver.FixedUpdate();
                }
                Assert.That(joint.slerpDrive.positionSpring, Is.EqualTo(40f));
                Assert.That(neighborJoint.slerpDrive.positionSpring, Is.EqualTo(40f));

                Object.DestroyImmediate(removed);
                Assert.That(joint.slerpDrive.positionSpring, Is.EqualTo(80f), "the destroyed receiver's drive");
                Assert.That(neighborJoint.slerpDrive.positionSpring, Is.EqualTo(40f), "the neighbor while driven");

                Object.DestroyImmediate(actor);
                kept.QueueSample(new ReactionSample { PhysicsWeight = .25f }, true);
                kept.FixedUpdate();
                Assert.That(neighborJoint.slerpDrive.positionSpring, Is.EqualTo(60f), "the neighbor after the actor is gone");
                kept.ReleaseTicks(owner);
                Assert.That(neighborJoint.slerpDrive.positionSpring, Is.EqualTo(80f));
            }
            finally
            {
                Object.DestroyImmediate(host);
                unload = SceneManager.UnloadSceneAsync(stage);
            }
            yield return unload;
        }

        [Test]
        public void SavedReactionTrackRetainsItsPhysicsTargetAndExportsTheExistingPayload()
        {
            var active = SceneManager.GetActiveScene();
            var dirty = active.isDirty;
            var roots = active.GetRootGameObjects();
            var previews = EditorSceneManager.previewSceneCount;
            var stage = EditorSceneManager.NewPreviewScene();
            var folder = AssetDatabase.GUIDToAssetPath(AssetDatabase.CreateFolder("Assets", "SAReaction" + Guid.NewGuid().ToString("N")));
            var directory = Path.Combine(Path.GetTempPath(), "SAReaction" + Guid.NewGuid().ToString("N"));
            try
            {
                Assert.That(folder, Is.Not.Empty);
                var host = Spawn(stage, "Director");
                var actor = Spawn(stage, "Runner", host.transform);
                var (body, joint) = Rig(stage, actor.transform);
                var timeline = ScriptableObject.CreateInstance<TimelineAsset>();
                var path = folder + "/Reaction.playable";
                AssetDatabase.CreateAsset(timeline, path);
                var (player, director) = Director(host, timeline);
                Add(timeline, player, actor, "Reaction", 0, 1, new SA_Tl_TimelineReactionClip_TlData
                {
                    PhysicsWeight = .75f, HitImpulseWeight = .25f, TriggerRagdoll = true, UseEnvelope = true,
                    Envelope = AnimationCurve.Linear(0, 0, 1, 1)
                });
                AssetDatabase.SaveAssetIfDirty(timeline);
                director.Seek(.75);
                Assert.That(director.BindingError, Is.Null);
                Assert.That(joint.slerpDrive.positionSpring, Is.EqualTo(80f));
                Assert.That(body.linearVelocity, Is.EqualTo(Vector3.zero));
                director.Stop();
                var prefab = folder + "/Reaction.prefab";
                Assert.That(PrefabUtility.SaveAsPrefabAsset(host, prefab), Is.Not.Null);
                Object.DestroyImmediate(host);
                AssetDatabase.ImportAsset(path, ImportAssetOptions.ForceUpdate);
                host = (GameObject)PrefabUtility.InstantiatePrefab(AssetDatabase.LoadAssetAtPath<GameObject>(prefab), stage);
                player = host.GetComponent<PlayableDirector>();
                var track = ((TimelineAsset)player.playableAsset).GetOutputTracks().OfType<TlTrack>().Single();
                actor = host.transform.Find("Runner").gameObject;
                Assert.That(TlTrack.TargetOf(player, track), Is.EqualTo(actor));
                using var receiver = new SerializedObject(actor.GetComponent<TlBinding>());
                Assert.That(receiver.FindProperty("hitBody").objectReferenceValue, Is.EqualTo(actor.GetComponentInChildren<Rigidbody>()));
                var data = (SA_Tl_TimelineReactionClip_TlData)((TlClip)track.GetClips().Single().asset).Data;
                Assert.That(data.PhysicsWeight, Is.EqualTo(.75f));
                Assert.That(data.HitImpulseWeight, Is.EqualTo(.25f));
                Assert.That(data.TriggerRagdoll && data.UseEnvelope, Is.True);
                Assert.That(data.Envelope.Evaluate(.5f), Is.EqualTo(.5f).Within(.001f));
                var name = TlExport.ExportJson(new[] { player }, directory).Single(file => file.Contains("__tl_actor"));
                var json = File.ReadAllText(Path.Combine(directory, name + ".json"));
                foreach (var field in new[] { "TimelineReactionClip", "PhysicsWeight", "HitImpulseWeight", "TriggerRagdoll", "Envelope", "UseEnvelope", "0.75", "0.25" })
                    StringAssert.Contains(field, json);
            }
            finally
            {
                EditorSceneManager.ClosePreviewScene(stage);
                if (!string.IsNullOrEmpty(folder))
                    Assert.That(AssetDatabase.DeleteAsset(folder), Is.True);
                if (Directory.Exists(directory))
                    Directory.Delete(directory, true);
                Assert.That(SceneManager.GetActiveScene(), Is.EqualTo(active));
                Assert.That(EditorSceneManager.previewSceneCount, Is.EqualTo(previews));
                Assert.That(active.isDirty, Is.EqualTo(dirty));
                Assert.That(active.GetRootGameObjects(), Is.EqualTo(roots));
            }
        }

        [UnityTearDown]
        public IEnumerator LeavePlayMode()
        {
            if (Application.isPlaying)
                yield return new ExitPlayMode();
        }
    }
}
