using System.Linq;
using NUnit.Framework;
using Unity.Collections;
using Unity.Entities;
using Unity.Mathematics;
using Unity.Physics;
using Unity.Transforms;
using Collider = Unity.Physics.Collider;
using Math = Unity.Physics.Math;

namespace SA.Reactions.Tests
{
    public class RagdollRefitTests
    {
        [UnityEngine.TestTools.UnityTest]
        public System.Collections.IEnumerator DemoRestoresOverridesAcrossDisableWorldChangeAndSceneUnload()
        {
            yield return new UnityEngine.TestTools.EnterPlayMode();
            var demoType = UnityEditor.TypeCache.GetTypesDerivedFrom<UnityEngine.MonoBehaviour>()
                .FirstOrDefault(type => type.FullName == "ReactionsDemo");
            Assert.That(demoType, Is.Not.Null, "Import the Reactions Demo sample before running this test");
            yield return CheckDemo(demoType);
            yield return new UnityEngine.TestTools.ExitPlayMode();
        }

        static System.Collections.IEnumerator CheckDemo(System.Type demoType)
        {
            var rate = UnityEngine.Application.targetFrameRate;
            var sync = UnityEngine.QualitySettings.vSyncCount;
            using var first = new World("Borrowed step");
            using var second = new World("Created step");
            var group = first.GetOrCreateSystemManaged<FixedStepSimulationSystemGroup>();
            var replacement = second.GetOrCreateSystemManaged<FixedStepSimulationSystemGroup>();
            group.Timestep = replacement.Timestep = 1f / 60f;
            var firstCleanup = first.GetOrCreateSystem<RagdollColliderCleanupSystem>();
            var secondCleanup = second.GetOrCreateSystem<RagdollColliderCleanupSystem>();
            var step = PhysicsStep.Default;
            step.SolverIterationCount = 3;
            var borrowed = first.EntityManager.CreateSingleton(step);
            var scene = UnityEngine.SceneManagement.SceneManager.CreateScene("SA demo lifecycle");
            try
            {
                using var firstScope = new World.ActiveWorldScope(first);
                var host = new UnityEngine.GameObject("Demo");
                host.SetActive(false);
                UnityEngine.SceneManagement.SceneManager.MoveGameObjectToScene(host, scene);
                var demo = (UnityEngine.MonoBehaviour)host.AddComponent(demoType);
                var settings = new UnityEditor.SerializedObject(demo);
                settings.FindProperty("HighRatePhysics").boolValue = true;
                settings.FindProperty("WriteTelemetry").boolValue = false;
                var systems = settings.FindProperty("DisabledSystems");
                systems.arraySize = 1;
                systems.GetArrayElementAtIndex(0).stringValue = typeof(RagdollColliderCleanupSystem).FullName;
                settings.ApplyModifiedPropertiesWithoutUndo();
                host.SetActive(true);
                for (var cycle = 0; cycle < 2; cycle++)
                {
                    Assert.That(group.Timestep, Is.EqualTo(1f / 480f));
                    Assert.IsFalse(first.Unmanaged.ResolveSystemStateRef(firstCleanup).Enabled);
                    Assert.AreEqual(1, Floors(first));
                    demo.enabled = false;
                    Assert.AreEqual(0, Floors(first));
                    Assert.AreEqual(step, first.EntityManager.GetComponentData<PhysicsStep>(borrowed));
                    Assert.IsTrue(first.Unmanaged.ResolveSystemStateRef(firstCleanup).Enabled);
                    Assert.AreEqual(1f / 60f, group.Timestep);
                    Assert.AreEqual(rate, UnityEngine.Application.targetFrameRate);
                    Assert.AreEqual(sync, UnityEngine.QualitySettings.vSyncCount);
                    demo.enabled = true;
                }
                using var secondScope = new World.ActiveWorldScope(second);
                host.SendMessage("Update");
                Assert.AreEqual(0, Floors(first));
                Assert.IsTrue(first.Unmanaged.ResolveSystemStateRef(firstCleanup).Enabled);
                Assert.AreEqual(1, Floors(second));
                Assert.IsFalse(second.Unmanaged.ResolveSystemStateRef(secondCleanup).Enabled);
                using var steps = second.EntityManager.CreateEntityQuery(typeof(PhysicsStep));
                Assert.AreEqual(1, steps.CalculateEntityCount());
                var unload = UnityEngine.SceneManagement.SceneManager.UnloadSceneAsync(scene);
                while (!unload.isDone)
                    yield return null;
                Assert.AreEqual(0, Floors(second));
                Assert.IsTrue(steps.IsEmpty);
                Assert.IsTrue(second.Unmanaged.ResolveSystemStateRef(secondCleanup).Enabled);
                Assert.AreEqual(1f / 60f, replacement.Timestep);
                Assert.AreEqual(rate, UnityEngine.Application.targetFrameRate);
                Assert.AreEqual(sync, UnityEngine.QualitySettings.vSyncCount);
            }
            finally
            {
                if (scene.isLoaded)
                    UnityEngine.SceneManagement.SceneManager.UnloadSceneAsync(scene);
                UnityEngine.Application.targetFrameRate = rate;
                UnityEngine.QualitySettings.vSyncCount = sync;
            }
        }

