using SA.Humanoid;
using Unity.Collections;
using Unity.Entities;
using Unity.Mathematics;
using Unity.Physics;
using Unity.Transforms;
using UnityEngine;
using Math = Unity.Physics.Math;

namespace SA.Reactions
{
    [UpdateInGroup(typeof(LateSimulationSystemGroup))]
    public partial struct RagdollSpawnSystem : ISystem
    {
        const float MaxInverseInertia = 80f;

        public void OnUpdate(ref SystemState state)
        {
            using var pending = new NativeList<Entity>(Allocator.Temp);
            foreach (var (ragdoll, entity) in SystemAPI.Query<RefRO<Ragdoll>>().WithEntityAccess())
                if (ragdoll.ValueRO.Spawned == 0)
                    pending.Add(entity);
            foreach (var rig in pending)
                Spawn(ref state, rig);
        }

        static void Spawn(ref SystemState state, Entity rig)
        {
            var manager = state.EntityManager;
            using var specs = manager.GetBuffer<RagdollRoleSpec>(rig).ToNativeArray(Allocator.Temp);
            for (var i = 0; i < specs.Length; i++)
                if (!manager.HasComponent<LocalToWorld>(specs[i].Bone))
                    return;
            using var boneBuffer = manager.GetBuffer<BoneEntity>(rig).ToNativeArray(Allocator.Temp);
            var ragdoll = manager.GetComponentData<Ragdoll>(rig);
            using var ownedBodies = new NativeArray<Entity>(Roles.Count, Allocator.Temp);
            var bodies = ownedBodies;
            using var boneIndices = new NativeArray<int>(specs.Length, Allocator.Temp);
            if (!ValidateSpecs(manager, specs, boneBuffer, boneIndices, out var error))
            {
                Debug.LogError(error);
                ragdoll.Spawned = 2;
                manager.SetComponentData(rig, ragdoll);
                return;
            }
            if (!RagdollPose.Evaluate(manager, rig, out var modelPosition, out var modelRotation))
                return;
            var bodyBuffer = manager.GetBuffer<RagdollBody>(rig);
            bodyBuffer.Length = Roles.Count;
            var origin = manager.GetComponentData<LocalToWorld>(rig);
            var originRotation = math.normalize(origin.Rotation);
            for (var i = 0; i < specs.Length; i++)
            {
                var spec = specs[i];
                var boneIndex = boneIndices[i];
                var collider = spec.Shape.Value.Clone();
                var mass = PhysicsMass.CreateDynamic(collider.Value.MassProperties, spec.Mass);
                var body = manager.CreateEntity(typeof(LocalTransform), typeof(PhysicsCollider), typeof(PhysicsVelocity), typeof(PhysicsMass), typeof(PhysicsDamping), typeof(PhysicsWorldIndex), typeof(RagdollOwner));
                manager.SetComponentData(body, LocalTransform.FromPositionRotation(origin.Position + math.rotate(originRotation, modelPosition[boneIndex]), math.mul(originRotation, modelRotation[boneIndex])));
                manager.SetComponentData(body, new PhysicsCollider { Value = collider });
                manager.AddComponentData(body, new RagdollRefitTag { Owned = collider });
                mass.InverseInertia = math.min(mass.InverseInertia, new float3(MaxInverseInertia));
                manager.SetComponentData(body, mass);
                manager.SetComponentData(body, new PhysicsDamping { Linear = 0.02f, Angular = 0.08f });
                manager.SetComponentData(body, new RagdollOwner { Rig = rig, Role = spec.Role });
                manager.AddComponentData(body, new PoseTrack { MaxLinearSpeed = 3f, MaxAngularSpeed = 20f, Rotation = quaternion.identity });
                bodies[spec.Role] = body;
                bodyBuffer = manager.GetBuffer<RagdollBody>(rig);
                bodyBuffer[spec.Role] = new RagdollBody { Body = body, BoneIndex = boneIndex, ParentRole = spec.ParentRole };
            }
            for (var i = 0; i < specs.Length; i++)
            {
                var spec = specs[i];
                if (spec.ParentRole < 0)
                    continue;
                var parent = bodies[spec.ParentRole];
                var child = bodies[spec.Role];
                var parentTransform = manager.GetComponentData<LocalTransform>(parent);
                var childTransform = manager.GetComponentData<LocalTransform>(child);
                var inverseParent = math.inverse(parentTransform.Rotation);
                var anchorInParent = math.rotate(inverseParent, childTransform.Position - parentTransform.Position);
                var frameInParent = math.mul(inverseParent, math.mul(childTransform.Rotation, spec.JointFrameInChild));
                if (ragdoll.JointMode != 2)
                {
                    var joint = ragdoll.JointMode == 1
                        ? PhysicsJoint.CreateBallAndSocket(anchorInParent, float3.zero)
                        : RagdollRefit.AttachedRagdollJoint(
                            new BodyFrame(new RigidTransform(frameInParent, anchorInParent)),
                            new BodyFrame(new RigidTransform(spec.JointFrameInChild, float3.zero)),
                            spec.ConeAngle, new Math.FloatRange(spec.PlaneRange.x, spec.PlaneRange.y), new Math.FloatRange(spec.TwistRange.x, spec.TwistRange.y));
                    var jointEntity = manager.CreateEntity(typeof(PhysicsJoint), typeof(PhysicsConstrainedBodyPair), typeof(PhysicsWorldIndex), typeof(RagdollOwner));
                    manager.SetComponentData(jointEntity, joint);
                    manager.SetComponentData(jointEntity, new RagdollOwner { Rig = rig, Role = spec.Role });
                    manager.SetComponentData(jointEntity, new PhysicsConstrainedBodyPair(parent, child, false));
                }
                manager.AddComponentData(child, new PoseDrive
                {
                    Parent = parent,
                    ParentJoint = quaternion.identity,
                    ChildJoint = quaternion.identity,
                    Target = quaternion.identity,
                    Frequency = spec.Frequency,
                    DampingRatio = spec.DampingRatio,
                    MaxTorque = spec.MaxTorque,
                    Strength = 0f
                });
                manager.AddComponentData(child, new PoseDriveReport());
            }
            ragdoll.Spawned = 1;
            ragdoll.Mode = RagdollMode.Tracking;
            ragdoll.Strength = ragdoll.MaxStrength;
            ragdoll.StandHeight = manager.GetComponentData<LocalTransform>(bodies[(int)Role.Pelvis]).Position.y;
            manager.SetComponentData(rig, ragdoll);
        }
        static bool ValidateSpecs(EntityManager manager, NativeArray<RagdollRoleSpec> specs, NativeArray<BoneEntity> bones, NativeArray<int> indices, out string error)
        {
            error = "SA: ragdoll has an invalid role, bone, collider or mass. Ragdoll disabled.";
            if (specs.Length != Roles.Count)
                return false;
            uint roles = 0;
            for (var i = 0; i < specs.Length; i++)
            {
                var spec = specs[i];
                if ((uint)spec.Role >= Roles.Count || (roles & (1u << spec.Role)) != 0
                    || (spec.Role == (int)Role.Pelvis ? spec.ParentRole != -1 : (uint)spec.ParentRole >= Roles.Count || spec.ParentRole == spec.Role)
                    || !spec.Shape.IsCreated || !math.isfinite(spec.Mass) || spec.Mass <= 0f || !math.isfinite(1f / spec.Mass))
                    return false;
                roles |= 1u << spec.Role;
                var index = -1;
                for (var b = 0; b < bones.Length; b++)
                    if (bones[b].Value == spec.Bone)
                        index = b;
                if (index < 0)
                    return false;
                indices[i] = index;
                var scale = math.length(manager.GetComponentData<LocalToWorld>(spec.Bone).Value.c0.xyz);
                if (!math.isfinite(scale) || scale < 0.98f || scale > 1.02f)
                {
                    error = $"SA: ragdoll needs a unit-scale rig; bone scale is {scale:F3}. Ragdoll disabled.";
                    return false;
                }
            }
            return true;
        }
    }
}
