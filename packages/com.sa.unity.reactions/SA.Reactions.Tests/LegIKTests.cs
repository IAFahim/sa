using NUnit.Framework;
using SA.Motion.Legs;
using SA.Motion.Unity;
using Unity.Collections;
using Unity.Core;
using Unity.Entities;
using Unity.Mathematics;
using Unity.Physics;
using Unity.Transforms;
using UnityEngine.TestTools;

namespace SA.Reactions.Tests
{
    public class LegIKTests
    {
        World world;
        EntityManager manager;
        PhysicsWorld physics;
        BlobAssetReference<Unity.Physics.Collider> collider;
        Entity floor;
        Entity step;
        BlobAssetReference<Unity.Physics.Collider> stepCollider;
        Entity rig;
        Entity upper;
        Entity lower;
        Entity foot;
        int frame;

        static readonly float3 UpperRest = new float3(0, 2, 0);
        static readonly float3 LowerRest = new float3(0, -0.9f, 0.1f);
        static readonly float3 FootRest = new float3(0, -0.95f, -0.1f);

        Entity Node(Entity parent, float3 position)
        {
            var entity = manager.CreateEntity(typeof(LocalTransform));
            manager.SetComponentData(entity, LocalTransform.FromPosition(position));
            if (parent != Entity.Null)
                manager.AddComponentData(entity, new Parent { Value = parent });
            return entity;
        }

        float4x4 Matrix(Entity node)
        {
            var matrix = float4x4.identity;
            while (node != Entity.Null)
            {
                matrix = math.mul(manager.GetComponentData<LocalTransform>(node).ToMatrix(), matrix);
                node = manager.HasComponent<Parent>(node) ? manager.GetComponentData<Parent>(node).Value : Entity.Null;
            }
            return matrix;
        }

        [SetUp]
        public void SetUp()
        {
            world = new World("SA.LegIK");
            manager = world.EntityManager;
            collider = BoxCollider.Create(new BoxGeometry { Center = new float3(0, -0.5f, 0), Size = new float3(10, 1, 10), Orientation = quaternion.identity, BevelRadius = 0 }, CollisionFilter.Default, Material.Default);
            stepCollider = BoxCollider.Create(new BoxGeometry { Center = new float3(0, 0.05f, 0), Size = new float3(2, 0.1f, 10), Orientation = quaternion.identity, BevelRadius = 0 }, CollisionFilter.Default, Material.Default);
            physics = new PhysicsWorld(2, 0, 0);
            floor = Node(Entity.Null, float3.zero);
            step = Node(Entity.Null, new float3(4, 0, 5.08f));
            var bodies = physics.Bodies;
            bodies[0] = new RigidBody { Collider = collider, Entity = floor, WorldFromBody = RigidTransform.identity, Scale = 1f };
            bodies[1] = new RigidBody { Collider = stepCollider, Entity = step, WorldFromBody = new RigidTransform(quaternion.identity, new float3(4, 0, 5.08f)), Scale = 1f };
            physics.CollisionWorld.BuildBroadphase(ref physics, 1f / 60f, new float3(0, -9.81f, 0));
            manager.CreateSingleton(new PhysicsWorldSingleton { PhysicsWorld = physics });
            rig = Node(Entity.Null, float3.zero);
            manager.AddComponent<CpuEngine>(rig);
            upper = Node(rig, UpperRest);
            lower = Node(upper, LowerRest);
            foot = Node(lower, FootRest);
            var bones = manager.AddBuffer<BoneEntity>(rig);
            bones.Add(new BoneEntity { Value = upper });
            bones.Add(new BoneEntity { Value = lower });
            bones.Add(new BoneEntity { Value = foot });
            manager.AddComponentData(rig, new LegIK { Params = LegParams.Standard, Weight = 1f, BodyScale = 1f, GroundMask = uint.MaxValue });
            manager.AddBuffer<LegIKFoot>(rig).Add(new LegIKFoot
            {
                Upper = upper,
                Lower = lower,
                Foot = foot,
                Shape = new FootShape { Heel = Conversions.ToMotion(new float3(0, -0.15f, -0.05f)), Ball = Conversions.ToMotion(new float3(0, -0.15f, 0.12f)) }
            });
            frame = 0;
        }

        [TearDown]
        public void TearDown()
        {
            manager.CompleteAllTrackedJobs();
            world.Dispose();
            physics.Dispose();
            collider.Dispose();
            stepCollider.Dispose();
        }

