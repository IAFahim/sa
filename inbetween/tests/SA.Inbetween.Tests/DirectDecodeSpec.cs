using System;
using SA.Inbetween.Contract;
using SA.Inbetween.Engine;
using SA.Inbetween.Soma;
using Xunit;

namespace SA.Inbetween.Tests;

public class DirectDecodeSpec
{
    private const int P = Poses.SkeletonFloatCount;

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Public_decoder_preserves_every_validated_bit(bool correct)
    {
        var (request, context) = Request(correct);
        for (var tokens = Limits.MinTokenCount; tokens <= Limits.MaxTokenCount; tokens++)
        {
            var prediction = Prediction();
            var expected = Staged(request, context, prediction, tokens);
            var actual = Ok.Value(EngineDecoder.Decode(request, 0, context, new NetworkOutputs(Blocks.Of(prediction), tokens)));
            Assert.Equal(expected.Frames.Length, actual.Frames.Length);
            Assert.Equal(expected.Timing, actual.Timing);
            for (var i = 0; i < actual.Frames.Length; i++)
            {
                Assert.True(Blocks.BitwiseEqual(expected.Frames.Span[i].Values, actual.Frames.Span[i].Values), $"tokens={tokens}, frame={i}");
                Assert.Equal(expected.Contacts.Span[i], actual.Contacts.Span[i]);
                Assert.Equal(BitConverter.SingleToInt32Bits(expected.Contacts.Span[i].LeftHeel), BitConverter.SingleToInt32Bits(actual.Contacts.Span[i].LeftHeel));
            }
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Pose_fault_order_precedes_contact_faults_and_preserves_the_frame_index(bool correct)
    {
        var (request, context) = Request(correct);
        var prediction = Prediction();
        const int firstBadFrame = 9;
        var offset = (NetworkShapes.BoundaryFrames + firstBadFrame) * NetworkShapes.OutputWidth;
        prediction[(NetworkShapes.BoundaryFrames * NetworkShapes.OutputWidth) + 362] = float.NaN;
        Assert.Equal(Faults.Of(FaultCode.ContactOutOfRange, 0, 0),
            Ok.Fault(EngineDecoder.Decode(request, 0, context, new NetworkOutputs(Blocks.Of(prediction), 16))));
        prediction[offset] = float.NaN;
        prediction[offset + NetworkShapes.OutputWidth + 91] = float.NaN;
        Assert.Equal(Faults.Of(FaultCode.FramePoseLength, firstBadFrame, (int)FaultCode.PoseValueNotFinite),
            Ok.Fault(EngineDecoder.Decode(request, 0, context, new NetworkOutputs(Blocks.Of(prediction), 16))));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Full_decoder_does_not_allocate_a_second_frame_slab(bool correct)
    {
        var (request, context) = Request(correct);
        var output = new NetworkOutputs(Blocks.Of(Prediction()), 16);
        var allocated = Allocations.PerCall(() =>
            Assert.Equal(Limits.MaxFrames, Ok.Value(EngineDecoder.Decode(request, 0, context, output)).Frames.Length));
        Assert.InRange(allocated, 10L * Limits.MaxFrames * P * sizeof(float), 10L * 140_000);
    }

    internal static (ValidRequest Request, Block<Pose> Context) Request(bool correct)
    {
        var context = Blocks.Of(MakePose(0), MakePose(1), MakePose(2), MakePose(3));
        var target = new TargetSpec(Blocks.Of(MakePose(19), MakePose(20)), 2, 0, 0, 0);
        var config = new GenerationConfig(6, 16, correct, false, 0.6f, -0.8f);
        return (Ok.Value(Requests.Parse(new GenerationRequest(context, Blocks.Of(target), config))), context);
    }

    internal static float[] Prediction()
    {
        var data = new float[NetworkShapes.OutputFrames * NetworkShapes.OutputWidth];
        for (var f = 0; f < NetworkShapes.OutputFrames; f++)
        {
            var row = data.AsSpan(f * NetworkShapes.OutputWidth, NetworkShapes.OutputWidth);
            row[0] = (f - 30) * 0.04375f;
            row[1] = 1f + (f * 0.015625f);
            row[2] = (f % 17) * -0.03125f;
            for (var j = 0; j < SomaJoints.Count; j++)
            {
                var angle = (f + (j * 13)) * 0.009375;
                var r = 92 + (j * 6);
                row[r] = (float)Math.Cos(angle);
                row[r + 1] = (float)Math.Sin(angle);
                row[r + 3] = -row[r + 1];
                row[r + 4] = row[r];
            }

            row[362] = BitConverter.Int32BitsToSingle(int.MinValue);
            row[363] = (f & 3) * 0.25f;
            row[364] = f < 10 ? -0.25f : 1.5f;
            row[365] = (f % 11) * 0.1f;
        }

        return data;
    }

    private static Pose MakePose(int i)
    {
        var data = new float[P];
        for (var j = 0; j < SkeletonJoints.Count; j++)
        {
            var k = j * Poses.FloatsPerJoint;
            var angle = ((i + 1) * (j - 16)) * 0.005;
            data[k] = j == 0 ? 0.1f * i : ((j & 1) == 0 ? -0.25f : 0.125f);
            data[k + 1] = (j % 7) * 0.03125f;
            data[k + 2] = j == 30 ? -0f : (j - 18) * -0.004f;
            data[k + 3] = (float)Math.Sin(angle);
            data[k + 6] = (float)Math.Cos(angle);
        }

        return Ok.Value(Poses.Parse(data));
    }

    private static GenerationResult Staged(ValidRequest request, Block<Pose> context, float[] prediction, int tokens)
    {
        var last = context.Span[^1].Values.Span;
        var world = new float[P];
        EngineKernels.ForwardKinematics(last, Xform.Identity, world);
        var config = request.Request.Config;
        var alignment = EngineKernels.Alignment(world, config.HeadingAlignmentX, config.HeadingAlignmentZ);
        var n = NetworkTensors.FrameCountFor(tokens);
        var flat = new float[n * P];
        var contacts = new float[n * 4];
        EngineKernels.Decode(prediction, n, alignment, Xform.Identity, last, flat, contacts);
        if (config.CorrectGeneratedDiff)
        {
            var start = new float[P];
            var end = new float[P];
            EngineKernels.EndpointDeltas(flat, n, last, request.Request.Targets.Span[0].Poses.Span[0].Values.Span, start, end);
            EngineKernels.ApplyEndpointDeltas(flat, n, start, end);
        }

        var result = new Pose[n];
        var feet = new FootContacts[n];
        for (var i = 0; i < n; i++)
        {
            result[i] = Ok.Value(Poses.Parse(flat.AsSpan(i * P, P)));
            feet[i] = new FootContacts(contacts[i * 4], contacts[(i * 4) + 1], contacts[(i * 4) + 2], contacts[(i * 4) + 3]);
        }

        return Ok.Value(GenerationResults.Parse(Blocks.Of(result), Blocks.Of(feet), new Timing(tokens, 0f, 0f)));
    }
}
