using System.Globalization;
using System.Text.RegularExpressions;
using NUnit.Framework;
using Unity.Collections;
using Unity.Entities;
using Unity.Mathematics;
using Unity.Physics;
using Unity.Transforms;
using UnityEngine;
using UnityEngine.TestTools;

namespace SA.Reactions.Tests
{
    public class RagdollScaleTests
    {
        [TestCase(0.5f)]
        [TestCase(2f)]
        [TestCase(1f)]
        public void RecoveryAndWriteBackDoNotMoveAnUnsupportedScaledRig(float scale)
        {
            using var builder = new BlobBuilder(Allocator.Temp);
            ref var skeleton = ref builder.ConstructRoot<RigBlob>();
            var bones = builder.Allocate(ref skeleton.Bones, 1);
            var rest = new float3(0f, 1f, 0f);
            bones[0] = new Bone { Parent = -1, Rest = new BonePose { Position = rest, Rotation = quaternion.identity, Scale = new float3(1f) } };
            using var blob = builder.CreateBlobAssetReference<RigBlob>(Allocator.Persistent);
            using var world = new World("SA.RagdollScale");
            var manager = world.EntityManager;
            var origin = new float3(3f, 2f, 4f);
            var beforeBody = new float3(13f, 9f, 7f);
            var beforeVelocity = new float3(2f, 3f, 4f);
            var beforeTarget = new float3(-7f, -8f, -9f);
            var rig = manager.CreateEntity(typeof(Ragdoll), typeof(RagdollGetUp), typeof(Rig), typeof(LocalTransform), typeof(LocalToWorld), typeof(ExternalPoseControl));
            manager.SetComponentData(rig, new Rig { Value = blob });
            manager.SetComponentData(rig, LocalTransform.FromPositionRotationScale(origin, quaternion.identity, scale));
            manager.SetComponentData(rig, new LocalToWorld { Value = float4x4.TRS(origin, quaternion.identity, new float3(scale)) });
            manager.SetComponentEnabled<ExternalPoseControl>(rig, false);
            var fallen = new Ragdoll { Spawned = 1, Mode = RagdollMode.Limp, Timer = 1f, Strength = 0.25f, MaxStrength = 1f };
            manager.SetComponentData(rig, fallen);
            var bone = manager.CreateEntity(typeof(LocalTransform));
            manager.SetComponentData(bone, LocalTransform.FromPosition(rest));
            var body = manager.CreateEntity(typeof(LocalTransform), typeof(PhysicsVelocity), typeof(PoseTrack));
            manager.SetComponentData(body, LocalTransform.FromPosition(beforeBody));
            manager.SetComponentData(body, new PhysicsVelocity { Linear = beforeVelocity });
            manager.SetComponentData(body, new PoseTrack { Position = beforeTarget, Rotation = quaternion.identity, Gain = 2f });
            manager.AddBuffer<BoneEntity>(rig).Add(new BoneEntity { Value = bone });
            manager.AddBuffer<RagdollBody>(rig).Add(new RagdollBody { Body = body, BoneIndex = 0, ParentRole = -1 });
            manager.AddBuffer<RagdollRoleSpec>(rig).Add(new RagdollRoleSpec { Role = 0, ParentRole = -1, Bone = bone, TrackGain = 1f });
            manager.AddBuffer<RagdollHit>(rig);
            manager.AddBuffer<ClipAsset>(rig);
            manager.AddBuffer<MaskAsset>(rig);
            manager.AddBuffer<ClipState>(rig);

            var unit = scale == 1f;
            LogAssert.Expect(LogType.Warning, new Regex(unit
                ? "cannot play its get-up clip"
                : "cannot control its bodies without a unit-scale rig root"));
            var control = world.GetOrCreateSystem<RagdollControlSystem>();
            control.Update(world.Unmanaged);
            var afterControl = manager.GetComponentData<Ragdoll>(rig);
            var decision = manager.GetComponentData<RagdollGetUp>(rig).Decision;
            Assert.AreEqual(unit ? GetUpDecision.Unsupported : GetUpDecision.NonUnitScale, decision);
            Assert.AreEqual(unit ? RagdollMode.Tracking : RagdollMode.Limp, afterControl.Mode);
            Assert.AreEqual(unit ? 0f : fallen.Timer, afterControl.Timer);
            Assert.AreEqual(unit ? 0.8f : fallen.Strength, afterControl.Strength);
            Assert.AreEqual(origin, manager.GetComponentData<LocalTransform>(rig).Position);
            Assert.AreEqual(scale, manager.GetComponentData<LocalTransform>(rig).Scale);
            Assert.AreEqual(unit ? origin + rest : beforeBody, manager.GetComponentData<LocalTransform>(body).Position);
            Assert.AreEqual(unit ? float3.zero : beforeVelocity, manager.GetComponentData<PhysicsVelocity>(body).Linear);
            Assert.AreEqual(unit ? origin + rest : beforeTarget, manager.GetComponentData<PoseTrack>(body).Position);
            Assert.AreEqual(unit ? 0.8f : 0f, manager.GetComponentData<PoseTrack>(body).Gain);

            manager.SetComponentData(rig, fallen);
            manager.SetComponentData(body, LocalTransform.FromPosition(beforeBody));
            world.GetOrCreateSystem<RagdollWriteBackSystem>().Update(world.Unmanaged);
            var afterWriteBack = manager.GetComponentData<LocalTransform>(bone).Position;
            Assert.AreEqual(unit ? beforeBody - origin : rest, afterWriteBack);
            Assert.AreEqual(unit, manager.IsComponentEnabled<ExternalPoseControl>(rig));
            Assert.AreEqual(fallen.Mode, manager.GetComponentData<Ragdoll>(rig).Mode);
            Debug.Log(string.Format(CultureInfo.InvariantCulture,
                "SA_GETUP_SCALE_RECEIPT| scale={0:R} decision={1} recoveryMode={2} writeBackChanged={3}",
                scale, decision, afterControl.Mode, math.any(afterWriteBack != rest)));
        }

