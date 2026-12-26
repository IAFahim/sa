using System;
using SA.Animation;
using SA.Motion.Numerics;
using Xunit;

namespace SA.Animation.Tests;

public class MotionBlendTests
{
    static void Near(float expected, float actual) => Assert.InRange(actual, expected - 1e-4f, expected + 1e-4f);

    static void Weights(float[] expected, ReadOnlySpan<float> actual)
    {
        for (var i = 0; i < expected.Length; i++)
            Near(expected[i], actual[i]);
    }

    [Fact]
    public void LinearBlendsTheTwoThresholdsAroundTheValueInAnyOrder()
    {
        var thresholds = new[] { 4f, 0f, 1.5f };
        Span<float> weights = stackalloc float[3];
        MotionBlend.Linear(thresholds, 0.75f, weights);
        Weights(new[] { 0f, 0.5f, 0.5f }, weights);
        MotionBlend.Linear(thresholds, 3.25f, weights);
        Weights(new[] { 0.7f, 0f, 0.3f }, weights);
        MotionBlend.Linear(thresholds, 1.5f, weights);
        Weights(new[] { 0f, 0f, 1f }, weights);
        MotionBlend.Linear(thresholds, -2f, weights);
        Weights(new[] { 0f, 1f, 0f }, weights);
        MotionBlend.Linear(thresholds, 9f, weights);
        Weights(new[] { 1f, 0f, 0f }, weights);
        MotionBlend.Linear(thresholds, float.NaN, weights);
        Weights(new[] { 0f, 1f, 0f }, weights);
    }

    static void Measured(float[] expected, ReadOnlySpan<float> actual, string label)
    {
        for (var i = 0; i < expected.Length; i++)
            Assert.True(Math.Abs(expected[i] - actual[i]) <= 2e-4f, label + " weight " + i + " expected " + expected[i] + " got " + actual[i]);
    }

    [Fact]
    public void PlanarMatchesUnityFreeformCartesianWeights()
    {
        var points = new[] { new Float2(0, 0), new Float2(1, 1), new Float2(1, -1), new Float2(-1, -1), new Float2(-1, 1) };
        var cases = new (Float2 input, float[] unity)[]
        {
            (new Float2(1f, 0f), new[] { 0.3333f, 0.3333f, 0.3333f, 0f, 0f }),
            (new Float2(0.3f, 0.4f), new[] { 0.619f, 0.3333f, 0f, 0f, 0.0476f }),
            (new Float2(-0.7f, 0.2f), new[] { 0.44f, 0f, 0f, 0.2f, 0.36f }),
            (new Float2(2f, 2f), new[] { 0f, 1f, 0f, 0f, 0f }),
            (new Float2(1f, 1f), new[] { 0f, 1f, 0f, 0f, 0f })
        };
        Span<float> weights = stackalloc float[5];
        foreach (var (input, unity) in cases)
        {
            MotionBlend.Planar(points, input, weights);
            Measured(unity, weights, "cartesian " + input.X + "," + input.Y);
        }
        MotionBlend.Planar(points, new Float2(float.NaN, 0f), weights);
        Weights(new[] { 1f, 0f, 0f, 0f, 0f }, weights);
    }

    static ClipIndex[] Headings(params int[] present)
    {
        var headings = new ClipIndex[MotionSelect.Headings];
        for (var i = 0; i < headings.Length; i++)
            headings[i] = Array.IndexOf(present, i) >= 0 ? new ClipIndex((ushort)i) : ClipIndex.None;
        return headings;
    }

    static Float2 At(int heading, float speed)
    {
        var angle = heading * Scalar.Pi / 4f;
        return new Float2((float)Math.Sin(angle) * speed, (float)Math.Cos(angle) * speed);
    }

    static readonly float[] Ring = { 2f, 2f, 2f, 2f, 2f, 2f, 2f, 2f };

