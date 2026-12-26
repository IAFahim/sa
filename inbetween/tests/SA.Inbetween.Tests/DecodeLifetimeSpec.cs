using System;
using SA.Inbetween.Contract;
using SA.Inbetween.Engine;
using SA.Inbetween.Soma;
using Xunit;

namespace SA.Inbetween.Tests;

public class DecodeLifetimeSpec
{
    private const float HeightDelta = 0.375f;

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void A_later_decode_does_not_change_a_retained_result(bool correct)
    {
        const int tokens = 16;
        var (request, context) = DirectDecodeSpec.Request(correct);
        var first = Ok.Value(EngineDecoder.Decode(request, 0, context, new NetworkOutputs(Blocks.Of(DirectDecodeSpec.Prediction()), tokens)));
        var poses = new Block<float>[first.Frames.Length];
        var contacts = first.Contacts.Span.ToArray();
        for (var i = 0; i < poses.Length; i++)
        {
            poses[i] = Blocks.Copy(first.Frames.Span[i].Values.Span);
        }

        var movedContext = Raise(context);
        var target = request.Request.Targets.Span[0];
        var movedTarget = target with { Poses = Raise(target.Poses) };
        var movedRequest = Ok.Value(Requests.Parse(request.Request with { Context = movedContext, Targets = Blocks.Of(movedTarget) }));
        var prediction = DirectDecodeSpec.Prediction();
        for (var i = 0; i < poses.Length; i++)
        {
            var offset = (NetworkShapes.BoundaryFrames + i) * NetworkShapes.OutputWidth;
            prediction[offset + 1] += HeightDelta;
            prediction[offset + 362] = 0.25f;
        }

        var second = Ok.Value(EngineDecoder.Decode(movedRequest, 0, movedContext, new NetworkOutputs(Blocks.Of(prediction), tokens)));
        Assert.Equal(poses.Length, second.Frames.Length);
        for (var i = 0; i < poses.Length; i++)
        {
            Assert.False(Blocks.BitwiseEqual(poses[i], second.Frames.Span[i].Values), $"second decode must differ at frame {i}");
            Assert.True(Blocks.BitwiseEqual(poses[i], first.Frames.Span[i].Values), $"retained frame {i} changed after a later decode");
            Assert.Equal(0.25f, second.Contacts.Span[i].LeftHeel);
        }

        Assert.True(first.Contacts.Span.SequenceEqual(contacts), "retained contacts changed after a later decode");
    }

    private static Block<Pose> Raise(Block<Pose> poses)
    {
        var raised = poses.Span.ToArray();
        for (var i = 0; i < raised.Length; i++)
        {
            var values = raised[i].Values.Span.ToArray();
            values[1] += HeightDelta;
            raised[i] = Ok.Value(Poses.Parse(values));
        }

        return Blocks.Of(raised);
    }
}
