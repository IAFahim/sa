using SA.Animation;
using SA.IK;
using SA.Motion.Numerics;
using Unity.Burst;
using Unity.Entities;
using Unity.Mathematics;
using Unity.Transforms;

namespace SA.Layers
{
    [BurstCompile]
    [UpdateInGroup(typeof(LayersSystemGroup))]
    [UpdateAfter(typeof(LayeredDirectorSystem))]
    public partial struct FootLockSystem : ISystem
    {
        [BurstCompile]
        public void OnUpdate(ref SystemState state)
        {
            var dt = math.clamp(SystemAPI.Time.DeltaTime, 0f, 0.1f);
            state.Dependency = new FootLockJob { DeltaTime = dt }.ScheduleParallel(state.Dependency);
        }

        [BurstCompile]
        [WithNone(typeof(RigCulled))]
        partial struct FootLockJob : IJobEntity
        {
            public float DeltaTime;

            void Execute(
                in Rig rig,
                in LocalTransform transform,
                in MotionBlackboard board,
                in MotionRigBones bones,
                in FootLockConfig cfg,
                in DynamicBuffer<ClipAsset> clips,
                in DynamicBuffer<MaskAsset> masks,
                in DynamicBuffer<ClipState> states,
                ref FootLockState lockState,
                ref DynamicBuffer<TwoBoneConstraint> constraints)
            {
                if (cfg.Enabled == 0 || !rig.Value.IsCreated || !bones.HasFeet)
                {
                    Release(ref constraints, cfg.LeftFootConstraintIndex, lockState.LeftAnchor.LockWeight);
                    Release(ref constraints, cfg.RightFootConstraintIndex, lockState.RightAnchor.LockWeight);
                    lockState.LeftAnchor = default;
                    lockState.RightAnchor = default;
                    return;
                }

                ref var rigBlob = ref rig.Value.Value;
                var clipSpan = clips.AsNativeArray().AsReadOnlySpan();
                var maskSpan = masks.AsNativeArray().AsReadOnlySpan();
                var stateSpan = states.AsNativeArray().AsReadOnlySpan();

                var leftMat = MotionPoseSampler.SampleLiveObjectPose(ref rigBlob, clipSpan, maskSpan, stateSpan, bones.LeftFootBone);
                var rightMat = MotionPoseSampler.SampleLiveObjectPose(ref rigBlob, clipSpan, maskSpan, stateSpan, bones.RightFootBone);
                var leftWorld = transform.TransformPoint(leftMat.c3);
                var rightWorld = transform.TransformPoint(rightMat.c3);

                var leftYielded = HasActiveExternalReach(constraints, cfg.LeftFootConstraintIndex, cfg.RightFootConstraintIndex);
                var rightYielded = HasActiveExternalReach(constraints, cfg.RightFootConstraintIndex, cfg.LeftFootConstraintIndex);

                var leftKneeBone = rigBlob.Bones[bones.LeftFootBone].Parent;
                var rightKneeBone = rigBlob.Bones[bones.RightFootBone].Parent;
                var forwardPole = math.mul(transform.Rotation, new float3(0f, 0f, 0.5f));
                var leftPoleWorld = (uint)leftKneeBone < (uint)rigBlob.Bones.Length
                    ? ComputeLegPoleWorld(ref rigBlob, transform, clipSpan, maskSpan, stateSpan, rigBlob.Bones[leftKneeBone].Parent, leftKneeBone, leftWorld, forwardPole)
                    : leftWorld + math.mul(transform.Rotation, new float3(0f, 0.35f, 0.5f));
                var rightPoleWorld = (uint)rightKneeBone < (uint)rigBlob.Bones.Length
                    ? ComputeLegPoleWorld(ref rigBlob, transform, clipSpan, maskSpan, stateSpan, rigBlob.Bones[rightKneeBone].Parent, rightKneeBone, rightWorld, forwardPole)
                    : rightWorld + math.mul(transform.Rotation, new float3(0f, 0.35f, 0.5f));

                if (leftYielded)
                {
                    lockState.LeftAnchor = default;
                    ApplyConstraint(ref constraints, cfg.LeftFootConstraintIndex, new Float3(leftWorld.x, leftWorld.y, leftWorld.z), leftPoleWorld, 0f);
                }
                else
                {
                    var leftPlanted = board.LeftContactWeight >= 0.5f ? (byte)1 : (byte)0;
                    var leftTarget = FootLockMath.UpdateAnchor(
                        new Float3(leftWorld.x, leftWorld.y, leftWorld.z),
                        leftPlanted,
                        DeltaTime,
                        cfg.Params,
                        ref lockState.LeftAnchor);
                    var leftIkWeight = lockState.LeftAnchor.LockWeight > 1e-4f ? 1f : 0f;
                    ApplyConstraint(ref constraints, cfg.LeftFootConstraintIndex, leftTarget, leftPoleWorld, leftIkWeight);
                }

                if (rightYielded)
                {
                    lockState.RightAnchor = default;
                    ApplyConstraint(ref constraints, cfg.RightFootConstraintIndex, new Float3(rightWorld.x, rightWorld.y, rightWorld.z), rightPoleWorld, 0f);
                }
                else
                {
                    var rightPlanted = board.RightContactWeight >= 0.5f ? (byte)1 : (byte)0;
                    var rightTarget = FootLockMath.UpdateAnchor(
                        new Float3(rightWorld.x, rightWorld.y, rightWorld.z),
                        rightPlanted,
                        DeltaTime,
                        cfg.Params,
                        ref lockState.RightAnchor);
                    var rightIkWeight = lockState.RightAnchor.LockWeight > 1e-4f ? 1f : 0f;
                    ApplyConstraint(ref constraints, cfg.RightFootConstraintIndex, rightTarget, rightPoleWorld, rightIkWeight);
                }
            }