    static void Directional(int[] present, bool idle, Float2 input, float[] unityHeadings, float unityIdle, string label)
    {
        Span<float> weights = stackalloc float[8];
        MotionBlend.Directional(Headings(present), Ring, idle, input, weights, out var idleWeight);
        Measured(unityHeadings, weights, label);
        Assert.True(Math.Abs(unityIdle - idleWeight) <= 2e-4f, label + " idle expected " + unityIdle + " got " + idleWeight);
    }

    [Fact]
    public void DirectionalMatchesUnitySimpleDirectionalWeights()
    {
        var all = new[] { 0, 1, 2, 3, 4, 5, 6, 7 };
        var four = new[] { 0, 2, 4, 6 };
        var between = (At(0, 2f) + At(1, 2f)) * 0.5f;
        var backLeft = (At(5, 2f) + At(6, 2f)) * 0.5f;
        Directional(all, true, Float2.Zero, new float[8], 1f, "8+idle still");
        Directional(all, true, At(0, 2f), new[] { 1f, 0f, 0f, 0f, 0f, 0f, 0f, 0f }, 0f, "8+idle forward");
        Directional(all, true, At(0, 1f), new[] { 0.5f, 0f, 0f, 0f, 0f, 0f, 0f, 0f }, 0.5f, "8+idle half forward");
        Directional(all, true, between, new[] { 0.5f, 0.5f, 0f, 0f, 0f, 0f, 0f, 0f }, 0f, "8+idle between");
        Directional(all, true, between * 0.5f, new[] { 0.25f, 0.25f, 0f, 0f, 0f, 0f, 0f, 0f }, 0.5f, "8+idle half between");
        Directional(all, true, between * 2f, new[] { 0.5f, 0.5f, 0f, 0f, 0f, 0f, 0f, 0f }, 0f, "8+idle beyond");
        Directional(all, true, At(1, 1.3f) + At(2, 0.4f), new[] { 0f, 0.65f, 0.2f, 0f, 0f, 0f, 0f, 0f }, 0.15f, "8+idle skew");
        Directional(all, true, backLeft * 0.25f, new[] { 0f, 0f, 0f, 0f, 0f, 0.125f, 0.125f, 0f }, 0.75f, "8+idle back left");
        Directional(all, false, backLeft * 0.25f, new[] { 0.09375f, 0.09375f, 0.09375f, 0.09375f, 0.09375f, 0.21875f, 0.21875f, 0.09375f }, 0f, "8 back left");
        Directional(all, false, between * 0.5f, new[] { 0.3125f, 0.3125f, 0.0625f, 0.0625f, 0.0625f, 0.0625f, 0.0625f, 0.0625f }, 0f, "8 half between");
        Directional(all, false, At(0, 1f), new[] { 0.5625f, 0.0625f, 0.0625f, 0.0625f, 0.0625f, 0.0625f, 0.0625f, 0.0625f }, 0f, "8 half forward");
        Directional(all, false, Float2.Zero, new[] { 0.125f, 0.125f, 0.125f, 0.125f, 0.125f, 0.125f, 0.125f, 0.125f }, 0f, "8 still");
        Directional(all, false, between * 2f, new[] { 0.5f, 0.5f, 0f, 0f, 0f, 0f, 0f, 0f }, 0f, "8 beyond");
        Directional(all, false, At(1, 1.3f) + At(2, 0.4f), new[] { 0.01875f, 0.66875f, 0.21875f, 0.01875f, 0.01875f, 0.01875f, 0.01875f, 0.01875f }, 0f, "8 skew");
        Directional(four, true, new Float2(1f, 1f), new[] { 0.5f, 0f, 0.5f, 0f, 0f, 0f, 0f, 0f }, 0f, "4+idle edge");
        Directional(four, true, At(1, 1f), new[] { 0.3536f, 0f, 0.3536f, 0f, 0f, 0f, 0f, 0f }, 0.2929f, "4+idle inside");
        Directional(four, true, At(3, 2.5f), new[] { 0f, 0f, 0.5f, 0f, 0.5f, 0f, 0f, 0f }, 0f, "4+idle beyond");
        Directional(four, false, At(1, 1f), new[] { 0.4268f, 0f, 0.4268f, 0f, 0.0732f, 0f, 0.0732f, 0f }, 0f, "4 inside");
        Directional(four, false, Float2.Zero, new[] { 0.25f, 0f, 0.25f, 0f, 0.25f, 0f, 0.25f, 0f }, 0f, "4 still");
        Directional(new[] { 0, 4 }, true, At(4, 2f), new[] { 0f, 0f, 0f, 0f, 1f, 0f, 0f, 0f }, 0f, "2+idle back");
        Directional(new[] { 0, 4 }, true, At(2, 2f), new float[8], 1f, "2+idle right");
        Directional(new[] { 0, 4 }, true, At(2, 1f), new float[8], 1f, "2+idle slow right");
        Directional(new[] { 0, 4 }, false, At(2, 2f), new[] { 0.5f, 0f, 0f, 0f, 0.5f, 0f, 0f, 0f }, 0f, "2 right");
        Directional(new[] { 0, 2 }, true, new Float2(1f, 1f), new[] { 0.5f, 0f, 0.5f, 0f, 0f, 0f, 0f, 0f }, 0f, "F,R+idle edge");
        Directional(new[] { 0, 2 }, true, new Float2(-1f, -1f), new float[8], 1f, "F,R+idle back left");
    }

