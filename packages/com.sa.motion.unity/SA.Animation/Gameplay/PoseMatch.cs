using System;
using System.Runtime.InteropServices;
using SA.Motion.Numerics;

namespace SA.Animation
{
    [Flags]
    public enum StandardPoseMainFlags : uint
    {
        None = 0,
        Standing = 1u << 0,
        Crouch = 1u << 1,
        SitOnGround = 1u << 2,
        LyingFront = 1u << 3,
        LyingBack = 1u << 4,
        LyingSideL = 1u << 5,
        LyingSideR = 1u << 6
    }

    [Flags]
    public enum StandardPoseLimbFlags : uint
    {
        None = 0,
        Neutral = 1u << 0,
        LeftFootForward = 1u << 1,
        RightFootForward = 1u << 2,
        LeftArmUp = 1u << 3,
        RightArmUp = 1u << 4
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct PoseVec14
    {
        public Float3 B0;
        public Float3 B1;
        public Float3 B2;
        public Float3 B3;
        public Float3 B4;
        public Float3 B5;
        public Float3 B6;
        public Float3 B7;
        public Float3 B8;
        public Float3 B9;
        public Float3 B10;
        public Float3 B11;
        public Float3 B12;
        public Float3 B13;

        public Float3 Get(int index) => index switch
        {
            0 => B0,
            1 => B1,
            2 => B2,
            3 => B3,
            4 => B4,
            5 => B5,
            6 => B6,
            7 => B7,
            8 => B8,
            9 => B9,
            10 => B10,
            11 => B11,
            12 => B12,
            13 => B13,
            _ => Float3.Zero
        };

        public void Set(int index, in Float3 value)
        {
            var s = new Float3(Scalar.Finite(value.X), Scalar.Finite(value.Y), Scalar.Finite(value.Z));
            switch (index)
            {
                case 0: B0 = s; break;
                case 1: B1 = s; break;
                case 2: B2 = s; break;
                case 3: B3 = s; break;
                case 4: B4 = s; break;
                case 5: B5 = s; break;
                case 6: B6 = s; break;
                case 7: B7 = s; break;
                case 8: B8 = s; break;
                case 9: B9 = s; break;
                case 10: B10 = s; break;
                case 11: B11 = s; break;
                case 12: B12 = s; break;
                case 13: B13 = s; break;
            }
        }
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct PoseFeature14
    {
        public const int MaxBones = 14;

        public PoseVec14 Positions;
        public PoseVec14 Velocities;
        public byte BoneCount;
        public byte HasVelocities;
        public ushort ValidBoneMask;
        public StandardPoseMainFlags MainFlags;
        public StandardPoseLimbFlags LimbFlags;
        public int ClipIndex;
        public float ClipTimeSeconds;
        public float NormalizedPhase;
        public uint Tags;

        public Float3 GetPosition(int index) => Positions.Get(index);

        public void SetPosition(int index, in Float3 pos) => Positions.Set(index, pos);

        public Float3 GetVelocity(int index) => Velocities.Get(index);

        public void SetVelocity(int index, in Float3 vel) => Velocities.Set(index, vel);
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct PoseMatchResult
    {
        public int CandidateIndex;
        public int ClipIndex;
        public float ClipTimeSeconds;
        public float NormalizedPhase;
        public float Cost;
        public byte Found;
    }

    public static class PoseMatch
    {
        public static void ClassifyPose(
            in Float3 pelvisPos,
            in Float3 pelvisForward,
            in Float3 pelvisRight,
            in Float3 headPos,
            in Float3 leftFootPos,
            in Float3 rightFootPos,
            in Float3 leftHandPos,
            in Float3 rightHandPos,
            in Float3 leftShoulderPos,
            in Float3 rightShoulderPos,
            out StandardPoseMainFlags mainFlags,
            out StandardPoseLimbFlags limbFlags)
        {
            mainFlags = StandardPoseMainFlags.Standing;
            limbFlags = StandardPoseLimbFlags.Neutral;

            var spine = headPos - pelvisPos;
            var spineLen = spine.Length;
            var torsoUpDot = spineLen > 1e-4f ? spine.Y / spineLen : 1f;

            if (torsoUpDot < 0.42f)
            {
                var fwdLen = pelvisForward.Length;
                var rightLen = pelvisRight.Length;
                var fwdUp = fwdLen > 1e-4f ? pelvisForward.Y / fwdLen : 0f;
                var rightUp = rightLen > 1e-4f ? pelvisRight.Y / rightLen : 0f;
                if (Scalar.Abs(fwdUp) >= Scalar.Abs(rightUp))
                    mainFlags = fwdUp >= 0f ? StandardPoseMainFlags.LyingBack : StandardPoseMainFlags.LyingFront;
                else
                    mainFlags = rightUp >= 0f ? StandardPoseMainFlags.LyingSideL : StandardPoseMainFlags.LyingSideR;
            }
            else
            {
                var footY = Scalar.Min(leftFootPos.Y, rightFootPos.Y);
                var hipHeight = pelvisPos.Y - footY;
                if (hipHeight < 0.42f)
                    mainFlags = StandardPoseMainFlags.SitOnGround;
                else if (hipHeight < 0.72f)
                    mainFlags = StandardPoseMainFlags.Crouch;
                else
                    mainFlags = StandardPoseMainFlags.Standing;
            }

            var flatFwd = new Float2(pelvisForward.X, pelvisForward.Z);
            var flatFwdLen = flatFwd.Length;
            var fwdDir = flatFwdLen > 1e-4f ? new Float2(flatFwd.X / flatFwdLen, flatFwd.Y / flatFwdLen) : new Float2(0f, 1f);

            var lFootFlat = new Float2(leftFootPos.X - pelvisPos.X, leftFootPos.Z - pelvisPos.Z);
            var rFootFlat = new Float2(rightFootPos.X - pelvisPos.X, rightFootPos.Z - pelvisPos.Z);
            var lProj = Float2.Dot(lFootFlat, fwdDir);
            var rProj = Float2.Dot(rFootFlat, fwdDir);
            if (lProj - rProj > 0.14f)
                limbFlags = StandardPoseLimbFlags.LeftFootForward;
            else if (rProj - lProj > 0.14f)
                limbFlags = StandardPoseLimbFlags.RightFootForward;

            if (leftHandPos.Y > leftShoulderPos.Y)
                limbFlags |= StandardPoseLimbFlags.LeftArmUp;
            if (rightHandPos.Y > rightShoulderPos.Y)
                limbFlags |= StandardPoseLimbFlags.RightArmUp;
        }

        public static bool UpdateSettle(
            float linearVelSq,
            float angularVelSq,
            float deltaSeconds,
            float velToleranceSq,
            float angVelToleranceSq,
            float motionlessSeconds,
            ref float motionlessTimer)
        {
            if (!Scalar.IsFinite(linearVelSq) || !Scalar.IsFinite(angularVelSq)
                || !Scalar.IsFinite(deltaSeconds) || deltaSeconds < 0f)
            {
                motionlessTimer = 0f;
                return false;
            }

            if (linearVelSq <= velToleranceSq && angularVelSq <= angVelToleranceSq)
            {
                motionlessTimer += deltaSeconds;
                var target = Scalar.IsFinite(motionlessSeconds) && motionlessSeconds > 0f ? motionlessSeconds : 0f;
                return motionlessTimer >= target;
            }

            motionlessTimer = 0f;
            return false;
        }

        public static PoseMatchResult Search(
            in PoseFeature14 query,
            ReadOnlySpan<PoseFeature14> database,
            float positionWeight = 1f,
            float velocityWeight = 0.25f,
            float mainFlagMismatchPenalty = 25f,
            float limbFlagMismatchPenalty = 2f,
            uint requiredTags = 0u,
            uint forbiddenTags = 0u)
        {
            if (database.IsEmpty)
                return default;

            var posW = Scalar.IsFinite(positionWeight) && positionWeight > 0f ? positionWeight : 0f;
            var velW = Scalar.IsFinite(velocityWeight) && velocityWeight > 0f ? velocityWeight : 0f;
            var mainPenalty = Scalar.IsFinite(mainFlagMismatchPenalty) && mainFlagMismatchPenalty > 0f ? mainFlagMismatchPenalty : 0f;
            var limbPenalty = Scalar.IsFinite(limbFlagMismatchPenalty) && limbFlagMismatchPenalty > 0f ? limbFlagMismatchPenalty : 0f;

            var qBones = (int)query.BoneCount;
            if (qBones > PoseFeature14.MaxBones)
                qBones = PoseFeature14.MaxBones;

            var bestIndex = -1;
            var bestCost = float.PositiveInfinity;

            for (var i = 0; i < database.Length; i++)
            {
                var c = database[i];
                if (!MotionMatch.MatchesTags(c.Tags, requiredTags, forbiddenTags))
                    continue;

                var cBones = (int)c.BoneCount;
                if (cBones > PoseFeature14.MaxBones)
                    cBones = PoseFeature14.MaxBones;
                var bones = qBones < cBones ? qBones : cBones;

                var posCost = 0f;
                var velCost = 0f;
                var useVel = velW > 0f && query.HasVelocities != 0 && c.HasVelocities != 0;

                for (var b = 0; b < bones; b++)
                {
                    var bit = 1u << b;
                    if (query.ValidBoneMask != 0 && (query.ValidBoneMask & bit) == 0u)
                        continue;
                    if (c.ValidBoneMask != 0 && (c.ValidBoneMask & bit) == 0u)
                        continue;
                    var qp = query.GetPosition(b);
                    var cp = c.GetPosition(b);
                    posCost += (qp - cp).LengthSquared;
                    if (useVel)
                    {
                        var qv = query.GetVelocity(b);
                        var cv = c.GetVelocity(b);
                        velCost += (qv - cv).LengthSquared;
                    }
                }

                var cost = posCost * posW + velCost * velW;
                if (query.MainFlags != StandardPoseMainFlags.None
                    && c.MainFlags != StandardPoseMainFlags.None
                    && (query.MainFlags & c.MainFlags) == 0)
                {
                    cost += mainPenalty;
                }
                if (query.LimbFlags != StandardPoseLimbFlags.None
                    && c.LimbFlags != StandardPoseLimbFlags.None
                    && query.LimbFlags != c.LimbFlags)
                {
                    var stanceMask = StandardPoseLimbFlags.Neutral | StandardPoseLimbFlags.LeftFootForward | StandardPoseLimbFlags.RightFootForward;
                    if ((query.LimbFlags & stanceMask) != (c.LimbFlags & stanceMask))
                        cost += limbPenalty;
                    if ((query.LimbFlags & StandardPoseLimbFlags.LeftArmUp) != (c.LimbFlags & StandardPoseLimbFlags.LeftArmUp))
                        cost += limbPenalty * 0.5f;
                    if ((query.LimbFlags & StandardPoseLimbFlags.RightArmUp) != (c.LimbFlags & StandardPoseLimbFlags.RightArmUp))
                        cost += limbPenalty * 0.5f;
                }

                if (Scalar.IsFinite(cost) && cost < bestCost)
                {
                    bestCost = cost;
                    bestIndex = i;
                }
            }

            if (bestIndex < 0)
                return default;

            var chosen = database[bestIndex];
            return new PoseMatchResult
            {
                CandidateIndex = bestIndex,
                ClipIndex = chosen.ClipIndex,
                ClipTimeSeconds = chosen.ClipTimeSeconds,
                NormalizedPhase = chosen.NormalizedPhase,
                Cost = bestCost,
                Found = 1
            };
        }
    }
}