        static int Floors(World world)
        {
            using var floors = world.EntityManager.CreateEntityQuery(typeof(RagdollRefitTag), typeof(PhysicsCollider));
            return floors.CalculateEntityCount();
        }

        sealed class Rig : System.IDisposable
        {
            public World World;
            public Entity Root;
            public Entity Bone0;
            public Entity Bone1;
            public Entity Body0;
            public Entity Body1;
            public Entity Joint;
            public BlobAssetReference<Collider> Baked0;
            public BlobAssetReference<Collider> Baked1;

            public EntityManager Manager => World.EntityManager;

            public void Dispose()
            {
                World.Dispose();
                if (Baked0.IsCreated)
                    Baked0.Dispose();
                if (Baked1.IsCreated)
                    Baked1.Dispose();
            }
        }

        [Test]
        public void CleanupRetiresDisabledBodiesWithoutClearingActiveColliders()
        {
            using var rig = CreateRig(0, float3.zero);
            var manager = rig.Manager;
            using var snapshots = Snapshots();
            Assert.AreEqual(RagdollRefitError.None, RagdollRefit.SyncRig(manager, rig.Root, 0, 7, 7, snapshots));

            manager.AddComponent<Disabled>(rig.Body0);
            manager.RemoveComponent<PhysicsCollider>(rig.Body0);
            var cleanup = rig.World.GetExistingSystem<RagdollColliderCleanupSystem>();
            cleanup.Update(rig.World.Unmanaged);

            Assert.IsFalse(manager.HasComponent<RagdollRefitTag>(rig.Body0));
            Assert.IsTrue(manager.HasComponent<RagdollRefitTag>(rig.Body1));
            Assert.IsTrue(manager.GetComponentData<PhysicsCollider>(rig.Body1).Value.IsCreated);
            cleanup.Update(rig.World.Unmanaged);
        }

        [TestCase(false)]
        [TestCase(true)]
        public void DisablingBalanceClearsTheLastTorqueAndReadiness(bool disableEntity)
        {
            using var world = new World("SA.BalanceDisable");
            var manager = world.EntityManager;
            var rig = StartBalanceRunner(world, out var body, out var system);
            manager.SetComponentData(body, new TorqueDrive { MaxTorque = 20f });
            manager.SetComponentData(rig, new BalanceControl
            {
                Enabled = disableEntity ? (byte)1 : (byte)0,
                Ready = 1,
                FootContacts = 3
            });
            if (disableEntity)
                manager.AddComponent<Disabled>(rig);
            system.Update();

            Assert.AreEqual(0f, manager.GetComponentData<TorqueDrive>(body).MaxTorque);
            var inactive = manager.GetComponentData<BalanceControl>(rig);
            Assert.AreEqual(0, inactive.Ready);
            Assert.AreEqual(0, inactive.FootContacts);
        }

