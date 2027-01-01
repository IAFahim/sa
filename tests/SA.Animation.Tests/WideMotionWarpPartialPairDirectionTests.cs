using System;
using BigInteger = System.Numerics.BigInteger;
using SA.Animation;
using SA.Motion.Numerics;
using Xunit;

namespace SA.Animation.Tests
{
    public sealed class WideMotionWarpPartialPairDirectionTests
    {
        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public void AdvancingWideWarpDoesNotDistortAnAlreadyRoundedMixedPairDirection(bool negative)
        {
            var sign = negative ? 0x80000000u : 0u;
            var direction = negative ? -BigInteger.One : BigInteger.One;
            var position = new Float3(Raw(0x7f000000u ^ sign), Raw(0x7f000000u ^ sign), 0f);
            var delta = new Float3(Raw(0xff000000u ^ sign), Raw(0xfeffffffu ^ sign), 0f);
            var target = new Float3(Raw(0x6f800003u ^ sign), Raw(0x64c00000u ^ sign), Raw(0x73000000u ^ sign));
            var cap = Raw(0x3f8009efu);
            var expectedZ = Raw(0x3f35124au ^ sign);
            var window = new MotionWarpWindow
            {
                TargetPosition = target,
                EndPhase = 1f,
                WarpTranslation = 1,
                MaxTranslationPerStep = cap
            };

            Assert.True(float.IsPositiveInfinity((target - (position + delta)).LengthSquared));
            var x = Units(target.X) - Units(position.X) - Units(delta.X);
            var y = Units(target.Y) - Units(position.Y) - Units(delta.Y);
            var z = Units(target.Z) - Units(position.Z) - Units(delta.Z);
            var c = Units(cap);
            var norm = x * x + y * y + z * z;
            var r = BigInteger.One << 222;
            var l = BigInteger.One << 252;
            Assert.Equal(BigInteger.Zero, Units(position.X) + Units(delta.X));
            Assert.Equal(direction * l, Units(position.Y) + Units(delta.Y));
            Assert.Equal(direction * ((BigInteger.One << 245) + 3 * r), x);
            Assert.Equal(direction * (-l + 3 * r), y);
            Assert.Equal(direction * l, z);
            Assert.True(norm > c * c);

            var rootX = direction * Units(delta.X);
            var rootY = direction * Units(delta.Y);
            Assert.True(Units(Raw(0xfeffffffu)) - rootX > 2 * c);
            Assert.True(rootY - Units(Raw(0xff000000u)) > 2 * c);
            Assert.True(Units(float.MaxValue) - rootX > c);
            Assert.True(Units(float.MaxValue) + rootY > c);

            var magnitude = Units(Raw(0x3f35124au));
            var lower = Units(Raw(0x3f351249u)) + magnitude;
            var upper = magnitude + Units(Raw(0x3f35124bu));
            AssertRoundedDirection(c, z, norm, lower, upper, BigInteger.One, BigInteger.One);
            var lengthDenominator = BigInteger.One << 50;
            AssertRoundedDirection(c, z, norm, lower, upper,
                lengthDenominator - 1, lengthDenominator);

            var step = MotionWarp.EvaluateStep(position, Quaternion.Identity, 0f, 1f, window, delta);
            var result = step.DeltaPosition;
            Assert.True(result.IsFinite);
            Assert.Equal(Bits(delta.X), Bits(result.X));
            Assert.Equal(Bits(delta.Y), Bits(result.Y));
            Assert.Equal(Bits(expectedZ), Bits(result.Z));

            var appliedX = Units(result.X) - Units(delta.X);
            var appliedY = Units(result.Y) - Units(delta.Y);
            var appliedZ = Units(result.Z) - Units(delta.Z);
            Assert.True(appliedX * appliedX + appliedY * appliedY + appliedZ * appliedZ <= c * c);

            var predicted = position + result;
            Assert.True(predicted.IsFinite);
            Assert.Equal(0u, Bits(predicted.X));
            Assert.Equal(0x73000000u ^ sign, Bits(predicted.Y));
            Assert.Equal(Bits(expectedZ), Bits(predicted.Z));
            Assert.Equal(1f, step.Alpha);
            Assert.Equal((byte)1, step.Active);
            Assert.Equal(Quaternion.Identity, step.NewRotation);
        }

        static void AssertRoundedDirection(BigInteger cap, BigInteger z, BigInteger norm,
            BigInteger lowerMidpointTwice, BigInteger upperMidpointTwice,
            BigInteger scaleNumerator, BigInteger scaleDenominator)
        {
            var lhs = 4 * cap * cap * z * z * scaleNumerator * scaleNumerator;
            var rhsFactor = norm * scaleDenominator * scaleDenominator;
            Assert.True(lhs > lowerMidpointTwice * lowerMidpointTwice * rhsFactor);
            Assert.True(lhs < upperMidpointTwice * upperMidpointTwice * rhsFactor);
        }

        static float Raw(uint bits) => BitConverter.Int32BitsToSingle(unchecked((int)bits));

        static uint Bits(float value) => unchecked((uint)BitConverter.SingleToInt32Bits(value));

        static BigInteger Units(float value)
        {
            var bits = Bits(value);
            int exponent = (int)((bits >> 23) & 255u);
            Assert.NotEqual(255, exponent);
            var mantissa = new BigInteger(bits & 0x007fffffu);
            if (exponent != 0)
                mantissa = (mantissa + new BigInteger(0x00800000u)) << (exponent - 1);
            return (bits & 0x80000000u) != 0 ? -mantissa : mantissa;
        }
    }
}
