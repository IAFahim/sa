using System;
using BigInteger = System.Numerics.BigInteger;
using SA.Animation;
using SA.Motion.Numerics;
using Xunit;

namespace SA.Animation.Tests
{
    public sealed class WideMotionWarpCancellationTests
    {
        [Theory]
        [InlineData(false, false, false, false)]
        [InlineData(false, false, false, true)]
        [InlineData(false, false, true, false)]
        [InlineData(false, false, true, true)]
        [InlineData(false, true, false, false)]
        [InlineData(false, true, false, true)]
        [InlineData(false, true, true, false)]
        [InlineData(false, true, true, true)]
        [InlineData(true, false, false, false)]
        [InlineData(true, false, false, true)]
        [InlineData(true, false, true, false)]
        [InlineData(true, false, true, true)]
        [InlineData(true, true, false, false)]
        [InlineData(true, true, false, true)]
        [InlineData(true, true, true, false)]
        [InlineData(true, true, true, true)]
        public void AdvancingWideWarpRetainsCancellationDirection(bool targetMatchesRoot, bool negative, bool preserveVertical, bool adjacent)
        {
            var large = BitConverter.Int32BitsToSingle(0x7f000000);
            var neighbor = BitConverter.Int32BitsToSingle(0x7f000001);
            var sign = negative ? -1f : 1f;
            var a = sign * large;
            var b = sign * (adjacent ? neighbor : large);
            var small = sign * 3e20f;
            var other = sign * 4e20f;
            var position = new Float3(targetMatchesRoot ? small : a, preserveVertical ? 7f : 0f, 0f);
            var delta = new Float3(targetMatchesRoot ? b : -b, preserveVertical ? .25f : 0f, 0f);
            var window = new MotionWarpWindow
            {
                TargetPosition = new Float3(targetMatchesRoot ? a : small, preserveVertical ? -9f : other, preserveVertical ? other : 0f),
                EndPhase = 1f,
                WarpTranslation = 1,
                PreserveVerticalOffset = preserveVertical ? (byte)1 : (byte)0,
                MaxTranslationPerStep = 10f
            };

            var error = window.TargetPosition - (position + delta);
            if (preserveVertical)
                error.Y = 0f;
            Assert.True(float.IsPositiveInfinity((error * .5f).LengthSquared));

            var step = MotionWarp.EvaluateStep(position, Quaternion.Identity, 0f, .5f, window, delta);
            var expectedBits = (adjacent ? 0x2f58d727 : 0x41000000) | (negative ? int.MinValue : 0);
            var expected = BitConverter.Int32BitsToSingle(expectedBits);
            var result = step.DeltaPosition;
            Assert.True(result.IsFinite);
            Assert.Equal(BitConverter.SingleToInt32Bits(delta.X), BitConverter.SingleToInt32Bits(result.X));
            Assert.Equal(preserveVertical ? .25f : expected, result.Y);
            Assert.Equal(preserveVertical ? expected : 0f, result.Z);

            double x = (double)result.X - delta.X;
            double y = (double)result.Y - delta.Y;
            double z = (double)result.Z - delta.Z;
            var changed = x * x + y * y + z * z;
            Assert.Equal((double)expected * expected, changed);
            Assert.InRange(changed, double.Epsilon, 100d);
            Assert.True(WithinExactCap(delta, result, 10f));

            var predicted = position + result;
            Assert.True(predicted.IsFinite);
            var expectedX = targetMatchesRoot ? b : adjacent ? -sign * BitConverter.Int32BitsToSingle(0x73800000) : 0f;
            Assert.Equal(expectedX, predicted.X);
            Assert.Equal(preserveVertical ? 7.25f : expected, predicted.Y);
            Assert.Equal(preserveVertical ? expected : 0f, predicted.Z);
            Assert.Equal(.5f, step.Alpha);
            Assert.Equal((byte)1, step.Active);
            Assert.Equal(Quaternion.Identity, step.NewRotation);
        }

