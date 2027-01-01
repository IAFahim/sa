using System;
using SA.Animation;
using SA.Motion.Numerics;
using Xunit;

namespace SA.Animation.Tests
{
    public sealed class MotionWarpSmallCapTests
    {
        [Theory]
        [InlineData(0x32000000, 0x34800000, 1)]
        [InlineData(0x32000000, 0x34800000, -1)]
        [InlineData(0x17800000, 0x1A000000, 1)]
        [InlineData(0x17800000, 0x1A000000, -1)]
        [InlineData(0x00000001, 0x01800000, 1)]
        [InlineData(0x00000001, 0x01800000, -1)]
        public void PositiveSmallCapLimitsSignedAdvancingCorrection(int capBits, int targetBits, int sign)
        {
            var cap = BitConverter.Int32BitsToSingle(capBits);
            var target = sign * BitConverter.Int32BitsToSingle(targetBits);
            var step = Evaluate(target, cap);
            AssertCommon(step);
            Assert.Equal(sign * cap, step.DeltaPosition.X);
            var delta = (double)step.DeltaPosition.X;
            Assert.True(delta * delta <= (double)cap * cap);
        }

        [Theory]
        [InlineData(0x32000000, 0x34800000, 1, 0)]
        [InlineData(0x32000000, 0x34800000, -1, 0)]
        [InlineData(0x32000000, 0x34800000, 1, -1)]
        [InlineData(0x32000000, 0x34800000, -1, -1)]
        [InlineData(0x17800000, 0x1A000000, 1, 0)]
        [InlineData(0x17800000, 0x1A000000, -1, 0)]
        [InlineData(0x17800000, 0x1A000000, 1, -1)]
        [InlineData(0x17800000, 0x1A000000, -1, -1)]
        [InlineData(0x00000001, 0x01800000, 1, 0)]
        [InlineData(0x00000001, 0x01800000, -1, 0)]
        [InlineData(0x00000001, 0x01800000, 1, -1)]
        [InlineData(0x00000001, 0x01800000, -1, -1)]
        public void NonPositiveCapLeavesSignedAdvancingCorrectionUncapped(int capBits, int targetBits, int sign, int capSign)
        {
            var cap = capSign * BitConverter.Int32BitsToSingle(capBits);
            var target = sign * BitConverter.Int32BitsToSingle(targetBits);
            var step = Evaluate(target, cap);
            AssertCommon(step);
            Assert.Equal(target * .5f, step.DeltaPosition.X);
        }

        [Theory]
        [InlineData(0x32000000, 1)]
        [InlineData(0x32000000, -1)]
        [InlineData(0x17800000, 1)]
        [InlineData(0x17800000, -1)]
        public void PositiveSmallCapLeavesSmallerSignedCorrectionUnchanged(int capBits, int sign)
        {
            var cap = BitConverter.Int32BitsToSingle(capBits);
            var target = sign * cap;
            var step = Evaluate(target, cap);
            AssertCommon(step);
            Assert.Equal(target * .5f, step.DeltaPosition.X);
        }

        [Theory]
        [InlineData(0x32000000)]
        [InlineData(0x17800000)]
        [InlineData(0x00000001)]
        public void PositiveSmallCapKeepsZeroErrorZero(int capBits)
        {
            var cap = BitConverter.Int32BitsToSingle(capBits);
            var step = Evaluate(0f, cap);
            AssertCommon(step);
            Assert.Equal(0f, step.DeltaPosition.X);
        }

        [Theory]
        [InlineData(0x41200000)]
        [InlineData(0x32000000)]
        [InlineData(0x17800000)]
        [InlineData(0x00000001)]
        [InlineData(0x00000000)]
        public void RoundedPredictionWithNoErrorPreservesRootDelta(int capBits)
        {
            var position = new Float3(16777216f, 0f, 0f);
            var delta = new Float3(1f, 0f, 0f);
            var window = new MotionWarpWindow
            {
                TargetPosition = position,
                EndPhase = 1f,
                MaxTranslationPerStep = BitConverter.Int32BitsToSingle(capBits),
                WarpTranslation = 1
            };
            var step = MotionWarp.EvaluateStep(position, Quaternion.Identity, 0f, 1f, window, delta);
            Assert.True(step.DeltaPosition.IsFinite);
            Assert.Equal(delta, step.DeltaPosition);
            Assert.Equal(Quaternion.Identity, step.NewRotation);
            Assert.Equal(1f, step.Alpha);
            Assert.Equal((byte)1, step.Active);
        }