        [TestCase("root")]
        [TestCase("ragdoll")]
        [TestCase("control")]
        [TestCase("bodies")]
        [TestCase("body transform")]
        public void LosingARegisteredRigClearsTorqueOnSurvivingBodies(string removed)
        {
            using var world = new World("SA.BalanceRetire");
            var manager = world.EntityManager;
            var rig = StartBalanceRunner(world, out var body, out var system);
            manager.SetComponentData(body, new TorqueDrive { MaxTorque = 20f });
            manager.SetComponentData(rig, new BalanceControl { Enabled = 1, Ready = 1, FootContacts = 3 });
            switch (removed)
            {
                case "root": manager.DestroyEntity(rig); break;
                case "ragdoll": manager.RemoveComponent<Ragdoll>(rig); break;
                case "control": manager.RemoveComponent<BalanceControl>(rig); break;
                case "bodies": manager.RemoveComponent<RagdollBody>(rig); break;
                case "body transform": manager.RemoveComponent<LocalTransform>(body); break;
            }
            system.Update();

            Assert.AreEqual(0f, manager.GetComponentData<TorqueDrive>(body).MaxTorque);
            if (manager.HasComponent<BalanceControl>(rig))
            {
                var control = manager.GetComponentData<BalanceControl>(rig);
                Assert.AreEqual(0, control.Ready);
                Assert.AreEqual(0, control.FootContacts);
            }
            manager.SetComponentData(body, new TorqueDrive { MaxTorque = 4f });
            system.Update();
            Assert.AreEqual(4f, manager.GetComponentData<TorqueDrive>(body).MaxTorque,
                "A retired runner must stop writing to its former body.");
        }

        [Test]
        public void ReplacingABodyRetiresTheOldDriveAndRegistersTheNewBody()
        {
            using var world = new World("SA.BalanceReplace");
            var manager = world.EntityManager;
            var rig = StartBalanceRunner(world, out var original, out var system);
            manager.SetComponentData(original, new TorqueDrive { MaxTorque = 20f });
            var replacement = manager.CreateEntity(typeof(LocalTransform));
            manager.SetComponentData(replacement, LocalTransform.FromPosition(float3.zero));
            var bodies = manager.GetBuffer<RagdollBody>(rig);
            for (var role = 0; role < bodies.Length; role++)
                bodies[role] = new RagdollBody { Body = replacement };
            system.Update();

            Assert.AreEqual(0f, manager.GetComponentData<TorqueDrive>(original).MaxTorque);
            Assert.IsTrue(manager.HasComponent<TorqueDrive>(replacement));
            Assert.AreEqual(0f, manager.GetComponentData<TorqueDrive>(replacement).MaxTorque);
        }

        [Test]
        public void DestroyingBalanceReleasesBodiesInItsOwnWorld()
        {
            using var world = new World("SA.BalanceDestroy");
            using var other = new World("SA.BalanceOther");
            var manager = world.EntityManager;
            var rig = StartBalanceRunner(world, out var body, out var system);
            StartBalanceRunner(other, out var otherBody, out _);
            manager.SetComponentData(body, new TorqueDrive { MaxTorque = 20f });
            manager.SetComponentData(rig, new BalanceControl { Enabled = 1, Ready = 1, FootContacts = 3 });
            other.EntityManager.SetComponentData(otherBody, new TorqueDrive { MaxTorque = 10f });

            world.DestroySystemManaged(system);

            Assert.AreEqual(0f, manager.GetComponentData<TorqueDrive>(body).MaxTorque);
            Assert.AreEqual(0, manager.GetComponentData<BalanceControl>(rig).Ready);
            Assert.AreEqual(0, manager.GetComponentData<BalanceControl>(rig).FootContacts);
            Assert.AreEqual(10f, other.EntityManager.GetComponentData<TorqueDrive>(otherBody).MaxTorque);
        }

        static Entity StartBalanceRunner(World world, out Entity body, out BalanceControlSystem system)
        {
            var manager = world.EntityManager;
            manager.CreateSingleton(default(PhysicsWorldSingleton));
            var rig = manager.CreateEntity(typeof(LocalToWorld));
            manager.SetComponentData(rig, new LocalToWorld { Value = float4x4.identity });
            manager.AddComponentData(rig, new Ragdoll { Spawned = 1, Mode = RagdollMode.Limp });
            manager.AddComponentData(rig, new BalanceControl { Enabled = 1 });
            body = manager.CreateEntity(typeof(LocalTransform));
            manager.SetComponentData(body, LocalTransform.FromPosition(float3.zero));
            var bodies = manager.AddBuffer<RagdollBody>(rig);
            for (var role = 0; role < SA.Humanoid.Roles.Count; role++)
                bodies.Add(new RagdollBody { Body = body });

            system = world.GetOrCreateSystemManaged<BalanceControlSystem>();
            system.Update();
            return rig;
        }

