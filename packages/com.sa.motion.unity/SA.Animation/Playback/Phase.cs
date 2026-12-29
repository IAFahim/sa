using System;
using System.Runtime.CompilerServices;
using SA.Motion.Numerics;

namespace SA.Animation
{
    public static class Phase
    {
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static float Shape(float phase, Wrap wrap)
        {
            var value = Scalar.Finite(phase);
            return wrap switch
            {
                Wrap.Loop => LoopFraction(value),
                Wrap.Clamp => Unit(value),
                _ => 1f - MathF.Abs(2f * Fraction(value * 0.5f) - 1f)
            };
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static float Wrapped(float phase, Wrap wrap)
        {
            var value = Scalar.Finite(phase);
            return wrap switch
            {
                Wrap.Loop => LoopFraction(value),
                Wrap.Clamp => Unit(value),
                _ => value - 2f * MathF.Floor(value * 0.5f)
            };
        }

        public static float Frame(float phase, Wrap wrap, int frameCount) => Shape(phase, wrap) * Math.Max(0, frameCount - 1);

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        static float LoopFraction(float value) => value >= 0f && value < 1f ? (value == 0f ? 0f : value) : MathF.Min(value - MathF.Floor(value), 0.99999994f);

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        static float Fraction(float value) => value >= 0f && value < 1f ? (value == 0f ? 0f : value) : value - MathF.Floor(value);

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        static float Unit(float value) => value < 0f ? 0f : value > 1f ? 1f : value;
    }
}
