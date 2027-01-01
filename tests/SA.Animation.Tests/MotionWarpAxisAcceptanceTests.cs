using System;
using SA.Animation;
using SA.Motion.Numerics;
using Xunit;

namespace SA.Animation.Tests
{
    public sealed class MotionWarpAxisAcceptanceTests
    {
        [Theory]
        [InlineData(unchecked((int)0xA1800000), 0x3089705E, false)]
        [InlineData(0x21800000, 0x3089705F, true)]
        public void RoundedAxisEqualityUsesWidenedTinyCapDecision(int rootXBits, int expectedXBits, bool keepOld)
        {
            const int capBits = 0x3089705F;
            var cap = BitConverter.Int32BitsToSingle(capBits);
            var x = BitConverter.Int32BitsToSingle(rootXBits);
            var delta = new Float3(x, 1f, 1f);
            var position = new Float3(-x, -1f, -1f);
            var window = new MotionWarpWindow
            {
                TargetPosition = new Float3(cap, 0f, 0f),
                EndPhase = 1f,
                MaxTranslationPerStep = cap,
                WarpTranslation = 1
            };

            var oldX = x + cap;
            Assert.Equal(capBits, BitConverter.SingleToInt32Bits(oldX));
            Assert.Equal(capBits, BitConverter.SingleToInt32Bits(Math.Abs(oldX - x)));
            Assert.Equal(keepOld, Math.Abs((double)oldX - x) <= cap);

            var step = MotionWarp.EvaluateStep(position, Quaternion.Identity, 0f, 1f, window, delta);
            Assert.True(step.DeltaPosition.IsFinite);
            Assert.Equal(expectedXBits, BitConverter.SingleToInt32Bits(step.DeltaPosition.X));
            Assert.Equal(0x3F800000, BitConverter.SingleToInt32Bits(step.DeltaPosition.Y));
            Assert.Equal(0x3F800000, BitConverter.SingleToInt32Bits(step.DeltaPosition.Z));
            Assert.True(Math.Abs((double)step.DeltaPosition.X - x) <= cap);
            Assert.Equal(Quaternion.Identity, step.NewRotation);
            Assert.Equal(1f, step.Alpha);
            Assert.Equal((byte)1, step.Active);
        }
    }
}
