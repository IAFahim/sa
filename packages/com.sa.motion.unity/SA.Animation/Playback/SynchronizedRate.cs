using System;
using System.Runtime.InteropServices;
using SA.Motion.Numerics;

namespace SA.Animation
{
    [StructLayout(LayoutKind.Sequential)]
    public struct SynchronizedRate
    {
        readonly bool cycleWeighted;
        float weighted;
        float weights;
        Direction forward;
        Direction reverse;

        [StructLayout(LayoutKind.Sequential)]
        struct Direction
        {
            public float Weight;
            float weightedCycles;
            float cycles;
            int members;

            public void Add(float rate, float weight, ref float shift)
            {
                var nextWeight = Weight + weight;
                var nextCycles = weightedCycles + weight / rate;
                if (shift == 0f && Scalar.IsFinite(nextWeight) && Scalar.IsFinite(nextCycles))
                {
                    Weight = nextWeight;
                    weightedCycles = nextCycles;
                }
                else if (Scalar.IsFinite(weight) && Scalar.IsFinite(rate) && Scalar.IsFinite(Weight) && Scalar.IsFinite(weightedCycles))
                    AddScaled(rate, weight, ref shift);
                else
                {
                    Weight = nextWeight;
                    weightedCycles = nextCycles;
                }
                cycles += 1f / rate;
                members++;
            }

            void AddScaled(float rate, float weight, ref float shift)
            {
                var scaledWeight = (double)weight * Math.Pow(.5d, shift);
                var nextWeight = Weight + scaledWeight;
                var nextCycles = weightedCycles + scaledWeight / rate;
                while (nextWeight > float.MaxValue || Math.Abs(nextCycles) > float.MaxValue)
                {
                    nextWeight *= .5d;
                    nextCycles *= .5d;
                    shift++;
                }
                Weight = (float)nextWeight;
                weightedCycles = (float)nextCycles;
            }

            public float Value(float shift)
            {
                if (weightedCycles == 0f)
                    return members > 0 && cycles != 0f ? members / cycles : 0f;
                var rate = Weight / weightedCycles;
                if (shift != 0f && float.IsInfinity(rate) && Scalar.IsFinite(Weight) && Scalar.IsFinite(weightedCycles))
                    return rate > 0f ? float.MaxValue : -float.MaxValue;
                return rate;
            }
        }

        public SynchronizedRate(bool cycleWeighted)
        {
            this = default;
            this.cycleWeighted = cycleWeighted;
        }

        public void Add(float rate, float weight)
        {
            if (!(weight > 0f))
                return;
            if (!cycleWeighted)
            {
                weighted += weight * rate;
                weights += weight;
            }
            else if (rate > 0f)
                forward.Add(rate, weight, ref weighted);
            else if (rate < 0f)
                reverse.Add(rate, weight, ref weights);
        }

        public float Value()
        {
            if (!cycleWeighted)
                return Scalar.Finite(weights > 0f ? weighted / weights : 0f);
            if (reverse.Weight == 0f)
                return Scalar.Finite(forward.Value(weighted));
            if (forward.Weight == 0f)
                return Scalar.Finite(reverse.Value(weights));
            var forwardRate = forward.Value(weighted);
            var reverseRate = reverse.Value(weights);
            if (weighted != 0f || weights != 0f)
            {
                var shift = Math.Max(weighted, weights);
                var forwardWeight = (double)forward.Weight * Math.Pow(.5d, shift - weighted);
                var reverseWeight = (double)reverse.Weight * Math.Pow(.5d, shift - weights);
                return Scalar.Finite((float)((forwardWeight * forwardRate + reverseWeight * reverseRate)
                    / (forwardWeight + reverseWeight)));
            }
            var weightedRate = forward.Weight * forwardRate + reverse.Weight * reverseRate;
            var totalWeight = forward.Weight + reverse.Weight;
            if (Scalar.IsFinite(weightedRate) && Scalar.IsFinite(totalWeight))
                return Scalar.Finite(weightedRate / totalWeight);
            return Scalar.Finite((float)(((double)forward.Weight * forwardRate + (double)reverse.Weight * reverseRate)
                / ((double)forward.Weight + reverse.Weight)));
        }
    }
}
