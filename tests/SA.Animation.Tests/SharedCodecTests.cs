using System.Buffers.Binary;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using SA.Animation.Content;
using SA.Motion.Numerics;
using Xunit;

namespace SA.Animation.Tests;

public class SharedCodecTests
{
    internal static readonly AssetId Family = new(1, 2, 3, 4);
    internal static readonly int[] Parents = [-1, 0, 1, 2];
    internal static Pose[] Reference() => [Pose.Identity, At(new Float3(0, 1, 0)), At(new Float3(.5f, .5f, 0)), At(new Float3(.6f, 0, 0))];
    internal static Pose At(Float3 position) => new() { Position = position, Rotation = Quaternion.Identity, Scale = Float3.One };

    internal static (Pose[] Samples, RigidPose[] Root) Motion(int count)
    {
        var reference = Reference();
        var samples = new Pose[count * 4];
        var root = new RigidPose[count];
        for (var i = 0; i < count; i++)
        {
            var t = count == 1 ? 0 : i / (float)(count - 1);
            reference.CopyTo(samples, i * 4);
            samples[i * 4 + 1].Position.Y += .03f * MathF.Sin(t * 4);
            samples[i * 4 + 2].Rotation = RotationVector.Exp(new Float3(0, 0, -.4f + .5f * MathF.Sin(t * 4)));
            samples[i * 4 + 3].Rotation = RotationVector.Exp(new Float3(.15f * MathF.Cos(t * 3), 0, 0));
            root[i] = new RigidPose(new Float3(0, 0, 2 * t), RotationVector.Exp(new Float3(0, .4f * t, 0)));
        }
        return (samples, root);
    }

    internal static byte[] Encode(int count = 35, bool packed = true)
    {
        var motion = Motion(count);
        Assert.Equal(AnimationError.None, SharedClipEncoder.Encode(Family, Parents, Reference(), motion.Samples, count, count == 1 ? 0 : 1,
            false, RootPolicy.Planar, motion.Root, [], [], [], packed, CompressionLimits.Default, out var bytes, out _));
        return bytes;
    }