        void Animate(float3 rigPosition, float lift)
        {
            manager.SetComponentData(rig, LocalTransform.FromPosition(rigPosition));
            SolvePose(lift);
        }

        void SolvePose(float lift)
        {
            manager.SetComponentData(upper, LocalTransform.FromPosition(UpperRest + new float3(0, lift, 0)));
            manager.SetComponentData(lower, LocalTransform.FromPosition(LowerRest));
            manager.SetComponentData(foot, LocalTransform.FromPosition(FootRest));
            frame++;
            world.SetTime(new TimeData(frame / 60.0, 1f / 60f));
            world.GetOrCreateSystem<LegIKSystem>().Update(world.Unmanaged);
            manager.CompleteAllTrackedJobs();
        }

        LegIKFoot Leg
        {
            get => manager.GetBuffer<LegIKFoot>(rig)[0];
            set
            {
                var feet = manager.GetBuffer<LegIKFoot>(rig);
                feet[0] = value;
            }
        }

        [Test]
        public void ContactWatcherReportsAPlantedFootOnce()
        {
            manager.SetName(rig, "watcher rig");
            var feet = manager.GetBuffer<LegIKFoot>(rig);
            var leg = feet[0];
            leg.State.Planted = 1;
            feet[0] = leg;
            var watch = world.GetOrCreateSystem<LegIKWatchSystem>();
            LogAssert.Expect(UnityEngine.LogType.Log, "SA Leg IK on 'watcher rig': feet are planted. Green crosses in the Scene view mark each planted foot (Tools > SA > Show Leg IK Contacts turns them off).");
            watch.Update(world.Unmanaged);
            watch.Update(world.Unmanaged);
            for (var i = 0; i < 64; i++)
            {
                var transient = manager.CreateEntity(typeof(LegIK), typeof(LegIKFoot), typeof(LocalToWorld));
                watch.Update(world.Unmanaged);
                Assert.AreEqual(2, world.Unmanaged.GetUnsafeSystemRef<LegIKWatchSystem>(watch).WatchCount);
                manager.DestroyEntity(transient);
            }
            watch.Update(world.Unmanaged);
            Assert.AreEqual(1, world.Unmanaged.GetUnsafeSystemRef<LegIKWatchSystem>(watch).WatchCount);
            manager.AddComponent<Disabled>(rig);
            watch.Update(world.Unmanaged);
            Assert.AreEqual(0, world.Unmanaged.GetUnsafeSystemRef<LegIKWatchSystem>(watch).WatchCount);
            manager.RemoveComponent<Disabled>(rig);
            manager.SetComponentData(rig, new LegIK { Weight = 0f });
            leg.State.Planted = 0;
            feet = manager.GetBuffer<LegIKFoot>(rig);
            feet[0] = leg;
            world.SetTime(new TimeData(1, 1f));
            watch.Update(world.Unmanaged);
            var warning = "SA Leg IK on 'watcher rig': " + LegIKAdvice.Message(LegIKCause.WeightZero);
            LogAssert.Expect(UnityEngine.LogType.Warning, warning);
            for (var tick = 1; tick <= 12; tick++)
            {
                world.SetTime(new TimeData(1 + tick * 0.25, 0.25f));
                watch.Update(world.Unmanaged);
            }
            watch.Update(world.Unmanaged);
            LogAssert.NoUnexpectedReceived();
        }

        void Present(double seconds, int expected)
        {
            world.SetTime(new TimeData(seconds, 0.25f));
            var watch = world.GetOrCreateSystem<LegIKWatchSystem>();
            watch.Update(world.Unmanaged);
            Assert.AreEqual(expected, world.Unmanaged.GetUnsafeSystemRef<LegIKWatchSystem>(watch).WatchCount);
        }

        void ExpectDiagnostic(double start, LegIKCause cause)
        {
            Present(start, 1);
            for (var i = 1; i < 12; i++)
                Present(start + i * 0.25, 1);
            LogAssert.Expect(UnityEngine.LogType.Warning, "SA Leg IK on 'local rig': " + LegIKAdvice.Message(cause));
            Present(start + 3, 1);
            Present(start + 3.25, 1);
            LogAssert.NoUnexpectedReceived();
        }

