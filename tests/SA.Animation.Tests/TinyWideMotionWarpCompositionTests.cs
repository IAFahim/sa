using System;
using SA.Motion.Numerics;
using Xunit;
using BigInteger = System.Numerics.BigInteger;

namespace SA.Animation.Tests
{
    public class TinyWideMotionWarpCompositionTests
    {
        static float Float(uint word) => BitConverter.Int32BitsToSingle(unchecked((int)word));
        static uint Word(float value) => unchecked((uint)BitConverter.SingleToInt32Bits(value));

        static Float3 Vector(uint x, uint y, uint z) => new Float3(Float(x), Float(y), Float(z));

        static BigInteger Units(float value)
        {
            var word = Word(value);
            var exponent = (int)((word >> 23) & 255u);
            Assert.NotEqual(255, exponent);
            var fraction = word & 0x007fffffu;
            var integer = new BigInteger(exponent == 0 ? fraction : fraction | 0x00800000u);
            if (exponent != 0)
                integer <<= exponent - 1;
            return (word & 0x80000000u) == 0u ? integer : -integer;
        }

        static bool WithinExact(Float3 delta, Float3 result, float cap)
        {
            var x = Units(result.X) - Units(delta.X);
            var y = Units(result.Y) - Units(delta.Y);
            var z = Units(result.Z) - Units(delta.Z);
            var limit = Units(cap);
            return x * x + y * y + z * z <= limit * limit;
        }

        static void CheckBits(Float3 result, uint x, uint y, uint z)
        {
            Assert.Equal(x, Word(result.X));
            Assert.Equal(y, Word(result.Y));
            Assert.Equal(z, Word(result.Z));
        }

        static MotionWarpStep Step(Float3 position, Float3 delta, Float3 target, float cap,
            bool preserveVertical, float nextPhase = 1f)
        {
            var predicted = position + delta;
            Assert.True(predicted.IsFinite);
            var window = new MotionWarpWindow
            {
                TargetPosition = target,
                StartPhase = 0f,
                EndPhase = 1f,
                WarpTranslation = 1,
                MaxTranslationPerStep = cap,
                PreserveVerticalOffset = preserveVertical ? (byte)1 : (byte)0
            };
            var step = MotionWarp.EvaluateStep(position, Quaternion.Identity, 0f, nextPhase, window, delta);
            Assert.True(step.DeltaPosition.IsFinite);
            Assert.True((position + step.DeltaPosition).IsFinite);
            Assert.Equal(nextPhase, step.Alpha);
            Assert.Equal(nextPhase > 0f ? (byte)1 : (byte)0, step.Active);
            Assert.Equal(0u, Word(step.NewRotation.X));
            Assert.Equal(0u, Word(step.NewRotation.Y));
            Assert.Equal(0u, Word(step.NewRotation.Z));
            Assert.Equal(0x3f800000u, Word(step.NewRotation.W));
            if (preserveVertical)
                Assert.Equal(Word(delta.Y), Word(step.DeltaPosition.Y));
            return step;
        }

        static void RequireWide(Float3 position, Float3 delta, Float3 target, bool preserveVertical,
            bool expectedFiniteError)
        {
            var error = target - (position + delta);
            if (preserveVertical)
                error.Y = 0f;
            Assert.Equal(expectedFiniteError, error.IsFinite);
            Assert.False(Scalar.IsFinite(error.LengthSquared));
        }

        [Theory]
        [InlineData(0x5f800000u, 0x987fffffu, 0x32ffffffu)]
        [InlineData(0x5f800000u, 0x98800000u, 0x32ffffffu)]
        [InlineData(0x5f800000u, 0x98800001u, 0x32ffffffu)]
        [InlineData(0x5f800000u, 0x00000000u, 0x33000000u)]
        [InlineData(0x5f800000u, 0x18800000u, 0x33000000u)]
        [InlineData(0x5f800000u, 0x80000001u, 0x32ffffffu)]
        [InlineData(0xdf800000u, 0x187fffffu, 0xb2ffffffu)]
        [InlineData(0xdf800000u, 0x18800000u, 0xb2ffffffu)]
        [InlineData(0xdf800000u, 0x18800001u, 0xb2ffffffu)]
        [InlineData(0xdf800000u, 0x00000000u, 0xb3000000u)]
        [InlineData(0xdf800000u, 0x98800000u, 0xb3000000u)]
        [InlineData(0xdf800000u, 0x00000001u, 0xb2ffffffu)]
        public void AxisWithOverflowingSquareUsesExactStoredTinyCap(uint targetX, uint deltaX, uint expectedX)
        {
            var position = Float3.Zero;
            var delta = Vector(deltaX, 0, 0);
            var target = Vector(targetX, 0, 0);
            var cap = Float(0x33000000u);
            RequireWide(position, delta, target, false, true);
            var result = Step(position, delta, target, cap, false).DeltaPosition;
            Assert.True(WithinExact(delta, result, cap));
            CheckBits(result, expectedX, 0, 0);
        }

