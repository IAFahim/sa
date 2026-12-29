using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using SA.Inbetween.Contract;
using SA.Inbetween.Engine;
using SA.Inbetween.Generators;
using SA.Inbetween.Soma;
using Xunit;

namespace SA.Inbetween.Tests;

[Trait(Packets.Name, Packets.P12)]
public class PortedTimingSpec
{
    [Theory]
    [InlineData(1, false)]
    [InlineData(1, true)]
    [InlineData(4, false)]
    [InlineData(4, true)]
    public async Task Timing_is_opt_in_per_segment_without_changing_the_generated_motion(int targetCount, bool correct)
    {
        var raw = DirectDecodeSpec.Request(correct).Request.Request;
        var request = raw with { Targets = Blocks.Of(Enumerable.Repeat(raw.Targets.Span[0], targetCount).ToArray()) };
        var untimedNetwork = new ObservedNetwork();
        var timedNetwork = new ObservedNetwork();
        var untimed = Ok.Value(await new PortedGenerator(untimedNetwork).GenerateAsync(
            Ok.Value(Requests.Parse(request with { Config = request.Config with { WantTiming = false } })), CancellationToken.None));
        var timedRequest = Ok.Value(Requests.Parse(request with { Config = request.Config with { WantTiming = true } }));
        var before = Stopwatch.GetTimestamp();
        var timed = Ok.Value(await new PortedGenerator(timedNetwork).GenerateAsync(timedRequest, CancellationToken.None));
        var wholeMilliseconds = (Stopwatch.GetTimestamp() - before) * (1000.0 / Stopwatch.Frequency);
        Assert.Equal(targetCount, untimedNetwork.WallMilliseconds.Count);
        Assert.Equal(targetCount, timedNetwork.WallMilliseconds.Count);
        Assert.Equal(targetCount, untimed.Length);
        Assert.Equal(targetCount, timed.Length);

        double total = 0.0;
        for (var i = 0; i < targetCount; i++)
        {
            var a = untimed.Span[i];
            var b = timed.Span[i];
            var tokens = 6 + (3 * i);
            Assert.Equal(new Timing(tokens, 0f, 0f), a.Timing);
            Assert.Equal(tokens, b.Timing.TokensChosen);
            Assert.True(float.IsFinite(b.Timing.GenerationMilliseconds));
            Assert.True(float.IsFinite(b.Timing.TotalMilliseconds));
            Assert.True(timedNetwork.WallMilliseconds[i] > 0.0);
            Assert.True(b.Timing.GenerationMilliseconds > 0f);
            Assert.True(b.Timing.GenerationMilliseconds + 0.01 >= timedNetwork.WallMilliseconds[i]);
            Assert.True(b.Timing.TotalMilliseconds >= b.Timing.GenerationMilliseconds);
            total += b.Timing.TotalMilliseconds;

            Assert.Equal(NetworkTensors.FrameCountFor(tokens), b.Frames.Length);
            Assert.Equal(a.Frames.Length, b.Frames.Length);
            Assert.Equal(a.Contacts.Length, b.Contacts.Length);
            for (var f = 0; f < a.Frames.Length; f++)
            {
                Assert.True(Blocks.BitwiseEqual(a.Frames.Span[f].Values, b.Frames.Span[f].Values));
                Assert.Equal(a.Contacts.Span[f], b.Contacts.Span[f]);
                Assert.Equal(BitConverter.SingleToInt32Bits(a.Contacts.Span[f].LeftHeel),
                    BitConverter.SingleToInt32Bits(b.Contacts.Span[f].LeftHeel));
            }
        }

        Assert.True(total <= wholeMilliseconds + 0.1, $"segments {total} ms > call {wholeMilliseconds} ms");
    }

    private sealed class ObservedNetwork : INetwork
    {
        private readonly Block<float> prediction = Blocks.Of(DirectDecodeSpec.Prediction());

        public List<double> WallMilliseconds { get; } = new();

        public async ValueTask<Result<NetworkOutputs, Fault>> RunAsync(NetworkInputs inputs, CancellationToken cancellationToken)
        {
            var index = WallMilliseconds.Count;
            var start = Stopwatch.GetTimestamp();
            await Task.Delay(15 + (index * 3), cancellationToken).ConfigureAwait(false);
            WallMilliseconds.Add((Stopwatch.GetTimestamp() - start) * (1000.0 / Stopwatch.Frequency));
            return Result.Ok<NetworkOutputs, Fault>(new NetworkOutputs(prediction, 6 + (3 * index)));
        }
    }
}
