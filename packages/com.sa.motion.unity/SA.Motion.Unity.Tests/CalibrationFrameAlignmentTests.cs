using System;
using NUnit.Framework;
using SA.Animation.Content;
using SA.Motion.Numerics;

namespace SA.Motion.Unity.Tests
{
    public class CalibrationFrameAlignmentTests
    {
        const float Tolerance = 1e-5f;

        [TestCase(0.001f)]
        [TestCase(-0.001f)]
        [TestCase(0.003f)]
        [TestCase(-0.003f)]
        [TestCase(0.0045f)]
        [TestCase(-0.0045f)]
        [TestCase(0.005f)]
        [TestCase(-0.005f)]
        public void NearOppositeFinitePrimaryWithRequestedRoll(float deviation)
        {
            Check(new Float3(1, 0, 0), new Float3(0, 1, 0), new Float3(-1, deviation, 0), new Float3(0, 0, 1));
        }

        [TestCase(0.002f)]
        [TestCase(-0.002f)]
        public void NearOppositeObliquePrimaryWithIndependentRoll(float deviation)
        {
            Check(new Float3(.6f, .8f, 0), new Float3(-.8f, .6f, 0),
                new Float3(-.6f + .8f * deviation, -.8f - .6f * deviation, 0), new Float3(0, 0, -1));
        }

        [Test]
        public void ExactOppositeWithRequestedRollRemainsAligned()
        {
            Check(new Float3(1, 0, 0), new Float3(0, 1, 0), new Float3(-1, 0, 0), new Float3(0, 0, 1));
        }

        [Test]
        public void OrdinaryPrimaryAndProjectedSecondaryRemainAligned()
        {
            Check(new Float3(1, 2, 0), new Float3(0, 1, 2), new Float3(2, 0, 1), new Float3(1, -2, 0));
        }

        static void Check(Float3 primary, Float3 secondary, Float3 desiredPrimary, Float3 desiredSecondary)
        {
            Assert.IsTrue(CalibrationFrame.TryRotation(primary, secondary, desiredPrimary, desiredSecondary, out var rotation));
            Assert.IsTrue(rotation.IsValidRotation);
            Assert.IsTrue(Math.Abs(Quaternion.Dot(rotation, rotation) - 1f) <= Tolerance);

            var source = primary / primary.Length;
            var target = desiredPrimary / desiredPrimary.Length;
            var sourceSide = secondary - source * Float3.Dot(source, secondary);
            var targetSide = desiredSecondary - target * Float3.Dot(target, desiredSecondary);
            sourceSide /= sourceSide.Length;
            targetSide /= targetSide.Length;
            var primaryError = (Quaternion.Rotate(rotation, source) - target).Length;
            var secondaryError = (Quaternion.Rotate(rotation, sourceSide) - targetSide).Length;
            Assert.IsTrue(primaryError <= Tolerance, $"Primary alignment error {primaryError:R}, secondary {secondaryError:R}; expected <= {Tolerance:R}.");
            Assert.IsTrue(secondaryError <= Tolerance, $"Secondary alignment error {secondaryError:R}; expected <= {Tolerance:R}.");

            Assert.IsTrue(CalibrationFrame.TryRotation(primary, secondary, desiredPrimary, desiredSecondary, out var repeated));
            Assert.AreEqual(rotation.X, repeated.X);
            Assert.AreEqual(rotation.Y, repeated.Y);
            Assert.AreEqual(rotation.Z, repeated.Z);
            Assert.AreEqual(rotation.W, repeated.W);
        }
    }
}
