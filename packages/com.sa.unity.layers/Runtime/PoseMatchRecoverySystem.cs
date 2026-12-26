using System;
using SA.Animation;
using SA.Motion.Numerics;
using SA.Reactions;
using Unity.Burst;
using Unity.Collections;
using Unity.Collections.LowLevel.Unsafe;
using Unity.Entities;
using Unity.Mathematics;
using Unity.Physics;
using Unity.Transforms;

namespace SA.Layers
{
    [BurstCompile]
    [UpdateInGroup(typeof(LayersSystemGroup))]
    [UpdateAfter(typeof(PostAnimBridgeSystem))]
    [UpdateBefore(typeof(MotionMatchingSystem))]
    public partial struct PoseMatchRecoverySystem : ISystem
    {
        ComponentLookup<LocalTransform> transformLookup;
        ComponentLookup<LocalToWorld> worldLookup;
        ComponentLookup<PhysicsVelocity> velocityLookup;

        [BurstCompile]
        public void OnCreate(ref SystemState state)
        {
            transformLookup = state.GetComponentLookup<LocalTransform>(true);
            worldLookup = state.GetComponentLookup<LocalToWorld>(true);
            velocityLookup = state.GetComponentLookup<PhysicsVelocity>(true);
        }

        [BurstCompile]
        public void OnUpdate(ref SystemState state)
        {
            transformLookup.Update(ref state);
            worldLookup.Update(ref state);
            velocityLookup.Update(ref state);
            var dt = math.clamp(SystemAPI.Time.DeltaTime, 0f, 0.1f);
            state.Dependency = new PoseRecoveryJob
            {
                DeltaTime = dt,
                TransformLookup = transformLookup,
                WorldLookup = worldLookup,
                VelocityLookup = velocityLookup
            }.ScheduleParallel(state.Dependency);
        }

        [BurstCompile]
        [WithNone(typeof(RigCulled))]
        unsafe partial struct PoseRecoveryJob : IJobEntity
        {
            public float DeltaTime;
            [ReadOnly] public ComponentLookup<LocalTransform> TransformLookup;
            [ReadOnly] public ComponentLookup<LocalToWorld> WorldLookup;
            [ReadOnly] public ComponentLookup<PhysicsVelocity> VelocityLookup;

