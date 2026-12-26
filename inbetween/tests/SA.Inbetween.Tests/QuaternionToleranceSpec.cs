using System;
using SA.Inbetween.Soma;
using Xunit;

namespace SA.Inbetween.Tests;

public sealed class QuaternionToleranceSpec
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Pose_preserves_norm_decisions_and_bits_at_both_tolerance_edges(bool model)
    {
        var length = model ? Poses.ModelFloatCount : Poses.SkeletonFloatCount;
        var values = new float[length];
        for (var i = 6; i < length; i += Poses.FloatsPerJoint)
        {
            values[i] = 1f;
        }

        values[0] = -0f;
        values[1] = float.Epsilon;
        values[2] = -float.Epsilon;
        var accepted = 0;
        var refused = 0;
        foreach (var joint in new[] { 0, (length / Poses.FloatsPerJoint) / 2, (length / Poses.FloatsPerJoint) - 1 })
        {
            var q = values.AsSpan((joint * Poses.FloatsPerJoint) + 3, 4);
            foreach (var axis in new[] { new[] { 0f, 0f, 0f, 1f }, new[] { .5f, -.5f, -.5f, .5f },
                new[] { .18257418f, .36514837f, -.5477226f, .73029673f } })
            {
                foreach (var boundary in new[] { .999f, 1f / 1.001f, 1f, 1.001f })
                {
                    var bits = BitConverter.SingleToInt32Bits(boundary);
                    for (var u = -256; u <= 256; u++)
                    {
                        var scale = BitConverter.Int32BitsToSingle(bits + u);
                        for (var lane = 0; lane < q.Length; lane++)
                        {
                            q[lane] = axis[lane] * scale;
                        }

                        double sum = 0;
                        foreach (var x in q)
                        {
                            sum += (double)x * x;
                        }

                        var expected = Math.Abs(Math.Sqrt(sum) - 1.0) <= Poses.UnitQuaternionTolerance;
                        var parsed = model
                            ? Poses.ParseModel(values).Select(pose => pose.Values)
                            : Poses.Parse(values).Select(pose => pose.Values);
                        if (expected)
                        {
                            accepted++;
                            Assert.True(Blocks.BitwiseEqual(Blocks.Copy<float>(values), Ok.Value(parsed)));
                        }
                        else
                        {
                            refused++;
                            Assert.Equal(Faults.Of(FaultCode.PoseQuaternionNotUnit, joint, 0), Ok.Fault(parsed));
                        }
                    }
                }
            }

            q.Clear();
            q[3] = 1;
        }

        Assert.Equal(18_468, accepted + refused);
        Assert.True(accepted > 10_000);
        Assert.True(refused > 1_000);
    }
}
