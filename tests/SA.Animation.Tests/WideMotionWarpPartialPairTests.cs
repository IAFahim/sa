using System;
using SA.Animation;
using SA.Motion.Numerics;
using Xunit;

namespace SA.Animation.Tests
{
    public sealed class WideMotionWarpPartialPairTests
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
        public void AdvancingWideWarpKeepsTheExactPairedDirection(bool targetEqualsRoot, bool negative, bool threeAxes, bool aligned)
        {
            var sign = negative ? -1f : 1f;
            var large = sign * BitConverter.Int32BitsToSingle(0x7f000000);
            var unit = BitConverter.Int32BitsToSingle(0x64000000);
            var small = sign * (aligned ? 4f : 3f) * unit;
            var other = sign * (aligned ? 3f : 4f) * unit;
            var last = threeAxes ? sign * 12f * unit : 0f;
            var position = new Float3(targetEqualsRoot ? small : large, 0f, 0f);
            var root = new Float3(targetEqualsRoot ? large : -large, 0f, 0f);
            var target = new Float3(targetEqualsRoot ? large : small, other, last);
            var cap = threeAxes ? 13f : 10f;
            var window = new MotionWarpWindow
            {
                TargetPosition = target,
                StartPhase = 0f,
                EndPhase = 1f,
                WarpTranslation = 1,
                MaxTranslationPerStep = cap
            };

            var rawError = target - (position + root);
            Assert.True(rawError.IsFinite);
            Assert.True(float.IsPositiveInfinity(rawError.LengthSquared));

            var pairedError = targetEqualsRoot ? -(double)position.X : target.X;
            var orderedError = ((double)target.X - position.X) - root.X;
            Assert.Equal((targetEqualsRoot ? -sign : sign) * 4d * unit, orderedError);
            Assert.Equal(aligned, pairedError == orderedError);
            Assert.NotEqual(0d, orderedError);

            var step = MotionWarp.EvaluateStep(position, Quaternion.Identity, 0f, 1f, window, root);
            var expectedY = sign * (aligned ? (threeAxes ? 3f : 6f) : (threeAxes ? 4f : 8f));
            var expectedZ = threeAxes ? sign * 12f : 0f;
            Assert.True(step.DeltaPosition.IsFinite);
            Assert.Equal(BitConverter.SingleToInt32Bits(root.X), BitConverter.SingleToInt32Bits(step.DeltaPosition.X));
            Assert.Equal(BitConverter.SingleToInt32Bits(expectedY), BitConverter.SingleToInt32Bits(step.DeltaPosition.Y));
            Assert.Equal(BitConverter.SingleToInt32Bits(expectedZ), BitConverter.SingleToInt32Bits(step.DeltaPosition.Z));

            var appliedY = (double)step.DeltaPosition.Y - root.Y;
            var appliedZ = (double)step.DeltaPosition.Z - root.Z;
            Assert.InRange(appliedY * appliedY + appliedZ * appliedZ, double.Epsilon, (double)cap * cap);
            var predicted = position + step.DeltaPosition;
            Assert.True(predicted.IsFinite);
            Assert.Equal(targetEqualsRoot ? large : 0f, predicted.X);
            Assert.Equal(expectedY, predicted.Y);
            Assert.Equal(expectedZ, predicted.Z);
            Assert.Equal(1f, step.Alpha);
            Assert.Equal((byte)1, step.Active);
            Assert.Equal(Quaternion.Identity, step.NewRotation);
        }
    }
}
