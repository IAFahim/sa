using SA.Animation;
using Xunit;

namespace SA.Shape.Tests;

public class ShapeParameterTests
{
    [Fact]
    public void StepConvergesExactlyToTheBoundedGoalAndCanReverseSmoothly()
    {
        ShapeChannel[] channels = [new(1, -1, 1)];
        ShapeParameter[] current = [new(0)];
        float[] request = [100];
        for (var tick = 0; tick < 15; tick++) Assert.Equal(AnimationError.None, ShapeParameters.Step(channels, request, current, .01f, current));
        var before = current[0];
        Assert.InRange(before.Value, 0.1f, .9f);
        Assert.True(before.Velocity > 0);
        request[0] = -100;
        Assert.Equal(AnimationError.None, ShapeParameters.Step(channels, request, current, .00001f, current));
        Assert.InRange(MathF.Abs(current[0].Value - before.Value), 0, .01f);
        Assert.InRange(MathF.Abs(current[0].Velocity - before.Velocity), 0, .01f);
        for (var tick = 0; tick < 2000; tick++)
        {
            Assert.Equal(AnimationError.None, ShapeParameters.Step(channels, request, current, .01f, current));
            Assert.InRange(current[0].Value, -1, 1);
        }
        Assert.Equal(new ShapeParameter(-1), current[0]);
        Assert.Equal(AnimationError.None, ShapeParameters.Reset(channels, current));
        Assert.Equal(new ShapeParameter(0), current[0]);
    }

    [Fact]
    public void PauseDoesNotAdvanceParametersAndZeroHalfLifeIsImmediate()
    {
        ShapeChannel[] channels = [new(1, 0, 1, .3f, 0)];
        ShapeParameter[] current = [new(.4f, .2f)];
        ShapeParameter[] output = [default];
        Assert.Equal(AnimationError.None, ShapeParameters.Step(channels, [1], current, 0, output));
        Assert.Equal(current[0], output[0]);
        Assert.Equal(AnimationError.None, ShapeParameters.Step(channels, [1], current, .01f, output));
        Assert.Equal(new ShapeParameter(1), output[0]);
    }

    [Fact]
    public void InvalidInputAndShiftedAliasingDoNotChangeParameterState()
    {
        ShapeChannel[] channels = [new(1, -1, 1), new(2, -1, 1)];
        ShapeParameter[] current = [new(.1f), new(.2f), new(.3f)];
        var saved = (ShapeParameter[])current.Clone();
        Assert.Equal(AnimationError.AliasedBuffers, ShapeParameters.Step(channels, [1, 1], current.AsSpan(0, 2), .01f, current.AsSpan(1)));
        Assert.Equal(saved, current);
        Assert.Equal(AnimationError.InvalidFrame, ShapeParameters.Step(channels, [1, float.NaN], current.AsSpan(0, 2), .01f, current));
        Assert.Equal(saved, current);
        Assert.Equal(AnimationError.InvalidFrame, ShapeParameters.Validate([channels[0], channels[0]]));
        Assert.Equal(AnimationError.InvalidFrame, ShapeParameters.Validate([new ShapeChannel(1, 1, -1)]));
        Assert.Equal(AnimationError.CapacityExceeded, ShapeParameters.Validate(new ShapeChannel[129]));
    }

