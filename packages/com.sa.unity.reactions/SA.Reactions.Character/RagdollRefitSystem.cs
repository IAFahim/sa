using Unity.Burst;
using Unity.Collections;
using Unity.Entities;
using Unity.Mathematics;
using Unity.Physics;
using Unity.Physics.Systems;
using Unity.Transforms;
using SA.Shape.Unity;

namespace SA.Reactions
{
    [UpdateInGroup(typeof(FixedStepSimulationSystemGroup))]
    [UpdateBefore(typeof(PhysicsSystemGroup))]
    public partial struct RagdollRefitSystem : ISystem
    {
        public void OnUpdate(ref SystemState state)
        {
            var manager = state.EntityManager;
            using var rigs = new NativeList<Entity>(Allocator.Temp);
            foreach (var (ragdoll, entity) in SystemAPI.Query<RefRO<Ragdoll>>().WithEntityAccess())
            {
                if (ragdoll.ValueRO.Spawned != 1)
                    continue;
                if (!manager.HasComponent<ShapePhysical>(entity) || !manager.HasComponent<ShapeState>(entity))
                    continue;
                if (!manager.HasBuffer<ShapePhysicalBody>(entity) || !manager.HasBuffer<ShapePhysicalJoint>(entity))
                    continue;
                if (!manager.HasBuffer<RagdollBody>(entity) || !manager.HasBuffer<RagdollRoleSpec>(entity))
                    continue;
                rigs.Add(entity);
            }
            foreach (var rig in rigs)
                SyncOne(manager, rig);
        }

        static void SyncOne(EntityManager manager, Entity rig)
        {
            var physical = manager.GetComponentData<ShapePhysical>(rig);
            var shapeState = manager.GetComponentData<ShapeState>(rig);
            var applied = manager.HasComponent<RagdollRefitState>(rig) ? manager.GetComponentData<RagdollRefitState>(rig).AppliedRevision : 0ul;
            if (applied == physical.AppliedRevision || (physical.LivePhysical != 0 && shapeState.Revision != physical.AppliedRevision))
            {
                using var settled = new NativeArray<RagdollRefitSnapshot>(0, Allocator.Temp);
                RagdollRefit.SyncRig(manager, rig, physical.LivePhysical, shapeState.Revision, physical.AppliedRevision, settled);
                return;
            }
            var snapshotBodies = manager.GetBuffer<ShapePhysicalBody>(rig);
            var snapshotJoints = manager.GetBuffer<ShapePhysicalJoint>(rig);
            var bodies = manager.GetBuffer<RagdollBody>(rig);
            var specs = manager.GetBuffer<RagdollRoleSpec>(rig);
            if (bodies.Length == 0 || snapshotBodies.Length == 0 || snapshotJoints.Length != snapshotBodies.Length)
            {
                RagdollRefit.Refuse(manager, rig, RagdollRefitError.InvalidSnapshot);
                return;
            }
            var ragdoll = manager.GetComponentData<Ragdoll>(rig);
            var skeleton = manager.GetComponentData<Rig>(rig).Value;
            if (!skeleton.IsCreated || skeleton.Value.Bones.Length != snapshotJoints.Length)
            {
                RagdollRefit.Refuse(manager, rig, RagdollRefitError.InvalidSnapshot);
                return;
            }
            var total = 0f;
            for (var i = 0; i < specs.Length; i++)
                total += specs[i].Mass;
            if (!math.isfinite(total) || total <= 0f)
            {
                RagdollRefit.Refuse(manager, rig, RagdollRefitError.InvalidSnapshot);
                return;
            }
            var snapshots = new NativeArray<RagdollRefitSnapshot>(bodies.Length, Allocator.Temp);
            try
            {
                for (var i = 0; i < bodies.Length; i++)
                {
                    var bone = bodies[i].BoneIndex;
                    if (bone < 0 || bone >= snapshotBodies.Length)
                    {
                        RagdollRefit.Refuse(manager, rig, RagdollRefitError.InvalidSnapshot);
                        return;
                    }
                    var anchor = float3.zero;
                    var parentRole = bodies[i].ParentRole;
                    if (ragdoll.JointMode != 2 && parentRole >= 0
                        && (parentRole >= bodies.Length || !AnchorInParent(ref skeleton.Value, snapshotJoints, bone, bodies[parentRole].BoneIndex, out anchor)))
                    {
                        RagdollRefit.Refuse(manager, rig, RagdollRefitError.InvalidSnapshot);
                        return;
                    }
                    snapshots[i] = new RagdollRefitSnapshot
                    {
                        ColliderCenter = snapshotBodies[bone].ColliderCenter,
                        ColliderRadius = snapshotBodies[bone].ColliderRadius,
                        ColliderHeight = snapshotBodies[bone].ColliderHeight,
                        MassKg = snapshotBodies[bone].Mass * total,
                        AnchorInParent = anchor
                    };
                }
                RagdollRefit.SyncRig(manager, rig, physical.LivePhysical, shapeState.Revision, physical.AppliedRevision, snapshots);
            }
            finally
            {
                snapshots.Dispose();
            }
        }

