using System.Runtime.InteropServices;
using SA.Animation.Content;
using SA.Motion.Numerics;
using Xunit;

namespace SA.Animation.Tests;

public class SegmentKeysTests
{
    const int Bones = 23;

    static bool SameBits(ReadOnlySpan<Pose> a, ReadOnlySpan<Pose> b) => MemoryMarshal.AsBytes(a).SequenceEqual(MemoryMarshal.AsBytes(b));

    static Pose[] Reference()
    {
        var reference = new Pose[Bones];
        reference[0] = Pose.Identity;
        for (var bone = 1; bone < Bones; bone++)
            reference[bone] = SharedCodecTests.At(new Float3(bone % 2 == 0 ? -.07f : .09f, .1f + bone * .003f, .01f * (bone % 3)));
        return reference;
    }

    static SharedClip Load(int count, bool packed, bool loop)
    {
        var reference = Reference();
        var parents = new int[Bones];
        parents[0] = -1;
        for (var bone = 1; bone < Bones; bone++)
            parents[bone] = (bone - 1) / 2;
        var samples = new Pose[count * Bones];
        var root = new RigidPose[count];
        var random = new Random(20261219);
        var axes = new Float3[Bones];
        for (var bone = 0; bone < Bones; bone++)
            axes[bone] = new Float3((float)random.NextDouble() * 4 - 2, (float)random.NextDouble() * 4 - 2, (float)random.NextDouble() * 4 - 2);
        for (var frame = 0; frame < count; frame++)
        {
            var t = count == 1 ? 0f : frame / (float)(count - 1);
            reference.CopyTo(samples, frame * Bones);
            root[frame] = new RigidPose(new Float3(0, 0, 1.5f * t), Quaternion.Identity);
            for (var bone = 1; bone < Bones; bone++)
            {
                ref var pose = ref samples[frame * Bones + bone];
                if (bone % 4 == 1)
                    continue;
                if (bone % 4 == 2)
                {
                    pose.Rotation = RotationVector.Exp(axes[bone]);
                    continue;
                }
                pose.Position.X += .05f * MathF.Sin(t * 5 + bone);
                pose.Rotation = RotationVector.Exp(axes[bone] * MathF.Cos(t * 3 + bone * .7f));
            }
        }
        Assert.Equal(AnimationError.None, SharedClipEncoder.Encode(SharedCodecTests.Family, parents, reference, samples, count, count == 1 ? 0 : 1.25,
            loop, RootPolicy.Planar, root, [], [], [], packed, CompressionLimits.Default, out var bytes, out _));
        Assert.Equal(AnimationError.None, SharedClipReader.Load(bytes, SharedCodecTests.Family, reference, out var clip));
        return clip!;
    }