        [Test]
        public void LocalTransformsDiagnoseOnlyLiveLegsAndRestartAfterFootLoss()
        {
            manager.SetName(rig, "local rig");
            var valid = Leg;
            var stale = valid;
            stale.Foot = Node(lower, FootRest);
            manager.DestroyEntity(stale.Foot);
            stale.State.Planted = 1;
            var feet = manager.GetBuffer<LegIKFoot>(rig);
            feet.Add(stale);
            feet.Add(default);
            ExpectDiagnostic(0, LegIKCause.NoGround);
            manager.DestroyEntity(foot);
            Present(3.5, 0);
            foot = Node(lower, FootRest);
            valid.Foot = foot;
            Leg = valid;
            ExpectDiagnostic(3.75, LegIKCause.NoGround);
        }

        [Test]
        public void WorldScaleAndLocalHierarchyGiveTheSameReachDiagnostic()
        {
            manager.SetName(rig, "local rig");
            manager.SetComponentData(lower, LocalTransform.FromScale(3f));
            ExpectDiagnostic(0, LegIKCause.BadFootShape);
            manager.AddComponent<Disabled>(rig);
            Present(3.5, 0);
            manager.RemoveComponent<Disabled>(rig);
            manager.SetComponentData(lower, LocalTransform.FromPosition(LowerRest));
            manager.AddComponentData(foot, new LocalToWorld { Value = float4x4.Scale(3f) });
            ExpectDiagnostic(3.75, LegIKCause.BadFootShape);
        }

        [Test]
        public void SolverRechecksTheRootAndReplacementFootAfterStructuralChanges()
        {
            manager.AddComponent<Disabled>(step);
            for (var i = 0; i < 8; i++)
                Animate(float3.zero, 0f);
            Assert.AreEqual(floor, Leg.Support);
            manager.RemoveComponent<LocalTransform>(rig);
            SolvePose(0f);
            Assert.AreEqual(Entity.Null, Leg.Support);
            Assert.AreEqual(0, Leg.State.Planted);
            manager.AddComponentData(rig, new LocalToWorld { Value = float4x4.identity });
            for (var i = 0; i < 8; i++)
                SolvePose(0f);
            Assert.AreEqual(floor, Leg.Support);
            manager.DestroyEntity(foot);
            foot = Node(lower, FootRest);
            SolvePose(0f);
            Assert.AreEqual(Entity.Null, Leg.Support);
            var replacement = Leg;
            replacement.Foot = foot;
            Leg = replacement;
            manager.AddComponentData(rig, LocalTransform.FromPosition(float3.zero));
            for (var i = 0; i < 8; i++)
                Animate(float3.zero, 0f);
            Assert.AreEqual(floor, Leg.Support);
        }

        [Test]
        public void DisabledLimbsReleaseThePinAndResumeFromAnimation()
        {
            for (var i = 0; i < 8; i++)
                Animate(float3.zero, 0f);
            Assert.AreEqual(1, Leg.State.Planted);
            Assert.AreEqual(floor, Leg.Support);
            manager.SetName(rig, "moving rig");
            foreach (var bone in new[] { upper, lower, foot })
            {
                LogAssert.Expect(UnityEngine.LogType.Log, "SA Leg IK on 'moving rig': feet are planted. Green crosses in the Scene view mark each planted foot (Tools > SA > Show Leg IK Contacts turns them off).");
                Present(frame / 60.0, 1);
                manager.AddComponent<Disabled>(bone);
                Present(frame / 60.0, 0);
                Animate(float3.zero, 0f);
                Assert.AreEqual(0, Leg.State.Planted);
                Assert.AreEqual(Entity.Null, Leg.Support);
                Assert.AreEqual(float3.zero, Leg.SupportAnchor);
                Assert.AreEqual(quaternion.identity, manager.GetComponentData<LocalTransform>(upper).Rotation);
                manager.RemoveComponent<Disabled>(bone);
                for (var i = 0; i < 8; i++)
                    Animate(float3.zero, 0f);
                Assert.AreEqual(1, Leg.State.Planted);
                Assert.AreEqual(floor, Leg.Support);
            }
        }

        [Test]
        public void WatcherRetiresBrokenLinksAndTheLastCharacter()
        {
            Present(0, 1);
            var leg = Leg;
            var broken = leg;
            broken.State.Planted = 1;
            broken.Lower = Entity.Null;
            Leg = broken;
            Present(0.1, 0);
            broken.Lower = upper;
            Leg = broken;
            Present(0.2, 0);
            Leg = leg;
            Present(0.3, 1);
            manager.RemoveComponent<LocalTransform>(foot);
            Present(0.4, 0);
            manager.AddComponentData(foot, LocalTransform.FromPosition(FootRest));
            Present(0.5, 1);
            manager.RemoveComponent<LocalTransform>(rig);
            Present(0.6, 0);
            manager.AddComponentData(rig, LocalTransform.FromPosition(float3.zero));
            Present(0.7, 1);
            manager.SetComponentEnabled<LegIK>(rig, false);
            Present(0.8, 0);
            manager.SetComponentEnabled<LegIK>(rig, true);
            Present(0.9, 1);
            manager.DestroyEntity(rig);
            Present(1, 0);
            LogAssert.NoUnexpectedReceived();
        }