        static Rig CreateRig(byte jointMode, float3 velocity)
        {
            var rig = new Rig { World = new World("SA.RagdollRefit") };
            rig.World.GetOrCreateSystem<RagdollColliderCleanupSystem>();
            var manager = rig.Manager;
            rig.Baked0 = CapsuleCollider.Create(new CapsuleGeometry
            {
                Vertex0 = new float3(0f, 0f, 0f),
                Vertex1 = new float3(0f, 0.4f, 0f),
                Radius = 0.1f
            }, CollisionFilter.Default, Material.Default);
            rig.Baked1 = SphereCollider.Create(new SphereGeometry
            {
                Center = new float3(0f, 0.05f, 0f),
                Radius = 0.1f
            }, CollisionFilter.Default, Material.Default);
            rig.Bone0 = manager.CreateEntity(typeof(LocalToWorld));
            manager.SetComponentData(rig.Bone0, new LocalToWorld { Value = float4x4.identity });
            rig.Bone1 = manager.CreateEntity(typeof(LocalToWorld));
            manager.SetComponentData(rig.Bone1, new LocalToWorld { Value = float4x4.identity });
            rig.Body0 = manager.CreateEntity(typeof(LocalTransform), typeof(PhysicsCollider), typeof(PhysicsVelocity), typeof(PhysicsMass));
            manager.SetComponentData(rig.Body0, LocalTransform.FromPosition(new float3(0f, 1f, 0f)));
            manager.SetComponentData(rig.Body0, new PhysicsCollider { Value = rig.Baked0 });
            manager.SetComponentData(rig.Body0, PhysicsMass.CreateDynamic(rig.Baked0.Value.MassProperties, 5f));
            manager.SetComponentData(rig.Body0, new PhysicsVelocity { Linear = velocity });
            rig.Body1 = manager.CreateEntity(typeof(LocalTransform), typeof(PhysicsCollider), typeof(PhysicsVelocity), typeof(PhysicsMass));
            manager.SetComponentData(rig.Body1, LocalTransform.FromPosition(new float3(0f, 0.6f, 0f)));
            manager.SetComponentData(rig.Body1, new PhysicsCollider { Value = rig.Baked1 });
            manager.SetComponentData(rig.Body1, PhysicsMass.CreateDynamic(rig.Baked1.Value.MassProperties, 4f));
            manager.SetComponentData(rig.Body1, new PhysicsVelocity { Linear = velocity });
            rig.Root = manager.CreateEntity(typeof(Ragdoll));
            manager.SetComponentData(rig.Root, new Ragdoll { Spawned = 1, JointMode = jointMode });
            var bodies = manager.AddBuffer<RagdollBody>(rig.Root);
            bodies.Add(new RagdollBody { Body = rig.Body0, BoneIndex = 0, ParentRole = -1 });
            bodies.Add(new RagdollBody { Body = rig.Body1, BoneIndex = 1, ParentRole = 0 });
            var specs = manager.AddBuffer<RagdollRoleSpec>(rig.Root);
            specs.Add(new RagdollRoleSpec
            {
                Bone = rig.Bone0,
                Role = 0,
                ParentRole = -1,
                Shape = rig.Baked0,
                Mass = 35f,
                JointFrameInChild = quaternion.identity,
                ConeAngle = 0.5f,
                PlaneRange = new float2(-0.5f, 0.5f),
                TwistRange = new float2(-0.4f, 0.4f),
                Frequency = 14f,
                DampingRatio = 1f,
                MaxTorque = 100f,
                TrackGain = 0.06f
            });
            specs.Add(new RagdollRoleSpec
            {
                Bone = rig.Bone1,
                Role = 1,
                ParentRole = 0,
                Shape = rig.Baked1,
                Mass = 10f,
                AnchorInParent = new float3(0f, -0.4f, 0f),
                JointFrameInChild = quaternion.identity,
                ConeAngle = 0.5f,
                PlaneRange = new float2(-0.5f, 0.5f),
                TwistRange = new float2(-0.4f, 0.4f),
                Frequency = 14f,
                DampingRatio = 1f,
                MaxTorque = 100f,
                TrackGain = 0.06f
            });
            PhysicsJoint.CreateRagdoll(
                new BodyFrame(new RigidTransform(quaternion.identity, new float3(0f, -0.4f, 0f))),
                new BodyFrame(new RigidTransform(quaternion.identity, float3.zero)),
                0.5f,
                new Math.FloatRange(-0.5f, 0.5f),
                new Math.FloatRange(-0.4f, 0.4f),
                out var joint,
                out _);
            rig.Joint = manager.CreateEntity(typeof(PhysicsJoint), typeof(PhysicsConstrainedBodyPair), typeof(PhysicsWorldIndex));
            manager.SetComponentData(rig.Joint, joint);
            manager.SetComponentData(rig.Joint, new PhysicsConstrainedBodyPair(rig.Body0, rig.Body1, false));
            return rig;
        }

