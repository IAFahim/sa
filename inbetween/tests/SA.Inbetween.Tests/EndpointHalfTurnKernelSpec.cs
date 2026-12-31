using System;
using SA.Inbetween.Soma;
using Xunit;

namespace SA.Inbetween.Tests;

public class EndpointHalfTurnKernelSpec
{
    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    [InlineData(4)]
    [InlineData(5)]
    public void Exact_half_turn_uses_one_relative_axis_for_both_endpoint_signs(int fixture)
    {
        var n = BitConverter.Int64BitsToDouble(long.MinValue);
        var (q0, q1, axis) = fixture switch
        {
            0 => (Quat.Identity, new Quat(-1.0, n, n, n), new Vec(1.0, 0.0, 0.0)),
            1 => (Quat.Identity, new Quat(n, -1.0, 0.0, n), new Vec(0.0, 1.0, 0.0)),
            2 => (Quat.Identity, new Quat(n, 0.0, -1.0, 0.0), new Vec(0.0, 0.0, 1.0)),
            3 => (new Quat(0.0, 0.0, 0.6, 0.8), new Quat(-1.0, n, n, n), new Vec(0.8, -0.6, 0.0)),
            4 => (new Quat(0.6, 0.0, 0.0, 0.8), new Quat(n, -1.0, 0.0, n), new Vec(0.0, 0.8, -0.6)),
            _ => (new Quat(0.0, 0.0, 0.6, 0.8), new Quat(n, -1.0, 0.0, n), new Vec(0.6, 0.8, 0.0))
        };

        foreach (var firstFlip in new[] { false, true })
            foreach (var secondFlip in new[] { false, true })
            {
                var first = firstFlip ? Negate(q0) : q0;
                var second = secondFlip ? Negate(q1) : q1;
                Assert.Equal(0.0, RotationMath.Mul(RotationMath.Conj(first), second).W);
                for (var i = 0; i <= 4; i++)
                {
                    var t = i * 0.25;
                    var halfAngle = t * Math.PI * 0.5;
                    var s = Math.Sin(halfAngle);
                    var expected = RotationMath.Mul(q0, new Quat(axis.X * s, axis.Y * s, axis.Z * s, Math.Cos(halfAngle)));
                    SameRotation(expected, RotationMath.Slerp(first, second, t));
                }
            }
    }

    [Theory]
    [InlineData(-1e-12, false)]
    [InlineData(1e-12, true)]
    public void Nonzero_relative_scalar_keeps_the_original_short_arc(double w, bool negativeAxis)
    {
        var q = new Quat(-1.0, 0.0, 0.0, w);
        var actual = RotationMath.Slerp(Quat.Identity, q, 0.5);
        Assert.True(negativeAxis ? actual.X < 0.0 : actual.X > 0.0);
        Assert.InRange(Math.Abs(actual.X), 0.7, 0.71);
        SameRotation(actual, RotationMath.Slerp(Quat.Identity, Negate(q), 0.5));
    }

    private static Quat Negate(Quat q) => new(-q.X, -q.Y, -q.Z, -q.W);

    private static void SameRotation(Quat expected, Quat actual)
    {
        var dot = expected.X * actual.X + expected.Y * actual.Y + expected.Z * actual.Z + expected.W * actual.W;
        if (dot < 0.0)
        {
            actual = Negate(actual);
        }

        Assert.InRange(Math.Abs(expected.X - actual.X), 0.0, 1e-12);
        Assert.InRange(Math.Abs(expected.Y - actual.Y), 0.0, 1e-12);
        Assert.InRange(Math.Abs(expected.Z - actual.Z), 0.0, 1e-12);
        Assert.InRange(Math.Abs(expected.W - actual.W), 0.0, 1e-12);
    }
}
