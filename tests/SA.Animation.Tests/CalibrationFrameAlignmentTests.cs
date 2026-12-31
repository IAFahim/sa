using SA.Animation.Content;
using SA.Motion.Numerics;
using Xunit;

namespace SA.Animation.Tests;

public class CalibrationFrameAlignmentTests
{
    const float Tolerance = 1e-5f;

    [Theory]
    [InlineData(0.003f)]
    [InlineData(-0.003f)]
    [InlineData(0.001f)]
    [InlineData(-0.001f)]
    [InlineData(0.0045f)]
    [InlineData(-0.0045f)]
    [InlineData(0.005f)]
    [InlineData(-0.005f)]
    [InlineData(0.0075f)]
    [InlineData(-0.0075f)]
    [InlineData(0.01f)]
    [InlineData(-0.01f)]
    public void AlignsNearOppositeFinitePrimaryWithoutInventingAnExactHalfTurn(float deviation)
    {
        Check(new Float3(1, 0, 0), new Float3(0, 1, 0),
              new Float3(-1, deviation, 0), new Float3(0, 0, 1));
    }

    [Theory]
    [InlineData(0.002f)]
    [InlineData(-0.002f)]
    public void AlignsNearOppositeObliquePrimaryWithIndependentRoll(float deviation)
    {
        Check(new Float3(.6f, .8f, 0), new Float3(-.8f, .6f, 0),
              new Float3(-.6f + .8f * deviation, -.8f - .6f * deviation, 0), new Float3(0, 0, -1));
    }

    [Fact]
    public void ExactOppositeWithRequestedRollRemainsAligned()
    {
        Check(new Float3(1, 0, 0), new Float3(0, 1, 0),
              new Float3(-1, 0, 0), new Float3(0, 0, 1));
    }

    [Fact]
    public void OrdinaryPrimaryAndProjectedSecondaryRemainAligned()
    {
        Check(new Float3(1, 2, 0), new Float3(0, 1, 2),
              new Float3(2, 0, 1), new Float3(1, -2, 0));
    }

    [Fact]
    public void NearOppositeFiniteFramesAlignAcrossDeterministicOrientationsAndRoll()
    {
        var random = new Random(47019);
        var worstPrimary = 0f;
        var worstSecondary = 0f;
        var failures = 0;
        for (var i = 0; i < 512; i++)
        {
            Float3 RandomVector() => new Float3((float)(2 * random.NextDouble() - 1), (float)(2 * random.NextDouble() - 1), (float)(2 * random.NextDouble() - 1));
            var source = RandomVector();
            if (source.Length < .25f) { i--; continue; }
            source /= source.Length;
            var sourceSide = RandomVector();
            sourceSide -= source * Float3.Dot(source, sourceSide);
            if (sourceSide.Length < .25f) { i--; continue; }
            sourceSide /= sourceSide.Length;
            var tangent = RandomVector();
            tangent -= source * Float3.Dot(source, tangent);
            if (tangent.Length < .25f) { i--; continue; }
            tangent /= tangent.Length;
            var deviation = .0001f + .0119f * (float)random.NextDouble();
            var desired = source * -1f + tangent * deviation;
            var desiredSide = RandomVector();
            desiredSide -= desired * (Float3.Dot(desiredSide, desired) / desired.LengthSquared);
            if (desiredSide.Length < .25f) { i--; continue; }
            desiredSide /= desiredSide.Length;

            Assert.True(CalibrationFrame.TryRotation(source, sourceSide, desired, desiredSide, out var rotation));
            Assert.True(rotation.IsValidRotation);
            Assert.InRange(MathF.Abs(Quaternion.Dot(rotation, rotation) - 1), 0, Tolerance);
            var unitSource = source / source.Length;
            var unitTarget = desired / desired.Length;
            var side = sourceSide - unitSource * Float3.Dot(unitSource, sourceSide);
            side /= side.Length;
            var targetSide = desiredSide - unitTarget * Float3.Dot(unitTarget, desiredSide);
            targetSide /= targetSide.Length;
            var primaryError = (Quaternion.Rotate(rotation, unitSource) - unitTarget).Length;
            var secondaryError = (Quaternion.Rotate(rotation, side) - targetSide).Length;
            worstPrimary = MathF.Max(worstPrimary, primaryError);
            worstSecondary = MathF.Max(worstSecondary, secondaryError);
            if (primaryError > Tolerance || secondaryError > Tolerance) failures++;
            Assert.True(CalibrationFrame.TryRotation(source, sourceSide, desired, desiredSide, out var repeated));
            Assert.Equal(rotation, repeated);
        }
        Assert.True(failures == 0, $"Failed {failures}/512 finite frames; maximum primary {worstPrimary:R}, secondary {worstSecondary:R} vs tolerance {Tolerance:R}.");
    }

    static void Check(Float3 primary, Float3 secondary, Float3 desiredPrimary, Float3 desiredSecondary)
    {
        Assert.True(CalibrationFrame.TryRotation(primary, secondary, desiredPrimary, desiredSecondary, out var rotation));
        Assert.True(rotation.IsValidRotation);
        Assert.InRange(MathF.Abs(Quaternion.Dot(rotation, rotation) - 1), 0, Tolerance);

        var source = primary / primary.Length;
        var target = desiredPrimary / desiredPrimary.Length;
        var sourceSide = secondary - source * Float3.Dot(source, secondary);
        var targetSide = desiredSecondary - target * Float3.Dot(target, desiredSecondary);
        sourceSide /= sourceSide.Length;
        targetSide /= targetSide.Length;
        var actualPrimary = Quaternion.Rotate(rotation, source);
        var actualSecondary = Quaternion.Rotate(rotation, sourceSide);
        var primaryError = (actualPrimary - target).Length;
        var secondaryError = (actualSecondary - targetSide).Length;
        Assert.True(primaryError <= Tolerance, $"Primary alignment error {primaryError:R}, secondary {secondaryError:R}; expected <= {Tolerance:R}.");
        Assert.True(secondaryError <= Tolerance, $"Secondary alignment error {secondaryError:R}; expected <= {Tolerance:R}.");
        Assert.True(CalibrationFrame.TryRotation(primary, secondary, desiredPrimary, desiredSecondary, out var repeated));
        Assert.Equal(rotation, repeated);
    }
}