        void AnimateAndCapture(float3 rigPosition)
        {
            var history = manager.GetBuffer<BoneTransition>(rig);
            var rest = new[] { UpperRest, LowerRest, FootRest };
            for (var b = 0; b < history.Length; b++)
            {
                var item = history[b];
                Inertial.Observe(ref item, new BonePose { Position = rest[b], Rotation = quaternion.identity, Scale = 1f }, 1f / 60f);
                history[b] = item;
            }
            Animate(rigPosition, 0f);
        }

        [Test]
        public void TheInertialHistoryKeepsTheAnimatedPoseSoASwitchDoesNotApplyTheCorrectionTwice()
        {
            var history = manager.AddBuffer<BoneTransition>(rig);
            for (var b = 0; b < 3; b++)
                history.Add(default);
            for (var i = 0; i < 8; i++)
                AnimateAndCapture(float3.zero);
            for (var i = 1; i <= 8; i++)
                AnimateAndCapture(new float3(0.015f * i, 0, 0));
            Assert.AreEqual(1, Leg.State.Planted);
            Assert.Greater(math.angle(quaternion.identity, manager.GetComponentData<LocalTransform>(upper).Rotation), 0.01f, "the solver turned the thigh");
            var thigh = manager.GetBuffer<BoneTransition>(rig)[0].History;
            Assert.AreEqual(0f, math.angle(quaternion.identity, Conversions.ToUnity(thigh.Current.Rotation)), 1e-4f, "the inertial history holds the animated thigh, not the solved one");
            Assert.AreEqual(0f, math.angle(quaternion.identity, Conversions.ToUnity(thigh.Previous.Rotation)), 1e-4f);
        }

        [Test]
        public void PlantedFootStaysInTheWorldWhileTheBodyDriftsAndFollowsItsSupport()
        {
            for (var i = 0; i < 8; i++)
                Animate(float3.zero, 0f);
            for (var i = 1; i <= 8; i++)
            {
                Animate(new float3(0.015f * i, 0, 0), 0f);
                Assert.AreEqual(1, Leg.State.Planted);
                Assert.Less(math.distance(new float3(0, 0.15f, 0), Matrix(foot).c3.xyz), 0.002f);
            }
            manager.SetComponentData(floor, LocalTransform.FromPosition(new float3(0.04f, 0, 0)));
            Animate(new float3(0.12f, 0, 0), 0f);
            Assert.AreEqual(0.04f, Matrix(foot).c3.x, 0.002f);
        }

        [Test]
        public void ADraggedPinStaysDraggedInsteadOfSnappingBackToWhereItPlanted()
        {
            var ik = manager.GetComponentData<LegIK>(rig);
            ik.Params = LegParams.Gentle;
            manager.SetComponentData(rig, ik);
            for (var i = 0; i < 8; i++)
                Animate(float3.zero, 0f);
            for (var i = 1; i <= 20; i++)
            {
                Animate(new float3(0.02f * i, 0, 0), 0f);
                Assert.AreEqual(1, Leg.State.Planted, "frame " + i);
            }
            Assert.That(0.4f - Matrix(foot).c3.x, Is.InRange(0f, LegParams.Gentle.PinRadius * 1.5f));
        }

        [Test]
        public void ATiltedFootWithItsBallOverAStepRestsOnTheStepNotTheFloorUnderItsHeel()
        {
            for (var i = 0; i < 8; i++)
                Animate(new float3(4, 0, 0), 0f);
            Assert.AreEqual(1, Leg.State.Planted);
            Assert.AreEqual(0.1f, Conversions.ToUnity(Leg.State.Anchor).y, 0.005f);
        }

        [Test]
        public void ReleaseNeverTeleportsAndThenFollowsTheAnimation()
        {
            for (var i = 0; i < 8; i++)
                Animate(float3.zero, 0f);
            var planted = Matrix(foot).c3.xyz;
            Animate(float3.zero, 0.2f);
            Assert.AreEqual(0, Leg.State.Planted);
            var released = Matrix(foot).c3.xyz;
            Assert.That(released.y, Is.InRange(planted.y - 0.002f, 0.35f + 0.002f));
            for (var i = 0; i < 30; i++)
                Animate(float3.zero, 0.2f);
            Assert.Less(math.distance(new float3(0, 0.35f, 0), Matrix(foot).c3.xyz), 0.01f);
        }