        [Theory]
        [InlineData(false, false)]
        [InlineData(false, true)]
        [InlineData(true, false)]
        [InlineData(true, true)]
        public void AdvancingWideWarpPreservesRecoveryAtSaturatedRoot(bool negative, bool uncapped)
        {
            var max = float.MaxValue;
            var sign = negative ? -1f : 1f;
            var root = sign * max;
            var position = new Float3(-root, max, 0f);
            var delta = new Float3(root, max, 0f);
            var window = new MotionWarpWindow
            {
                TargetPosition = new Float3(sign * 3e20f, -max, 0f),
                EndPhase = 1f,
                WarpTranslation = 1,
                MaxTranslationPerStep = uncapped ? 0f : max
            };

            var step = MotionWarp.EvaluateStep(position, Quaternion.Identity, 0f, 1f, window, delta);
            Assert.True(step.DeltaPosition.IsFinite);
            Assert.Equal(root, step.DeltaPosition.X);
            Assert.Equal(uncapped ? -max : BitConverter.Int32BitsToSingle(0x66800000), step.DeltaPosition.Y);
            if (!uncapped)
            {
                Assert.InRange(AppliedSquared(delta, step.DeltaPosition), 0d, (double)max * max);
                Assert.True(WithinExactCap(delta, step.DeltaPosition, max));
            }
            var predicted = position + step.DeltaPosition;
            Assert.True(predicted.IsFinite);
            Assert.Equal(0f, predicted.X);
            Assert.Equal(uncapped ? 0f : max, predicted.Y);
            Assert.Equal(0f, predicted.Z);
            Assert.Equal(1f, step.Alpha);
            Assert.Equal((byte)1, step.Active);
        }

        [Theory]
        [InlineData(false, false)]
        [InlineData(false, true)]
        [InlineData(true, false)]
        [InlineData(true, true)]
        public void AdvancingWideWarpRecoversOnlyFeasibleSaturatedDirection(bool negative, bool inward)
        {
            var sign = negative ? -1f : 1f;
            var root = sign * float.MaxValue;
            var position = new Float3(-root, 0f, 0f);
            var delta = new Float3(root, 0f, 0f);
            var window = new MotionWarpWindow
            {
                TargetPosition = new Float3((inward ? -sign : sign) * 3e20f, sign * 4e20f, 0f),
                EndPhase = 1f,
                WarpTranslation = 1,
                MaxTranslationPerStep = 10f
            };

            var step = MotionWarp.EvaluateStep(position, Quaternion.Identity, 0f, .5f, window, delta);
            Assert.True(step.DeltaPosition.IsFinite);
            Assert.Equal(root, step.DeltaPosition.X);
            Assert.Equal(sign * (inward ? 8f : 10f), step.DeltaPosition.Y);
            Assert.Equal(0f, step.DeltaPosition.Z);
            Assert.InRange(AppliedSquared(delta, step.DeltaPosition), 0d, 100d);
            Assert.True(WithinExactCap(delta, step.DeltaPosition, 10f));
            var predicted = position + step.DeltaPosition;
            Assert.True(predicted.IsFinite);
            Assert.Equal(0f, predicted.X);
            Assert.Equal(sign * (inward ? 8f : 10f), predicted.Y);
            Assert.Equal(0f, predicted.Z);
            Assert.Equal(.5f, step.Alpha);
            Assert.Equal((byte)1, step.Active);
        }

        [Theory]
        [InlineData(false, false, false)]
        [InlineData(false, false, true)]
        [InlineData(false, true, false)]
        [InlineData(false, true, true)]
        [InlineData(true, false, false)]
        [InlineData(true, false, true)]
        [InlineData(true, true, false)]
        [InlineData(true, true, true)]
        public void AdvancingWideWarpPreservesCapHeadroomBoundary(bool negative, bool atMax, bool subnormal)
        {
            var sign = negative ? -1f : 1f;
            var root = sign * BitConverter.Int32BitsToSingle(0x7f000000);
            var bound = sign * BitConverter.Int32BitsToSingle(atMax ? 0x7f7fffff : 0x7f7ffffe);
            var cap = subnormal ? float.Epsilon : 10f;
            var position = new Float3(root, 0f, bound);
            var delta = new Float3(-root, 0f, 0f);
            var window = new MotionWarpWindow
            {
                TargetPosition = new Float3(sign * 3e20f, sign * 4e20f, bound),
                EndPhase = 1f,
                WarpTranslation = 1,
                MaxTranslationPerStep = cap
            };
            Assert.Equal(!atMax, Math.Abs((double)position.Z + delta.Z) + cap < float.MaxValue);
            Assert.True(float.IsPositiveInfinity(((window.TargetPosition - (position + delta)) * .5f).LengthSquared));

            var step = MotionWarp.EvaluateStep(position, Quaternion.Identity, 0f, .5f, window, delta);
            var expected = sign * (subnormal ? float.Epsilon : atMax ? 10f : 8f);
            Assert.True(step.DeltaPosition.IsFinite);
            Assert.Equal(-root, step.DeltaPosition.X);
            Assert.Equal(BitConverter.SingleToInt32Bits(expected), BitConverter.SingleToInt32Bits(step.DeltaPosition.Y));
            Assert.Equal(0f, step.DeltaPosition.Z);
            var changed = AppliedSquared(delta, step.DeltaPosition);
            Assert.Equal((double)expected * expected, changed);
            Assert.InRange(changed, double.Epsilon, (double)cap * cap);
            Assert.True(WithinExactCap(delta, step.DeltaPosition, cap));

            var predicted = position + step.DeltaPosition;
            Assert.True(predicted.IsFinite);
            Assert.Equal(0f, predicted.X);
            Assert.Equal(BitConverter.SingleToInt32Bits(expected), BitConverter.SingleToInt32Bits(predicted.Y));
            Assert.Equal(bound, predicted.Z);
            Assert.Equal(.5f, step.Alpha);
            Assert.Equal((byte)1, step.Active);
        }

