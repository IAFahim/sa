using SA.Animation;
using Xunit;

namespace SA.Animation.Tests;

public class LoopPhaseSeamTests
{
    const float LastPhase = 0.99999994f;

    [Fact]
    public void NegativeSubFrameSeekKeepsTheLastLoopPhase()
    {
        float[] phases = { -float.Epsilon, -1e-30f, -1e-12f, -1e-8f };
        ClipState[] states = new ClipState[1];
        var clip = new ClipIndex(0);
        var count = 0;
        Playback.Play(states, ref count, clip, PlayOptions.Default);
        foreach (var phase in phases)
        {
            Assert.Equal(LastPhase, Phase.Shape(phase, Wrap.Loop));
            Assert.True(Playback.Seek(states, count, 0, clip, phase));
            Assert.Equal(LastPhase, states[0].Phase);
            Assert.Equal(LastPhase, Playback.NormalizedTime(states, count, 0, clip));
            Playback.Step(states, ref count, new[] { 1f }, 0f);
            Assert.Equal(LastPhase, states[0].Phase);
            Assert.Equal(LastPhase, Playback.NormalizedTime(states, count, 0, clip));
        }
    }

    [Fact]
    public void AReverseSubFrameStepDoesNotJumpToTheFirstFrame()
    {
        ClipState[] states = new ClipState[1];
        var clip = new ClipIndex(0);
        var count = 0;
        Playback.Play(states, ref count, clip, PlayOptions.Default.WithSpeed(-1f));
        Playback.Step(states, ref count, new[] { 1f }, 1e-8f);
        Assert.Equal(1, count);
        Assert.Equal(LastPhase, states[0].Phase);
        Assert.Equal(LastPhase, Playback.NormalizedTime(states, count, 0, clip));
        Playback.Step(states, ref count, new[] { 1f }, 0f);
        Assert.Equal(LastPhase, states[0].Phase);
    }

    [Fact]
    public void FiniteLoopWrappingIsBoundedIdempotentAndKeepsOrdinaryBits()
    {
        var random = new Random(17);
        var nearSeam = 0;
        var ordinary = 0;
        for (var i = 0; i < 20000; i++)
        {
            var phase = BitConverter.Int32BitsToSingle((int)random.NextInt64(int.MinValue, (long)int.MaxValue + 1));
            if (!float.IsFinite(phase)) continue;
            var old = phase >= 0f && phase < 1f ? phase == 0f ? 0f : phase : phase - MathF.Floor(phase);
            var expected = old == 1f ? LastPhase : old;
            if (old == 1f) nearSeam++;
            else ordinary++;
            var wrapped = Phase.Wrapped(phase, Wrap.Loop);
            Assert.InRange(wrapped, 0f, LastPhase);
            Assert.Equal(BitConverter.SingleToInt32Bits(expected), BitConverter.SingleToInt32Bits(wrapped));
            Assert.Equal(BitConverter.SingleToInt32Bits(wrapped), BitConverter.SingleToInt32Bits(Phase.Wrapped(wrapped, Wrap.Loop)));
            Assert.Equal(BitConverter.SingleToInt32Bits(wrapped), BitConverter.SingleToInt32Bits(Phase.Shape(phase, Wrap.Loop)));
        }

        Assert.True(nearSeam > 3000);
        Assert.True(ordinary > 10000);
    }
}
