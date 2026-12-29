using System;
using System.Runtime.InteropServices;
using SA.Motion.Numerics;

namespace SA.Animation
{
    [StructLayout(LayoutKind.Sequential)]
    public readonly struct SegmentRange
    {
        public readonly int FirstSample;
        public readonly int SampleCount;
        public readonly int ByteOffset;
        public readonly int ByteLength;
        public readonly int BlockOffset;
        public readonly int BlockCount;

        public SegmentRange(int firstSample, int sampleCount, int byteOffset, int byteLength, int blockOffset, int blockCount)
        {
            FirstSample = firstSample;
            SampleCount = sampleCount;
            ByteOffset = byteOffset;
            ByteLength = byteLength;
            BlockOffset = blockOffset;
            BlockCount = blockCount;
        }
    }

    public static class SegmentSampling
    {
        public static AnimationError Sample(double duration, int samples, bool loop, double seconds,
            ReadOnlySpan<TrackDescription> tracks, ReadOnlySpan<SegmentRange> segments, ReadOnlySpan<TrackBlock> blocks, ReadOnlySpan<byte> bytes,
            ReadOnlySpan<Pose> familyReference, Span<Pose> output)
        {
            var error = SampleLocator.Locate(duration, samples, seconds, loop, out var window);
            if (error != AnimationError.None)
                return error;
            if (tracks.Length == 0 || familyReference.Length > SampleLocator.MaxBones || tracks.Length != 2 * familyReference.Length || window.Segment >= segments.Length)
                return AnimationError.InvalidFrame;
            if (Overlaps(tracks, output) || Overlaps(segments, output) || Overlaps(blocks, output) || Overlaps(bytes, output) || Overlaps(familyReference, output))
                return AnimationError.AliasedBuffers;
            ref readonly var segment = ref segments[window.Segment];
            var firstSample = window.Segment * SampleLocator.SegmentIntervals;
            if (segment.FirstSample != firstSample || segment.SampleCount != Math.Min(SampleLocator.SegmentIntervals + 1, samples - firstSample)
                || !Wire.Fits(blocks.Length, segment.BlockOffset, segment.BlockCount) || !Wire.Fits(bytes.Length, segment.ByteOffset, segment.ByteLength))
                return AnimationError.CorruptData;
            return SegmentDecoder.DecodeCompact(tracks, blocks.Slice(segment.BlockOffset, segment.BlockCount), bytes.Slice(segment.ByteOffset, segment.ByteLength),
                segment.SampleCount, window.First - segment.FirstSample, window.Second - segment.FirstSample, window.Alpha, familyReference, output);
        }

        static unsafe bool Overlaps<T>(ReadOnlySpan<T> input, Span<Pose> output) where T : unmanaged
        {
            if (input.IsEmpty || output.IsEmpty)
                return false;
            fixed (T* a = input)
            fixed (Pose* b = output)
                return (byte*)a < (byte*)(b + output.Length) && (byte*)b < (byte*)(a + input.Length);
        }
    }
}