    [Theory]
    [InlineData(false, 0f, 1f, 0f)]
    [InlineData(true, 0f, 1f, 0f)]
    [InlineData(false, 1f, 0f, 0f)]
    [InlineData(true, 1f, 0f, 0f)]
    [InlineData(false, 0.6f, -0.8f, 0f)]
    [InlineData(true, 0.6f, -0.8f, 0f)]
    public void CanonicalHalfTurnCoversEncodeTheSame(bool packed, float x, float y, float z)
    {
        var reference = Reference();
        var a = reference.Concat(reference).ToArray();
        var b = (Pose[])a.Clone();
        a[5].Rotation = new Quaternion(x, y, z, 0);
        b[5].Rotation = new Quaternion(-x, -y, -z, 0);
        var root = new[] { RigidPose.Identity, RigidPose.Identity };
        Assert.Equal(AnimationError.None, ContentIdentity.Motion(Family, a, 4, 2, 1, false, RootPolicy.None, root, [], [], out var ida));
        Assert.Equal(AnimationError.None, ContentIdentity.Motion(Family, b, 4, 2, 1, false, RootPolicy.None, root, [], [], out var idb));
        Assert.Equal(ida, idb);
        Assert.Equal(AnimationError.None, SharedClipEncoder.Encode(Family, Parents, reference, a, 2, 1, false, RootPolicy.None, root, [], [], [], packed, CompressionLimits.Default, out var ba, out var ra));
        Assert.Equal(AnimationError.None, SharedClipEncoder.Encode(Family, Parents, reference, b, 2, 1, false, RootPolicy.None, root, [], [], [], packed, CompressionLimits.Default, out var bb, out var rb));
        Assert.Equal(ba, bb);
        Assert.Equal(ra.RawFallbackSegments, rb.RawFallbackSegments);
        if (packed && x != 0f && y != 0f) Assert.Equal(1, ra.RawFallbackSegments);
        Assert.Equal(AnimationError.None, SharedClipReader.Load(ba, Family, reference, out var clip));
        var pose = new Pose[reference.Length];
        Assert.Equal(AnimationError.None, clip!.Sample(.5, reference, pose));
        var expected = PoseMath.Nlerp(Quaternion.Canonical(a[1].Rotation), Quaternion.Canonical(a[5].Rotation), .5f);
        Assert.InRange(MathF.Abs(Quaternion.Dot(expected, pose[1].Rotation)), .9999f, 1.001f);
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public void OrthogonalHalfTurnsAreIndependentOfBothQuaternionSigns(bool packed, bool reversed)
    {
        var reference = Reference();
        var first = new Quaternion(1, 0, 0, 0);
        var last = new Quaternion(0, 1, 0, 0);
        if (reversed) (first, last) = (last, first);
        var root = new[] { RigidPose.Identity, RigidPose.Identity };
        AssetId expectedId = default;
        byte[]? expectedBytes = null;
        foreach (var negateFirst in new[] { false, true })
        foreach (var negateLast in new[] { false, true })
        {
            var samples = reference.Concat(reference).ToArray();
            samples[1].Rotation = negateFirst ? -first : first;
            samples[5].Rotation = negateLast ? -last : last;
            Assert.Equal(AnimationError.None, ContentIdentity.Motion(Family, samples, 4, 2, 1, false, RootPolicy.None, root, [], [], out var id));
            Assert.Equal(AnimationError.None, SharedClipEncoder.Encode(Family, Parents, reference, samples, 2, 1, false, RootPolicy.None, root,
                [], [], [], packed, CompressionLimits.Default, out var bytes, out _));
            if (expectedBytes == null)
            {
                expectedId = id;
                expectedBytes = bytes;
            }
            else
            {
                Assert.Equal(expectedId, id);
                Assert.Equal(expectedBytes, bytes);
            }
        }
    }

    [Fact]
    public void OverrideContributorsAccumulateInIdentityOrderBitForBit()
    {
        var angle = 140f * MathF.PI / 180f;
        var forward = new Float3(0, 0, 1);
        var poses = new[]
        {
            Pose.Identity,
            new Pose { Position = new Float3(-10000000f, 0, 0), Rotation = Quaternion.AxisAngle(forward, angle), Scale = Float3.One },
            new Pose { Position = new Float3(10000000f, 0, 0), Rotation = Quaternion.AxisAngle(forward, -angle), Scale = Float3.One }
        };
        poses[0].Position = new Float3(.125f, 0, 0);
        var layers = new[] { new LayerInput(0, ClipMode.Override, 0, poses.Length) };
        var reference = new[] { Pose.Identity };
        var expected = new Pose[1];
        var actual = new Pose[1];
        var contributions = new ClipContribution[3];
        var decoded = new Pose[3];
        foreach (var order in new[] { new[] { 0, 1, 2 }, new[] { 2, 0, 1 }, new[] { 1, 2, 0 } })
        {
            for (var i = 0; i < order.Length; i++)
            {
                contributions[i] = new ClipContribution(new ClipHandle((uint)order[i], 1), 0, 1f);
                decoded[i] = poses[order[i]];
            }
            Assert.Equal(AnimationError.None, CanonicalBlend.Evaluate(contributions, layers, decoded, [], [], reference, actual));
            if (order[0] == 0)
                expected[0] = actual[0];
            else
                Assert.True(System.Runtime.InteropServices.MemoryMarshal.AsBytes(expected.AsSpan()).SequenceEqual(
                    System.Runtime.InteropServices.MemoryMarshal.AsBytes(actual.AsSpan())));
        }
    }

    [Fact]
    public void AcceptedNearIdentityRootEncodesAsDefault()
    {
        var reference = Reference();
        var samples = Reference();
        samples[0].Position = new Float3(0.0000005f, 0f, 0f);
        Assert.Equal(AnimationError.None, SharedClipEncoder.Encode(Family, Parents, reference, samples, 1, 0, false,
            RootPolicy.None, new[] { RigidPose.Identity }, default, default, default, true, CompressionLimits.Default, out var bytes, out _));
        Assert.Equal(AnimationError.None, SharedClipReader.Load(bytes, Family, reference, out var clip));
        Assert.Equal(TrackStorage.Default, clip!.Tracks[0].Storage);
    }

    [Fact]
    public void OverrideBlendUsesOneHemisphereForAllItsSamples()
    {
        var front = Pose.Identity;
        var a = Rotated(140f);
        var b = Rotated(-140f);
        var expected = Blend([Member(0, 1f), Member(1, 1f), Member(2, 1f)], [front, a, b]);
        var swapped = Blend([Member(0, 1f), Member(2, 1f), Member(1, 1f)], [front, b, a]);
        Assert.Equal(expected.Rotation, swapped.Rotation);
        Assert.Equal(Quaternion.Identity, expected.Rotation);
    }

    [Fact]
    public void OverrideBlendCrossesTheHalfTurnSeam()
    {
        var a = Rotated(179f);
        var b = Rotated(-179f);
        var canonical = Blend([Member(0, .5f), Member(1, .5f)], [a, b]);
        var streaming = PoseMath.Mean(PoseMath.Add(PoseMath.Add(default, a, .5f), b, .5f));
        var halfTurn = new Quaternion(0, 0, 1, 0);
        Assert.Equal(halfTurn, canonical.Rotation);
        Assert.Equal(halfTurn, streaming.Rotation);
    }

    [Fact]
    public void OverrideAnchorFollowsTheWeightAfterMasking()
    {
        var a = Rotated(80f);
        var b = Rotated(-80f);
        var lowIndex = new Pose { Rotation = new Quaternion(0, 0, 1, 0), Scale = Float3.One };
        ClipContribution[] members = [new(new ClipHandle(0, 1), 0, 1f, maskIndex: 0), Member(1, .5f), Member(2, .5f)];
        Pose[] decoded = [lowIndex, a, b];
        var original = Blend(members[1..], decoded[1..]);
        Assert.Equal(original, Blend(members, decoded, 0f));
        foreach (var fade in new[] { 1e-6f, 1e-5f, 1e-4f })
        {
            var result = Blend(members, decoded, fade);
            Assert.InRange(MathF.Abs(result.Rotation.Z - original.Rotation.Z), 0, 2f * fade);
            Assert.Equal(result, Blend([members[2], members[0], members[1]], [b, lowIndex, a], fade));
        }
    }

    [Theory]
    [InlineData(.4001f, .3999f, 36.1701f)]
    [InlineData(.4f, .4f, 36.1484f)]
    [InlineData(.3999f, .4001f, -36.1701f)]
    public void OverrideRotationCrossoverUsesTheLargestWeightThenLowestClipIndex(float first, float second, float degrees)
    {
        var a = Rotated(80f);
        var b = Rotated(-80f);
        var halfTurn = new Pose { Rotation = new Quaternion(0, 0, 1, 0), Scale = Float3.One };
        var members = new[] { Member(0, first), Member(1, second), Member(2, .2f) };
        var pose = Blend(members, [a, b, halfTurn]);
        var angle = 2f * MathF.Atan2(pose.Rotation.Z, pose.Rotation.W) * (180f / MathF.PI);
        Assert.InRange(angle, degrees - .001f, degrees + .001f);
        var reordered = Blend([members[2], members[1], members[0]], [halfTurn, b, a]);
        Assert.True(MemoryMarshal.AsBytes(new[] { pose }.AsSpan()).SequenceEqual(MemoryMarshal.AsBytes(new[] { reordered }.AsSpan())));
    }

    [Fact]
    public void TwoBoneBlendRejectsOrderingScratchOverlappingTheOutput()
    {
        var contributions = new[] { Member(1, 1f), Member(0, 1f) };
        var layers = new[] { new LayerInput(0, ClipMode.Override, 0, 2) };
        var firstBone = At(new Float3(1f, 0f, 0f));
        Pose[] decoded = [firstBone, Pose.Identity, firstBone, Pose.Identity];
        Pose[] reference = [Pose.Identity, Pose.Identity];
        var output = new Pose[2];
        var orderScratch = MemoryMarshal.Cast<Pose, int>(output.AsSpan())[..2];

        Assert.Equal(AnimationError.AliasedBuffers, CanonicalBlend.Evaluate(contributions, layers, decoded, [], [], reference, output, orderScratch));
        Assert.Equal(new Pose[2], output);
    }

    [Theory]
    [InlineData("contributions")]
    [InlineData("layers")]
    [InlineData("decoded")]
    [InlineData("additiveReferences")]
    [InlineData("masks")]
    [InlineData("familyReference")]
    public void OrderingScratchCannotOverlapBlendInputs(string buffer)
    {
        var contributions = new[] { Member(1, 1f), Member(0, 1f) };
        var layers = new[] { new LayerInput(0, ClipMode.Override, 0, 2) };
        Pose[] decoded = [Pose.Identity, Pose.Identity, Pose.Identity, Pose.Identity];
        Pose[] additiveReferences = [Pose.Identity, Pose.Identity, Pose.Identity, Pose.Identity];
        float[] masks = [1f, 1f];
        Pose[] familyReference = [Pose.Identity, Pose.Identity];
        var output = new Pose[2];
        var orderScratch = buffer switch
        {
            "contributions" => MemoryMarshal.Cast<ClipContribution, int>(contributions.AsSpan()),
            "layers" => MemoryMarshal.Cast<LayerInput, int>(layers.AsSpan()),
            "decoded" => MemoryMarshal.Cast<Pose, int>(decoded.AsSpan()),
            "additiveReferences" => MemoryMarshal.Cast<Pose, int>(additiveReferences.AsSpan()),
            "masks" => MemoryMarshal.Cast<float, int>(masks.AsSpan()),
            "familyReference" => MemoryMarshal.Cast<Pose, int>(familyReference.AsSpan()),
            _ => throw new ArgumentOutOfRangeException(nameof(buffer))
        };
        orderScratch = orderScratch[..2];
        var before = orderScratch.ToArray();

        Assert.Equal(AnimationError.AliasedBuffers, CanonicalBlend.Evaluate(contributions, layers, decoded, additiveReferences, masks, familyReference, output, orderScratch));
        Assert.Equal(before, orderScratch.ToArray());
        Assert.Equal(new Pose[2], output);
    }

    [Fact]
    public void LargeOverrideLayerIsBitStableAndAllocationFreeAfterWarmup()
    {
        const int count = 128, bones = 256;
        var contributions = new ClipContribution[count];
        var decoded = new Pose[count * bones];
        var reference = new Pose[bones];
        Array.Fill(reference, Pose.Identity);
        var layers = new[] { new LayerInput(0, ClipMode.Override, 0, count) };
        var expected = new Pose[bones];
        var actual = new Pose[bones];
        Span<int> orderScratch = stackalloc int[count];
        for (var i = 0; i < count; i++)
        {
            contributions[i] = Member((uint)i, .125f);
            for (var bone = 0; bone < bones; bone++)
            {
                var pose = Pose.Identity;
                pose.Rotation = new Quaternion(0f, 0f, (i + bone) % 3 == 0 ? .6f : -.6f, .8f);
                pose.Position.X = (i % 3 == 0 ? 1e7f : i * .0125f) + bone;
                decoded[i * bones + bone] = pose;
            }
        }
        Assert.Equal(AnimationError.CapacityExceeded, CanonicalBlend.Evaluate(contributions, layers, decoded, [], [], reference, actual));
        Assert.Equal(AnimationError.CapacityExceeded, CanonicalBlend.Evaluate(contributions, layers, decoded, [], [], reference, actual, orderScratch[..^1]));
        Assert.Equal(default, actual[0]);
        Assert.Equal(AnimationError.None, CanonicalBlend.Evaluate(contributions, layers, decoded, [], [], reference, expected, orderScratch));
        var round2Hash = Convert.ToHexString(SHA256.HashData(MemoryMarshal.AsBytes(expected.AsSpan())));
        Assert.Equal("09DB90BC1A4DC03DE654C48486C13DCDEB4B1A0AAA7C46D8106BF6D5C168E270", round2Hash);
        Array.Reverse(contributions);
        for (var i = 0; i < count / 2; i++)
            for (var bone = 0; bone < bones; bone++)
            {
                var a = i * bones + bone;
                var b = (count - 1 - i) * bones + bone;
                (decoded[a], decoded[b]) = (decoded[b], decoded[a]);
            }
        var before = GC.GetAllocatedBytesForCurrentThread();
        var error = CanonicalBlend.Evaluate(contributions, layers, decoded, [], [], reference, actual, orderScratch);
        var after = GC.GetAllocatedBytesForCurrentThread();
        Assert.Equal(AnimationError.None, error);
        Assert.Equal(before, after);
        Assert.True(MemoryMarshal.AsBytes(expected.AsSpan()).SequenceEqual(MemoryMarshal.AsBytes(actual.AsSpan())));
    }

    static ClipContribution Member(uint index, float weight) => new(new ClipHandle(index, 1), 0, weight);

    static Pose Rotated(float degrees) => new()
    {
        Rotation = Quaternion.AxisAngle(new Float3(0, 0, 1), degrees * MathF.PI / 180f),
        Scale = Float3.One
    };

    static Pose Blend(ClipContribution[] members, Pose[] samples, params float[] masks)
    {
        var output = new Pose[1];
        Assert.Equal(AnimationError.None, CanonicalBlend.Evaluate(members, [new LayerInput(0, ClipMode.Override, 0, members.Length)],
            samples, [], masks, [Pose.Identity], output));
        return output[0];
    }

    [Fact]
    public void LoadedSegmentsUseOnlyDynamicBlocksAndSampleBitForBit()
    {
        var bytes = Encode();
        var reference = Reference();
        Assert.Equal(AnimationError.None, SharedClipReader.Load(bytes, Family, reference, out var clip));
        var pose = new Pose[reference.Length];
        var expected = new Pose[reference.Length];
        var dense = new TrackBlock[clip!.Tracks.Length];
        foreach (var segment in clip.Segments)
            Assert.Equal(Array.FindAll(clip.Tracks, track => track.Storage == TrackStorage.Dynamic).Length, segment.Blocks.Length);
        foreach (var seconds in new[] { 0d, .135, .47, .75, .99 })
        {
            Assert.Equal(AnimationError.None, SampleLocator.Locate(clip.Duration, clip.SampleCount, seconds, clip.Loop, out var frame));
            var segment = clip.Segments[frame.Segment];
            Assert.Equal(AnimationError.None, SegmentDecoder.Bind(clip.Tracks, segment.SampleCount, segment.Bytes, true, dense));
            Assert.Equal(AnimationError.None, SegmentDecoder.Decode(clip.Tracks, dense, segment.Bytes, segment.SampleCount,
                frame.First - segment.FirstSample, frame.Second - segment.FirstSample, frame.Alpha, reference, expected));
            Assert.Equal(AnimationError.None, clip.Sample(seconds, reference, pose));
            Assert.True(System.Runtime.InteropServices.MemoryMarshal.AsBytes(expected.AsSpan()).SequenceEqual(
                System.Runtime.InteropServices.MemoryMarshal.AsBytes(pose.AsSpan())));
        }
    }

    [Fact]
    public void QuaternionGoldenAndRandomRoundTripsMeetErrorBudget()
    {
        var random = new Random(20261103);
        Span<byte> encoded = stackalloc byte[8];
        Span<byte> flipped = stackalloc byte[8];
        Assert.True(PackedRotation.Encode(Quaternion.Identity, encoded));
        Assert.Equal("0300000000000000", Convert.ToHexString(encoded).ToLowerInvariant());
        for (var i = 0; i < 20000; i++)
        {
            var q = PoseFixtures.RandomRotation(random);
            Assert.True(PackedRotation.Encode(q, encoded));
            Assert.True(PackedRotation.Encode(-q, flipped));
            Assert.True(encoded.SequenceEqual(flipped));
            Assert.True(PackedRotation.Decode(encoded, out var actual));
            var angle = RotationVector.Log(Quaternion.Multiply(q, Quaternion.InverseUnit(actual))).Length;
            Assert.InRange(angle, 0, .01f * Scalar.Pi / 180);
        }
        encoded[0] = 4;
        Assert.False(PackedRotation.Decode(encoded, out _));
        Assert.False(PackedRotation.Encode(default, encoded));
    }

    [Fact]
    public void PositionRangesHandleConstantsAndShortPackedBlocks()
    {
        var min = new Float3(-2, 3, 1);
        var max = new Float3(4, 3, 2);
        Span<byte> data = stackalloc byte[6];
        var expected = new Float3(.12345f, 3, 1.2345f);
        Assert.True(PackedPosition.Encode(expected, min, max, data));
        Assert.True(PackedPosition.Decode(data, min, max, out var actual));
        Assert.InRange(Math.Abs(actual.X - expected.X), 0, 6f / 65535 / 2 + 1e-6f);
        Assert.Equal(3, actual.Y);
        Assert.False(PackedPosition.Decode(data[..5], min, max, out _));
        Assert.False(PackedPosition.Encode(new Float3(10, 3, 1), min, max, data));
    }

    [Fact]
    public void SharedFileRoundTripsRandomAccessAndEverySegmentBoundary()
    {
        var bytes = Encode();
        Assert.Equal(bytes, Encode());
        Assert.Equal(AnimationError.None, SharedClipReader.Load(bytes, Family, Reference(), out var clip));
        Assert.NotNull(clip);
        var raw = Motion(35).Samples;
        var expected = new Pose[4];
        var actual = new Pose[4];
        var scratch = new RigidPose[8];
        for (var step = 0; step <= 136; step++)
        {
            var time = step / 136d;
            Assert.Equal(AnimationError.None, clip.Sample(time, Reference(), actual));
            for (var bone = 0; bone < 4; bone++) expected[bone] = ClipSampling.At(raw, 4, bone, (float)(time * 34));
            Assert.Equal(AnimationError.None, ObjectSpaceError.Measure(Parents, expected, actual, [], scratch, out var error));
            Assert.InRange(error.AngleRadians, 0, CompressionLimits.Default.AngleRadians);
            Assert.InRange(error.PositionMetres, 0, CompressionLimits.Default.PositionMetres);
        }
        Assert.Equal(3, clip.Segments.Length);
        Assert.Equal(35, clip.Root.Length);
        Assert.Equal(AnimationError.FamilyMismatch, SharedClipReader.Load(bytes, new AssetId(9, 9, 9, 9), Reference(), out _));
    }

    [Fact]
    public void StrictPositionalBudgetPromotesAnOffendingSegmentToRaw()
    {
        var reference = Reference();
        var samples = new Pose[12];
        for (var frame = 0; frame < 3; frame++) reference.CopyTo(samples, frame * 4);
        samples[5].Position.X = .1234567f;
        samples[9].Position.X = 10f;
        var root = Enumerable.Repeat(RigidPose.Identity, 3).ToArray();
        Assert.Equal(AnimationError.None, SharedClipEncoder.Encode(Family, Parents, reference, samples, 3, 1, false, RootPolicy.None, root,
            [], [], [], true, new CompressionLimits(0, 0), out var bytes, out var report));
        Assert.Equal(1, report.RawFallbackSegments);
        Assert.Equal(AnimationError.None, SharedClipReader.Load(bytes, Family, reference, out var loaded));
        var actual = new Pose[4];
        Assert.Equal(AnimationError.None, loaded!.Sample(.5, reference, actual));
        Assert.Equal(samples[5].Position, actual[1].Position);
    }

    [Fact]
    public void AdditiveReferenceAndContactsHaveIndependentStorage()
    {
        var motion = Motion(18);
        var reference = Reference();
        var contacts = Enumerable.Range(0, 72).Select(i => i % 4 == 0 ? .75f : 0f).ToArray();
        Assert.Equal(AnimationError.None, SharedClipEncoder.Encode(Family, Parents, reference, motion.Samples, 18, 1, true, RootPolicy.Planar,
            motion.Root, reference, contacts, [], true, CompressionLimits.Default, out var bytes, out _));
        Assert.Equal(AnimationError.None, SharedClipReader.Load(bytes, Family, reference, out var loaded));
        Assert.Equal(4, loaded!.AdditiveReference.Length);
        Assert.Equal(contacts, loaded.ContactWeights);
        Assert.True(loaded.Loop);
    }

    [Fact]
    public void HashCrcTruncationAndOffsetsAreCheckedBeforePublication()
    {
        Assert.Equal(0xcbf43926u, AnimationCrc32.Of(Encoding.ASCII.GetBytes("123456789")));
        var bytes = Encode();
        for (var length = 0; length < bytes.Length; length += Math.Max(1, bytes.Length / 20))
            Assert.NotEqual(AnimationError.None, SharedClipReader.Load(bytes.AsSpan(0, length), Family, Reference(), out _));
        var corrupt = (byte[])bytes.Clone();
        corrupt[^1] ^= 1;
        Assert.Equal(AnimationError.CorruptData, SharedClipReader.Load(corrupt, Family, Reference(), out _));
        corrupt = (byte[])bytes.Clone();
        BinaryPrimitives.WriteUInt64LittleEndian(corrupt.AsSpan(128 + 8), ulong.MaxValue);
        Assert.Equal(AnimationError.InvalidFormat, SharedClipReader.Load(corrupt, Family, Reference(), out _));
        Span<SacaChunk> directory = stackalloc SacaChunk[64];
        Assert.Equal(AnimationError.None, SacaFile.Verify(bytes, directory, out var count, out _));
        Assert.True(SacaContainer.Find(directory[..count], SacaContainer.Data, out var data));
        corrupt = (byte[])bytes.Clone();
        corrupt[data.Offset] ^= 4;
        Stamp(corrupt);
        Assert.Equal(AnimationError.CorruptData, SharedClipReader.Load(corrupt, Family, Reference(), out _));
    }

    [Fact]
    public void HostileBytesAndDecoderMetadataNeverThrow()
    {
        var random = new Random(42);
        var bytes = Encode();
        for (var i = 0; i < 500; i++)
        {
            var corrupt = (byte[])bytes.Clone();
            corrupt[random.Next(corrupt.Length)] ^= (byte)random.Next(1, 256);
            var error = SharedClipReader.Load(corrupt, Family, Reference(), out _);
            Assert.NotEqual(AnimationError.None, error);
        }
        var tracks = new[] { new TrackDescription(0, TrackChannel.Position, TrackStorage.Dynamic, default), new TrackDescription(0, TrackChannel.Rotation, TrackStorage.Default, default) };
        var blocks = new[] { new TrackBlock(int.MaxValue, TrackEncoding.Position16, Float3.Zero, Float3.One), default };
        Assert.Equal(AnimationError.CorruptData, SegmentDecoder.Decode(tracks, blocks, [], 2, 0, 1, .5f, [Pose.Identity], new Pose[1]));
    }

    internal static void Stamp(byte[] bytes)
    {
        var digest = SacaFile.Digest(bytes);
        BinaryPrimitives.WriteUInt64LittleEndian(bytes.AsSpan(40), digest.A);
        BinaryPrimitives.WriteUInt64LittleEndian(bytes.AsSpan(48), digest.B);
        BinaryPrimitives.WriteUInt64LittleEndian(bytes.AsSpan(56), digest.C);
        BinaryPrimitives.WriteUInt64LittleEndian(bytes.AsSpan(64), digest.D);
    }
}