        [Theory]
        [InlineData(false, -1, 0)]
        [InlineData(false, -1, 1)]
        [InlineData(false, -1, 2)]
        [InlineData(false, -1, 3)]
        [InlineData(false, 0, 0)]
        [InlineData(false, 0, 1)]
        [InlineData(false, 0, 2)]
        [InlineData(false, 0, 3)]
        [InlineData(false, 1, 0)]
        [InlineData(false, 1, 1)]
        [InlineData(false, 1, 2)]
        [InlineData(false, 1, 3)]
        [InlineData(true, -1, 0)]
        [InlineData(true, -1, 1)]
        [InlineData(true, -1, 2)]
        [InlineData(true, -1, 3)]
        [InlineData(true, 0, 0)]
        [InlineData(true, 0, 1)]
        [InlineData(true, 0, 2)]
        [InlineData(true, 0, 3)]
        [InlineData(true, 1, 0)]
        [InlineData(true, 1, 1)]
        [InlineData(true, 1, 2)]
        [InlineData(true, 1, 3)]
        public void AdvancingWideWarpKeepsLegacyWhenStoredCapIsUncertain(bool negative, int rootOffset, int zIndex)
        {
            var sign = negative ? -1f : 1f;
            var root = sign * BitConverter.Int32BitsToSingle(0x7f000000);
            var residue = BitConverter.Int32BitsToSingle(0x0d800000);
            var zBias = zIndex switch { 0 => -65536.25f, 1 => -.25f, 2 => 0f, _ => 65535.75f };
            var position = new Float3(root, 0f, zBias == 0f ? 0f : sign * zBias);
            var delta = new Float3(-root, rootOffset == 0 ? 0f : sign * rootOffset * residue, sign * .25f);
            var window = new MotionWarpWindow
            {
                TargetPosition = new Float3(sign * BitConverter.Int32BitsToSingle(0x5c000000),
                    sign * BitConverter.Int32BitsToSingle(0x62800000), sign * BitConverter.Int32BitsToSingle(0x55800000)),
                EndPhase = 1f,
                WarpTranslation = 1,
                MaxTranslationPerStep = 1f
            };
            Assert.True(float.IsPositiveInfinity((window.TargetPosition - (position + delta)).LengthSquared));

            var step = MotionWarp.EvaluateStep(position, Quaternion.Identity, 0f, 1f, window, delta);
            var expectedY = sign * BitConverter.Int32BitsToSingle(zIndex == 0 ? 0x3f7fffff : 0x3f800000);
            Assert.True(step.DeltaPosition.IsFinite);
            Assert.Equal(BitConverter.SingleToInt32Bits(delta.X), BitConverter.SingleToInt32Bits(step.DeltaPosition.X));
            Assert.Equal(BitConverter.SingleToInt32Bits(expectedY), BitConverter.SingleToInt32Bits(step.DeltaPosition.Y));
            Assert.Equal(BitConverter.SingleToInt32Bits(delta.Z), BitConverter.SingleToInt32Bits(step.DeltaPosition.Z));
            Assert.Equal(rootOffset != -1 || zIndex == 0, WithinExactCap(delta, step.DeltaPosition, 1f));
            var predicted = position + step.DeltaPosition;
            Assert.True(predicted.IsFinite);
            Assert.Equal(0f, predicted.X);
            Assert.Equal(expectedY, predicted.Y);
            Assert.Equal(sign * (zBias + .25f), predicted.Z);
            Assert.Equal(1f, step.Alpha);
            Assert.Equal((byte)1, step.Active);
            Assert.Equal(Quaternion.Identity, step.NewRotation);
        }