        [Test]
        public void ClipsWithoutFootIKFadeTheSolverOut()
        {
            var clips = manager.AddBuffer<ClipAsset>(rig);
            clips.Add(new ClipAsset { FootIK = 0f });
            var unticked = Names.ClipAt(clips.AsNativeArray().AsReadOnlySpan(), 0);
            manager.AddBuffer<ClipState>(rig).Add(new ClipState { Clip = unticked, Weight = 1f, Fade = 1f });
            for (var i = 0; i < 8; i++)
                Animate(float3.zero, 0f);
            for (var i = 1; i <= 60; i++)
                Animate(new float3(0.005f * i, 0, 0), 0f);
            Assert.Less(manager.GetComponentData<LegIK>(rig).State.Weight.Value, 0.01f);
            Assert.Less(math.distance(new float3(0.3f, 0.15f, 0), Matrix(foot).c3.xyz), 0.01f, "with the clip's Foot IK unticked the foot follows the animation");
        }

        [Test]
        public void DisablingOrSpawningTheRagdollLeavesTheAnimatedPose()
        {
            for (var i = 0; i < 8; i++)
                Animate(float3.zero, 0f);
            manager.SetComponentEnabled<LegIK>(rig, false);
            Animate(new float3(0.1f, 0, 0), 0f);
            Assert.AreEqual(quaternion.identity, manager.GetComponentData<LocalTransform>(upper).Rotation);
            manager.SetComponentEnabled<LegIK>(rig, true);
            manager.AddComponentData(rig, new Ragdoll { Spawned = 1 });
            Animate(new float3(0.2f, 0, 0), 0f);
            Assert.AreEqual(0, Leg.State.Planted);
            Assert.AreEqual(quaternion.identity, manager.GetComponentData<LocalTransform>(upper).Rotation);
        }

        [Test]
        public void GetUpModeDoesNotBlockLegIK()
        {
            manager.AddComponentData(rig, new Ragdoll { Spawned = 1, Mode = RagdollMode.GetUp, BlendLeft = 0f });
            for (var i = 0; i < 8; i++)
                Animate(float3.zero, 0f);
            Animate(new float3(0.08f, 0, 0), 0f);
            Assert.AreEqual(1, Leg.State.Planted);
            Assert.Greater(math.angle(quaternion.identity, manager.GetComponentData<LocalTransform>(upper).Rotation), 0.01f);
        }
    }
}

namespace SA.Reactions.Tests
{
    using System.Collections.Generic;
    using SA.Humanoid;
    using SA.Reactions.Editor;
    using UnityEditor.SceneManagement;
    using UnityEngine;
    using UnityEngine.SceneManagement;

    public class LegIKRigBoundaryTests
    {
        Scene preview;

        [SetUp]
        public void SetUp() => preview = EditorSceneManager.NewPreviewScene();

        [TearDown]
        public void TearDown() => EditorSceneManager.ClosePreviewScene(preview);

        Transform Add(string name, Transform parent = null)
        {
            var node = new GameObject(name);
            SceneManager.MoveGameObjectToScene(node, preview);
            node.transform.SetParent(parent, false);
            return node.transform;
        }

        Transform Rig(string name, Transform parent = null) =>
            Add(name, parent).gameObject.AddComponent<RigAuthoring>().transform;

        Transform[] Skeleton(Transform parent)
        {
            var names = new[]
            {
                "Hips", "Chest", "Head", "LeftArm", "RightArm", "LeftForeArm", "RightForeArm", "LeftHand", "RightHand",
                "LeftUpLeg", "RightUpLeg", "LeftLeg", "RightLeg", "LeftFoot", "RightFoot"
            };
            var bones = new Transform[Roles.Count];
            for (var i = 0; i < bones.Length; i++)
                bones[i] = Add(names[i], i == 0 ? parent : bones[(int)Roles.Parent((Role)i)]);
            return bones;
        }

