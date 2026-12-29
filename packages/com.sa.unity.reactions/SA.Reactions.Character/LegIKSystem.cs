using System;
using SA.Motion.Legs;
using SA.Motion.Unity;
using Unity.Burst;
using Unity.Collections;
using Unity.Entities;
using Unity.Mathematics;
using Unity.Physics;
using Unity.Physics.Extensions;
using Unity.Transforms;

namespace SA.Reactions
{
    [UpdateInGroup(typeof(AnimationSystemGroup))]
    [UpdateAfter(typeof(RagdollWriteBackSystem))]
    [UpdateBefore(typeof(PoseConstraintSystemGroup))]
    public partial struct LegIKSystem : ISystem
    {
        public const int MaxLegs = 8;
        uint frame;
        EntityQueryMask activeBones;

        public void OnCreate(ref SystemState state)
        {
            activeBones = ActiveBones(ref state);
        }

        internal static EntityQueryMask ActiveBones(ref SystemState state) =>
            new EntityQueryBuilder(Allocator.Temp).WithAll<LocalTransform>().WithNone<Disabled>()
                .WithOptions(EntityQueryOptions.IncludePrefab | EntityQueryOptions.IncludeSystems | EntityQueryOptions.IncludeMetaChunks)
                .Build(ref state).GetEntityQueryMask();

        [BurstCompile]
        public void OnUpdate(ref SystemState state)
        {
            if (!SystemAPI.TryGetSingleton<PhysicsWorldSingleton>(out var physics))
                return;
            frame++;
            state.Dependency = new SolveJob
            {
                World = physics.PhysicsWorld,
                DeltaTime = SystemAPI.Time.DeltaTime,
                Frame = frame,
                Transforms = SystemAPI.GetComponentLookup<LocalTransform>(),
                Parents = SystemAPI.GetComponentLookup<Parent>(true),
                Post = SystemAPI.GetComponentLookup<PostTransformMatrix>(true),
                Fixed = SystemAPI.GetComponentLookup<LocalToWorld>(true),
                Bones = activeBones,
                Ragdolls = SystemAPI.GetComponentLookup<Ragdoll>(true),
                Clips = SystemAPI.GetBufferLookup<ClipAsset>(true),
                States = SystemAPI.GetBufferLookup<ClipState>(true)
            }.ScheduleParallel(state.Dependency);
        }

        public static float ClipWeight(ReadOnlySpan<ClipAsset> clips, ReadOnlySpan<ClipState> states)
        {
            var total = 0f;
            var weighted = 0f;
            foreach (var state in states)
            {
                var weight = math.max(0f, state.Weight * state.Fade);
                if (state.Mode != ClipMode.Override || state.Clip.Index >= clips.Length || !(weight > 0f))
                    continue;
                total += weight;
                weighted += weight * math.saturate(clips[state.Clip.Index].FootIK);
            }
            return total > 0f ? weighted / total : 1f;
        }

        internal static bool Active(in LegIKFoot leg, in EntityQueryMask bones) =>
            leg.Upper.Index >= 0 && leg.Lower.Index >= 0 && leg.Foot.Index >= 0
            && leg.Upper != leg.Lower && leg.Upper != leg.Foot && leg.Lower != leg.Foot
            && bones.MatchesIgnoreFilter(leg.Upper) && bones.MatchesIgnoreFilter(leg.Lower) && bones.MatchesIgnoreFilter(leg.Foot);

        internal static float4x4 WorldMatrix(Entity entity, in ComponentLookup<LocalTransform> transforms,
            in ComponentLookup<Parent> parents, in ComponentLookup<PostTransformMatrix> post, in ComponentLookup<LocalToWorld> worlds)
        {
            TryWorldMatrix(entity, transforms, parents, post, worlds, out var matrix);
            return matrix;
        }

        static bool TryWorldMatrix(Entity entity, in ComponentLookup<LocalTransform> transforms,
            in ComponentLookup<Parent> parents, in ComponentLookup<PostTransformMatrix> post, in ComponentLookup<LocalToWorld> worlds,
            out float4x4 matrix)
        {
            matrix = float4x4.identity;
            for (var depth = 0; depth < 256 && entity != Entity.Null; depth++)
            {
                if (!transforms.TryGetComponent(entity, out var transform))
                {
                    if (!worlds.TryGetComponent(entity, out var world))
                        return depth > 0;
                    matrix = math.mul(world.Value, matrix);
                    return true;
                }
                var local = transform.ToMatrix();
                if (post.TryGetComponent(entity, out var adjustment))
                    local = math.mul(local, adjustment.Value);
                matrix = math.mul(local, matrix);
                entity = parents.TryGetComponent(entity, out var parent) ? parent.Value : Entity.Null;
            }
            return true;
        }

