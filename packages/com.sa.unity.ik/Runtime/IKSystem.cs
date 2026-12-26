using SA.Motion.Kinematics;
using SA.Motion.Unity;
using Unity.Burst;
using Unity.Collections;
using Unity.Collections.LowLevel.Unsafe;
using Unity.Entities;
using Unity.Jobs;
using Unity.Mathematics;
using Unity.Transforms;

namespace SA.IK
{
    [UpdateInGroup(typeof(PoseConstraintSystemGroup))]
    public partial struct IKSystem : ISystem
    {
        NativeHashMap<Entity, Entity> owners;
        NativeHashMap<Entity, float4x4> snapshots;

        public void OnCreate(ref SystemState state)
        {
            state.RequireForUpdate<IKEnabled>();
            owners = new NativeHashMap<Entity, Entity>(128, Allocator.Persistent);
            snapshots = new NativeHashMap<Entity, float4x4>(32, Allocator.Persistent);
        }

        public void OnDestroy(ref SystemState state)
        {
            state.Dependency.Complete();
            owners.Dispose();
            snapshots.Dispose();
        }

        [BurstCompile]
        public void OnUpdate(ref SystemState state)
        {
            var transforms = SystemAPI.GetComponentLookup<LocalTransform>();
            var parents = SystemAPI.GetComponentLookup<Parent>(true);
            var post = SystemAPI.GetComponentLookup<PostTransformMatrix>(true);
            var fixedWorld = SystemAPI.GetComponentLookup<LocalToWorld>(true);
            var looks = SystemAPI.GetBufferLookup<LookAtConstraint>(true);
            var limbs = SystemAPI.GetBufferLookup<TwoBoneConstraint>(true);
            var cleared = new ClearSnapshots { Owners = owners, Snapshots = snapshots }.Schedule(state.Dependency);
            var collected = new SnapshotJob
            {
                Transforms = SystemAPI.GetComponentLookup<LocalTransform>(true),
                Parents = parents, Post = post, Fixed = fixedWorld, Looks = looks, Limbs = limbs,
                Enabled = SystemAPI.GetComponentLookup<IKEnabled>(true),
                External = SystemAPI.GetComponentLookup<ExternalPoseControl>(true),
                Owners = owners, Snapshots = snapshots
            }.Schedule(cleared);
            state.Dependency = new SolveJob
            {
                Transforms = transforms, Parents = parents, Post = post, Looks = looks, Limbs = limbs,
                Owners = owners, Snapshots = snapshots,
                History = SystemAPI.GetBufferLookup<BoneTransition>()
            }.ScheduleParallel(collected);
        }

        [BurstCompile]
        struct ClearSnapshots : IJob
        {
            public NativeHashMap<Entity, Entity> Owners;
            public NativeHashMap<Entity, float4x4> Snapshots;

            public void Execute()
            {
                Owners.Clear();
                Snapshots.Clear();
            }
        }

        [BurstCompile]
        [WithAll(typeof(CpuEngine))]
        partial struct SnapshotJob : IJobEntity
        {
            [ReadOnly] public ComponentLookup<LocalTransform> Transforms;
            [ReadOnly] public ComponentLookup<Parent> Parents;
            [ReadOnly] public ComponentLookup<PostTransformMatrix> Post;
            [ReadOnly] public ComponentLookup<LocalToWorld> Fixed;
            [ReadOnly] public BufferLookup<LookAtConstraint> Looks;
            [ReadOnly] public BufferLookup<TwoBoneConstraint> Limbs;
            [ReadOnly] public ComponentLookup<IKEnabled> Enabled;
            [ReadOnly] public ComponentLookup<ExternalPoseControl> External;
            public NativeHashMap<Entity, Entity> Owners;
            public NativeHashMap<Entity, float4x4> Snapshots;

            void Execute(Entity rig, in DynamicBuffer<BoneEntity> bones)
            {
                var solves = Enabled.HasComponent(rig) && !(External.HasComponent(rig) && External.IsComponentEnabled(rig));
                foreach (var bone in bones)
                {
                    var entity = bone.Value;
                    if (entity == Entity.Null)
                        continue;
                    if (!Owners.TryAdd(entity, rig) && Owners[entity] != rig)
                        Owners[entity] = Entity.Null;
                    if (solves && Parents.TryGetComponent(entity, out var parent))
                        Capture(parent.Value);
                }
                if (!solves)
                    return;
                if (Looks.HasBuffer(rig))
                    foreach (var item in Looks[rig])
                        Capture(item.Target);
                if (Limbs.HasBuffer(rig))
                    foreach (var item in Limbs[rig])
                    {
                        Capture(item.Target);
                        Capture(item.Pole);
                    }
            }

            void Capture(Entity entity)
            {
                if (entity == Entity.Null || Snapshots.ContainsKey(entity)
                    || (!Transforms.HasComponent(entity) && !Fixed.HasComponent(entity)))
                    return;
                var result = float4x4.identity;
                var target = entity;
                for (var depth = 0; depth < 256 && entity != Entity.Null; depth++)
                {
                    if (!Transforms.HasComponent(entity))
                    {
                        if (Fixed.TryGetComponent(entity, out var world))
                            result = math.mul(world.Value, result);
                        break;
                    }
                    result = math.mul(LocalMatrix(Transforms[entity], entity, Post), result);
                    entity = Parents.TryGetComponent(entity, out var parent) ? parent.Value : Entity.Null;
                }
                Snapshots.TryAdd(target, result);
            }
        }