        [Theory]
        [InlineData(0x62400000u, 0x62800000u, 0x00000000u, 0x00000000u, 0x00000000u, 0x00000000u, 0x31a00000u, 0x31400000u, 0x31800000u, 0x00000000u)]
        [InlineData(0x62000000u, 0x62400000u, 0x62c00000u, 0x00000000u, 0x00000000u, 0x00000000u, 0x31e00000u, 0x31000000u, 0x31400000u, 0x31c00000u)]
        [InlineData(0x62400000u, 0x62800000u, 0x00000000u, 0x8d800000u, 0x0d800000u, 0x00000000u, 0x31a00000u, 0x31400000u, 0x31800000u, 0x00000000u)]
        [InlineData(0x62400000u, 0x62800000u, 0x00000000u, 0x0d800000u, 0x8d800000u, 0x00000000u, 0x31a00000u, 0x313fffffu, 0x317fffffu, 0x00000000u)]
        [InlineData(0x62400000u, 0x62800000u, 0x00000000u, 0x0d800000u, 0x00000000u, 0x00000000u, 0x31a00000u, 0x31400000u, 0x31800000u, 0x00000000u)]
        [InlineData(0x62400000u, 0x62800000u, 0x00000000u, 0x8d800000u, 0x8d800000u, 0x00000000u, 0x31a00000u, 0x313fffffu, 0x317fffffu, 0x00000000u)]
        [InlineData(0x62000000u, 0x62400000u, 0x62c00000u, 0x0d800000u, 0x0d800000u, 0x8d800000u, 0x31e00000u, 0x30ffffffu, 0x313fffffu, 0x31bfffffu)]
        [InlineData(0x62000000u, 0x62400000u, 0x62c00000u, 0x8d800000u, 0x8d800000u, 0x0d800000u, 0x31e00000u, 0x31000000u, 0x31400000u, 0x31c00000u)]
        [InlineData(0xe2400000u, 0xe2800000u, 0x00000000u, 0x00000000u, 0x00000000u, 0x00000000u, 0x31a00000u, 0xb1400000u, 0xb1800000u, 0x00000000u)]
        [InlineData(0xe2000000u, 0xe2400000u, 0xe2c00000u, 0x00000000u, 0x00000000u, 0x00000000u, 0x31e00000u, 0xb1000000u, 0xb1400000u, 0xb1c00000u)]
        [InlineData(0xe2400000u, 0xe2800000u, 0x00000000u, 0x0d800000u, 0x8d800000u, 0x00000000u, 0x31a00000u, 0xb1400000u, 0xb1800000u, 0x00000000u)]
        [InlineData(0xe2400000u, 0xe2800000u, 0x00000000u, 0x8d800000u, 0x0d800000u, 0x00000000u, 0x31a00000u, 0xb13fffffu, 0xb17fffffu, 0x00000000u)]
        [InlineData(0xe2400000u, 0xe2800000u, 0x00000000u, 0x8d800000u, 0x00000000u, 0x00000000u, 0x31a00000u, 0xb1400000u, 0xb1800000u, 0x00000000u)]
        [InlineData(0xe2400000u, 0xe2800000u, 0x00000000u, 0x0d800000u, 0x0d800000u, 0x00000000u, 0x31a00000u, 0xb13fffffu, 0xb17fffffu, 0x00000000u)]
        [InlineData(0xe2000000u, 0xe2400000u, 0xe2c00000u, 0x8d800000u, 0x8d800000u, 0x0d800000u, 0x31e00000u, 0xb0ffffffu, 0xb13fffffu, 0xb1bfffffu)]
        [InlineData(0xe2000000u, 0xe2400000u, 0xe2c00000u, 0x0d800000u, 0x0d800000u, 0x8d800000u, 0x31e00000u, 0xb1000000u, 0xb1400000u, 0xb1c00000u)]
        public void WideTinyDiagonalsKeepExactValidBitsAndRepairOnlyExcess(
            uint tx, uint ty, uint tz, uint dx, uint dy, uint dz, uint capWord,
            uint expectedX, uint expectedY, uint expectedZ)
        {
            var position = Float3.Zero;
            var target = Vector(tx, ty, tz);
            var delta = Vector(dx, dy, dz);
            var cap = Float(capWord);
            RequireWide(position, delta, target, false, true);
            var result = Step(position, delta, target, cap, false).DeltaPosition;
            Assert.True(WithinExact(delta, result, cap));
            CheckBits(result, expectedX, expectedY, expectedZ);
        }

