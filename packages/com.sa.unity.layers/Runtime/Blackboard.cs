using System;
using SA.Animation;
using Unity.Entities;
using Unity.Mathematics;

namespace SA.Layers
{
    [UpdateInGroup(typeof(SimulationSystemGroup))]
    [UpdateBefore(typeof(AnimationSystemGroup))]
    public partial class LayersSystemGroup : ComponentSystemGroup
    {
    }

    [Flags]
    public enum MotionTagFlags : uint
    {
        None = 0u,
        Grounded = 1u << 0,
        Crouched = 1u << 1,
        Aiming = 1u << 2,
        Cover = 1u << 3,
        Sprinting = 1u << 4,
        Injured = 1u << 5,
        Armed = 1u << 6,
        InWater = 1u << 7,
        Vehicle = 1u << 8,
        Airborne = 1u << 9,
        Custom0 = 1u << 10
    }

    public struct MotionRigBones : IComponentData
    {
        public int RootBone;
        public int PelvisBone;
        public int LeftFootBone;
        public int RightFootBone;
        public int ChestBone;

        public static MotionRigBones Invalid => new MotionRigBones
        {
            RootBone = -1,
            PelvisBone = -1,
            LeftFootBone = -1,
            RightFootBone = -1,
            ChestBone = -1
        };

        public bool HasFeet => LeftFootBone >= 0 && RightFootBone >= 0;
    }

    public struct MotionQueryBudget : IComponentData
    {
        public float QueryIntervalSeconds;
        public float ForceSearchTurnRadians;
        public float ForceSearchSpeedDelta;
        public byte BudgetGroupCount;
        public byte BudgetGroupIndex;
        public uint FrameCounter;
        public float LastSearchDesiredSpeed;
        public float LastSearchDesiredFacing;
        public uint LastSearchRequiredTags;
        public uint LastSearchForbiddenTags;
        public int LastCandidateIndex;

        public static MotionQueryBudget Default => new MotionQueryBudget
        {
            QueryIntervalSeconds = 0.08f,
            ForceSearchTurnRadians = 0.45f,
            ForceSearchSpeedDelta = 1.5f,
            BudgetGroupCount = 1,
            BudgetGroupIndex = 0,
            LastCandidateIndex = -1
        };
    }

    public struct MotionDatabaseBlob
    {
        public BlobArray<MotionFeatureDescriptor> Features;
        public BlobArray<MotionFeature32> StandardizedFeatures;
        public BlobArray<MotionFrameMeta> FrameMeta;
        public BlobArray<MotionBvhNode> BvhNodes;
        public MotionFeature32 Mean;
        public MotionFeature32 InvStd;
        public float3 Horizons;
        public MotionRigBones RigBones;
        public MotionDatabaseWeights DefaultWeights;
    }

    public struct MotionDatabaseRef : IComponentData
    {
        public BlobAssetReference<MotionDatabaseBlob> Value;
        public MotionFeatureWeights Weights;
        public float QueryIntervalSeconds;
        public MotionDatabaseWeights DatabaseWeights;
    }

    public struct PoseDatabaseBlob
    {
        public BlobArray<PoseFeature14> Entries;
        public BlobArray<int> BoneIndices;
    }

    public struct PoseDatabaseRef : IComponentData
    {
        public BlobAssetReference<PoseDatabaseBlob> Value;
        public float PositionWeight;
        public float VelocityWeight;
        public float MainFlagPenalty;
        public float LimbFlagPenalty;

        public static PoseDatabaseRef Default => new PoseDatabaseRef
        {
            PositionWeight = 1f,
            VelocityWeight = 0.25f,
            MainFlagPenalty = 25f,
            LimbFlagPenalty = 2f
        };
    }

    public struct PoseRecoveryConfig : IComponentData
    {
        public float VelToleranceSq;
        public float AngVelToleranceSq;
        public float MotionlessSeconds;
        public float BlendSeconds;
        public float RecoveryHandoffPhase;
        public float MotionlessTimer;
        public byte TargetLayer;
        public byte Triggered;
        public byte Enabled;

