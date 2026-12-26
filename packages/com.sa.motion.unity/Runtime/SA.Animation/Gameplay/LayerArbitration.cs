using System;
using System.Runtime.InteropServices;
using SA.Motion.Numerics;

namespace SA.Animation
{
    public enum AnimationLayerSlot : byte
    {
        Locomotion = 0,
        Action = 1,
        UpperBody = 2,
        CoverPosture = 3,
        AdditiveBreathing = 4,
        AimLookAt = 5,
        FacialSpeech = 6,
        HitReaction = 7
    }

    public enum LayerMaskMode : byte
    {
        FullBody = 0,
        UpperBody = 1,
        ArmsOnly = 2,
        HeadFace = 3,
        SpineAndUp = 4
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct LayerRequest
    {
        public AnimationLayerSlot Slot;
        public ClipIndex Clip;
        public LayerMaskMode MaskMode;
        public Wrap Wrap;
        public ClipMode BlendMode;
        public float Weight;
        public float FadeSeconds;
        public float Speed;
        public byte Synced;
        public byte Restart;
        public byte Mirror;
        public byte Active;
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct ResolvedLayerWeights
    {
        public float Slot0;
        public float Slot1;
        public float Slot2;
        public float Slot3;
        public float Slot4;
        public float Slot5;
        public float Slot6;
        public float Slot7;
        public byte ForcedActionOverride;

        public float Get(AnimationLayerSlot slot)
        {
            switch (slot)
            {
                case AnimationLayerSlot.Locomotion: return Slot0;
                case AnimationLayerSlot.Action: return Slot1;
                case AnimationLayerSlot.UpperBody: return Slot2;
                case AnimationLayerSlot.CoverPosture: return Slot3;
                case AnimationLayerSlot.AdditiveBreathing: return Slot4;
                case AnimationLayerSlot.AimLookAt: return Slot5;
                case AnimationLayerSlot.FacialSpeech: return Slot6;
                case AnimationLayerSlot.HitReaction: return Slot7;
                default: return 0f;
            }
        }

        public void Set(AnimationLayerSlot slot, float value)
        {
            switch (slot)
            {
                case AnimationLayerSlot.Locomotion: Slot0 = value; break;
                case AnimationLayerSlot.Action: Slot1 = value; break;
                case AnimationLayerSlot.UpperBody: Slot2 = value; break;
                case AnimationLayerSlot.CoverPosture: Slot3 = value; break;
                case AnimationLayerSlot.AdditiveBreathing: Slot4 = value; break;
                case AnimationLayerSlot.AimLookAt: Slot5 = value; break;
                case AnimationLayerSlot.FacialSpeech: Slot6 = value; break;
                case AnimationLayerSlot.HitReaction: Slot7 = value; break;
            }
        }
    }

    public static class LayerArbitration
    {
        public const int LayerCount = 8;

        public static ResolvedLayerWeights ResolveWeights(
            ReadOnlySpan<LayerRequest> requests,
            bool ragdollActive,
            float hitReactionWeight,
            float fullBodyActionWeight)
        {
            var resolved = default(ResolvedLayerWeights);
            if (ragdollActive)
                return resolved;

            for (var i = 0; i < requests.Length; i++)
            {
                var req = requests[i];
                if (req.Active == 0 || (byte)req.Slot >= LayerCount)
                    continue;
                var weight = Clamp01(req.Weight);
                if (weight > resolved.Get(req.Slot))
                    resolved.Set(req.Slot, weight);
            }

            var actionWeight = Clamp01(fullBodyActionWeight);
            if (resolved.Slot1 > actionWeight)
                actionWeight = resolved.Slot1;
            resolved.Slot1 = actionWeight;

            if (actionWeight > 0f)
            {
                var remaining = 1f - actionWeight;
                resolved.Slot0 *= remaining;
                resolved.Slot3 *= remaining;
                if (actionWeight >= 0.95f)
                {
                    resolved.Slot0 = 0f;
                    resolved.ForcedActionOverride = 1;
                }
            }

            if (resolved.Slot2 > 0f)
                resolved.Slot3 *= 1f - resolved.Slot2 * 0.5f;

            var reaction = Clamp01(hitReactionWeight);
            if (resolved.Slot7 > reaction)
                reaction = resolved.Slot7;
            resolved.Slot7 = reaction;

            if (reaction > 0f)
            {
                var damp = 1f - reaction * 0.7f;
                resolved.Slot4 *= damp;
                resolved.Slot5 *= damp;
            }

            return resolved;
        }

        public static AnimationLayerSlot DominantSlot(in ResolvedLayerWeights weights)
        {
            var bestSlot = AnimationLayerSlot.Locomotion;
            var bestWeight = -1f;
            for (var i = 0; i < LayerCount; i++)
            {
                var slot = (AnimationLayerSlot)i;
                var w = weights.Get(slot);
                if (w > bestWeight)
                {
                    bestWeight = w;
                    bestSlot = slot;
                }
            }
            return bestSlot;
        }

        public static ClipMode DefaultBlendMode(AnimationLayerSlot slot)
        {
            switch (slot)
            {
                case AnimationLayerSlot.AdditiveBreathing:
                case AnimationLayerSlot.AimLookAt:
                case AnimationLayerSlot.FacialSpeech:
                case AnimationLayerSlot.HitReaction:
                    return ClipMode.Additive;
                default:
                    return ClipMode.Override;
            }
        }

        public static LayerMaskMode DefaultMaskMode(AnimationLayerSlot slot)
        {
            switch (slot)
            {
                case AnimationLayerSlot.UpperBody:
                case AnimationLayerSlot.HitReaction:
                    return LayerMaskMode.UpperBody;
                case AnimationLayerSlot.AimLookAt:
                    return LayerMaskMode.SpineAndUp;
                case AnimationLayerSlot.FacialSpeech:
                    return LayerMaskMode.HeadFace;
                default:
                    return LayerMaskMode.FullBody;
            }
        }

        static float Clamp01(float value) => !Scalar.IsFinite(value) || value <= 0f ? 0f : (value >= 1f ? 1f : value);
    }
}