        [TestCase(0.5f, true, true)]
        [TestCase(2f, true, true)]
        [TestCase(0.99f, true, false)]
        [TestCase(1.01f, true, false)]
        [TestCase(2f, false, false)]
        public void ActiveMotorsAndPoseOwnershipRespectTheGetUpScaleTransition(float scale, bool useGetUp, bool suspends)
        {
            using var builder = new BlobBuilder(Allocator.Temp);
            ref var skeleton = ref builder.ConstructRoot<RigBlob>();
            var bones = builder.Allocate(ref skeleton.Bones, 2);
            var rest = new float3(0f, 1f, 0f);
            var childRest = new float3(1f, 0f, 0f);
            bones[0] = new Bone { Parent = -1, Rest = new BonePose { Position = rest, Rotation = quaternion.identity, Scale = new float3(1f) } };
            bones[1] = new Bone { Parent = 0, Rest = new BonePose { Position = childRest, Rotation = quaternion.identity, Scale = new float3(1f) } };
            using var blob = builder.CreateBlobAssetReference<RigBlob>(Allocator.Persistent);
            using var world = new World("SA.RagdollScaleTransition");
            var manager = world.EntityManager;
            var origin = new float3(3f, 2f, 4f);
            var rig = manager.CreateEntity(typeof(Ragdoll), typeof(Rig), typeof(LocalTransform), typeof(LocalToWorld), typeof(ExternalPoseControl));
            if (useGetUp) manager.AddComponentData(rig, new RagdollGetUp());
            manager.SetComponentData(rig, new Rig { Value = blob });
            manager.SetComponentData(rig, new Ragdoll
            {
                Spawned = 1, Mode = RagdollMode.Tracking, Strength = 0.6f, MaxStrength = 1f, LimpImpulse = 0.1f, LimpSeconds = 20f
            });
            manager.SetComponentEnabled<ExternalPoseControl>(rig, false);
            manager.AddBuffer<BoneEntity>(rig);
            manager.AddBuffer<RagdollBody>(rig);
            manager.AddBuffer<RagdollRoleSpec>(rig);
            manager.AddBuffer<RagdollHit>(rig);
            manager.AddBuffer<ClipAsset>(rig);
            manager.AddBuffer<MaskAsset>(rig);
            manager.AddBuffer<ClipState>(rig);

            var root = AddBone(-1, rest, origin + rest);
            var child = AddBone(0, childRest, origin + rest + childRest).Body;
            manager.AddComponentData(child, new PoseDrive { Parent = root.Body, Target = quaternion.identity });
            var control = world.GetOrCreateSystem<RagdollControlSystem>();
            var writeBack = world.GetOrCreateSystem<RagdollWriteBackSystem>();
            SetOrigin(1f, origin);
            control.Update(world.Unmanaged);
            writeBack.Update(world.Unmanaged);
            Assert.IsTrue(manager.IsComponentEnabled<ExternalPoseControl>(rig), "Precondition: physics owns the pose at unit scale.");
            Assert.Greater(manager.GetComponentData<PoseTrack>(child).Gain, 0f);
            Assert.Greater(manager.GetComponentData<PoseDrive>(child).Strength, 0f);
            Assert.Greater(manager.GetComponentData<PoseDrive>(child).MaxTorque, 0f);
            var originalTarget = manager.GetComponentData<PoseTrack>(child).Position;
            var originalBody = manager.GetComponentData<LocalTransform>(child).Position;
            var originalVelocity = manager.GetComponentData<PhysicsVelocity>(child).Linear;
            var originalHitCapacity = manager.GetBuffer<RagdollHit>(rig, true).Capacity;
            var contact = new RagdollHit { Role = 1, Impulse = new float3(4f, 0f, 0f), Point = originalBody };

            if (suspends)
            {
                manager.AddComponentData(child, new TorqueDrive { Stiffness = 5f, Damping = 2f, MaxTorque = 11f });
                manager.GetBuffer<RagdollHit>(rig).Add(contact);
                LogAssert.Expect(LogType.Warning, new Regex("cannot control its bodies without a unit-scale rig root"));
            }
            SetOrigin(scale, origin + new float3(20f, 0f, 0f));
            control.Update(world.Unmanaged);
            var observedTrack = manager.GetComponentData<PoseTrack>(child);
            var observedDrive = manager.GetComponentData<PoseDrive>(child);
            Assert.AreEqual(suspends ? 0f : 0.6f, observedTrack.Gain);
            Assert.AreEqual(suspends ? 0f : 0.6f, observedDrive.Strength);
            Assert.AreEqual(suspends, observedDrive.MaxTorque == 0f);
            Assert.AreEqual(suspends, math.all(observedTrack.Position == originalTarget));
            Assert.AreEqual(0, manager.GetBuffer<RagdollHit>(rig, true).Length);
            Assert.AreEqual(RagdollMode.Tracking, manager.GetComponentData<Ragdoll>(rig).Mode);
            Assert.AreEqual(originalBody, manager.GetComponentData<LocalTransform>(child).Position);
            Assert.AreEqual(originalVelocity, manager.GetComponentData<PhysicsVelocity>(child).Linear);

            if (suspends)
            {
                var motors = manager.GetComponentData<TorqueDrive>(child);
                Assert.AreEqual(0f, motors.Stiffness);
                Assert.AreEqual(0f, motors.Damping);
                Assert.AreEqual(0f, motors.MaxTorque);
                manager.SetComponentData(child, new TorqueDrive { Stiffness = 5f, Damping = 2f, MaxTorque = 11f });
                manager.AddComponentData(rig, new BalanceControl { Enabled = 1, Ready = 1 });
                manager.CreateSingleton(new PhysicsWorldSingleton());
                world.GetOrCreateSystemManaged<BalanceControlSystem>().Update();
                Assert.AreEqual((byte)0, manager.GetComponentData<BalanceControl>(rig).Ready, "Balance cannot reactivate the motors during suspension.");
                Assert.AreEqual(0f, manager.GetComponentData<TorqueDrive>(child).MaxTorque);
                manager.RemoveComponent<BalanceControl>(rig);
            }

            writeBack.Update(world.Unmanaged);
            Assert.AreEqual(!suspends, manager.IsComponentEnabled<ExternalPoseControl>(rig));
            if (suspends)
            {
                Assert.AreEqual(rest, manager.GetComponentData<LocalTransform>(root.Bone).Position);
                for (var tick = 0; tick < 8; tick++)
                {
                    var pending = manager.GetBuffer<RagdollHit>(rig);
                    for (var i = 0; i < 64; i++) pending.Add(contact);
                    Assert.Greater(pending.Capacity, 32, "The producer forced a real spill before the paused tick.");
                    control.Update(world.Unmanaged);
                    writeBack.Update(world.Unmanaged);
                    var remaining = manager.GetBuffer<RagdollHit>(rig, true);
                    Assert.AreEqual(0, remaining.Length, "Paused ticks discard new contacts rather than building a backlog.");
                    Assert.AreEqual(originalHitCapacity, remaining.Capacity, "Large paused bursts release their extra capacity.");
                    Assert.AreEqual(originalVelocity, manager.GetComponentData<PhysicsVelocity>(child).Linear);
                    Assert.AreEqual(RagdollMode.Tracking, manager.GetComponentData<Ragdoll>(rig).Mode);
                }
                var betweenTicks = manager.GetBuffer<RagdollHit>(rig);
                for (var i = 0; i < 8; i++) betweenTicks.Add(contact);
                Assert.Greater(betweenTicks.Capacity, originalHitCapacity);
            }

            SetOrigin(1f, origin);
            control.Update(world.Unmanaged);
            writeBack.Update(world.Unmanaged);
            var resumedHits = manager.GetBuffer<RagdollHit>(rig, true);
            Assert.AreEqual(0, resumedHits.Length);
            Assert.AreEqual(originalHitCapacity, resumedHits.Capacity, "The first resumed tick drops and trims between-tick contacts.");
            Assert.IsTrue(manager.IsComponentEnabled<ExternalPoseControl>(rig));
            Assert.AreEqual(0.6f, manager.GetComponentData<PoseTrack>(child).Gain);
            Assert.AreEqual(0.6f, manager.GetComponentData<PoseDrive>(child).Strength);
            Assert.Greater(manager.GetComponentData<PoseDrive>(child).MaxTorque, 0f);
            Assert.AreEqual(originalVelocity, manager.GetComponentData<PhysicsVelocity>(child).Linear, "A paused contact cannot replay as a fresh impulse.");
            Assert.AreEqual(RagdollMode.Tracking, manager.GetComponentData<Ragdoll>(rig).Mode);
            Debug.Log(string.Format(CultureInfo.InvariantCulture,
                "SA_GETUP_SCALE_TRANSITION| scale={0:R} getUp={1} suspended={2} ownershipRestored=true pendingImpacts=0 resumedCapacity={3}",
                scale, useGetUp, suspends, resumedHits.Capacity));

            void SetOrigin(float currentScale, float3 position)
            {
                manager.SetComponentData(rig, LocalTransform.FromPositionRotationScale(position, quaternion.identity, currentScale));
                manager.SetComponentData(rig, new LocalToWorld { Value = float4x4.TRS(position, quaternion.identity, new float3(currentScale)) });
            }

            (Entity Bone, Entity Body) AddBone(int parent, float3 local, float3 bodyPosition)
            {
                var bone = manager.CreateEntity(typeof(LocalTransform));
                manager.SetComponentData(bone, LocalTransform.FromPosition(local));
                var body = manager.CreateEntity(typeof(LocalTransform), typeof(PhysicsVelocity), typeof(PhysicsMass), typeof(PoseTrack));
                manager.SetComponentData(body, LocalTransform.FromPosition(bodyPosition));
                manager.SetComponentData(body, new PhysicsMass { Transform = RigidTransform.identity, InverseMass = 1f, InverseInertia = new float3(1f) });
                var entries = manager.GetBuffer<BoneEntity>(rig);
                var index = entries.Length;
                entries.Add(new BoneEntity { Value = bone });
                manager.GetBuffer<RagdollBody>(rig).Add(new RagdollBody { Body = body, BoneIndex = index, ParentRole = parent });
                manager.GetBuffer<RagdollRoleSpec>(rig).Add(new RagdollRoleSpec { Role = index, ParentRole = parent, Bone = bone, TrackGain = 1f, MaxTorque = 9f });
                return (bone, body);
            }
        }
    }
}