        public static PoseRecoveryConfig Default => new PoseRecoveryConfig
        {
            VelToleranceSq = 0.20f,
            AngVelToleranceSq = 0.50f,
            MotionlessSeconds = 0.60f,
            BlendSeconds = 0.25f,
            RecoveryHandoffPhase = 0.95f,
            MotionlessTimer = 0f,
            TargetLayer = 0,
            Triggered = 0,
            Enabled = 1
        };
    }

    public struct FootLockConfig : IComponentData
    {
        public FootLockParams Params;
        public int LeftFootConstraintIndex;
        public int RightFootConstraintIndex;
        public byte Enabled;

        public static FootLockConfig Default => new FootLockConfig
        {
            Params = FootLockParams.Default,
            LeftFootConstraintIndex = 0,
            RightFootConstraintIndex = 1,
            Enabled = 1
        };
    }

    public struct FootLockState : IComponentData
    {
        public FootAnchorState LeftAnchor;
        public FootAnchorState RightAnchor;
        public float PelvisDropOffset;
    }

    public struct MotionBlackboard : IComponentData
    {
        public float2 MoveInput;
        public float DesiredSpeed;
        public float DesiredFacingRadians;
        public float HalfLifeSeconds;
        public uint RequiredTags;
        public uint ForbiddenTags;
        public uint TimelineRequiredTags;
        public uint TimelineForbiddenTags;
        public float HitReactionWeight;
        public float TimelineHitReactionWeight;
        public float FullBodyActionWeight;
        public float TimelineFullBodyActionWeight;
        public byte RagdollOverride;
        public byte PauseMotionMatching;
        public byte ActiveMirrored;

        public float2 PlanarVelocity;
        public float2 VelocityRate;
        public float FacingRadians;
        public float FacingRate;
        public float TurnAngleRadians;

        public TrajectoryPoint HorizonNear;
        public TrajectoryPoint HorizonMid;
        public TrajectoryPoint HorizonFar;

        public float CyclePhase;
        public float LeftContactWeight;
        public float RightContactWeight;
        public StanceFoot Stance;
        public ProportionScale Proportions;

        public int ActiveClipIndex;
        public int ActiveCandidateIndex;
        public float ActiveClipTime;
        public float SearchTimer;
        public uint TransitionKey;
        public uint CommandSequence;
        public ClipId RecoveryClip;
        public byte RecoveryActive;
        public byte RecoveryLayer;

        public static MotionBlackboard Default => new MotionBlackboard
        {
            HalfLifeSeconds = 0.16f,
            Proportions = ProportionScale.Identity,
            Stance = StanceFoot.Both,
            ActiveClipIndex = -1,
            ActiveCandidateIndex = -1,
            RecoveryClip = ClipId.None
        };
    }

    [InternalBufferCapacity(8)]
    public struct LayerCommand : IBufferElementData
    {
        public AnimationLayerSlot Slot;
        public ClipId Clip;
        public LayerMaskMode MaskMode;
        public global::SA.ClipMode Mode;
        public global::SA.Wrap Wrap;
        public float Weight;
        public float BlendSeconds;
        public float Speed;
        public float TargetPhase;
        public byte SeekPhase;
        public uint CommandToken;
        public uint AppliedToken;
        public byte Synced;
        public byte Mirror;
        public byte Active;
        public byte Clear;
    }

    public struct MotionWarpTarget : IComponentData, IEnableableComponent
    {
        public float3 TargetPosition;
        public quaternion TargetRotation;
        public byte WatchLayer;
        public ClipId WatchClip;
        public float StartPhase;
        public float EndPhase;
        public float MaxTranslationPerStep;
        public byte WarpTranslation;
        public byte WarpRotation;
        public byte PreserveVerticalOffset;
        public float PreviousPhase;
        public float PreviousStepAdvance;
        public uint LastTimelineClipRestart;
        public uint LastLayeredSlotRestart;
        public uint LastScrubApplied;
        public byte Initialized;
    }
}