        static bool AnchorInParent(ref RigBlob skeleton, DynamicBuffer<ShapePhysicalJoint> joints, int child, int parent, out float3 anchor)
        {
            anchor = float3.zero;
            if (parent < 0 || parent >= child)
                return false;
            for (var bone = child; bone != parent;)
            {
                var next = joints[bone].ParentBone;
                if (next < parent || next >= bone || next != skeleton.Bones[bone].Parent)
                    return false;
                anchor = joints[bone].Anchor + math.rotate(skeleton.Bones[bone].Rest.Rotation, anchor);
                bone = next;
            }
            return math.all(math.isfinite(anchor));
        }
    }
    [UpdateInGroup(typeof(FixedStepSimulationSystemGroup))]
    [UpdateBefore(typeof(RagdollRefitSystem))]
    [UpdateBefore(typeof(PhysicsSystemGroup))]
    internal partial struct RagdollDespawnSystem : ISystem
    {
        public void OnUpdate(ref SystemState state)
        {
            var manager = state.EntityManager;
            var commands = default(EntityCommandBuffer);
            try
            {
                foreach (var (owner, entity) in SystemAPI.Query<RefRO<RagdollOwner>>().WithEntityAccess().WithOptions(EntityQueryOptions.IncludeDisabledEntities))
                {
                    if (manager.HasComponent<Ragdoll>(owner.ValueRO.Rig))
                        continue;
                    if (!commands.IsCreated)
                        commands = new EntityCommandBuffer(Allocator.Temp);
                    commands.DestroyEntity(entity);
                }
                if (commands.IsCreated)
                    commands.Playback(manager);
            }
            finally
            {
                if (commands.IsCreated)
                    commands.Dispose();
            }
        }
    }

    internal struct RagdollSuspended : IComponentData
    {
        public float3 Position;
        public quaternion Rotation;
    }

    [UpdateInGroup(typeof(FixedStepSimulationSystemGroup))]
    [UpdateAfter(typeof(RagdollDespawnSystem))]
    [UpdateBefore(typeof(RagdollRefitSystem))]
    [UpdateBefore(typeof(PhysicsSystemGroup))]
    internal partial struct RagdollSuspendSystem : ISystem
    {
        public void OnUpdate(ref SystemState state)
        {
            var manager = state.EntityManager;
            using var disabled = new NativeList<Entity>(Allocator.Temp);
            foreach (var (ragdoll, _, entity) in SystemAPI.Query<RefRO<Ragdoll>, RefRO<Disabled>>()
                         .WithNone<RagdollSuspended>().WithEntityAccess().WithOptions(EntityQueryOptions.IncludeDisabledEntities))
                if (ragdoll.ValueRO.Spawned == 1)
                    disabled.Add(entity);
            foreach (var rig in disabled)
                Suspend(manager, rig);
            using var enabled = new NativeList<Entity>(Allocator.Temp);
            foreach (var (_, entity) in SystemAPI.Query<RefRO<RagdollSuspended>>().WithAll<Ragdoll>().WithEntityAccess())
                enabled.Add(entity);
            foreach (var rig in enabled)
                Resume(manager, rig);
        }

        static void Suspend(EntityManager manager, Entity rig)
        {
            var origin = manager.GetComponentData<LocalToWorld>(rig);
            manager.AddComponentData(rig, new RagdollSuspended { Position = origin.Position, Rotation = math.normalize(origin.Rotation) });
            using var parts = Parts(manager, rig);
            foreach (var part in parts)
                manager.AddComponent<Disabled>(part);
        }

