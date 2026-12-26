using System;
using System.Runtime.InteropServices;
using SA.Motion.Numerics;

namespace SA.Animation
{
    public enum StanceFoot : byte
    {
        Left = 0,
        Right = 1,
        Both = 2,
        Airborne = 3
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct FootCycleInput
    {
        public float CyclePhase;
        public float LeftContactWeight;
        public float RightContactWeight;
        public float LeftPlantThreshold;
        public float RightPlantThreshold;
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct FootCycleResult
    {
        public StanceFoot Stance;
        public byte LeftPlanted;
        public byte RightPlanted;
        public byte PhaseSynced;
        public float NormalizedPhase;
        public float TransitionWindowWeight;
    }

    public static class FootPhase
    {
        public static float WrapPhase(float phase)
        {
            if (!Scalar.IsFinite(phase))
                return 0f;
            var wrapped = phase - (float)Math.Floor(phase);
            if (wrapped < 0f || wrapped >= 1f)
                return 0f;
            return wrapped;
        }

        public static float ShortestPhaseDelta(float fromPhase, float toPhase)
        {
            var delta = WrapPhase(toPhase) - WrapPhase(fromPhase);
            if (delta > 0.5f)
                delta -= 1f;
            else if (delta <= -0.5f)
                delta += 1f;
            return delta;
        }

        public static float InterpolatePhase(float fromPhase, float toPhase, float factor)
        {
            var clamped = Scalar.IsFinite(factor) ? Clamp01(factor) : 0f;
            return WrapPhase(WrapPhase(fromPhase) + ShortestPhaseDelta(fromPhase, toPhase) * clamped);
        }

        public static float AdvancePhase(float phase, float deltaSeconds, float durationSeconds, float playbackSpeed)
        {
            var wrapped = WrapPhase(phase);
            if (!Scalar.IsFinite(deltaSeconds) || !Scalar.IsFinite(durationSeconds) || !Scalar.IsFinite(playbackSpeed))
                return wrapped;
            if (durationSeconds <= Scalar.DurationEpsilon)
                return wrapped;
            return WrapPhase(wrapped + (deltaSeconds * playbackSpeed) / durationSeconds);
        }

        public static float AlignPhase(float sourcePhase, float sourceDuration, float targetDuration, float phaseOffset)
        {
            var basePhase = WrapPhase(sourcePhase);
            var ratio = 1f;
            if (Scalar.IsFinite(sourceDuration) && Scalar.IsFinite(targetDuration)
                && sourceDuration > Scalar.DurationEpsilon && targetDuration > Scalar.DurationEpsilon)
            {
                ratio = ClampRange(targetDuration / sourceDuration, 0.25f, 4f);
            }
            var scaledOffset = Scalar.IsFinite(phaseOffset) ? phaseOffset : 0f;
            var aligned = basePhase + scaledOffset * (2f - ClampRange(ratio, 0.5f, 1.5f));
            return WrapPhase(aligned);
        }

        public static FootCycleResult EvaluateContact(in FootCycleInput input)
        {
            var phase = WrapPhase(input.CyclePhase);
            var leftThresh = input.LeftPlantThreshold > 0f && Scalar.IsFinite(input.LeftPlantThreshold) ? Clamp01(input.LeftPlantThreshold) : 0.5f;
            var rightThresh = input.RightPlantThreshold > 0f && Scalar.IsFinite(input.RightPlantThreshold) ? Clamp01(input.RightPlantThreshold) : 0.5f;
            var leftWeight = Scalar.IsFinite(input.LeftContactWeight) ? Clamp01(input.LeftContactWeight) : 0f;
            var rightWeight = Scalar.IsFinite(input.RightContactWeight) ? Clamp01(input.RightContactWeight) : 0f;

            var leftPlanted = leftWeight >= leftThresh ? (byte)1 : (byte)0;
            var rightPlanted = rightWeight >= rightThresh ? (byte)1 : (byte)0;

            StanceFoot stance;
            if (leftPlanted != 0 && rightPlanted != 0)
                stance = StanceFoot.Both;
            else if (leftPlanted != 0)
                stance = StanceFoot.Left;
            else if (rightPlanted != 0)
                stance = StanceFoot.Right;
            else
                stance = StanceFoot.Airborne;

            var transitionWeight = 0f;
            if (stance == StanceFoot.Both)
                transitionWeight = 1f;
            else if (stance != StanceFoot.Airborne)
                transitionWeight = Clamp01(1f - Scalar.Abs(leftWeight - rightWeight));

            return new FootCycleResult
            {
                Stance = stance,
                LeftPlanted = leftPlanted,
                RightPlanted = rightPlanted,
                PhaseSynced = (byte)(stance != StanceFoot.Airborne ? 1 : 0),
                NormalizedPhase = phase,
                TransitionWindowWeight = transitionWeight
            };
        }

        public static int PickBestEntryPhase(float currentPhase, StanceFoot desiredStance, ReadOnlySpan<float> candidatePhases, ReadOnlySpan<StanceFoot> candidateStances)
        {
            if (candidatePhases.IsEmpty)
                return -1;
            var current = WrapPhase(currentPhase);
            var hasStances = !candidateStances.IsEmpty;
            var bestMatching = -1;
            var bestMatchingDistance = float.PositiveInfinity;
            var bestAny = -1;
            var bestAnyDistance = float.PositiveInfinity;

            for (var i = 0; i < candidatePhases.Length; i++)
            {
                if (!Scalar.IsFinite(candidatePhases[i]))
                    continue;
                var distance = Scalar.Abs(ShortestPhaseDelta(current, candidatePhases[i]));
                if (distance < bestAnyDistance)
                {
                    bestAnyDistance = distance;
                    bestAny = i;
                }
                if (hasStances && i < candidateStances.Length && candidateStances[i] == desiredStance && distance < bestMatchingDistance)
                {
                    bestMatchingDistance = distance;
                    bestMatching = i;
                }
            }

            return bestMatching >= 0 ? bestMatching : bestAny;
        }

        static float Clamp01(float value) => value < 0f ? 0f : (value > 1f ? 1f : value);
        static float ClampRange(float value, float min, float max) => value < min ? min : (value > max ? max : value);
    }
}