        [Theory]
        [InlineData(0xff7fffffu, 0x00000000u, 0x00000000u, 0x00000000u, 0x00000000u, 0x00000000u, 0x7f7fffffu, 0x00000000u, 0x00000000u, 0x33000000u, false, false, 0x33000000u, 0x00000000u, 0x00000000u)]
        [InlineData(0x7f000000u, 0x00000000u, 0x00000000u, 0xff000000u, 0x00000000u, 0x00000000u, 0x62000000u, 0x62800000u, 0x00000000u, 0x33000000u, false, true, 0xff000000u, 0x32e4f92eu, 0x00000000u)]
        [InlineData(0x00000000u, 0x00000000u, 0x00000000u, 0x98800000u, 0x30800000u, 0x00000000u, 0x5f800000u, 0x5f800000u, 0x00000000u, 0x33000000u, true, true, 0x32ffffffu, 0x30800000u, 0x00000000u)]
        [InlineData(0x00000000u, 0x00000000u, 0x00000000u, 0x8d800000u, 0x00000000u, 0x00000000u, 0x5f800000u, 0x00000000u, 0x00000000u, 0x358637bcu, false, true, 0x358637bbu, 0x00000000u, 0x00000000u)]
        [InlineData(0x00000000u, 0x00000000u, 0x00000000u, 0x80000001u, 0x00000000u, 0x00000000u, 0x5f800000u, 0x00000000u, 0x00000000u, 0x00000001u, false, true, 0x80000000u, 0x00000000u, 0x00000000u)]
        [InlineData(0x00000000u, 0x00000000u, 0x00000000u, 0x80000001u, 0x00000000u, 0x00000000u, 0x5f800000u, 0x00000000u, 0x00000000u, 0x007fffffu, false, true, 0x007ffffeu, 0x00000000u, 0x00000000u)]
        [InlineData(0x00000000u, 0x00000000u, 0x00000000u, 0x80000001u, 0x00000000u, 0x00000000u, 0x5f800000u, 0x00000000u, 0x00000000u, 0x00800000u, false, true, 0x007fffffu, 0x00000000u, 0x00000000u)]
        [InlineData(0x7f7fffffu, 0x00000000u, 0x00000000u, 0x00000000u, 0x00000000u, 0x00000000u, 0xff7fffffu, 0x00000000u, 0x00000000u, 0x33000000u, false, false, 0xb3000000u, 0x00000000u, 0x00000000u)]
        [InlineData(0xff000000u, 0x00000000u, 0x00000000u, 0x7f000000u, 0x00000000u, 0x00000000u, 0xe2000000u, 0xe2800000u, 0x00000000u, 0x33000000u, false, true, 0x7f000000u, 0xb2e4f92eu, 0x00000000u)]
        [InlineData(0x00000000u, 0x00000000u, 0x00000000u, 0x18800000u, 0xb0800000u, 0x00000000u, 0xdf800000u, 0xdf800000u, 0x00000000u, 0x33000000u, true, true, 0xb2ffffffu, 0xb0800000u, 0x00000000u)]
        [InlineData(0x00000000u, 0x00000000u, 0x00000000u, 0x0d800000u, 0x00000000u, 0x00000000u, 0xdf800000u, 0x00000000u, 0x00000000u, 0x358637bcu, false, true, 0xb58637bbu, 0x00000000u, 0x00000000u)]
        [InlineData(0x00000000u, 0x00000000u, 0x00000000u, 0x00000001u, 0x00000000u, 0x00000000u, 0xdf800000u, 0x00000000u, 0x00000000u, 0x00000001u, false, true, 0x00000000u, 0x00000000u, 0x00000000u)]
        [InlineData(0x00000000u, 0x00000000u, 0x00000000u, 0x00000001u, 0x00000000u, 0x00000000u, 0xdf800000u, 0x00000000u, 0x00000000u, 0x007fffffu, false, true, 0x807ffffeu, 0x00000000u, 0x00000000u)]
        [InlineData(0x00000000u, 0x00000000u, 0x00000000u, 0x00000001u, 0x00000000u, 0x00000000u, 0xdf800000u, 0x00000000u, 0x00000000u, 0x00800000u, false, true, 0x807fffffu, 0x00000000u, 0x00000000u)]
        public void WideTinyBoundaryPredictionRecoveryAndVerticalControls(
            uint px, uint py, uint pz, uint dx, uint dy, uint dz,
            uint tx, uint ty, uint tz, uint capWord, bool preserveVertical, bool finiteError,
            uint expectedX, uint expectedY, uint expectedZ)
        {
            var position = Vector(px, py, pz);
            var target = Vector(tx, ty, tz);
            var delta = Vector(dx, dy, dz);
            var cap = Float(capWord);
            RequireWide(position, delta, target, preserveVertical, finiteError);
            var result = Step(position, delta, target, cap, preserveVertical).DeltaPosition;
            Assert.True(WithinExact(delta, result, cap));
            CheckBits(result, expectedX, expectedY, expectedZ);
        }