        [BurstCompile]
        [WithAll(typeof(CpuEngine), typeof(BoneEntity))]
        partial struct SolveJob : IJobEntity
        {
            [ReadOnly] public PhysicsWorld World;
            public float DeltaTime;
            public uint Frame;
            [NativeDisableParallelForRestriction] public ComponentLookup<LocalTransform> Transforms;
            [ReadOnly] public ComponentLookup<Parent> Parents;
            [ReadOnly] public ComponentLookup<PostTransformMatrix> Post;
            [ReadOnly] public ComponentLookup<LocalToWorld> Fixed;
            public EntityQueryMask Bones;
            [ReadOnly] public ComponentLookup<Ragdoll> Ragdolls;
            [ReadOnly] public BufferLookup<ClipAsset> Clips;
            [ReadOnly] public BufferLookup<ClipState> States;

            void Execute(Entity entity, ref LegIK ik, ref DynamicBuffer<LegIKFoot> feet)
            {
                var resumed = ik.LastFrame + 1u != Frame;
                ik.LastFrame = Frame;
                var physical = Ragdolls.HasComponent(entity) && Ragdolls[entity].Spawned == 1 && Ragdolls[entity].BlendLeft <= 0f && Ragdolls[entity].Mode != RagdollMode.GetUp;
                var root = float4x4.identity;
                var unavailable = physical || !TryWorldMatrix(entity, Transforms, Parents, Post, Fixed, out root);
                if (resumed || unavailable)
                {
                    ik.State = default;
                    for (var i = 0; i < feet.Length; i++)
                    {
                        var reset = feet[i];
                        reset.State = default;
                        reset.Support = Entity.Null;
                        reset.SupportAnchor = default;
                        feet[i] = reset;
                    }
                    if (unavailable)
                        return;
                }
                var count = math.min(feet.Length, MaxLegs);
                if (count == 0)
                    return;
                var rootScale = math.max(0.01f, math.length(root.c1.xyz));
                var up = math.normalizesafe(root.c1.xyz, math.up());
                var forward = math.normalizesafe(root.c2.xyz, new float3(0f, 0f, 1f));
                var parameters = ik.Params;
                var pelvis = ik.Pelvis != Entity.Null && ik.Pelvis.Index >= 0 && Bones.MatchesIgnoreFilter(ik.Pelvis);
                if (!pelvis)
                    parameters.PelvisWeight = 0f;
                var bodyScale = math.max(0.01f, ik.BodyScale) * rootScale;
                var reach = (parameters.MaxStepHeight + 0.15f) * bodyScale;
                var weight = ik.Weight * (Clips.HasBuffer(entity) && States.HasBuffer(entity)
                    ? ClipWeight(Clips[entity].AsNativeArray().AsReadOnlySpan(), States[entity].AsNativeArray().AsReadOnlySpan())
                    : 1f);
                Span<LegInput> inputs = stackalloc LegInput[count];
                Span<FootShape> shapes = stackalloc FootShape[count];
                Span<LegState> states = stackalloc LegState[count];
                Span<LegPose> poses = stackalloc LegPose[count];
                Span<Entity> supports = stackalloc Entity[count];
                var active = 0;
                for (var i = 0; i < count; i++)
                {
                    var foot = feet[i];
                    if (!Active(foot, Bones))
                    {
                        foot.State = default;
                        foot.Support = Entity.Null;
                        foot.SupportAnchor = default;
                        feet[i] = foot;
                        inputs[i] = default;
                        shapes[i] = default;
                        states[i] = default;
                        supports[i] = Entity.Null;
                        continue;
                    }
                    active++;
                    var upper = Matrix(foot.Upper);
                    var lower = Matrix(foot.Lower);
                    var ankle = Matrix(foot.Foot);
                    var footScale = math.max(0.01f, math.length(ankle.c0.xyz));
                    var shape = new FootShape
                    {
                        Heel = Conversions.ToMotion(Conversions.ToUnity(foot.Shape.Heel) * footScale),
                        Ball = Conversions.ToMotion(Conversions.ToUnity(foot.Shape.Ball) * footScale)
                    };
                    var footRotation = Rotation(ankle);
                    var contact = ankle.c3.xyz + math.rotate(footRotation, math.lerp(Conversions.ToUnity(shape.Heel), Conversions.ToUnity(shape.Ball), math.saturate(parameters.TurnPivot)));
                    var heelPoint = ankle.c3.xyz + math.rotate(footRotation, Conversions.ToUnity(shape.Heel));
                    var ballPoint = ankle.c3.xyz + math.rotate(footRotation, Conversions.ToUnity(shape.Ball));
                    var filter = new CollisionFilter { BelongsTo = uint.MaxValue, CollidesWith = ik.GroundMask };
                    var drop = reach + 0.2f * bodyScale;
                    var hitHeel = World.CastRay(new RaycastInput { Start = heelPoint + up * reach, End = heelPoint - up * drop, Filter = filter }, out var groundHeel);
                    var hitBall = World.CastRay(new RaycastInput { Start = ballPoint + up * reach, End = ballPoint - up * drop, Filter = filter }, out var groundBall);
                    var hit = hitHeel || hitBall;
                    var ground = hitHeel && (!hitBall || math.dot(groundHeel.Position, up) >= math.dot(groundBall.Position, up)) ? groundHeel : groundBall;
                    supports[i] = hit ? World.Bodies[ground.RigidBodyIndex].Entity : Entity.Null;
                    if (foot.State.Planted != 0 && foot.Support != Entity.Null && (Transforms.HasComponent(foot.Support) || Fixed.HasComponent(foot.Support)))
                        foot.State.Anchor = Conversions.ToMotion(math.transform(Matrix(foot.Support), foot.SupportAnchor));
                    inputs[i] = new LegInput
                    {
                        Hip = Conversions.ToMotion(upper.c3.xyz),
                        Knee = Conversions.ToMotion(lower.c3.xyz),
                        Ankle = Conversions.ToMotion(ankle.c3.xyz),
                        Upper = Conversions.ToMotion(Rotation(upper)),
                        Lower = Conversions.ToMotion(Rotation(lower)),
                        Foot = Conversions.ToMotion(footRotation),
                        Ground = new GroundHit
                        {
                            Hit = (byte)(hit ? 1 : 0),
                            Point = Conversions.ToMotion(hit ? ground.Position : contact),
                            Normal = Conversions.ToMotion(hit ? ground.SurfaceNormal : up)
                        },
                        GroundVelocity = Conversions.ToMotion(hit ? World.GetLinearVelocity(ground.RigidBodyIndex, ground.Position) : float3.zero)
                    };
                    shapes[i] = shape;
                    states[i] = foot.State;
                }
                if (active == 0)
                {
                    ik.State = default;
                    return;
                }
                var shift = Conversions.ToUnity(LegRig.Step(parameters, bodyScale, weight, ref ik.State, states, inputs, shapes,
                    Conversions.ToMotion(root.c3.xyz), Conversions.ToMotion(up), Conversions.ToMotion(forward), DeltaTime, poses));
                if (pelvis && math.lengthsq(shift) > 0f)
                {
                    var local = Transforms[ik.Pelvis];
                    var parent = Parents.HasComponent(ik.Pelvis) ? Matrix(Parents[ik.Pelvis].Value) : float4x4.identity;
                    local.Position += math.mul(math.inverse(parent), new float4(shift, 0f)).xyz;
                    Transforms[ik.Pelvis] = local;
                }
                for (var i = 0; i < count; i++)
                {
                    var foot = feet[i];
                    foot.State = states[i];
                    var pose = poses[i];
                    if (pose.Planted != 0)
                    {
                        foot.Support = supports[i];
                        foot.SupportAnchor = supports[i] != Entity.Null && (Transforms.HasComponent(supports[i]) || Fixed.HasComponent(supports[i]))
                            ? math.transform(math.inverse(Matrix(supports[i])), Conversions.ToUnity(foot.State.Anchor))
                            : float3.zero;
                    }
                    else
                        foot.Support = Entity.Null;
                    feet[i] = foot;
                    if (pose.Solved == 0)
                        continue;
                    if (pose.Stretch > 1.0001f)
                    {
                        Stretch(foot.Lower, pose.Stretch);
                        Stretch(foot.Foot, pose.Stretch);
                    }
                    SetRotation(foot.Upper, Conversions.ToUnity(pose.Upper));
                    SetRotation(foot.Lower, Conversions.ToUnity(pose.Lower));
                    SetRotation(foot.Foot, Conversions.ToUnity(pose.Foot));
                }
            }

            void Stretch(Entity bone, float amount)
            {
                var local = Transforms[bone];
                local.Position *= amount;
                Transforms[bone] = local;
            }

            float4x4 Matrix(Entity entity) => WorldMatrix(entity, Transforms, Parents, Post, Fixed);

            void SetRotation(Entity bone, quaternion rotation)
            {
                var parent = Parents.HasComponent(bone) ? Rotation(Matrix(Parents[bone].Value)) : quaternion.identity;
                var local = Transforms[bone];
                local.Rotation = math.normalizesafe(math.mul(math.inverse(parent), rotation));
                Transforms[bone] = local;
            }

            static quaternion Rotation(float4x4 matrix) => math.rotation((float3x3)matrix);
        }
    }
}