            void Execute(
                ref Ragdoll ragdoll,
                ref PoseRecoveryConfig cfg,
                ref MotionBlackboard board,
                in PoseDatabaseRef db,
                in DynamicBuffer<RagdollBody> bodies,
                in DynamicBuffer<ClipAsset> clips,
                in DynamicBuffer<ClipState> states,
                ref DynamicBuffer<LayerCommand> commands)
            {
                if (cfg.Enabled == 0 || ragdoll.Spawned == 0 || bodies.Length == 0 || !db.Value.IsCreated)
                    return;

                if (ragdoll.Mode != RagdollMode.Limp)
                {
                    cfg.Triggered = 0;
                    if (board.RecoveryActive != 0)
                    {
                        if (HasPendingCommand(commands, board.RecoveryLayer, board.RecoveryClip))
                            return;
                        var handoff = cfg.RecoveryHandoffPhase > 0f && cfg.RecoveryHandoffPhase <= 1f ? cfg.RecoveryHandoffPhase : 0.95f;
                        var recIdx = Playback.Find(states, board.RecoveryLayer, board.RecoveryClip);
                        var done = recIdx < 0
                            || Playback.HasFinished(states, board.RecoveryLayer, board.RecoveryClip)
                            || Playback.NormalizedTime(states, board.RecoveryLayer, board.RecoveryClip) >= handoff;
                        if (done)
                        {
                            board.RecoveryActive = 0;
                            board.RecoveryClip = ClipId.None;
                            if (board.RecoveryLayer == (byte)AnimationLayerSlot.Locomotion)
                            {
                                board.ActiveClipIndex = -1;
                                board.ActiveCandidateIndex = -1;
                                board.SearchTimer = 0f;
                            }
                        }
                    }
                    return;
                }

                board.RecoveryActive = 0;
                board.RecoveryClip = ClipId.None;
                if (cfg.Triggered != 0)
                    return;

                ref var blob = ref db.Value.Value;
                if (blob.Entries.Length == 0 || blob.BoneIndices.Length == 0)
                    return;

                var pelvisEntity = FindBodyExact(bodies, blob.BoneIndices[0]);
                if (pelvisEntity == Entity.Null)
                    return;
                var linVelSq = 0f;
                var angVelSq = 0f;
                if (VelocityLookup.HasComponent(pelvisEntity))
                {
                    var pv = VelocityLookup[pelvisEntity];
                    linVelSq = math.lengthsq(pv.Linear);
                    angVelSq = math.lengthsq(pv.Angular);
                }

                if (!PoseMatch.UpdateSettle(
                    linVelSq,
                    angVelSq,
                    DeltaTime,
                    cfg.VelToleranceSq,
                    cfg.AngVelToleranceSq,
                    cfg.MotionlessSeconds,
                    ref cfg.MotionlessTimer))
                {
                    return;
                }

                GetBodyPose(pelvisEntity, TransformLookup, WorldLookup, out var pelvisPos, out var pelvisRot);
                var pelvisForward = math.mul(pelvisRot, new float3(0f, 0f, 1f));
                var pelvisRight = math.mul(pelvisRot, new float3(1f, 0f, 0f));

                Entity headEntity;
                Entity leftFootEntity;
                Entity rightFootEntity;
                var leftHandEntity = Entity.Null;
                var rightHandEntity = Entity.Null;
                var leftShoulderEntity = Entity.Null;
                var rightShoulderEntity = Entity.Null;

                if (bodies.Length >= 15)
                {
                    headEntity = bodies[2].Body;
                    leftShoulderEntity = bodies[3].Body;
                    rightShoulderEntity = bodies[4].Body;
                    leftHandEntity = bodies[7].Body;
                    rightHandEntity = bodies[8].Body;
                    leftFootEntity = bodies[13].Body;
                    rightFootEntity = bodies[14].Body;
                }
                else
                {
                    headEntity = blob.BoneIndices.Length > 1 ? FindBodyExact(bodies, blob.BoneIndices[1]) : Entity.Null;
                    leftFootEntity = blob.BoneIndices.Length > 2 ? FindBodyExact(bodies, blob.BoneIndices[2]) : Entity.Null;
                    rightFootEntity = blob.BoneIndices.Length > 3 ? FindBodyExact(bodies, blob.BoneIndices[3]) : Entity.Null;
                }

                var headPos = pelvisPos + new float3(0f, 0.5f, 0f);
                var leftFootPos = pelvisPos;
                var rightFootPos = pelvisPos;
                if (headEntity != Entity.Null)
                    GetBodyPose(headEntity, TransformLookup, WorldLookup, out headPos, out _);
                if (leftFootEntity != Entity.Null)
                    GetBodyPose(leftFootEntity, TransformLookup, WorldLookup, out leftFootPos, out _);
                if (rightFootEntity != Entity.Null)
                    GetBodyPose(rightFootEntity, TransformLookup, WorldLookup, out rightFootPos, out _);

                var leftHandPos = pelvisPos;
                var rightHandPos = pelvisPos;
                var leftShoulderPos = headPos;
                var rightShoulderPos = headPos;
                if (leftHandEntity != Entity.Null)
                    GetBodyPose(leftHandEntity, TransformLookup, WorldLookup, out leftHandPos, out _);
                if (rightHandEntity != Entity.Null)
                    GetBodyPose(rightHandEntity, TransformLookup, WorldLookup, out rightHandPos, out _);
                if (leftShoulderEntity != Entity.Null)
                    GetBodyPose(leftShoulderEntity, TransformLookup, WorldLookup, out leftShoulderPos, out _);
                if (rightShoulderEntity != Entity.Null)
                    GetBodyPose(rightShoulderEntity, TransformLookup, WorldLookup, out rightShoulderPos, out _);

                PoseMatch.ClassifyPose(
                    ToF3(pelvisPos),
                    ToF3(pelvisForward),
                    ToF3(pelvisRight),
                    ToF3(headPos),
                    ToF3(leftFootPos),
                    ToF3(rightFootPos),
                    ToF3(leftHandPos),
                    ToF3(rightHandPos),
                    ToF3(leftShoulderPos),
                    ToF3(rightShoulderPos),
                    out var mainFlags,
                    out var limbFlags);

                var pelvisAffine = PoseAlgebra.Affine(new BonePose { Position = pelvisPos, Rotation = pelvisRot, Scale = new float3(1f) });
                var yaw = MotionPoseSampler.PlanarHeadingRadians(pelvisAffine);

                var count = math.min(PoseFeature14.MaxBones, blob.BoneIndices.Length);
                var query = new PoseFeature14
                {
                    BoneCount = (byte)count,
                    HasVelocities = 0,
                    MainFlags = mainFlags,
                    LimbFlags = limbFlags
                };

                var anyVelocity = false;
                ushort validMask = 0;
                for (var b = 0; b < count; b++)
                {
                    var boneIndex = blob.BoneIndices[b];
                    var body = FindBodyExact(bodies, boneIndex);
                    if (body == Entity.Null)
                        continue;
                    validMask |= (ushort)(1u << b);
                    GetBodyPose(body, TransformLookup, WorldLookup, out var bPos, out _);
                    var local = MotionPoseSampler.ToPlanarRootLocal(bPos, pelvisPos, yaw);
                    query.SetPosition(b, local);
                    if (VelocityLookup.HasComponent(body))
                    {
                        var v = VelocityLookup[body].Linear;
                        query.SetVelocity(b, MotionPoseSampler.RotateDirToPlanarRootLocal(v, yaw));
                        anyVelocity = true;
                    }
                }
                if (validMask == 0u)
                    return;
                query.ValidBoneMask = validMask;
                if (anyVelocity)
                    query.HasVelocities = 1;

                var dbSpan = new ReadOnlySpan<PoseFeature14>(UnsafeUtility.AddressOf(ref blob.Entries[0]), blob.Entries.Length);
                var posW = db.PositionWeight > 0f ? db.PositionWeight : 1f;
                var velW = db.VelocityWeight >= 0f ? db.VelocityWeight : 0.25f;
                var mainPen = db.MainFlagPenalty > 0f ? db.MainFlagPenalty : 25f;
                var limbPen = db.LimbFlagPenalty > 0f ? db.LimbFlagPenalty : 2f;

                var match = PoseMatch.Search(query, dbSpan, posW, velW, mainPen, limbPen);
                if (match.Found == 0 || (uint)match.ClipIndex >= (uint)clips.Length)
                    return;

                var clipSpan = clips.AsNativeArray().AsReadOnlySpan();
                var clip = Names.ClipAt(clipSpan, match.ClipIndex);
                if (clip.IsNone || !clipSpan[match.ClipIndex].Value.IsCreated)
                    return;

                var blend = cfg.BlendSeconds > 0f ? cfg.BlendSeconds : 0.25f;
                ragdoll.Mode = RagdollMode.Tracking;
                ragdoll.Timer = 0f;
                ragdoll.Strength = math.max(ragdoll.Strength, 0.8f);
                ragdoll.BlendLeft = blend;
                ragdoll.BlendSeconds = blend;
                cfg.Triggered = 1;
                cfg.MotionlessTimer = 0f;
                board.RagdollOverride = 0;
                board.RecoveryActive = 1;
                board.RecoveryClip = clip;
                board.RecoveryLayer = cfg.TargetLayer;
                if (cfg.TargetLayer == (byte)AnimationLayerSlot.Locomotion)
                {
                    board.ActiveClipIndex = match.ClipIndex;
                    board.ActiveCandidateIndex = -1;
                    board.ActiveClipTime = match.ClipTimeSeconds;
                    board.ActiveMirrored = 0;
                    board.LeftContactWeight = 0f;
                    board.RightContactWeight = 0f;
                    board.SearchTimer = math.max(board.SearchTimer, blend);
                }

                var token = ++board.CommandSequence;
                var entry = new LayerCommand
                {
                    Slot = (AnimationLayerSlot)cfg.TargetLayer,
                    Clip = clip,
                    MaskMode = LayerMaskMode.FullBody,
                    Mode = global::SA.ClipMode.Override,
                    Wrap = global::SA.Wrap.Clamp,
                    Weight = 1f,
                    BlendSeconds = blend,
                    Speed = 1f,
                    TargetPhase = match.NormalizedPhase,
                    SeekPhase = 1,
                    CommandToken = token,
                    AppliedToken = 0,
                    Synced = 0,
                    Mirror = 0,
                    Active = 1,
                    Clear = 0
                };

                Upsert(ref commands, entry);
            }