        [Theory]
        [InlineData(0x8d800000u, 0x5f800000u, 0x358637bdu)]
        [InlineData(0x0d800000u, 0xdf800000u, 0xb58637bdu)]
        public void ExactMagnitudeEpsilonRetainsTheInheritedWideBoundary(uint rootX, uint targetX, uint expectedX)
        {
            var position = Float3.Zero;
            var delta = Vector(rootX, 0, 0);
            var target = Vector(targetX, 0, 0);
            var cap = Scalar.MagnitudeEpsilon;
            Assert.Equal(0x358637bdu, Word(cap));
            RequireWide(position, delta, target, false, true);
            var result = Step(position, delta, target, cap, false).DeltaPosition;
            CheckBits(result, expectedX, 0, 0);
            Assert.False(WithinExact(delta, result, cap));
        }

        [Theory]
        [InlineData(0x00000000u, 0x00000001u, 0x00000000u, 0x00000000u)]
        [InlineData(0x00000001u, 0x00000001u, 0x00000000u, 0x00000001u)]
        [InlineData(0x00000002u, 0x00000001u, 0x00000000u, 0x00000001u)]
        [InlineData(0x32800000u, 0x30800000u, 0x25800000u, 0x30800000u)]
        [InlineData(0x80000000u, 0x00000001u, 0x00000000u, 0x00000000u)]
        [InlineData(0x80000001u, 0x00000001u, 0x00000000u, 0x80000001u)]
        [InlineData(0x80000002u, 0x00000001u, 0x00000000u, 0x80000001u)]
        [InlineData(0xb2800000u, 0x30800000u, 0x25800000u, 0xb0800000u)]
        public void FiniteTinyPathKeepsZeroAndUnderflowingSquareBehavior(
            uint targetX, uint capWord, uint lengthWord, uint expectedX)
        {
            var position = Float3.Zero;
            var delta = Float3.Zero;
            var target = Vector(targetX, 0, 0);
            var cap = Float(capWord);
            Assert.True(target.IsFinite);
            Assert.True(Scalar.IsFinite(target.LengthSquared));
            Assert.Equal(lengthWord, Word(target.LengthSquared));
            var result = Step(position, delta, target, cap, false).DeltaPosition;
            Assert.True(WithinExact(delta, result, cap));
            CheckBits(result, expectedX, 0, 0);
        }

        [Theory]
        [InlineData(0x98800000u, 0x5f800000u)]
        [InlineData(0x18800000u, 0xdf800000u)]
        public void HeldWindowDoesNotEnterEitherTranslationPath(uint rootX, uint targetX)
        {
            var position = Float3.Zero;
            var delta = Vector(rootX, 0, 0);
            var target = Vector(targetX, 0, 0);
            var cap = Float(0x33000000u);
            var result = Step(position, delta, target, cap, false, 0f).DeltaPosition;
            CheckBits(result, rootX, 0, 0);
        }
    }
}