        [TestCase(false)]
        [TestCase(true)]
        public void AnimatorStaysWithItsRigRegardlessOfSiblingOrder(bool nestedFirst)
        {
            var root = Rig("Actor");
            var other = Rig("Other", root);
            var foreign = other.gameObject.AddComponent<Animator>();
            Assert.IsNull(LegIKAuthoring.RigAnimator(root));
            Assert.AreSame(foreign, LegIKAuthoring.RigAnimator(other));
            var own = Add("Model", root).gameObject.AddComponent<Animator>();
            if (!nestedFirst)
                own.transform.SetAsFirstSibling();
            Assert.AreSame(own, LegIKAuthoring.RigAnimator(root));
            own.gameObject.SetActive(false);
            Assert.IsNull(LegIKAuthoring.RigAnimator(root));
            own.gameObject.SetActive(true);
            var direct = root.gameObject.AddComponent<Animator>();
            Assert.AreSame(direct, LegIKAuthoring.RigAnimator(root));
        }

        [Test]
        public void NamedLegsDoNotComeFromTheNestedSkeleton()
        {
            var root = Rig("Actor");
            var other = Rig("Other", root);
            var foreign = Skeleton(other);
            var errors = new List<string>();
            RagdollGeometry.ResolveLegs(root, null, errors);
            Assert.IsNotEmpty(errors);
            errors.Clear();
            CollectionAssert.AreEqual(foreign, RagdollGeometry.Resolve(root, null, foreign, errors));
            Assert.IsEmpty(errors);
            var own = Skeleton(Add("Deep", Add("Body", root)));
            CollectionAssert.AreEqual(own, RagdollGeometry.ResolveLegs(root, null, errors));
            Assert.IsEmpty(errors);
        }

        [Test]
        public void HeelAndBallIgnoreANestedToeAndKeepAnExplicitOverride()
        {
            var root = Rig("Actor");
            var foot = Add("Foot", root);
            var foreign = Rig("Toe prop", foot);
            Assert.IsFalse(LegIKAuthoring.Owns(root, foreign));
            Assert.IsNull(FootShapes.Toe(null, null, true));
            Assert.IsNull(FootShapes.Toe(null, foot, true));
            var toe = Add("Toe", foot);
            Assert.AreSame(toe, FootShapes.Toe(null, foot, true));
            var manual = new FootShapeOverride { Override = true, Heel = Vector3.back, Ball = Vector3.forward };
            var resolved = FootShapes.Resolve(root, null, foot, true, manual, 1f);
            Assert.AreEqual(-1f, resolved.Heel.Z);
            Assert.AreEqual(1f, resolved.Ball.Z);
        }
    }

    public class LegIKSliderTests
    {
        [Test]
        public void OnlyEditedSlidersWriteConvertedValues()
        {
            var preview = EditorSceneManager.NewPreviewScene();
            try
            {
                var actor = new GameObject("Actor");
                SceneManager.MoveGameObjectToScene(actor, preview);
                var ik = actor.AddComponent<LegIKAuthoring>();
                ik.Customize = true;
                ik.Custom.RollBand = 0.11f;
                ik.Custom.MaxSlopeAlign = 0.81f;
                ik.Custom.MaxWalkableSlope = 1.45f;
                ik.Custom.MaxStretch = 0.6f;
                using var inspector = new UnityEditor.SerializedObject(ik);
                for (var i = 0; i < LegParamsSpec.Count; i++)
                {
                    var field = (LegParam)i;
                    var bounds = LegParamsSpec.Bounds(field);
                    var factor = bounds.Unit == SA.Motion.Tuning.ParamUnit.Radians ? Mathf.Rad2Deg : 1f;
                    var property = inspector.FindProperty(nameof(LegIKAuthoring.Custom)).FindPropertyRelative(LegParamsSpec.Text(field).Name);
                    var before = property.floatValue;
                    var display = Mathf.Clamp(before * factor, bounds.Minimum * factor, bounds.Maximum * factor);
                    LegIKAuthoringEditor.ApplySlider(property, display, factor, false);
                    Assert.AreEqual(math.asint(before), math.asint(property.floatValue));
                    Assert.IsFalse(inspector.hasModifiedProperties);
                    var edited = (bounds.Minimum + 0.333f * (bounds.Maximum - bounds.Minimum)) * factor;
                    LegIKAuthoringEditor.ApplySlider(property, edited, factor, true);
                    Assert.IsTrue(inspector.ApplyModifiedPropertiesWithoutUndo());
                    Assert.AreEqual(math.asint(edited / factor), math.asint(LegParamsSpec.Get(ik.Custom, field)));
                }
            }
            finally
            {
                EditorSceneManager.ClosePreviewScene(preview);
            }
        }
    }
}
