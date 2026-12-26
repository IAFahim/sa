using System;
using System.Buffers.Binary;
using System.Security.Cryptography;
using SA.Inbetween.Contract;
using SA.Inbetween.Contract.Wire;
using SA.Inbetween.Soma;
using Xunit;

namespace SA.Inbetween.Tests;

public class PoseCodecSpec
{
    [Fact]
    public void Motion_file_reads_and_writes_exact_little_endian_pose_bits_at_an_odd_address()
    {
        var source = Fixtures.IdentityFloats(SkeletonJoints.Count);
        source[0] = BitConverter.Int32BitsToSingle(int.MinValue);
        source[1] = float.Epsilon;
        source[2] = -42.125f;
        var pose = Ok.Value(Poses.Parse(source));
        var fixture = Fixtures.Result();
        var frames = fixture.Frames.Span.ToArray();
        frames[0] = pose;
        var generation = Ok.Value(GenerationResults.Parse(Blocks.Of(frames), fixture.Contacts, fixture.Timing));
        var recipe = Fixtures.Recipe();
        var clip = MotionFiles.From(generation, recipe);
        var bytes = new byte[1 + MotionFiles.SizeOf(clip)];
        var encoded = bytes.AsSpan(1);
        Assert.Equal(encoded.Length, Ok.Value(MotionFiles.Write(clip, encoded)));
        var poseOffset = MotionFiles.HeaderSize + sizeof(int) + Recipes.CanonicalSize(recipe);
        AssertFloatBits(source, encoded.Slice(poseOffset));
        var recipeBytes = encoded.Slice(MotionFiles.HeaderSize + sizeof(int), Recipes.CanonicalSize(recipe));
        Assert.True(SHA256.HashData(recipeBytes).AsSpan().SequenceEqual(clip.RecipeHash.Bytes.Span));
        var parsed = Ok.Value(MotionFiles.Read(encoded));
        Assert.True(Blocks.BitwiseEqual(pose.Values, parsed.Frames.Span[0].Values));
        BinaryPrimitives.WriteInt32LittleEndian(encoded.Slice(poseOffset + (5 * sizeof(float))), 0x7F800000);
        Assert.Equal(Faults.Of(FaultCode.PoseValueNotFinite, 5, 0), Ok.Fault(MotionFiles.Read(encoded)));
        encoded.Clear();
        Assert.True(Blocks.BitwiseEqual(pose.Values, parsed.Frames.Span[0].Values));
    }

    [Fact]
    public void Sidecar_frame_preserves_exact_little_endian_pose_bits_without_aliasing_input()
    {
        var source = Fixtures.IdentityFloats(SomaJoints.Count);
        source[2] = BitConverter.Int32BitsToSingle(int.MinValue);
        source[3] = float.Epsilon;
        source[7] = -42.125f;
        var pose = Ok.Value(Poses.ParseModel(source));
        var root = Poses.Joint(pose, SomaJoints.Hips);
        var result = new GenerateResult(0, true, 8, 0f, 0f, Blocks.Of(new WireFrame(pose, root, default)));
        var bytes = new byte[WireCodec.SizeOf(result)];
        Assert.Equal(bytes.Length, Ok.Value(WireCodec.WriteGenerateResult(9, result, bytes)));
        var body = bytes.AsSpan(WireFormat.HeaderSize);
        AssertFloatBits(source, body.Slice(WireFormat.GenerateResultFixedSize));
        var parsed = Ok.Value(WireCodec.ReadGenerateResult(body));
        Assert.True(Blocks.BitwiseEqual(pose.Values, parsed.Frames.Span[0].Pose.Values));
        BinaryPrimitives.WriteInt32LittleEndian(body.Slice(WireFormat.GenerateResultFixedSize + (5 * sizeof(float))), 0x7F800000);
        Assert.Equal(Faults.Of(FaultCode.WireFieldOutOfRange, WireFormat.GenerateResultFixedSize, (int)FaultCode.PoseValueNotFinite),
            Ok.Fault(WireCodec.ReadGenerateResult(body)));
        body.Clear();
        Assert.True(Blocks.BitwiseEqual(pose.Values, parsed.Frames.Span[0].Pose.Values));
    }

    [Theory]
    [InlineData(31)]
    [InlineData(128)]
    [InlineData(Poses.SkeletonFloatCount - 2)]
    public void Pose_reports_the_first_nonfinite_value_before_a_quaternion_fault(int index)
    {
        var source = Fixtures.IdentityFloats(SkeletonJoints.Count);
        source[6] = 0f;
        source[index] = float.NaN;
        source[index + 1] = float.NegativeInfinity;
        Assert.Equal(Faults.Of(FaultCode.PoseValueNotFinite, index, 0), Ok.Fault(Poses.Parse(source)));
    }

    private static void AssertFloatBits(float[] floats, ReadOnlySpan<byte> encoded)
    {
        for (var i = 0; i < floats.Length; i++)
        {
            Assert.Equal(BitConverter.SingleToInt32Bits(floats[i]), BinaryPrimitives.ReadInt32LittleEndian(encoded.Slice(i * sizeof(float))));
        }
    }
}
