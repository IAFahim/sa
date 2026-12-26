using System.Buffers.Binary;
using System.Runtime.InteropServices;
using SA.Motion.Numerics;
using Xunit;

namespace SA.Animation.Tests;

public class PackedDecodeParityTests
{
    [Fact]
    public void RotationWireDecodeMatchesScalarBits()
    {
        Span<byte> buffer = stackalloc byte[9];
        var bytes = buffer[1..];
        for (ushort largest = 0; largest < 4; largest++)
        {
            BinaryPrimitives.WriteUInt16LittleEndian(bytes, largest);
            for (var index = 0; index <= ushort.MaxValue; index++)
            {
                BinaryPrimitives.WriteUInt16LittleEndian(bytes[2..], (ushort)index);
                BinaryPrimitives.WriteUInt16LittleEndian(bytes[4..], (ushort)(index * 41131 + 521));
                BinaryPrimitives.WriteUInt16LittleEndian(bytes[6..], (ushort)(index * 23897 + 991));
                Assert.Equal(ScalarDecode(bytes, out var expected), PackedRotation.Decode(bytes, out var actual));
                Assert.True(MemoryMarshal.AsBytes(MemoryMarshal.CreateReadOnlySpan(ref expected, 1))
                    .SequenceEqual(MemoryMarshal.AsBytes(MemoryMarshal.CreateReadOnlySpan(ref actual, 1))));
            }
        }
        BinaryPrimitives.WriteUInt16LittleEndian(bytes, 0x100);
        Assert.False(PackedRotation.Decode(bytes, out _));
        Assert.False(PackedRotation.Decode(bytes[..7], out _));
    }

    [Fact]
    public void CompactAndIndexedReadPairsMatchAtKeyframesAndFractionalTimes()
    {
        var file = SharedCodecTests.Encode();
        var reference = SharedCodecTests.Reference();
        Assert.Equal(AnimationError.None, Content.SharedClipReader.Load(file, SharedCodecTests.Family, reference, out var clip));
        var actual = new Pose[reference.Length];
        var expected = new Pose[reference.Length];
        var indexed = new TrackBlock[clip!.Tracks.Length];
        foreach (var segment in clip.Segments)
        {
            Assert.Equal(AnimationError.None, SegmentDecoder.Bind(clip.Tracks, segment.SampleCount, segment.Bytes, true, indexed));
            for (var frame = 0; frame < segment.SampleCount; frame++)
            {
                var next = Math.Min(frame + 1, segment.SampleCount - 1);
                foreach (var (first, second, alpha) in new[] { (frame, frame, 0f), (frame, next, .3125f), (next, frame, .625f) })
                {
                    Assert.Equal(AnimationError.None, SegmentDecoder.Decode(clip.Tracks, indexed, segment.Bytes,
                        segment.SampleCount, first, second, alpha, reference, expected));
                    Assert.Equal(AnimationError.None, SegmentDecoder.DecodeCompact(clip.Tracks, segment.Blocks, segment.Bytes,
                        segment.SampleCount, first, second, alpha, reference, actual));
                    Assert.True(MemoryMarshal.AsBytes(actual.AsSpan()).SequenceEqual(MemoryMarshal.AsBytes(expected.AsSpan())));
                }
            }
            var last = segment.SampleCount - 1;
            foreach (var (first, second) in new[] { (0, last), (last, 0), (last, last) })
            {
                Assert.Equal(AnimationError.CorruptData, SegmentDecoder.DecodeCompact(clip.Tracks, segment.Blocks,
                    segment.Bytes.AsSpan(0, segment.Bytes.Length - 1), segment.SampleCount, first, second, .5f, reference, actual));
            }
        }
    }

    static bool ScalarDecode(ReadOnlySpan<byte> bytes, out Quaternion rotation)
    {
        rotation = Quaternion.Identity;
        var largest = BinaryPrimitives.ReadUInt16LittleEndian(bytes);
        Span<float> values = stackalloc float[4];
        var sum = 0d;
        var offset = 2;
        for (var i = 0; i < 4; i++)
        {
            if (i == largest) continue;
            var item = BinaryPrimitives.ReadInt16LittleEndian(bytes[offset..]);
            if (item == short.MinValue) return false;
            var value = item * .7071067811865475244 / 32767d;
            values[i] = (float)value;
            sum += value * value;
            offset += 2;
        }
        values[largest] = (float)Math.Sqrt(Math.Max(0, 1 - sum));
        rotation = Quaternion.Normalize(new Quaternion(values[0], values[1], values[2], values[3]));
        return true;
    }
}
