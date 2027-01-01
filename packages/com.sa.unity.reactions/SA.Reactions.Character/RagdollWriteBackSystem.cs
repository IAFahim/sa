using Unity.Collections;
using Unity.Entities;
using Unity.Mathematics;
using Unity.Transforms;

namespace SA.Reactions
{
    [UpdateInGroup(typeof(AnimationSystemGroup))]
    [UpdateAfter(typeof(CpuPoseSystem))]
    [UpdateBefore(typeof(PoseConstraintSystemGroup))]
    public partial struct RagdollWriteBackSystem : ISystem
    {
        public void OnUpdate(ref SystemState state)
        {
            var manager = state.EntityManager;
            var dt = SystemAPI.Time.DeltaTime;
            using var resumed = new NativeList<Entity>(Allocator.Temp);
            foreach (var (_, entity) in SystemAPI.Query<RefRO<RagdollSuspended>>().WithAll<Ragdoll>().WithEntityAccess())
                resumed.Add(entity);
            foreach (var rig in resumed)
                RagdollSuspendSystem.Resume(manager, rig);
            using var rigs = new NativeList<Entity>(Allocator.Temp);
            using var recovering = new NativeList<Entity>(Allocator.Temp);
            foreach (var (ragdoll, entity) in SystemAPI.Query<RefRW<Ragdoll>>().WithEntityAccess())
            {
                var active = ragdoll.ValueRO.Spawned == 1 && !RagdollControlSystem.GetUpScaleIsUnsupported(manager, entity);
                var left = ragdoll.ValueRO.BlendLeft;
                if (active && left > 0f)
                {
                    left = RecoveryLeft(manager, entity, left);
                    ragdoll.ValueRW.BlendLeft = left;
                }
                var blending = left > 0f;
                var physical = active && !blending && ragdoll.ValueRO.Mode != RagdollMode.GetUp;
                if (manager.HasComponent<ExternalPoseControl>(entity))
                    manager.SetComponentEnabled<ExternalPoseControl>(entity, physical);
                if (physical)
                    rigs.Add(entity);
                if (active && (blending || ragdoll.ValueRO.Mode == RagdollMode.GetUp))
                    recovering.Add(entity);
            }
            foreach (var rig in rigs)
                WriteBack(manager, rig, dt);
            foreach (var rig in recovering)
            {
                var ragdoll = manager.GetComponentData<Ragdoll>(rig);
                if (ragdoll.Mode == RagdollMode.GetUp)
                    BlendGetUpMotion(manager, rig, ragdoll.BlendSeconds);
                else
                    KeepAboveGround(manager, rig);
            }
        }

        static void BlendGetUpMotion(EntityManager manager, Entity rig, float seconds)
        {
            if (!(seconds > 0f) || !manager.HasComponent<RagdollGetUp>(rig))
                return;
            var getUp = manager.GetComponentData<RagdollGetUp>(rig);
            var clips = manager.GetBuffer<ClipAsset>(rig, true).AsNativeArray().AsReadOnlySpan();
            var clip = Names.Clip(clips, getUp.Clip);
            if (clip.IsNone)
                return;
            var states = manager.GetBuffer<ClipState>(rig, true);
            var index = Playback.Find(states, 0, clip);
            if (index < 0)
                return;
            var playing = states[index];
            if (getUp.MotionStartPhase < 0f)
            {
                getUp.MotionStartPhase = playing.Phase;
                manager.SetComponentData(rig, getUp);
                return;
            }
            var duration = clips[clip.Index].Value.Value.Duration;
            var elapsed = playing.Phase * duration;
            var window = math.min(seconds, duration);
            if (elapsed >= window || window <= 0f)
                return;
            var weight = math.smoothstep(0f, window, elapsed);
            var first = playing;
            first.Phase = getUp.MotionStartPhase;
            var skeleton = manager.GetComponentData<Rig>(rig).Value;
            ref var blob = ref skeleton.Value;
            var bones = manager.GetBuffer<BoneEntity>(rig, true);
            var transitions = manager.GetBuffer<BoneTransition>(rig);
            var count = math.min(blob.Bones.Length, math.min(bones.Length, transitions.Length));
            for (var b = 0; b < count; b++)
            {
                var bone = bones[b].Value;
                var start = Evaluation.Sample(ref blob, clips, first, b);
                var live = Evaluation.Sample(ref blob, clips, playing, b);
                var local = manager.GetComponentData<LocalTransform>(bone);
                local.Position += (start.Position - live.Position) * (1f - weight);
                var residual = math.mul(local.Rotation, math.inverse(live.Rotation));
                local.Rotation = math.normalizesafe(math.mul(residual, math.slerp(start.Rotation, live.Rotation, weight)));
                manager.SetComponentData(bone, local);
                transitions.ElementAt(b).History.Current = Inertial.ToMotion(new BonePose
                {
                    Position = local.Position, Rotation = local.Rotation, Scale = new float3(local.Scale)
                });
            }
        }

