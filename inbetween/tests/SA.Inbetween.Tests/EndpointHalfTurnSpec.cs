using SA.Inbetween.Contract;
using SA.Inbetween.Engine;
using SA.Inbetween.Soma;
using Xunit;

namespace SA.Inbetween.Tests;

public class EndpointHalfTurnSpec
{
    [Theory]
    [InlineData(0, 0, true)]
    [InlineData(0, 1, true)]
    [InlineData(0, 2, true)]
    [InlineData(1, 0, true)]
    [InlineData(1, 1, true)]
    [InlineData(1, 2, true)]
    [InlineData(0, 0, false)]
    [InlineData(0, 1, false)]
    [InlineData(0, 2, false)]
    [InlineData(1, 0, false)]
    [InlineData(1, 1, false)]
    [InlineData(1, 2, false)]
    public void Corrected_generation_does_not_depend_on_the_target_quaternion_sign(int joint, int axis, bool halfTurn)
    {
        var contextValues = Fixtures.IdentityFloats(SkeletonJoints.Count);
        contextValues[SomaSkeleton.LeftLeg * Poses.FloatsPerJoint] = 0.125f;
        contextValues[SomaSkeleton.RightLeg * Poses.FloatsPerJoint] = -0.125f;
        var contextPose = Ok.Value(Poses.Parse(contextValues));
        var context = Blocks.Of(contextPose, contextPose, contextPose, contextPose);
        var plus = (float[])contextValues.Clone();
        var offset = joint * Poses.FloatsPerJoint + 3;
        plus[offset + axis] = halfTurn ? 1f : 0.6f;
        plus[offset + 3] = halfTurn ? 0f : 0.8f;
        var minus = (float[])plus.Clone();
        for (var i = 0; i < 4; i++)
        {
            minus[offset + i] = -minus[offset + i];
        }

        var targetPlus = Ok.Value(Poses.Parse(plus));
        var targetMinus = Ok.Value(Poses.Parse(minus));
        var config = GenerationConfigs.Default with
        {
            AllowedTokenMin = 6,
            AllowedTokenMax = 16,
            CorrectGeneratedDiff = true,
            HeadingAlignmentX = 0f,
            HeadingAlignmentZ = 1f
        };
        var prediction = new float[NetworkShapes.OutputFrames * NetworkShapes.OutputWidth];
        for (var f = 0; f < NetworkShapes.OutputFrames; f++)
        {
            for (var j = 0; j < SomaJoints.Count; j++)
            {
                var at = f * NetworkShapes.OutputWidth + 92 + j * 6;
                prediction[at] = 1f;
                prediction[at + 4] = 1f;
            }
        }

        var output = new NetworkOutputs(Blocks.Of(prediction), 6);
        GenerationResult Decode(Pose target)
        {
            var request = new GenerationRequest(context,
                Blocks.Of(new TargetSpec(Blocks.Of(target), 1, 0, 0, 0)), config);
            return Ok.Value(EngineDecoder.Decode(Ok.Value(Requests.Parse(request)), 0, context, output));
        }

        var a = Decode(targetPlus);
        var b = Decode(targetMinus);
        Assert.Equal(18, a.Frames.Length);
        Assert.Equal(a.Frames.Length, b.Frames.Length);
        Assert.Equal(a.Timing, b.Timing);
        Assert.InRange(Angle(RotationAt(contextPose, joint), RotationAt(a.Frames.Span[0], joint)), 0f, 0.0001f);
        Assert.InRange(Angle(RotationAt(targetPlus, joint), RotationAt(a.Frames.Span[^1], joint)), 0f, 0.0001f);
        Assert.InRange(Angle(RotationAt(targetMinus, joint), RotationAt(b.Frames.Span[^1], joint)), 0f, 0.0001f);
        var middle = RotationAt(a.Frames.Span[a.Frames.Length / 2], joint);
        Assert.True(Angle(RotationAt(contextPose, joint), middle) > 0.1f);
        Assert.True(Angle(RotationAt(targetPlus, joint), middle) > 0.1f);
        for (var f = 0; f < a.Frames.Length; f++)
        {
            Assert.Equal(a.Contacts.Span[f], b.Contacts.Span[f]);
            for (var j = 0; j < SkeletonJoints.Count; j++)
            {
                var k = j * Poses.FloatsPerJoint;
                for (var lane = 0; lane < 3; lane++)
                {
                    Near.Equal(a.Frames.Span[f].Values.Span[k + lane], b.Frames.Span[f].Values.Span[k + lane], 1e-6f);
                }

                Assert.True(Angle(RotationAt(a.Frames.Span[f], j), RotationAt(b.Frames.Span[f], j)) <= 0.0001f,
                    $"joint {j}, frame {f}, equivalent target signs");
            }
        }
    }

    private static Quaternion<SomaModel> RotationAt(Pose pose, int joint)
    {
        var q = pose.Values.Span.Slice(joint * Poses.FloatsPerJoint + 3, 4);
        return new Quaternion<SomaModel>(q[0], q[1], q[2], q[3]);
    }

    private static float Angle(Quaternion<SomaModel> a, Quaternion<SomaModel> b) =>
        Rotations.AngleBetween(a, b).Value;
}