        internal static void Resume(EntityManager manager, Entity rig)
        {
            var held = manager.GetComponentData<RagdollSuspended>(rig);
            var origin = manager.HasComponent<LocalTransform>(rig)
                ? new LocalToWorld { Value = WorldMatrix(manager, rig) }
                : manager.GetComponentData<LocalToWorld>(rig);
            var turn = math.mul(math.normalize(origin.Rotation), math.inverse(held.Rotation));
            manager.SetComponentData(rig, origin);
            using var parts = Parts(manager, rig);
            foreach (var part in parts)
            {
                manager.RemoveComponent<Disabled>(part);
                if (!manager.HasComponent<PhysicsVelocity>(part))
                    continue;
                var body = manager.GetComponentData<LocalTransform>(part);
                body.Position = origin.Position + math.rotate(turn, body.Position - held.Position);
                body.Rotation = math.normalize(math.mul(turn, body.Rotation));
                manager.SetComponentData(part, body);
                manager.SetComponentData(part, new PhysicsVelocity());
            }
            manager.RemoveComponent<RagdollSuspended>(rig);
        }

        static NativeList<Entity> Parts(EntityManager manager, Entity rig)
        {
            var parts = new NativeList<Entity>(Allocator.Temp);
            using var query = new EntityQueryBuilder(Allocator.Temp).WithAll<RagdollOwner>()
                .WithOptions(EntityQueryOptions.IncludeDisabledEntities).Build(manager);
            using var entities = query.ToEntityArray(Allocator.Temp);
            foreach (var entity in entities)
                if (manager.GetComponentData<RagdollOwner>(entity).Rig == rig)
                    parts.Add(entity);
            return parts;
        }

        static float4x4 WorldMatrix(EntityManager manager, Entity entity)
        {
            var matrix = float4x4.identity;
            for (var depth = 0; depth < 256 && manager.HasComponent<LocalTransform>(entity); depth++)
            {
                var local = manager.GetComponentData<LocalTransform>(entity).ToMatrix();
                if (manager.HasComponent<PostTransformMatrix>(entity))
                    local = math.mul(local, manager.GetComponentData<PostTransformMatrix>(entity).Value);
                matrix = math.mul(local, matrix);
                if (!manager.HasComponent<Parent>(entity))
                    break;
                entity = manager.GetComponentData<Parent>(entity).Value;
            }
            return matrix;
        }
    }

    [UpdateInGroup(typeof(FixedStepSimulationSystemGroup))]
    [UpdateAfter(typeof(PhysicsSystemGroup))]
    [BurstCompile]
    public partial struct RagdollColliderCleanupSystem : ISystem
    {
        EntityQuery retired;
        EntityQuery owned;

        [BurstCompile]
        public void OnCreate(ref SystemState state)
        {
            retired = new EntityQueryBuilder(Allocator.Temp)
                .WithAll<RagdollRefitTag>().WithNone<PhysicsCollider>()
                .WithOptions(EntityQueryOptions.IncludeDisabledEntities).Build(ref state);
            owned = new EntityQueryBuilder(Allocator.Temp)
                .WithAll<RagdollRefitTag>()
                .WithOptions(EntityQueryOptions.IncludeDisabledEntities).Build(ref state);
        }

        [BurstCompile]
        public void OnUpdate(ref SystemState state)
        {
            if (retired.IsEmptyIgnoreFilter)
                return;
            var manager = state.EntityManager;
            DisposeColliders(manager, retired);
            manager.RemoveComponent<RagdollRefitTag>(retired);
        }

        [BurstCompile]
        public void OnDestroy(ref SystemState state)
        {
            if (!owned.IsEmptyIgnoreFilter)
                DisposeColliders(state.EntityManager, owned);
        }

        static void DisposeColliders(EntityManager manager, EntityQuery query)
        {
            manager.CompleteAllTrackedJobs();
            using var tags = query.ToComponentDataArray<RagdollRefitTag>(Allocator.Temp);
            foreach (var tag in tags)
            {
                var collider = tag.Owned;
                if (collider.IsCreated)
                    collider.Dispose();
            }
        }
    }
}
