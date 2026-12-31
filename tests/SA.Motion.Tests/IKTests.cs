using SA.Motion.Kinematics;
using SA.Motion.Numerics;
using Xunit;

namespace SA.Motion.Tests;

public class IKTests
{
    [Fact]
    public void AimHonorsConeWeightAndInvalidTarget()
    {
        var right = new Float3(1, 0, 0);
        var forward = new Float3(0, 0, 1);
        var rotation = Aim.Solve(Quaternion.Identity, forward, right, 1f, Scalar.Pi * 0.25f);
        var aimed = Quaternion.Rotate(rotation, forward);
        Assert.InRange(aimed.X, 0.706f, 0.708f);
        Assert.InRange(aimed.Z, 0.706f, 0.708f);
        Assert.Equal(Quaternion.Identity, Aim.Solve(Quaternion.Identity, forward, right, 0f, Scalar.Pi));
        Assert.Equal(Quaternion.Identity, Aim.Solve(Quaternion.Identity, forward, new Float3(float.NaN, 0, 0), 1f, Scalar.Pi));
    }

    [Theory]
    [InlineData(0f, 0f)]
    [InlineData(0.003f, 0f)]
    [InlineData(-0.003f, 0f)]
    [InlineData(0f, 0.001f)]
    [InlineData(0f, -0.001f)]
    public void NearOppositeDirectionsKeepTheRequestedAxisAndAngle(float x, float y)
    {
        var forward = new Float3(0, 0, 1);
        var requested = new Float3(x, y, -1);
        var target = requested / requested.Length;
        var swing = TwoBoneIK.FromTo(forward, requested);
        var aimed = Aim.Solve(Quaternion.Identity, forward, requested, 1f, Scalar.Pi);
        if (x == 0f && y == 0f)
            Assert.Equal(Quaternion.AxisAngle(new Float3(0, 1, 0), Scalar.Pi), swing);
        Assert.InRange((Quaternion.Rotate(swing, forward) - target).Length, 0f, 1e-5f);
        Assert.InRange((Quaternion.Rotate(aimed, forward) - target).Length, 0f, 1e-5f);
    }

    [Theory]
    [InlineData(0.5496085286f, 0.5341970325f, 0.6423113942f, -0.5496092439f, -0.5341970921f, -0.6423106790f)]
    [InlineData(-0.6931296587f, -0.5078545809f, -0.5115222335f, 0.6931766272f, 0.5077689290f, 0.5115436316f)]
    [InlineData(-0.4531274438f, 0.5257084966f, 0.7199347615f, 0.4548095763f, -0.5233192444f, -0.7206144333f)]
    public void NearOppositeObliqueDirectionsRemainAccurate(float ax, float ay, float az, float bx, float by, float bz)
    {
        var from = new Float3(ax, ay, az);
        var to = new Float3(bx, by, bz);
        var forward = TwoBoneIK.FromTo(from, to);
        var reverse = TwoBoneIK.FromTo(to, from);
        from /= from.Length;
        to /= to.Length;
        Assert.InRange((Quaternion.Rotate(forward, from) - to).Length, 0f, 1e-5f);
        Assert.InRange((Quaternion.Rotate(reverse, to) - from).Length, 0f, 1e-5f);
        Assert.True(forward.W >= 0f);
        Assert.True(reverse.W >= 0f);
    }

    [Theory]
    [InlineData(0.4f, -1.5f, 0f)]
    [InlineData(4f, -5f, 1f)]
    [InlineData(0f, 0f, 0f)]
    [InlineData(0f, 2f, 0f)]
    public void PreservesLengthsAndRotationDeltas(float x, float y, float z)
    {
        var middle = new Float3(0, -1, 0);
        var end = new Float3(0, -2, 0);
        var result = TwoBoneIK.Solve(default, middle, end, new Float3(x, y, z), new Float3(0, -1, 1));
        Assert.True(result.Valid);
        Assert.InRange(Math.Abs(result.Middle.Length - 1f), 0, 1e-4f);
        Assert.InRange(Math.Abs((result.End - result.Middle).Length - 1f), 0, 1e-4f);
        Assert.InRange((Quaternion.Rotate(result.UpperDelta, middle) - result.Middle).Length, 0, 1e-4f);
        Assert.InRange((Quaternion.Rotate(result.LowerDelta, end - middle) - (result.End - result.Middle)).Length, 0, 1e-4f);
    }

    [Fact]
    public void RejectsDegenerateOrNonfiniteChains()
    {
        Assert.False(TwoBoneIK.Solve(default, default, new Float3(0, -1, 0), default, default).Valid);
        Assert.False(TwoBoneIK.Solve(default, new Float3(0, -1, 0), new Float3(0, -2, 0), new Float3(float.NaN, 0, 0), default).Valid);
        Assert.True(TwoBoneIK.Solve(default, new Float3(0, -1, 0), new Float3(0, -2, 0), new Float3(0, -1, 0), default).Valid);
    }
}