    [Theory]
    [InlineData(-1)]
    [InlineData(1)]
    public void ExactBoundClearsOutwardVelocityAndPreservesInteriorInwardAndPausedMotion(int sign)
    {
        ShapeChannel[] channels = [new(1, -1, 1, 0, .2f)];
        ShapeParameter[] current = [new(sign * .98f, sign * .5f)];
        ShapeParameter[] output = [default];
        var before = current[0];
        var seed = new SA.Motion.Mechanics.SpringState { Value = before.Value, Velocity = before.Velocity };
        var low = BitConverter.SingleToInt32Bits(.01f);
        var high = BitConverter.SingleToInt32Bits(.056f);
        Assert.True(sign * SA.Motion.Mechanics.CriticalSpring.Step(seed, sign, .2f, BitConverter.Int32BitsToSingle(low)).Value < 1f);
        Assert.True(sign * SA.Motion.Mechanics.CriticalSpring.Step(seed, sign, .2f, BitConverter.Int32BitsToSingle(high)).Value > 1f);
        while (high - low > 1)
        {
            var middle = low + (high - low) / 2;
            var sample = SA.Motion.Mechanics.CriticalSpring.Step(seed, sign, .2f, BitConverter.Int32BitsToSingle(middle));
            if (sign * sample.Value < 1f) low = middle;
            else high = middle;
        }
        var interior = BitConverter.Int32BitsToSingle(low);
        var crossing = BitConverter.Int32BitsToSingle(high);
        var spring = SA.Motion.Mechanics.CriticalSpring.Step(seed, sign, .2f, interior);
        Assert.Equal(MathF.BitDecrement(1f), sign * spring.Value);
        Assert.True(sign * spring.Velocity > 0);
        Assert.Equal(AnimationError.None, ShapeParameters.Step(channels, [sign], current, interior, output));
        Assert.Equal(new ShapeParameter(spring.Value, spring.Velocity), output[0]);
        Assert.Equal(before, current[0]);

        spring = SA.Motion.Mechanics.CriticalSpring.Step(seed, sign, .2f, crossing);
        Assert.Equal((float)sign, spring.Value);
        Assert.True(sign * spring.Velocity > .2f);
        Assert.Equal(AnimationError.None, ShapeParameters.Step(channels, [sign], current, crossing, output));
        Assert.Equal(new ShapeParameter(sign), output[0]);
        Assert.Equal(before, current[0]);
        Assert.Equal(AnimationError.None, ShapeParameters.Step(channels, [sign], current, crossing, current));
        Assert.Equal(output[0], current[0]);

        spring = SA.Motion.Mechanics.CriticalSpring.Step(seed, sign, .2f, .056f);
        Assert.True(sign * spring.Value > 1);
        current[0] = before;
        Assert.Equal(AnimationError.None, ShapeParameters.Step(channels, [sign], current, .056f, output));
        Assert.Equal(new ShapeParameter(sign), output[0]);

        current[0] = new ShapeParameter(sign, -.5f * sign);
        spring = SA.Motion.Mechanics.CriticalSpring.Step(new SA.Motion.Mechanics.SpringState { Value = sign, Velocity = current[0].Velocity }, sign, .2f, 1e-9f);
        Assert.Equal((float)sign, spring.Value);
        Assert.True(sign * spring.Velocity < 0f);
        Assert.Equal(AnimationError.None, ShapeParameters.Step(channels, [sign], current, 1e-9f, output));
        Assert.Equal(new ShapeParameter(spring.Value, spring.Velocity), output[0]);

        current[0] = new ShapeParameter(sign, .5f * sign);
        Assert.Equal(AnimationError.None, ShapeParameters.Step(channels, [sign], current, 0f, output));
        Assert.Equal(current[0], output[0]);
    }

    [Theory]
    [InlineData(-1)]
    [InlineData(1)]
    public void FixedParameterRangeClearsEitherOutwardVelocityAfterPositiveTime(int sign)
    {
        ShapeChannel[] channels = [new(1, 1, 1, 1, .2f)];
        ShapeParameter[] current = [new(1, sign * .5f)];
        ShapeParameter[] output = [default];
        Assert.Equal(AnimationError.None, ShapeParameters.Step(channels, [1], current, 1e-9f, output));
        Assert.Equal(new ShapeParameter(1), output[0]);
        Assert.Equal(AnimationError.None, ShapeParameters.Step(channels, [1], current, 0f, output));
        Assert.Equal(current[0], output[0]);
    }

    [Fact]
    public void ResetOriginBoundedParameterNeverKeepsOutwardVelocity()
    {
        ShapeChannel[] channels = [default];
        ShapeParameter[] current = [default];
        ShapeParameter[] output = [default];
        float[] requested = [0f];
        foreach (var sign in new[] { -1, 1 })
        {
            requested[0] = sign;
            foreach (var rate in new[] { 30, 60, 90, 120, 144, 165, 180, 200, 240, 360 })
            {
                var dt = 1f / rate;
                for (var k = 5; k <= 1500; k++)
                {
                    var halfLife = k * .000001f;
                    channels[0] = new ShapeChannel(1, -1, 1, 0, halfLife);
                    Assert.Equal(AnimationError.None, ShapeParameters.Reset(channels, current));
                    Assert.Equal(AnimationError.None, ShapeParameters.Step(channels, requested, current, dt, output));
                    Assert.InRange(output[0].Value, -1f, 1f);
                    Assert.False(output[0].Value == sign && sign * output[0].Velocity > 0f,
                        $"rate={rate} halfLife={halfLife:R} sign={sign} velocity={output[0].Velocity:R}");
                }
            }
        }
    }

    [Fact]
    public void MorphTargetsRebuildFromAuthoredBaseAndClampToRendererRanges()
    {
        ShapeChannel[] channels = [new(1, -1, 1), new(2, -1, 1)];
        ShapeMorph[] morphs = [new(0, 1, .2f), new(-1, 1, -.1f)];
        MorphEffect[] effects = [new(0, 0, .7f), new(1, 0, .5f), new(1, 1, -.4f)];
        float[] output = new float[2];
        for (var pass = 0; pass < 100; pass++) Assert.Equal(AnimationError.None, ShapeMorphs.Evaluate(channels, [1, 1], morphs, effects, output));
        Assert.Equal(1f, output[0]);
        Assert.Equal(-.5f, output[1]);
        Assert.Equal(AnimationError.None, ShapeMorphs.Evaluate(channels, [0, 0], morphs, effects, output));
        Assert.Equal(.2f, output[0]);
        Assert.Equal(-.1f, output[1]);
        Assert.Equal(AnimationError.InvalidTable, ShapeMorphs.Evaluate(channels, [0, 0], morphs, [new MorphEffect(0, 2, 1)], output));
        Assert.Equal(AnimationError.AliasedBuffers, ShapeMorphs.Evaluate(channels, output, morphs, effects, output));
    }
}
