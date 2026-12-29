using System;
using System.Runtime.InteropServices;
using SA.Motion.Numerics;

namespace SA.Animation
{
    [Serializable]
    [StructLayout(LayoutKind.Sequential)]
    public struct FootLockParams
    {
        public float SpeedLockThreshold;
        public float SpeedUnlockThreshold;
        public float HeightLockThreshold;
        public float MaxStretchMeters;
        public float UnlockBlendSeconds;
        public float MaxPelvisDrop;
        public float PelvisSmoothHalfLife;

        public static FootLockParams Default => new FootLockParams
        {
            SpeedLockThreshold = 0.35f,
            SpeedUnlockThreshold = 0.65f,
            HeightLockThreshold = 0.14f,
            MaxStretchMeters = 0.25f,
            UnlockBlendSeconds = 0.12f,
            MaxPelvisDrop = 0.38f,
            PelvisSmoothHalfLife = 0.08f
        };
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct FootAnchorState
    {
        public Float3 AnchorPos;
        public float LockWeight;
        public byte Locked;
    }

    public static class FootLockMath
    {
        public static byte DetectContact(float footSpeed, float footHeightAboveRoot, byte wasPlanted, in FootLockParams cfg)
        {
            if (!Scalar.IsFinite(footSpeed) || !Scalar.IsFinite(footHeightAboveRoot))
                return 0;

            var lockSpeed = cfg.SpeedLockThreshold > 0f && Scalar.IsFinite(cfg.SpeedLockThreshold) ? cfg.SpeedLockThreshold : 0.35f;
            var unlockSpeed = cfg.SpeedUnlockThreshold > lockSpeed && Scalar.IsFinite(cfg.SpeedUnlockThreshold) ? cfg.SpeedUnlockThreshold : lockSpeed * 1.5f;
            var lockHeight = cfg.HeightLockThreshold > 0f && Scalar.IsFinite(cfg.HeightLockThreshold) ? cfg.HeightLockThreshold : 0.14f;
            var unlockHeight = lockHeight * 1.5f;

            if (wasPlanted != 0)
                return footSpeed <= unlockSpeed && footHeightAboveRoot <= unlockHeight ? (byte)1 : (byte)0;

            return footSpeed <= lockSpeed && footHeightAboveRoot <= lockHeight ? (byte)1 : (byte)0;
        }

        public static Float3 UpdateAnchor(
            in Float3 animFootWorld,
            byte wantPlanted,
            float deltaSeconds,
            in FootLockParams cfg,
            ref FootAnchorState state)
        {
            if (!animFootWorld.IsFinite)
                return Float3.Zero;

            var maxStretch = cfg.MaxStretchMeters > 0f && Scalar.IsFinite(cfg.MaxStretchMeters) ? cfg.MaxStretchMeters : 0.25f;
            var blendSec = cfg.UnlockBlendSeconds > 1e-4f && Scalar.IsFinite(cfg.UnlockBlendSeconds) ? cfg.UnlockBlendSeconds : 0.12f;
            var dt = deltaSeconds > 0f && Scalar.IsFinite(deltaSeconds) ? deltaSeconds : 0f;

            if (wantPlanted != 0)
            {
                state.AnchorPos = state.Locked == 0
                    ? (state.LockWeight > 1e-4f
                        ? ClampToMaxStretch(animFootWorld, Lerp3(animFootWorld, state.AnchorPos, state.LockWeight), maxStretch)
                        : animFootWorld)
                    : ClampToMaxStretch(animFootWorld, state.AnchorPos, maxStretch);
                state.Locked = 1;
                state.LockWeight = 1f;
                return state.AnchorPos;
            }

            state.Locked = 0;
            if (state.LockWeight <= 1e-4f || dt <= 0f)
            {
                if (dt > 0f)
                {
                    state.LockWeight = 0f;
                    state.AnchorPos = animFootWorld;
                }
                return state.LockWeight > 1e-4f
                    ? ClampToMaxStretch(animFootWorld, Lerp3(animFootWorld, state.AnchorPos, state.LockWeight), maxStretch)
                    : animFootWorld;
            }

            var nextWeight = state.LockWeight - dt / blendSec;
            if (nextWeight <= 1e-4f)
            {
                state.LockWeight = 0f;
                state.AnchorPos = animFootWorld;
                return animFootWorld;
            }

            state.LockWeight = nextWeight;
            return ClampToMaxStretch(animFootWorld, Lerp3(animFootWorld, state.AnchorPos, state.LockWeight), maxStretch);
        }

        static Float3 ClampToMaxStretch(in Float3 animFootWorld, in Float3 candidate, float maxStretch)
        {
            var delta = candidate - animFootWorld;
            var dist = delta.Length;
            if (dist > maxStretch && dist > 1e-6f)
                return animFootWorld + delta * (maxStretch / dist);
            return candidate;
        }

        public static Float3 ClampRootOffset(in Float3 animRootPos, in Float3 simCapsulePos, float maxPlanarOffsetMeters)
        {
            if (!animRootPos.IsFinite || !simCapsulePos.IsFinite)
                return simCapsulePos.IsFinite ? simCapsulePos : Float3.Zero;

            var maxOffset = maxPlanarOffsetMeters >= 0f && Scalar.IsFinite(maxPlanarOffsetMeters) ? maxPlanarOffsetMeters : 0f;
            var dx = animRootPos.X - simCapsulePos.X;
            var dz = animRootPos.Z - simCapsulePos.Z;
            var distSq = dx * dx + dz * dz;
            if (distSq <= maxOffset * maxOffset)
                return animRootPos;
            if (maxOffset <= 1e-6f)
                return new Float3(simCapsulePos.X, animRootPos.Y, simCapsulePos.Z);
            var scale = maxOffset / (float)Math.Sqrt(distSq);
            return new Float3(simCapsulePos.X + dx * scale, animRootPos.Y, simCapsulePos.Z + dz * scale);
        }

        static Float3 Lerp3(in Float3 a, in Float3 b, float t) =>
            new Float3(a.X + (b.X - a.X) * t, a.Y + (b.Y - a.Y) * t, a.Z + (b.Z - a.Z) * t);
    }
}