        [Theory]
        [InlineData(0x32000000, 1)]
        [InlineData(0x32000000, -1)]
        [InlineData(0x17800000, 1)]
        [InlineData(0x17800000, -1)]
        public void PositiveSmallCapLimitsChangeToRootDeltaAndPreservesVertical(int capBits, int sign)
        {
            var cap = BitConverter.Int32BitsToSingle(capBits);
            var delta = new Float3(sign * cap * 2f, .25f, 0f);
            var window = new MotionWarpWindow
            {
                TargetPosition = new Float3(sign * cap * 34f, 5f, 0f),
                EndPhase = 1f,
                MaxTranslationPerStep = cap,
                WarpTranslation = 1,
                PreserveVerticalOffset = 1
            };
            var step = MotionWarp.EvaluateStep(Float3.Zero, Quaternion.Identity, 0f, .5f, window, delta);
            Assert.True(step.DeltaPosition.IsFinite);
            Assert.Equal(sign * cap * 3f, step.DeltaPosition.X);
            Assert.Equal(delta.Y, step.DeltaPosition.Y);
            Assert.Equal(0f, step.DeltaPosition.Z);
            Assert.Equal(Quaternion.Identity, step.NewRotation);
            Assert.Equal(.5f, step.Alpha);
            Assert.Equal((byte)1, step.Active);
            var applied = (double)step.DeltaPosition.X - delta.X;
            Assert.True(applied * applied <= (double)cap * cap);
        }

        [Theory]
        [InlineData(0x7f800000)]
        [InlineData(unchecked((int)0xff800000))]
        [InlineData(0x7fc00000)]
        [InlineData(unchecked((int)0xffc00000))]
        [InlineData(unchecked((int)0x80000000))]
        public void InvalidOrNegativeZeroCapLeavesOrdinaryCorrectionUncapped(int capBits)
        {
            var cap = BitConverter.Int32BitsToSingle(capBits);
            var ordinary = Evaluate(4f, cap);
            AssertCommon(ordinary);
            Assert.Equal(2f, ordinary.DeltaPosition.X);
        }

        [Theory]
        [InlineData(0x32000000, 1, 1, 0x31999999, 0x31cccccc)]
        [InlineData(0x32000000, -1, -1, unchecked((int)0xb1999999), unchecked((int)0xb1cccccc))]
        [InlineData(0x17800000, 1, -1, 0x17199999, unchecked((int)0x974ccccc))]
        [InlineData(0x17800000, -1, 1, unchecked((int)0x97199999), 0x174ccccc)]
        public void RoundedTinyDiagonalCorrectionStaysWithinCap(int capBits, int signX, int signZ, int xBits, int zBits)
        {
            var cap = BitConverter.Int32BitsToSingle(capBits);
            var window = new MotionWarpWindow
            {
                TargetPosition = new Float3(signX * cap * 6f, 0f, signZ * cap * 8f),
                EndPhase = 1f,
                MaxTranslationPerStep = cap,
                WarpTranslation = 1
            };
            var step = MotionWarp.EvaluateStep(Float3.Zero, Quaternion.Identity, 0f, .5f, window, Float3.Zero);
            Assert.True(step.DeltaPosition.IsFinite);
            Assert.Equal(xBits, BitConverter.SingleToInt32Bits(step.DeltaPosition.X));
            Assert.Equal(zBits, BitConverter.SingleToInt32Bits(step.DeltaPosition.Z));
            Assert.Equal(0f, step.DeltaPosition.Y);
            Assert.Equal(Quaternion.Identity, step.NewRotation);
            Assert.Equal(.5f, step.Alpha);
            Assert.Equal((byte)1, step.Active);
            var x = (double)step.DeltaPosition.X;
            var z = (double)step.DeltaPosition.Z;
            Assert.True(x * x + z * z <= (double)cap * cap);
        }

