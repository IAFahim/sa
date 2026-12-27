using Unity.Entities;
using Unity.Mathematics;
using Unity.Physics;

namespace SA.Reactions
{
    public enum RagdollMode : byte { Tracking, Limp, GetUp }

    public struct Ragdoll : IComponentData
    {
        public RagdollMode Mode;
        public float Strength;
        public float MaxStrength;
        public float Timer;
        public float RecoverRate;
        public float LimpSeconds;
        public float LimpImpulse;
        public float LimpTone;
        public float StrengthLossPerImpulse;
        public float StandHeight;
        public float BlendSeconds;
        public float BlendLeft;
        public byte Spawned;
        public byte JointMode;
    }

    public enum GetUpDecision : byte { None, GettingUp, Finished, FaceDown, OnItsSide, NoFit, Unsupported, Interrupted, KnockedDown, NonUnitScale }

    public struct RagdollGetUp : IComponentData
    {
        public uint Clip;
        public uint Stand;
        public Wrap StandWrap;
        public float MaxRootMove;
        public float MaxPelvisHeightError;
        public float MinUpAgreement;
        public GetUpDecision Decision;
        public float UpAgreement;
        public float RootMove;
        public float Turn;
        public float PelvisHeightError;
        internal float MotionStartPhase;
        public byte Warned;
    }

    public struct BalanceControl : IComponentData
    {
        public byte Enabled;
        public byte Ready;
        public byte Decision;
        public byte FootContacts;
        public float Margin;
        public float DistanceLeft;
        public float DistanceRight;
    }

    [InternalBufferCapacity(0)]
    public struct RagdollRoleSpec : IBufferElementData
    {
        public Entity Bone;
        public int Role;
        public int ParentRole;
        public BlobAssetReference<Collider> Shape;
        public float Mass;
        public float3 AnchorInParent;
        public quaternion JointFrameInParent;
        public quaternion JointFrameInChild;
        public float ConeAngle;
        public float2 PlaneRange;
        public float2 TwistRange;
        public float Frequency;
        public float DampingRatio;
        public float MaxTorque;
        public float TrackGain;
    }

    [InternalBufferCapacity(0)]
    public struct RagdollBody : IBufferElementData
    {
        public Entity Body;
        public int BoneIndex;
        public int ParentRole;
    }

    [InternalBufferCapacity(2)]
    public struct RagdollHit : IBufferElementData
    {
        public int Role;
        public float3 Impulse;
        public float3 Point;
    }

    public struct RagdollOwner : IComponentData
    {
        public Entity Rig;
        public int Role;
    }
}