            static bool HasPendingCommand(in DynamicBuffer<LayerCommand> commands, byte layer, ClipId clip)
            {
                for (var i = 0; i < commands.Length; i++)
                {
                    var cmd = commands[i];
                    if ((byte)cmd.Slot == layer && cmd.Clip.Index == clip.Index && cmd.Active != 0 && cmd.CommandToken != cmd.AppliedToken)
                        return true;
                }
                return false;
            }

            static Entity FindBodyExact(in DynamicBuffer<RagdollBody> bodies, int boneIndex)
            {
                if (boneIndex < 0)
                    return Entity.Null;
                for (var i = 0; i < bodies.Length; i++)
                    if (bodies[i].BoneIndex == boneIndex)
                        return bodies[i].Body;
                return Entity.Null;
            }

            static void GetBodyPose(
                Entity body,
                in ComponentLookup<LocalTransform> transforms,
                in ComponentLookup<LocalToWorld> worlds,
                out float3 pos,
                out quaternion rot)
            {
                if (worlds.HasComponent(body))
                {
                    var m = worlds[body].Value;
                    pos = m.c3.xyz;
                    rot = math.normalizesafe(new quaternion((float3x3)m), quaternion.identity);
                    return;
                }
                if (transforms.HasComponent(body))
                {
                    var t = transforms[body];
                    pos = t.Position;
                    rot = t.Rotation;
                    return;
                }
                pos = float3.zero;
                rot = quaternion.identity;
            }

            static Float3 ToF3(in float3 v) => new Float3(v.x, v.y, v.z);

            static void Upsert(ref DynamicBuffer<LayerCommand> commands, in LayerCommand entry)
            {
                for (var i = 0; i < commands.Length; i++)
                {
                    if (commands[i].Slot == entry.Slot)
                    {
                        commands[i] = entry;
                        return;
                    }
                }
                commands.Add(entry);
            }
        }
    }
}