        static NativeArray<RagdollRefitSnapshot> Snapshots()
        {
            var snapshots = new NativeArray<RagdollRefitSnapshot>(2, Allocator.Temp);
            snapshots[0] = new RagdollRefitSnapshot
            {
                ColliderCenter = new float3(0f, 0.2f, 0f),
                ColliderRadius = 0.12f,
                ColliderHeight = 0.5f,
                MassKg = 35f,
                AnchorInParent = float3.zero
            };
            snapshots[1] = new RagdollRefitSnapshot
            {
                ColliderCenter = new float3(0f, 0.05f, 0f),
                ColliderRadius = 0.12f,
                ColliderHeight = 0.24f,
                MassKg = 10f,
                AnchorInParent = new float3(0f, -0.4f, 0f)
            };
            return snapshots;
        }

        static unsafe CapsuleGeometry ReadCapsule(BlobAssetReference<Collider> shape)
        {
            return ((CapsuleCollider*)shape.GetUnsafePtr())->Geometry;
        }

        static unsafe SphereGeometry ReadSphere(BlobAssetReference<Collider> shape)
        {
            return ((SphereCollider*)shape.GetUnsafePtr())->Geometry;
        }

        static bool HoldsTheChildOnItsAnchor(PhysicsJoint joint)
        {
            var constraints = joint.GetConstraints();
            for (var i = 0; i < constraints.Length; i++)
                if (constraints[i].Type == ConstraintType.Linear && constraints[i].Max <= 0f && math.all(constraints[i].ConstrainedAxes))
                    return true;
            return false;
        }

        static bool LimitsTwistAndCone(PhysicsJoint joint)
        {
            var constraints = joint.GetConstraints();
            var angular = 0;
            for (var i = 0; i < constraints.Length; i++)
                if (constraints[i].Type == ConstraintType.Angular)
                    angular++;
            return angular == 2;
        }

        [Test]
        public void ARagdollJointKeepsTheLimbOnItsAnchorAndItsAngleLimits()
        {
            var joint = RagdollRefit.AttachedRagdollJoint(
                new BodyFrame(new RigidTransform(quaternion.identity, new float3(0f, -0.4f, 0f))),
                new BodyFrame(new RigidTransform(quaternion.identity, float3.zero)),
                0.5f,
                new Math.FloatRange(-0.5f, 0.5f),
                new Math.FloatRange(-0.4f, 0.4f));
            Assert.IsTrue(HoldsTheChildOnItsAnchor(joint), "without a ball and socket the limb hangs from angle limits only and drifts off the body");
            Assert.IsTrue(LimitsTwistAndCone(joint));
            Assert.AreEqual(-0.4f, joint.BodyAFromJoint.Position.y, 1e-6f);
        }

        [Test]
        public void ARefittedRagdollJointStillKeepsTheLimbOnItsAnchor()
        {
            using var rig = CreateRig(0, float3.zero);
            var manager = rig.Manager;
            using var snapshots = Snapshots();
            Assert.AreEqual(RagdollRefitError.None, RagdollRefit.SyncRig(manager, rig.Root, 0, 7, 7, snapshots));
            var joint = manager.GetComponentData<PhysicsJoint>(rig.Joint);
            Assert.IsTrue(HoldsTheChildOnItsAnchor(joint));
            Assert.IsTrue(LimitsTwistAndCone(joint));
        }