        static float4x4 LocalMatrix(in LocalTransform transform, Entity entity, in ComponentLookup<PostTransformMatrix> post)
        {
            var local = transform.ToMatrix();
            return post.TryGetComponent(entity, out var matrix) ? math.mul(local, matrix.Value) : local;
        }

        [BurstCompile]
        [WithAll(typeof(CpuEngine), typeof(IKEnabled))]
        [WithNone(typeof(ExternalPoseControl))]
        partial struct SolveJob : IJobEntity
        {
            [NativeDisableParallelForRestriction] public ComponentLookup<LocalTransform> Transforms;
            [ReadOnly] public ComponentLookup<Parent> Parents;
            [ReadOnly] public ComponentLookup<PostTransformMatrix> Post;
            [ReadOnly] public NativeHashMap<Entity, Entity> Owners;
            [ReadOnly] public NativeHashMap<Entity, float4x4> Snapshots;
            [ReadOnly] public BufferLookup<LookAtConstraint> Looks;
            [ReadOnly] public BufferLookup<TwoBoneConstraint> Limbs;
            [NativeDisableParallelForRestriction] public BufferLookup<BoneTransition> History;

            void Execute(Entity entity, in DynamicBuffer<BoneEntity> bones)
            {
                if (Looks.HasBuffer(entity))
                    foreach (var item in Looks[entity])
                    {
                        if (!Owns(entity, item.Bone))
                            continue;
                        var matrix = Matrix(entity, item.Bone);
                        var target = Position(item.Target, item.Position);
                        var rotation = Aim.Solve(Conversions.ToMotion(Rotation(matrix)), Conversions.ToMotion(item.Forward),
                            Conversions.ToMotion(target - matrix.c3.xyz), item.Weight, item.MaxRadians);
                        Set(entity, item.Bone, Conversions.ToUnity(rotation));
                    }
                if (Limbs.HasBuffer(entity))
                    foreach (var item in Limbs[entity])
                    {
                        if (!Owns(entity, item.Upper) || !Owns(entity, item.Middle) || !Owns(entity, item.End))
                            continue;
                        var upper = Matrix(entity, item.Upper);
                        var middle = Matrix(entity, item.Middle);
                        var end = Matrix(entity, item.End);
                        var solved = TwoBoneIK.Solve(Conversions.ToMotion(upper.c3.xyz), Conversions.ToMotion(middle.c3.xyz),
                            Conversions.ToMotion(end.c3.xyz), Conversions.ToMotion(Position(item.Target, item.Position)), Conversions.ToMotion(Position(item.Pole, item.PolePosition)));
                        if (!solved.Valid)
                            continue;
                        var weight = math.saturate(math.select(0f, item.Weight, math.isfinite(item.Weight)));
                        Set(entity, item.Upper, math.nlerp(Rotation(upper), math.mul(Conversions.ToUnity(solved.UpperDelta), Rotation(upper)), weight));
                        Set(entity, item.Middle, math.nlerp(Rotation(middle), math.mul(Conversions.ToUnity(solved.LowerDelta), Rotation(middle)), weight));
                        Set(entity, item.End, Rotation(end));
                    }
                if (History.HasBuffer(entity))
                {
                    var transitions = History[entity];
                    for (var i = 0; i < math.min(transitions.Length, bones.Length); i++)
                        if (Owns(entity, bones[i].Value))
                        {
                            var value = transitions[i];
                            value.History.Current.Rotation = Conversions.ToMotion(Transforms[bones[i].Value].Rotation);
                            transitions[i] = value;
                        }
                }
            }

            bool Owns(Entity rig, Entity bone) =>
                Owners.TryGetValue(bone, out var owner) && owner == rig && Transforms.HasComponent(bone);

            float3 Position(Entity target, float3 fallback) =>
                Snapshots.TryGetValue(target, out var snapshot) ? snapshot.c3.xyz : fallback;

            static quaternion Rotation(float4x4 value) => math.rotation((float3x3)value);

            float4x4 Matrix(Entity rig, Entity entity)
            {
                var result = float4x4.identity;
                for (var depth = 0; depth < 256 && entity != Entity.Null; depth++)
                {
                    if (!Owns(rig, entity))
                        return Snapshots.TryGetValue(entity, out var snapshot) ? math.mul(snapshot, result) : result;
                    result = math.mul(LocalMatrix(Transforms[entity], entity, Post), result);
                    entity = Parents.TryGetComponent(entity, out var parent) ? parent.Value : Entity.Null;
                }
                return result;
            }

            void Set(Entity rig, Entity bone, quaternion rotation)
            {
                var parent = Parents.HasComponent(bone) ? Rotation(Matrix(rig, Parents[bone].Value)) : quaternion.identity;
                var local = Transforms[bone];
                local.Rotation = math.normalizesafe(math.mul(math.inverse(parent), rotation));
                Transforms[bone] = local;
            }
        }
    }
}
