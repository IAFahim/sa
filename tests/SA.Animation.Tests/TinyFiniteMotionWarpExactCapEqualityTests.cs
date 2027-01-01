using System;
using System.Numerics;
using SA.Motion.Numerics;
using Xunit;
using Quaternion = SA.Motion.Numerics.Quaternion;

namespace SA.Animation.Tests
{
    public sealed class TinyFiniteMotionWarpExactCapEqualityTests
    {
        static float Raw(uint bits) => BitConverter.Int32BitsToSingle(unchecked((int)bits));
        static uint Bits(float value) => unchecked((uint)BitConverter.SingleToInt32Bits(value));
        static float Signed(uint magnitude, bool negative)
            => Raw(negative && magnitude != 0u ? magnitude | 0x80000000u : magnitude);

        static BigInteger Units(float value)
        {
            var bits = Bits(value);
            var exponent = (int)((bits >> 23) & 255u);
            Assert.NotEqual(255, exponent);
            BigInteger significand = bits & 0x007fffffu;
            if (exponent != 0)
                significand = (significand + 0x00800000) << (exponent - 1);
            return (bits & 0x80000000u) != 0 ? -significand : significand;
        }

        static BigInteger AppliedSquared(Float3 before, Float3 after)
        {
            var x = Units(after.X) - Units(before.X);
            var y = Units(after.Y) - Units(before.Y);
            var z = Units(after.Z) - Units(before.Z);
            return x * x + y * y + z * z;
        }

        static void AssertBits(Float3 expected, Float3 actual)
        {
            Assert.Equal(Bits(expected.X), Bits(actual.X));
            Assert.Equal(Bits(expected.Y), Bits(actual.Y));
            Assert.Equal(Bits(expected.Z), Bits(actual.Z));
        }

        [Theory]
        [InlineData(false, false)]
        [InlineData(false, true)]
        [InlineData(true, false)]
        [InlineData(true, true)]
        public void AdvancingTinyFiniteCapNeedsNearBelowAndNormLossChecks(bool negative, bool oneUlpBelow)
        {
            var delta = oneUlpBelow
                ? new Float3(Signed(0x17200000u, !negative), Signed(0x17c00000u, negative), 0f)
                : Float3.Zero;
            var target = oneUlpBelow
                ? new Float3(Signed(0x32400000u, negative), Signed(0x31a00000u, negative), 0f)
                : new Float3(Signed(0x30800000u, negative), Signed(0x12800000u, negative), 0f);
            var cap = Raw(oneUlpBelow ? 0x32500000u : 0x30800000u);
            var correction = target - (Float3.Zero + delta);
            AssertBits(target, correction);
            var lengthSquared = correction.LengthSquared;
            Assert.True(Scalar.IsFinite(lengthSquared));
            Assert.True(lengthSquared > 0f && lengthSquared < Scalar.MagnitudeEpsilon * Scalar.MagnitudeEpsilon);
            Assert.True(cap > 0f && cap < Scalar.MagnitudeEpsilon);

            var old = delta + correction;
            AssertBits(target, old);
            var x = (double)old.X - delta.X;
            var y = (double)old.Y - delta.Y;
            var z = (double)old.Z - delta.Z;
            var roundedSquared = x * x + y * y + z * z;
            var bound = (double)cap * cap;
            Assert.Equal(oneUlpBelow ? 1L : 0L,
                BitConverter.DoubleToInt64Bits(bound) - BitConverter.DoubleToInt64Bits(roundedSquared));

            var limit = Units(cap);
            var capSquared = limit * limit;
            var oldSquared = AppliedSquared(delta, old);
            var expectedExcess = oneUlpBelow
                ? AppliedSquared(Float3.Zero, delta)
                : Units(target.Y) * Units(target.Y);
            Assert.True(expectedExcess > BigInteger.Zero);
            Assert.Equal(expectedExcess, oldSquared - capSquared);
            Assert.True(10000 * oldSquared < 10201 * capSquared);

            var window = new MotionWarpWindow
            {
                TargetPosition = target, StartPhase = 0f, EndPhase = 1f,
                WarpTranslation = 1, MaxTranslationPerStep = cap
            };
            var step = MotionWarp.EvaluateStep(Float3.Zero, Quaternion.Identity, 0f, 1f, window, delta);
            Assert.True(step.DeltaPosition.IsFinite);
            Assert.Equal(0x3f800000u, Bits(step.Alpha));
            Assert.Equal((byte)1, step.Active);
            Assert.Equal(Quaternion.Identity, step.NewRotation);
            var appliedSquared = AppliedSquared(delta, step.DeltaPosition);
            Assert.True(appliedSquared > BigInteger.Zero);
            Assert.True(appliedSquared <= capSquared, "The exact stored change exceeds the strict positive cap.");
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
        public void AdvancingTinyFiniteCapChecksExactAppliedNormAtRoundedEquality(
            bool negative, bool threeAxes, bool hiddenTail)
        {
            var delta = new Float3(hiddenTail ? Signed(0x12800000u, !negative) : 0f, 0f, 0f);
            var target = new Float3(
                Signed(threeAxes ? 0x31000000u : 0x31400000u, negative),
                Signed(threeAxes ? 0x31400000u : 0x31800000u, negative),
                threeAxes ? Signed(0x31c00000u, negative) : 0f);
            var cap = Raw(threeAxes ? 0x31e00000u : 0x31a00000u);
            var correction = target - (Float3.Zero + delta);
            AssertBits(target, correction);
            var lengthSquared = correction.LengthSquared;
            Assert.True(Scalar.IsFinite(lengthSquared));
            Assert.True(lengthSquared > 0f && lengthSquared < Scalar.MagnitudeEpsilon * Scalar.MagnitudeEpsilon);
            Assert.Equal(threeAxes ? 0x24440000u : 0x23c80000u, Bits(lengthSquared));
            Assert.True(cap > 0f && cap < Scalar.MagnitudeEpsilon);

            var old = delta + correction;
            AssertBits(target, old);
            var x = (double)old.X - delta.X;
            var y = (double)old.Y - delta.Y;
            var z = (double)old.Z - delta.Z;
            Assert.Equal((double)cap * cap, x * x + y * y + z * z);

            var unit = Units(Raw(0x30800000u));
            var tail = Units(Raw(0x12800000u));
            var limit = Units(cap);
            var capSquared = limit * limit;
            var oldSquared = AppliedSquared(delta, old);
            var expectedExcess = hiddenTail ? 2 * (threeAxes ? 2 : 3) * unit * tail + tail * tail : BigInteger.Zero;
            Assert.Equal(expectedExcess, oldSquared - capSquared);
            Assert.True(10000 * oldSquared < 10201 * capSquared);

            var window = new MotionWarpWindow
            {
                TargetPosition = target, StartPhase = 0f, EndPhase = 1f,
                WarpTranslation = 1, MaxTranslationPerStep = cap
            };
            var step = MotionWarp.EvaluateStep(Float3.Zero, Quaternion.Identity, 0f, 1f, window, delta);
            Assert.True(step.DeltaPosition.IsFinite);
            Assert.Equal(0x3f800000u, Bits(step.Alpha));
            Assert.Equal((byte)1, step.Active);
            Assert.Equal(Quaternion.Identity, step.NewRotation);
            var appliedSquared = AppliedSquared(delta, step.DeltaPosition);
            Assert.True(appliedSquared > BigInteger.Zero);
            Assert.True(appliedSquared <= capSquared, "The exact stored change exceeds the strict positive cap.");
            if (!hiddenTail)
                AssertBits(target, step.DeltaPosition);
        }
    }
}