        static void KeepAboveGround(EntityManager manager, Entity rig)
        {
            var skeleton = manager.GetComponentData<Rig>(rig).Value;
            if (!skeleton.IsCreated)
                return;
            var bones = manager.GetBuffer<BoneEntity>(rig).ToNativeArray(Allocator.Temp);
            ref var blob = ref skeleton.Value;
            var count = math.min(bones.Length, blob.Bones.Length);
            if (count == 0)
                return;
            var origin = manager.GetComponentData<LocalToWorld>(rig);
            var originRotation = math.normalize(origin.Rotation);
            var up = math.rotate(originRotation, new float3(0f, 1f, 0f));
            var worldPosition = new NativeArray<float3>(count, Allocator.Temp);
            var worldRotation = new NativeArray<quaternion>(count, Allocator.Temp);
            var lowest = float.MaxValue;
            for (var b = 0; b < count; b++)
            {
                var parent = blob.Bones[b].Parent;
                var parentPosition = parent < 0 ? origin.Position : worldPosition[parent];
                var parentRotation = parent < 0 ? originRotation : worldRotation[parent];
                var local = manager.GetComponentData<LocalTransform>(bones[b].Value);
                worldPosition[b] = parentPosition + math.rotate(parentRotation, local.Position);
                worldRotation[b] = math.mul(parentRotation, local.Rotation);
                if (parent >= 0)
                    lowest = math.min(lowest, math.dot(worldPosition[b] - origin.Position, up));
            }
            if (lowest >= 0f)
                return;
            for (var b = 0; b < count; b++)
                if (blob.Bones[b].Parent < 0)
                {
                    var local = manager.GetComponentData<LocalTransform>(bones[b].Value);
                    local.Position += new float3(0f, -lowest, 0f);
                    manager.SetComponentData(bones[b].Value, local);
                }
        }

        static float RecoveryLeft(EntityManager manager, Entity rig, float pending)
        {
            if (manager.HasBuffer<TransitionIntent>(rig)
                && Inertial.AnyPending(manager.GetBuffer<TransitionIntent>(rig, true).AsNativeArray().AsReadOnlySpan()))
                return pending;
            var left = 0f;
            if (manager.HasBuffer<BoneTransition>(rig))
                foreach (var transition in manager.GetBuffer<BoneTransition>(rig, true))
                    left = math.max(left, Inertial.Length(transition.Offset) - transition.Elapsed);
            return left;
        }

        static void WriteBack(EntityManager manager, Entity rig, float dt)
        {
            var skeleton = manager.GetComponentData<Rig>(rig).Value;
            if (!skeleton.IsCreated)
                return;
            var bones = manager.GetBuffer<BoneEntity>(rig).ToNativeArray(Allocator.Temp);
            var bodies = manager.GetBuffer<RagdollBody>(rig).ToNativeArray(Allocator.Temp);
            ref var blob = ref skeleton.Value;
            var count = math.min(bones.Length, blob.Bones.Length);
            var bodyOfBone = new NativeArray<Entity>(count, Allocator.Temp);
            for (var role = 0; role < bodies.Length; role++)
                if (bodies[role].BoneIndex >= 0 && bodies[role].BoneIndex < count)
                    bodyOfBone[bodies[role].BoneIndex] = bodies[role].Body;
            var origin = manager.GetComponentData<LocalToWorld>(rig);
            var originRotation = math.normalize(origin.Rotation);
            var worldPosition = new NativeArray<float3>(count, Allocator.Temp);
            var worldRotation = new NativeArray<quaternion>(count, Allocator.Temp);
            var pelvisBone = -1;
            var pelvisBody = Entity.Null;
            for (var role = 0; role < bodies.Length; role++)
                if (bodies[role].BoneIndex >= 0 && bodies[role].BoneIndex < count && bodies[role].ParentRole < 0)
                {
                    pelvisBone = bodies[role].BoneIndex;
                    pelvisBody = bodies[role].Body;
                }
            if (pelvisBone < 0)
                return;
            for (var b = 0; b < count; b++)
            {
                var parent = blob.Bones[b].Parent;
                var parentPosition = parent < 0 ? origin.Position : worldPosition[parent];
                var parentRotation = parent < 0 ? originRotation : worldRotation[parent];
                var local = manager.GetComponentData<LocalTransform>(bones[b].Value);
                worldPosition[b] = parentPosition + math.rotate(parentRotation, local.Position);
                worldRotation[b] = math.mul(parentRotation, local.Rotation);
            }
            var offset = manager.GetComponentData<LocalTransform>(pelvisBody).Position - worldPosition[pelvisBone];
            for (var b = 0; b < count; b++)
            {
                var parent = blob.Bones[b].Parent;
                var parentPosition = parent < 0 ? origin.Position : worldPosition[parent];
                var parentRotation = parent < 0 ? originRotation : worldRotation[parent];
                var local = manager.GetComponentData<LocalTransform>(bones[b].Value);
                if (parent < 0)
                {
                    local.Position += math.rotate(math.inverse(originRotation), offset);
                    manager.SetComponentData(bones[b].Value, local);
                }
                if (bodyOfBone[b] != Entity.Null)
                {
                    var body = manager.GetComponentData<LocalTransform>(bodyOfBone[b]);
                    local.Rotation = math.mul(math.inverse(parentRotation), body.Rotation);
                    manager.SetComponentData(bones[b].Value, local);
                    worldRotation[b] = body.Rotation;
                }
                else
                    worldRotation[b] = math.mul(parentRotation, local.Rotation);
                worldPosition[b] = parentPosition + math.rotate(parentRotation, local.Position);
            }
            Observe(manager, rig, bones, dt);
        }

        static void Observe(EntityManager manager, Entity rig, NativeArray<BoneEntity> bones, float dt)
        {
            if (!manager.HasBuffer<BoneTransition>(rig))
                return;
            var transitions = manager.GetBuffer<BoneTransition>(rig);
            var count = math.min(bones.Length, transitions.Length);
            for (var b = 0; b < count; b++)
            {
                var local = manager.GetComponentData<LocalTransform>(bones[b].Value);
                var bone = transitions[b];
                Inertial.Observe(ref bone, new BonePose { Position = local.Position, Rotation = local.Rotation, Scale = local.Scale }, dt);
                transitions[b] = bone;
            }
        }
    }
}