    [Fact]
    public void SectorsOfHalfATurnOrMoreBlendByTheForwardShareInsteadOfJumping()
    {
        Directional(new[] { 0, 4 }, true, At(1, 2f), new[] { 0.7071f, 0f, 0f, 0f, 0f, 0f, 0f, 0f }, 0.2929f, "2+idle diagonal");
        Directional(new[] { 0, 4 }, true, new Float2(0.05f, 2f), new[] { 1f, 0f, 0f, 0f, 0f, 0f, 0f, 0f }, 0f, "2+idle just right of forward");
        Directional(new[] { 0, 4 }, true, new Float2(-0.05f, 2f), new[] { 1f, 0f, 0f, 0f, 0f, 0f, 0f, 0f }, 0f, "2+idle just left of forward");
        Directional(new[] { 0, 4 }, true, new Float2(0.3f, -1.5f), new[] { 0f, 0f, 0f, 0f, 0.75f, 0f, 0f, 0f }, 0.25f, "2+idle back right");
        Directional(new[] { 0, 4 }, false, At(1, 2f), new[] { 0.8536f, 0f, 0f, 0f, 0.1464f, 0f, 0f, 0f }, 0f, "2 diagonal");
        Directional(new[] { 0, 2 }, true, new Float2(1.4f, -1.4f), new[] { 0f, 0f, 0.7f, 0f, 0f, 0f, 0f, 0f }, 0.3f, "F,R+idle back right");
        Directional(new[] { 0, 2, 4 }, true, new Float2(-2f, 0f), new float[8], 1f, "F,R,B+idle left");
        Directional(new[] { 0, 2, 4 }, true, new Float2(-1f, 1f), new[] { 0.5f, 0f, 0f, 0f, 0f, 0f, 0f, 0f }, 0.5f, "F,R,B+idle forward left");
        var previous = -1f;
        Span<float> weights = stackalloc float[8];
        for (var step = -20; step <= 20; step++)
        {
            MotionBlend.Directional(Headings(0, 4), Ring, true, new Float2(step * 0.01f, 2f), weights, out _);
            if (previous >= 0f)
                Assert.True(Math.Abs(weights[0] - previous) < 1e-3f, "forward weight jumps at x " + step * 0.01f);
            previous = weights[0];
        }
    }

    [Fact]
    public void DirectionalWithoutHeadingsPlaysTheIdle()
    {
        Directional(new int[0], true, At(0, 1f), new float[8], 1f, "no headings");
        Directional(new[] { 2, 4, 6 }, false, new Float2(float.NaN, 1f), new[] { 0f, 0f, 0.3333f, 0f, 0.3333f, 0f, 0.3333f, 0f }, 0f, "no input");
    }
}