        [Test]
        public unsafe void CommittedSnapshotOverwritesColliderMassAndJointAnchor()
        {
            using var rig = CreateRig(0, new float3(1f, 2f, 3f));
            var manager = rig.Manager;
            using var snapshots = Snapshots();
            var error = RagdollRefit.SyncRig(manager, rig.Root, 0, 7, 7, snapshots);
            Assert.AreEqual(RagdollRefitError.None, error);
            var capsule = ReadCapsule(manager.GetComponentData<PhysicsCollider>(rig.Body0).Value);
            Assert.AreEqual(0.07f, capsule.Vertex0.y, 1e-5f);
            Assert.AreEqual(0.33f, capsule.Vertex1.y, 1e-5f);
            Assert.AreEqual(0f, capsule.Vertex0.x, 1e-6f);
            Assert.AreEqual(0.12f, capsule.Radius, 1e-6f);
            var sphere = ReadSphere(manager.GetComponentData<PhysicsCollider>(rig.Body1).Value);
            Assert.AreEqual(0.05f, sphere.Center.y, 1e-6f);
            Assert.AreEqual(0.12f, sphere.Radius, 1e-6f);
            Assert.AreEqual(1f / 35f, manager.GetComponentData<PhysicsMass>(rig.Body0).InverseMass, 1e-6f);
            Assert.AreEqual(1f / 10f, manager.GetComponentData<PhysicsMass>(rig.Body1).InverseMass, 1e-6f);
            var anchor = manager.GetComponentData<PhysicsJoint>(rig.Joint).BodyAFromJoint.Position;
            Assert.AreEqual(-0.4f, anchor.y, 1e-6f);
            Assert.AreEqual(0f, anchor.x, 1e-6f);
            var filter = manager.GetComponentData<PhysicsCollider>(rig.Body0).Value.Value.GetCollisionFilter();
            Assert.IsTrue(filter.Equals(CollisionFilter.Default));
            Assert.AreEqual(float3.zero, manager.GetComponentData<PhysicsVelocity>(rig.Body0).Linear);
            var state = manager.GetComponentData<RagdollRefitState>(rig.Root);
            Assert.AreEqual(7ul, state.AppliedRevision);
            Assert.AreEqual(1, state.CommittedCount);
            Assert.AreEqual(0, state.Diagnostic.Length);
        }

        [Test]
        public void MidSimulationChangeRefusesWithoutTouchingBodies()
        {
            using var rig = CreateRig(0, float3.zero);
            var manager = rig.Manager;
            using var snapshots = Snapshots();
            Assert.AreEqual(RagdollRefitError.None, RagdollRefit.SyncRig(manager, rig.Root, 0, 7, 7, snapshots));
            var before = manager.GetComponentData<PhysicsCollider>(rig.Body0).Value;
            manager.SetComponentData(rig.Body0, new PhysicsVelocity { Linear = new float3(1f, 0f, 0f) });
            var error = RagdollRefit.SyncRig(manager, rig.Root, 1, 9, 7, snapshots);
            Assert.AreEqual(RagdollRefitError.MidSimulationChange, error);
            var after = manager.GetComponentData<PhysicsCollider>(rig.Body0).Value;
            Assert.IsTrue(before.Equals(after));
            Assert.AreEqual(1f, manager.GetComponentData<PhysicsVelocity>(rig.Body0).Linear.x, 1e-6f);
            var state = manager.GetComponentData<RagdollRefitState>(rig.Root);
            Assert.AreEqual(7ul, state.AppliedRevision);
            Assert.AreEqual(1, state.CommittedCount);
            Assert.AreEqual(1, state.RefusedCount);
            Assert.AreEqual(RagdollRefit.MidSimulationMessage, state.Diagnostic.ToString());
        }

