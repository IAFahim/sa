using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using SA.Animation.Content;
using SA.Motion.Numerics;
using Xunit;

namespace SA.Animation.Tests;

public class SacaWireCompatibilityTests
{
    [Theory]
    [InlineData(1, true, false, 0, "E8CD35C778BA832DDE99A88579C8CE4F1654DC21D33051E6A56F1088E39BE39C")]
    [InlineData(34, false, false, 0, "86EEAAAAF8A39D2FB35CA77C2A79EA1B69F69B3BDA1E377A24947074FE53AEE7")]
    [InlineData(34, true, false, 0, "3DB3E363CD129020FDDF09F58CB722189C46BBF22D6D48113220F50302775183")]
    [InlineData(34, true, true, 1, "BBF94378B8EDE85F0151CE83565CB12D18CFC637E2FFBA13327203C7323D2CB9")]
    public void EncodedClipsRemainByteExact(int frames, bool packed, bool strict, int fallbacks, string expected)
    {
        var samples = Enumerable.Repeat(Pose.Identity, 2 * frames).ToArray();
        if (frames > 2)
        {
            samples[3].Position.X = .1234567f;
            samples[5].Position.X = 10f;
        }
        var roots = Enumerable.Repeat(RigidPose.Identity, frames).ToArray();
        var limits = strict ? new CompressionLimits(0, 0) : CompressionLimits.Default;
        var error = SharedClipEncoder.Encode(new AssetId(1, 2, 3, 4), [-1, 0], [Pose.Identity, Pose.Identity],
            samples, frames, frames == 1 ? 0 : 1, false, RootPolicy.None, roots, [], [], [], packed, limits, out var bytes, out var report);
        Assert.Equal(AnimationError.None, error);
        Assert.Equal(fallbacks, report.RawFallbackSegments);
        Assert.Equal(expected, Convert.ToHexString(SHA256.HashData(bytes)));
    }

    [Theory]
    [InlineData(false, 1, "DD9FAE2F128C6375BE871583830F176FD267B5ACFA7019D17787328E31635B35")]
    [InlineData(true, 0, "7C4F422274AC05A8282736F38B7462041A48648D8BB84D861A48806B4A5C38CB")]
    public void RepeatedLocalsRetainRootMotionAndNoticeALastFrameChange(bool changeLast, int constants, string expected)
    {
        const int count = 50;
        var samples = Enumerable.Repeat(Pose.Identity, 2 * count).ToArray();
        for (var frame = 0; frame < count; frame++) samples[2 * frame + 1].Position.Z = .5f;
        if (changeLast) samples[^1].Position.Y = .25f;
        var root = Enumerable.Range(0, count).Select(i => new RigidPose(new Float3(0, 0, i * .125f), Quaternion.Identity)).ToArray();
        var error = SharedClipEncoder.Encode(new AssetId(1, 2, 3, 4), [-1, 0], [Pose.Identity, Pose.Identity],
            samples, count, 1, false, RootPolicy.Planar, root, [], [], [new PoseMarker(1, new Float3(.1f, .2f, .3f))],
            true, CompressionLimits.Default, out var bytes, out var report);
        Assert.Equal(AnimationError.None, error);
        Assert.Equal(expected, Convert.ToHexString(SHA256.HashData(bytes)));
        Assert.Equal(4, report.Segments);
        Assert.Equal(0, report.RawFallbackSegments);
        Assert.Equal(3, report.DefaultTracks);
        Assert.Equal(constants, report.ConstantTracks);
        Assert.Equal(0f, report.Error.PositionMetres);
        Assert.Equal(0f, report.Error.AngleRadians);
    }

    [Fact]
    public void RepeatedLocalsStillEnforceErrorBudgetsAndValidateLateRootSamples()
    {
        const int count = 50;
        var pose = Pose.Identity;
        pose.Position.X = .0000005f;
        var samples = Enumerable.Repeat(pose, count).ToArray();
        var root = Enumerable.Repeat(RigidPose.Identity, count).ToArray();
        AnimationError Encode(CompressionLimits limits, out CompressionReport report) =>
            SharedClipEncoder.Encode(new AssetId(1, 2, 3, 4), [-1], [Pose.Identity], samples, count, 1, false,
                RootPolicy.None, root, [], [], [], true, limits, out _, out report);
        Assert.Equal(AnimationError.None, Encode(CompressionLimits.Default, out var report));
        Assert.True(report.Error.PositionMetres > 0f);
        Assert.Equal(AnimationError.CorruptData, Encode(new CompressionLimits(0f, 0f), out _));
        root[^1] = new RigidPose(new Float3(float.NaN, 0, 0), Quaternion.Identity);
        Assert.Equal(AnimationError.InvalidFrame, Encode(CompressionLimits.Default, out _));
    }

    [Fact]
    public void CrcMatchesBitwiseReferenceAcrossAlignmentsAndRemainders()
    {
        var data = new byte[2048 + 8];
        new Random(177).NextBytes(data);
        foreach (var length in new[] { 0, 1, 2, 3, 4, 5, 6, 7, 8, 31, 63, 255, 2046, 2047, 2048 })
        {
            for (var offset = 0; offset < 8; offset++)
            {
                var slice = data.AsSpan(offset, length);
                uint crc = uint.MaxValue;
                foreach (var value in slice)
                {
                    crc ^= value;
                    for (var bit = 0; bit < 8; bit++)
                        crc = (crc & 1u) != 0u ? (crc >> 1) ^ 0xEDB88320u : crc >> 1;
                }
                Assert.Equal(~crc, AnimationCrc32.Of(slice));
            }
        }
    }

    [Fact]
    public void Sha256MatchesSystemCryptographyAcrossLengthsAndSplits()
    {
        var rng = new Random(907);
        var lengths = new[] { 0, 1, 3, 55, 56, 57, 63, 64, 65, 119, 120, 127, 128, 129, 1000 };
        foreach (var len in lengths)
        {
            var data = new byte[len];
            rng.NextBytes(data);
            var id = ContentIdentity.Hash(data);
            var actual = MemoryMarshal.AsBytes(new ReadOnlySpan<AssetId>(in id)).ToArray();
            Assert.Equal(SHA256.HashData(data), actual);

            var sacaLen = 128 + len;
            var saca = new byte[sacaLen];
            rng.NextBytes(saca);
            Array.Clear(saca, 40, 32);
            var digest = SacaFile.Digest(saca);
            var digestBytes = MemoryMarshal.AsBytes(new ReadOnlySpan<AssetId>(in digest)).ToArray();
            Assert.Equal(SHA256.HashData(saca), digestBytes);
        }
    }
}