            static void Release(ref DynamicBuffer<TwoBoneConstraint> constraints, int index, float weight)
            {
                if (!(weight > 1e-4f) || (uint)index >= (uint)constraints.Length)
                    return;
                var constraint = constraints[index];
                if (constraint.Target != Entity.Null || constraint.Pole != Entity.Null)
                    return;
                constraint.Weight = 0f;
                constraints[index] = constraint;
            }

            static bool HasActiveExternalReach(in DynamicBuffer<TwoBoneConstraint> constraints, int slotIndex, int otherFootSlotIndex)
            {
                if ((uint)slotIndex >= (uint)constraints.Length)
                    return false;
                var mine = constraints[slotIndex];
                if (mine.Upper == Entity.Null && mine.Middle == Entity.Null && mine.End == Entity.Null)
                    return false;

                for (var i = 0; i < constraints.Length; i++)
                {
                    if (i == slotIndex || i == otherFootSlotIndex)
                        continue;
                    var other = constraints[i];
                    var w = math.isfinite(other.Weight) ? other.Weight : 0f;
                    if (w <= 1e-4f)
                        continue;
                    if ((mine.Upper != Entity.Null && (other.Upper == mine.Upper || other.Middle == mine.Upper || other.End == mine.Upper))
                        || (mine.Middle != Entity.Null && (other.Upper == mine.Middle || other.Middle == mine.Middle || other.End == mine.Middle))
                        || (mine.End != Entity.Null && (other.Upper == mine.End || other.Middle == mine.End || other.End == mine.End)))
                        return true;
                }
                return false;
            }

            static float3 ComputeLegPoleWorld(
                ref RigBlob rigBlob,
                in LocalTransform transform,
                System.ReadOnlySpan<ClipAsset> clips,
                System.ReadOnlySpan<MaskAsset> masks,
                System.ReadOnlySpan<ClipState> states,
                int hipBone,
                int kneeBone,
                in float3 footWorld,
                in float3 forwardPole)
            {
                var kneeWorld = transform.TransformPoint(MotionPoseSampler.SampleLiveObjectPose(ref rigBlob, clips, masks, states, kneeBone).c3);
                if ((uint)hipBone >= (uint)rigBlob.Bones.Length)
                    return kneeWorld + forwardPole;

                var hipWorld = transform.TransformPoint(MotionPoseSampler.SampleLiveObjectPose(ref rigBlob, clips, masks, states, hipBone).c3);
                var toFoot = footWorld - hipWorld;
                var lenSq = math.lengthsq(toFoot);
                if (lenSq <= 1e-6f)
                    return kneeWorld + forwardPole;

                var toKnee = kneeWorld - hipWorld;
                var perp = toKnee - toFoot * (math.dot(toKnee, toFoot) / lenSq);
                var perpLenSq = math.lengthsq(perp);
                if (perpLenSq <= 1e-6f)
                    return kneeWorld + forwardPole;

                return kneeWorld + perp * (0.5f * math.rsqrt(perpLenSq));
            }

            static void ApplyConstraint(ref DynamicBuffer<TwoBoneConstraint> constraints, int idx, in Float3 target, in float3 poleWorld, float weight)
            {
                if ((uint)idx >= (uint)constraints.Length)
                    return;
                var c = constraints[idx];
                c.Target = Entity.Null;
                c.Pole = Entity.Null;
                c.Position = new float3(target.X, target.Y, target.Z);
                c.PolePosition = poleWorld;
                c.Weight = math.saturate(weight);
                constraints[idx] = c;
            }
        }
    }
}