        [Test]
        public void InvalidSnapshotRollsBackPauseAndKeepsBodies()
        {
            using var rig = CreateRig(0, new float3(1f, 2f, 3f));
            var manager = rig.Manager;
            var snapshots = Snapshots();
            snapshots[1] = new RagdollRefitSnapshot
            {
                ColliderCenter = new float3(0f, 0.05f, 0f),
                ColliderRadius = 0f,
                ColliderHeight = 0.24f,
                MassKg = 10f,
                AnchorInParent = new float3(0f, -0.4f, 0f)
            };
            var massBefore = manager.GetComponentData<PhysicsMass>(rig.Body1);
            var error = RagdollRefit.SyncRig(manager, rig.Root, 0, 7, 7, snapshots);
            Assert.AreEqual(RagdollRefitError.InvalidSnapshot, error);
            Assert.IsTrue(rig.Baked1.Equals(manager.GetComponentData<PhysicsCollider>(rig.Body1).Value));
            Assert.AreEqual(massBefore.InverseMass, manager.GetComponentData<PhysicsMass>(rig.Body1).InverseMass);
            var velocity = manager.GetComponentData<PhysicsVelocity>(rig.Body1).Linear;
            Assert.AreEqual(1f, velocity.x, 1e-6f);
            Assert.AreEqual(2f, velocity.y, 1e-6f);
            Assert.AreEqual(3f, velocity.z, 1e-6f);
            Assert.IsFalse(manager.HasComponent<RagdollRefitTag>(rig.Body0));
            var state = manager.GetComponentData<RagdollRefitState>(rig.Root);
            Assert.AreEqual(0ul, state.AppliedRevision);
            Assert.AreEqual(0, state.CommittedCount);
            Assert.AreEqual(1, state.RefusedCount);
            Assert.AreEqual(RagdollRefit.InvalidSnapshotMessage, state.Diagnostic.ToString());
            snapshots.Dispose();
        }

        [Test]
        public void ScaledBoneRefusesInsteadOfScalingBones()
        {
            using var rig = CreateRig(0, new float3(1f, 0f, 0f));
            var manager = rig.Manager;
            manager.SetComponentData(rig.Bone1, new LocalToWorld
            {
                Value = new float4x4(new float4(2f, 0f, 0f, 0f), new float4(0f, 2f, 0f, 0f), new float4(0f, 0f, 2f, 0f), new float4(0f, 0f, 0f, 1f))
            });
            using var snapshots = Snapshots();
            var error = RagdollRefit.SyncRig(manager, rig.Root, 0, 7, 7, snapshots);
            Assert.AreEqual(RagdollRefitError.ScaledBone, error);
            Assert.IsTrue(rig.Baked0.Equals(manager.GetComponentData<PhysicsCollider>(rig.Body0).Value));
            Assert.AreEqual(1f, manager.GetComponentData<PhysicsVelocity>(rig.Body0).Linear.x, 1e-6f);
            var state = manager.GetComponentData<RagdollRefitState>(rig.Root);
            Assert.AreEqual(RagdollRefit.ScaledBoneMessage, state.Diagnostic.ToString());
        }

        [Test]
        public unsafe void SecondCommitReplacesTheOwnedBlob()
        {
            using var rig = CreateRig(0, float3.zero);
            var manager = rig.Manager;
            var snapshots = Snapshots();
            Assert.AreEqual(RagdollRefitError.None, RagdollRefit.SyncRig(manager, rig.Root, 0, 7, 7, snapshots));
            var first = manager.GetComponentData<RagdollRefitTag>(rig.Body0).Owned;
            snapshots[0] = new RagdollRefitSnapshot
            {
                ColliderCenter = new float3(0f, 0.25f, 0f),
                ColliderRadius = 0.15f,
                ColliderHeight = 0.6f,
                MassKg = 35f,
                AnchorInParent = float3.zero
            };
            snapshots[1] = new RagdollRefitSnapshot
            {
                ColliderCenter = new float3(0f, 0.05f, 0f),
                ColliderRadius = 0.12f,
                ColliderHeight = 0.24f,
                MassKg = 10f,
                AnchorInParent = new float3(0f, -0.45f, 0f)
            };
            Assert.AreEqual(RagdollRefitError.None, RagdollRefit.SyncRig(manager, rig.Root, 0, 8, 8, snapshots));
            var second = manager.GetComponentData<RagdollRefitTag>(rig.Body0).Owned;
            Assert.IsTrue(second.IsCreated);
            Assert.IsFalse(second.Equals(first));
            var capsule = ReadCapsule(second);
            Assert.AreEqual(0.15f, capsule.Radius, 1e-6f);
            Assert.AreEqual(0.1f, capsule.Vertex0.y, 1e-5f);
            Assert.AreEqual(0.4f, capsule.Vertex1.y, 1e-5f);
            var anchor = manager.GetComponentData<PhysicsJoint>(rig.Joint).BodyAFromJoint.Position;
            Assert.AreEqual(-0.45f, anchor.y, 1e-6f);
            var state = manager.GetComponentData<RagdollRefitState>(rig.Root);
            Assert.AreEqual(8ul, state.AppliedRevision);
            Assert.AreEqual(2, state.CommittedCount);
            snapshots.Dispose();
        }
    }
}