        [Theory]
        [InlineData(1, 0x31fffffe, 0x22fffffe)]
        [InlineData(-1, unchecked((int)0xb1fffffe), unchecked((int)0xa2fffffe))]
        public void NewRepairDoesNotCreditRoundedNormEqualityWithAnotherAxis(int sign, int xBits, int zBits)
        {
            var cap = BitConverter.Int32BitsToSingle(0x32000000);
            var window = new MotionWarpWindow
            {
                TargetPosition = new Float3(sign * BitConverter.Int32BitsToSingle(0x34800000), 0f,
                    sign * BitConverter.Int32BitsToSingle(0x25800000)),
                EndPhase = 1f,
                MaxTranslationPerStep = cap,
                WarpTranslation = 1
            };
            var step = MotionWarp.EvaluateStep(Float3.Zero, Quaternion.Identity, 0f, .5f, window, Float3.Zero);
            Assert.True(step.DeltaPosition.IsFinite);
            Assert.Equal(xBits, BitConverter.SingleToInt32Bits(step.DeltaPosition.X));
            Assert.Equal(zBits, BitConverter.SingleToInt32Bits(step.DeltaPosition.Z));
            Assert.True(Math.Abs(step.DeltaPosition.X) < cap);
            Assert.Equal(0f, step.DeltaPosition.Y);
            Assert.Equal(Quaternion.Identity, step.NewRotation);
            Assert.Equal(.5f, step.Alpha);
            Assert.Equal((byte)1, step.Active);
        }

        [Theory]
        [InlineData(1, 0x31fffffe)]
        [InlineData(-1, unchecked((int)0xb1fffffe))]
        public void NewRepairRejectsRoundedAxisEqualityAcrossTinyRootDelta(int sign, int xBits)
        {
            var cap = BitConverter.Int32BitsToSingle(0x32000000);
            var position = new Float3(sign * float.Epsilon, 0f, 0f);
            var delta = new Float3(-sign * float.Epsilon, 0f, 0f);
            var window = new MotionWarpWindow
            {
                TargetPosition = new Float3(sign * BitConverter.Int32BitsToSingle(0x34800000), 0f, 0f),
                EndPhase = 1f,
                MaxTranslationPerStep = cap,
                WarpTranslation = 1
            };
            var step = MotionWarp.EvaluateStep(position, Quaternion.Identity, 0f, .5f, window, delta);
            AssertCommon(step);
            Assert.Equal(xBits, BitConverter.SingleToInt32Bits(step.DeltaPosition.X));
            Assert.True(Math.Abs(step.DeltaPosition.X) < cap);
        }

        [Fact]
        public void PreviouslyClampedTinyCapKeepsLegacyOutputBits()
        {
            var cap = BitConverter.Int32BitsToSingle(0x32000000);
            var window = new MotionWarpWindow
            {
                TargetPosition = new Float3(2f, 18f, 0f),
                EndPhase = 1f,
                MaxTranslationPerStep = cap,
                WarpTranslation = 1
            };
            var step = MotionWarp.EvaluateStep(Float3.Zero, Quaternion.Identity, 0f, .5f, window, Float3.Zero);
            Assert.True(step.DeltaPosition.IsFinite);
            Assert.Equal(0x306229ec, BitConverter.SingleToInt32Bits(step.DeltaPosition.X));
            Assert.Equal(0x31fe6f2a, BitConverter.SingleToInt32Bits(step.DeltaPosition.Y));
            Assert.Equal(0f, step.DeltaPosition.Z);
            Assert.Equal(Quaternion.Identity, step.NewRotation);
            Assert.Equal(.5f, step.Alpha);
            Assert.Equal((byte)1, step.Active);
            var x = (double)step.DeltaPosition.X;
            var y = (double)step.DeltaPosition.Y;
            Assert.True(x * x + y * y <= (double)cap * cap);
        }

        [Fact]
        public void PreviouslyClampedSmallestCapPreservesLegacyFactorUnderflow()
        {
            var step = Evaluate(4f, float.Epsilon);
            AssertCommon(step);
            Assert.Equal(0f, step.DeltaPosition.X);
        }

        static MotionWarpStep Evaluate(float targetX, float cap)
        {
            var window = new MotionWarpWindow
            {
                TargetPosition = new Float3(targetX, 0f, 0f),
                EndPhase = 1f,
                MaxTranslationPerStep = cap,
                WarpTranslation = 1
            };
            return MotionWarp.EvaluateStep(Float3.Zero, Quaternion.Identity, 0f, .5f, window, Float3.Zero);
        }

        static void AssertCommon(MotionWarpStep step)
        {
            Assert.True(step.DeltaPosition.IsFinite);
            Assert.Equal(0f, step.DeltaPosition.Y);
            Assert.Equal(0f, step.DeltaPosition.Z);
            Assert.Equal(Quaternion.Identity, step.NewRotation);
            Assert.Equal(.5f, step.Alpha);
            Assert.Equal((byte)1, step.Active);
        }
    }
}