        [Theory]
        [InlineData(false, false)]
        [InlineData(false, true)]
        [InlineData(true, false)]
        [InlineData(true, true)]
        public void AdvancingWideWarpPreservesLegacySubnormalCases(bool negative, bool subnormalOutput)
        {
            var sign = negative ? -1f : 1f;
            var root = sign * BitConverter.Int32BitsToSingle(0x7f000000);
            var cap = subnormalOutput ? BitConverter.Int32BitsToSingle(0x00800000) : 10f;
            var position = new Float3(root, 0f, 0f);
            var delta = new Float3(-root, 0f, subnormalOutput ? 0f : sign * float.Epsilon);
            var window = new MotionWarpWindow
            {
                TargetPosition = new Float3(sign * 3e20f, sign * 4e20f, delta.Z),
                EndPhase = 1f,
                WarpTranslation = 1,
                MaxTranslationPerStep = cap
            };
            Assert.True(float.IsPositiveInfinity(((window.TargetPosition - (position + delta)) * .5f).LengthSquared));

            var step = MotionWarp.EvaluateStep(position, Quaternion.Identity, 0f, .5f, window, delta);
            Assert.True(step.DeltaPosition.IsFinite);
            Assert.Equal(BitConverter.SingleToInt32Bits(delta.X), BitConverter.SingleToInt32Bits(step.DeltaPosition.X));
            Assert.Equal(BitConverter.SingleToInt32Bits(sign * cap), BitConverter.SingleToInt32Bits(step.DeltaPosition.Y));
            Assert.Equal(BitConverter.SingleToInt32Bits(delta.Z), BitConverter.SingleToInt32Bits(step.DeltaPosition.Z));
            Assert.True(WithinExactCap(delta, step.DeltaPosition, cap));
            var predicted = position + step.DeltaPosition;
            Assert.True(predicted.IsFinite);
            Assert.Equal(0f, predicted.X);
            Assert.Equal(sign * cap, predicted.Y);
            Assert.Equal(delta.Z, predicted.Z);
            Assert.Equal(.5f, step.Alpha);
            Assert.Equal((byte)1, step.Active);
            Assert.Equal(Quaternion.Identity, step.NewRotation);
        }

        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public void AdvancingWideWarpPreservesLegacyWithoutFinitePredictionHeadroom(bool negative)
        {
            var sign = negative ? -1f : 1f;
            var root = sign * float.MaxValue;
            var position = new Float3(-root, root, 0f);
            var delta = new Float3(root, root, 0f);
            var window = new MotionWarpWindow
            {
                TargetPosition = new Float3(sign * 3e20f, -root, 0f),
                EndPhase = 1f,
                WarpTranslation = 1,
                MaxTranslationPerStep = 10f
            };
            var step = MotionWarp.EvaluateStep(position, Quaternion.Identity, 0f, 1f, window, delta);
            Assert.True(step.DeltaPosition.IsFinite);
            Assert.Equal(delta, step.DeltaPosition);
            Assert.True(WithinExactCap(delta, step.DeltaPosition, 10f));
            var predicted = position + step.DeltaPosition;
            Assert.Equal(0f, predicted.X);
            Assert.Equal(negative ? float.NegativeInfinity : float.PositiveInfinity, predicted.Y);
            Assert.Equal(0f, predicted.Z);
            Assert.Equal(1f, step.Alpha);
            Assert.Equal((byte)1, step.Active);
            Assert.Equal(Quaternion.Identity, step.NewRotation);
        }

        static bool WithinExactCap(Float3 before, Float3 after, float cap)
        {
            var x = DyadicUnits(after.X) - DyadicUnits(before.X);
            var y = DyadicUnits(after.Y) - DyadicUnits(before.Y);
            var z = DyadicUnits(after.Z) - DyadicUnits(before.Z);
            var c = DyadicUnits(cap);
            return x * x + y * y + z * z <= c * c;
        }

        static BigInteger DyadicUnits(float value)
        {
            var bits = unchecked((uint)BitConverter.SingleToInt32Bits(value));
            int exponent = (int)((bits >> 23) & 255u);
            Assert.NotEqual(255, exponent);
            var mantissa = new BigInteger(bits & 0x007fffffu);
            if (exponent != 0)
                mantissa = (mantissa + new BigInteger(0x00800000u)) << (exponent - 1);
            return (bits & 0x80000000u) != 0 ? -mantissa : mantissa;
        }

        static double AppliedSquared(Float3 before, Float3 after)
        {
            double x = (double)after.X - before.X;
            double y = (double)after.Y - before.Y;
            double z = (double)after.Z - before.Z;
            return x * x + y * y + z * z;
        }
    }
}