    [Theory]
    [InlineData(1, true, false)]
    [InlineData(2, false, false)]
    [InlineData(17, true, true)]
    [InlineData(18, true, false)]
    [InlineData(35, false, true)]
    [InlineData(100, true, true)]
    [InlineData(100, true, false)]
    public void SampleManyWritesTheSameBitsAsSamplingEachCharacter(int count, bool packed, bool loop)
    {
        var clip = Load(count, packed, loop);
        var reference = Reference();
        var random = new Random(count * 31 + (packed ? 1 : 0));
        const int characters = 301;
        var seconds = new double[characters];
        var expected = new Pose[characters * Bones];
        var actual = new Pose[characters * Bones];
        var keys = new Pose[clip.KeyScratchLength];
        var pending = new int[characters];
        for (var round = 0; round < 6; round++)
        {
            for (var i = 0; i < characters; i++)
                seconds[i] = round == 0 ? i / 120.0 - .25 : random.NextDouble() * 7 - 3;
            for (var i = 0; i < characters; i++)
                Assert.Equal(AnimationError.None, clip.Sample(seconds[i], reference, expected.AsSpan(i * Bones, Bones)));
            Assert.Equal(AnimationError.None, clip.SampleMany(seconds, reference, actual, keys, pending));
            Assert.True(SameBits(expected, actual), $"round {round} differs");
        }
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void ExpandedKeysInterpolateToTheSameBitsAsSegmentDecode(bool packed)
    {
        var clip = Load(40, packed, false);
        var reference = Reference();
        var keys = new Pose[clip.KeyScratchLength];
        var expected = new Pose[Bones];
        var actual = new Pose[Bones];
        foreach (var segment in clip.Segments)
        {
            Assert.Equal(AnimationError.None, SegmentKeys.ExpandCompact(clip.Tracks, segment.Blocks, segment.Bytes, segment.SampleCount, reference, keys));
            for (var first = 0; first < segment.SampleCount; first++)
                for (var second = 0; second < segment.SampleCount; second++)
                    foreach (var alpha in new[] { 0f, .0625f, .3125f, .5f, .875f, 1f })
                    {
                        Assert.Equal(AnimationError.None, SegmentDecoder.DecodeCompact(clip.Tracks, segment.Blocks, segment.Bytes, segment.SampleCount,
                            first, second, alpha, reference, expected));
                        Assert.Equal(AnimationError.None, SegmentKeys.Interpolate(keys, Bones, segment.SampleCount, first, second, alpha, actual));
                        Assert.True(SameBits(expected, actual), $"keys {first} {second} at {alpha} differ");
                    }
        }
    }

    [Fact]
    public void BadArgumentsReturnTheSameErrorsAsSamplingAndNeverThrow()
    {
        var clip = Load(35, true, false);
        var reference = Reference();
        var keys = new Pose[clip.KeyScratchLength];
        var output = new Pose[2 * Bones];
        var pending = new int[2];
        Assert.Equal(clip.Sample(double.NaN, reference, output), clip.SampleMany([0, double.NaN], reference, output, keys, pending));
        Assert.Equal(AnimationError.InvalidFrame, clip.SampleMany([0, double.PositiveInfinity], reference, output, keys, pending));
        Assert.Equal(AnimationError.InvalidFrame, clip.SampleMany([0, .5], reference.AsSpan(1), output, keys, pending));
        Assert.Equal(AnimationError.InvalidFrame, clip.SampleMany([0, .5], reference, output.AsSpan(1), keys, pending));
        Assert.Equal(AnimationError.InvalidFrame, clip.SampleMany([0, .5], reference, output, keys.AsSpan(1), pending));
        Assert.Equal(AnimationError.InvalidFrame, clip.SampleMany([0, .5], reference, output, keys, pending.AsSpan(1)));
        var shared = new Pose[keys.Length + output.Length];
        Assert.Equal(AnimationError.AliasedBuffers, clip.SampleMany([0, .5], reference, shared.AsSpan(0, output.Length), shared.AsSpan(1, keys.Length), pending));
        Assert.Equal(AnimationError.AliasedBuffers, clip.SampleMany([0, .5], shared.AsSpan(0, Bones), shared.AsSpan(Bones - 1, output.Length), keys, pending));
        Assert.Equal(AnimationError.None, clip.SampleMany([], reference, [], keys, []));

        var segment = clip.Segments[0];
        Assert.Equal(AnimationError.InvalidFrame, SegmentKeys.ExpandCompact(clip.Tracks, segment.Blocks, segment.Bytes, segment.SampleCount, reference, keys.AsSpan(0, keys.Length - 1)));
        Assert.Equal(AnimationError.InvalidFrame, SegmentKeys.ExpandCompact(clip.Tracks, segment.Blocks, segment.Bytes, 18, reference, keys));
        Assert.Equal(AnimationError.InvalidFrame, SegmentKeys.ExpandCompact(clip.Tracks.AsSpan(2), segment.Blocks, segment.Bytes, segment.SampleCount, reference, keys));
        Assert.Equal(AnimationError.AliasedBuffers, SegmentKeys.ExpandCompact(clip.Tracks, segment.Blocks, segment.Bytes, segment.SampleCount, shared.AsSpan(0, Bones), shared.AsSpan(1, keys.Length)));
        Assert.Equal(AnimationError.CorruptData, SegmentKeys.ExpandCompact(clip.Tracks, segment.Blocks, segment.Bytes.AsSpan(0, segment.Bytes.Length - 1), segment.SampleCount, reference, keys));
        Assert.Equal(AnimationError.CorruptData, SegmentKeys.ExpandCompact(clip.Tracks, segment.Blocks.AsSpan(1), segment.Bytes, segment.SampleCount, reference, keys));
        var unscaled = Reference();
        unscaled[3].Scale = new Float3(2, 1, 1);
        Assert.Equal(AnimationError.CorruptData, SegmentKeys.ExpandCompact(clip.Tracks, segment.Blocks, segment.Bytes, segment.SampleCount, unscaled, keys));

        Assert.Equal(AnimationError.None, SegmentKeys.ExpandCompact(clip.Tracks, segment.Blocks, segment.Bytes, segment.SampleCount, reference, keys));
        Assert.Equal(AnimationError.InvalidFrame, SegmentKeys.Interpolate(keys, Bones, segment.SampleCount, -1, 0, .5f, output));
        Assert.Equal(AnimationError.InvalidFrame, SegmentKeys.Interpolate(keys, Bones, segment.SampleCount, 0, segment.SampleCount, .5f, output));
        Assert.Equal(AnimationError.InvalidFrame, SegmentKeys.Interpolate(keys, Bones, segment.SampleCount, 0, 1, float.NaN, output));
        Assert.Equal(AnimationError.InvalidFrame, SegmentKeys.Interpolate(keys, Bones, segment.SampleCount, 0, 1, 1.5f, output));
        Assert.Equal(AnimationError.InvalidFrame, SegmentKeys.Interpolate(keys, 0, segment.SampleCount, 0, 1, .5f, output));
        Assert.Equal(AnimationError.InvalidFrame, SegmentKeys.Interpolate(keys.AsSpan(1), Bones, segment.SampleCount, 0, 1, .5f, output));
        Assert.Equal(AnimationError.InvalidFrame, SegmentKeys.Interpolate(keys, Bones, segment.SampleCount, 0, 1, .5f, output.AsSpan(0, Bones - 1)));
        keys.AsSpan(0, keys.Length).CopyTo(shared);
        Assert.Equal(AnimationError.AliasedBuffers, SegmentKeys.Interpolate(shared.AsSpan(0, keys.Length), Bones, segment.SampleCount, 0, 1, .5f, shared.AsSpan(keys.Length - 1, Bones)));
        var planes = MemoryMarshal.Cast<Pose, float>(keys.AsSpan());
        planes[5] = -float.MaxValue;
        planes[7 * Bones + 5] = float.MaxValue;
        Assert.Equal(AnimationError.CorruptData, SegmentKeys.Interpolate(keys, Bones, segment.SampleCount, 0, 1, .5f, output));
        Assert.Equal(0, SegmentKeys.Length(0, Bones));
        Assert.Equal(0, SegmentKeys.Length(18, Bones));
        Assert.Equal(0, SegmentKeys.Length(17, SampleLocator.MaxBones + 1));
        Assert.Equal(17 * Bones, clip.KeyScratchLength);
    }

    [Theory]
    [InlineData(1)]
    [InlineData(8)]
    [InlineData(37)]
    public void InterpolationMatchesScalarNlerpBitsForEdgeKeys(int bones)
    {
        const int samples = 3;
        float[] palette = [0f, -0f, 1e-30f, -1e-30f, 1e-4f, .5f, -.5f, 1f, -1f, 1e20f, -1e20f, float.NaN, float.PositiveInfinity, float.NegativeInfinity];
        var random = new Random(bones * 977);
        var keys = new Pose[SegmentKeys.Length(samples, bones)];
        var planes = MemoryMarshal.Cast<Pose, float>(keys.AsSpan());
        for (var sample = 0; sample < samples; sample++)
            for (var plane = 0; plane < 7; plane++)
                for (var bone = 0; bone < bones; bone++)
                    planes[(sample * 7 + plane) * bones + bone] = plane < 3 ? (float)(random.NextDouble() * 2000 - 1000)
                        : random.Next(3) == 0 ? palette[random.Next(palette.Length)] : (float)(random.NextDouble() * 2 - 1);
        var expected = new Pose[bones];
        var actual = new Pose[bones];
        for (var first = 0; first < samples; first++)
            for (var second = 0; second < samples; second++)
                foreach (var alpha in new[] { 0f, 1e-7f, .25f, .5f, .9999999f, 1f })
                {
                    for (var bone = 0; bone < bones; bone++)
                    {
                        var p0 = Plane(planes, bones, first, bone, 0);
                        var p1 = Plane(planes, bones, second, bone, 0);
                        var q0 = new Quaternion(planes[(first * 7 + 3) * bones + bone], planes[(first * 7 + 4) * bones + bone], planes[(first * 7 + 5) * bones + bone], planes[(first * 7 + 6) * bones + bone]);
                        var q1 = new Quaternion(planes[(second * 7 + 3) * bones + bone], planes[(second * 7 + 4) * bones + bone], planes[(second * 7 + 5) * bones + bone], planes[(second * 7 + 6) * bones + bone]);
                        expected[bone] = new Pose { Position = p0 + (p1 - p0) * alpha, Rotation = PoseMath.Nlerp(q0, q1, alpha), Scale = Float3.One };
                    }
                    Assert.Equal(AnimationError.None, SegmentKeys.Interpolate(keys, bones, samples, first, second, alpha, actual));
                    Assert.True(SameBits(expected, actual), $"keys {first} {second} at {alpha} differ");
                }
    }

    [Theory]
    [InlineData(1)]
    [InlineData(8)]
    [InlineData(17)]
    [InlineData(23)]
    public void InterpolationOrthogonalRotationsMatchesScalarAndCanonicalSigns(int bones)
    {
        const int samples = 2;
        var keys = new Pose[SegmentKeys.Length(samples, bones)];
        var planes = MemoryMarshal.Cast<Pose, float>(keys.AsSpan());
        var source = new Quaternion[bones];
        var target = new Quaternion[bones];
        for (var bone = 0; bone < bones; bone++)
        {
            source[bone] = (bone % 4) switch
            {
                1 => new Quaternion(0f, 1f, 0f, 0f),
                2 => new Quaternion(.5f, .5f, .5f, .5f),
                _ => Quaternion.Identity
            };
            target[bone] = (bone % 4) switch
            {
                1 => new Quaternion(0f, 0f, 1f, 0f),
                2 => new Quaternion(-.5f, -.5f, .5f, .5f),
                3 => Quaternion.AxisAngle(new Float3(0f, 1f, 0f), Scalar.Pi * .5f),
                _ => new Quaternion(1f, 0f, 0f, 0f)
            };
        }
        var expected = new Pose[bones];
        var actual = new Pose[bones];
        for (var signs = 0; signs < 4; signs++)
        {
            for (var bone = 0; bone < bones; bone++)
            {
                WriteRotation(planes, bones, 0, bone, (signs & 1) == 0 ? source[bone] : -source[bone]);
                WriteRotation(planes, bones, 1, bone, (signs & 2) == 0 ? target[bone] : -target[bone]);
            }
            foreach (var alpha in new[] { 0f, .25f, .5f, .75f, 1f })
            {
                for (var bone = 0; bone < bones; bone++)
                {
                    var a = (signs & 1) == 0 ? source[bone] : -source[bone];
                    var b = (signs & 2) == 0 ? target[bone] : -target[bone];
                    expected[bone] = new Pose { Rotation = PoseMath.Nlerp(a, b, alpha), Scale = Float3.One };
                }
                Assert.Equal(AnimationError.None, SegmentKeys.Interpolate(keys, bones, samples, 0, 1, alpha, actual));
                Assert.True(SameBits(expected, actual), $"signs {signs}, alpha {alpha} differ");
                for (var bone = 0; bone < bones; bone++)
                {
                    var a = source[bone];
                    var b = target[bone];
                    var canonical = Quaternion.Normalize(new Quaternion(a.X * (1f - alpha) + b.X * alpha, a.Y * (1f - alpha) + b.Y * alpha,
                        a.Z * (1f - alpha) + b.Z * alpha, a.W * (1f - alpha) + b.W * alpha));
                    Assert.InRange(PoseFixtures.RotationGap(actual[bone].Rotation, canonical), 0f, 1e-5f);
                }
            }
        }
    }

    static void WriteRotation(Span<float> planes, int bones, int sample, int bone, Quaternion rotation)
    {
        var offset = sample * 7 * bones + bone;
        planes[offset + 3 * bones] = rotation.X;
        planes[offset + 4 * bones] = rotation.Y;
        planes[offset + 5 * bones] = rotation.Z;
        planes[offset + 6 * bones] = rotation.W;
    }

    static Float3 Plane(ReadOnlySpan<float> planes, int bones, int sample, int bone, int plane) =>
        new(planes[(sample * 7 + plane) * bones + bone], planes[(sample * 7 + plane + 1) * bones + bone], planes[(sample * 7 + plane + 2) * bones + bone]);

    [Fact]
    public void WarmSampleManyAllocatesNothing()
    {
        var clip = Load(100, true, true);
        var reference = Reference();
        const int characters = 64;
        var seconds = new double[characters];
        var output = new Pose[characters * Bones];
        var keys = new Pose[clip.KeyScratchLength];
        var pending = new int[characters];
        for (var frame = 0; frame < 200; frame++)
        {
            for (var i = 0; i < characters; i++)
                seconds[i] = i * .173 + frame / 60.0;
            Assert.Equal(AnimationError.None, clip.SampleMany(seconds, reference, output, keys, pending));
        }
        var before = GC.GetAllocatedBytesForCurrentThread();
        var result = AnimationError.None;
        for (var frame = 200; frame < 260; frame++)
        {
            for (var i = 0; i < characters; i++)
                seconds[i] = i * .173 + frame / 60.0;
            result = clip.SampleMany(seconds, reference, output, keys, pending);
        }
        var allocated = GC.GetAllocatedBytesForCurrentThread() - before;
        Assert.Equal(AnimationError.None, result);
        Assert.Equal(0, allocated);
    }
}
