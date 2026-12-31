using System.Security.Cryptography;
using SA.Animation.Content;
using SA.Motion.Numerics;
using Xunit;
using Xunit.Abstractions;

namespace SA.Animation.Tests;

public class RootCurveEncodingTests
{
    readonly ITestOutputHelper output;

    public RootCurveEncodingTests(ITestOutputHelper output) => this.output = output;

    [Theory]
    [InlineData(RootPolicy.Planar, 0)]
    [InlineData(RootPolicy.FullRigid, 0)]
    [InlineData(RootPolicy.None, 1)]
    [InlineData(RootPolicy.Planar, 1)]
    public void ValidRootCurvePreservesIdentityAndNearBounds(RootPolicy policy, int frame)
    {
        var motion = SharedCodecTests.Motion(2);
        var reference = SharedCodecTests.Reference();
        if (policy == RootPolicy.None) motion.Root[1] = RigidPose.Identity;
        var position = motion.Root[frame].Position;
        var near = policy == RootPolicy.Planar && frame != 0 ? new Quaternion(.5e-6f, 0, 0, .999999f) : new Quaternion(0, .0005f, 0, .9999999f);
        AssetId identity = default;
        byte[]? identityBytes = null;
        var rotations = new[] { Quaternion.Identity, -Quaternion.Identity, near };
        for (var i = 0; i < rotations.Length; i++)
        {
            var rotation = rotations[i];
            motion.Root[frame] = new RigidPose(position, rotation);
            var canonical = Quaternion.Canonical(rotation);
            Assert.True(RigidMath.UnitRotation(rotation));
            if (frame == 0 || policy == RootPolicy.None) Assert.True(canonical.W >= .999999f);
            if (policy == RootPolicy.Planar) Assert.True(MathF.Abs(canonical.X) <= 1e-6f && MathF.Abs(canonical.Z) <= 1e-6f);
            Assert.Equal(AnimationError.None, ContentIdentity.Motion(SharedCodecTests.Family, motion.Samples, 4, 2, 1, false, policy,
                motion.Root, [], [], out var id));
            Assert.False(id.IsEmpty);
            Assert.Equal(AnimationError.None, SharedClipEncoder.Encode(SharedCodecTests.Family, SharedCodecTests.Parents, reference, motion.Samples, 2, 1,
                false, policy, motion.Root, [], [], [], false, CompressionLimits.Default, out var bytes, out _));
            Assert.Equal(AnimationError.None, SharedClipReader.Load(bytes, SharedCodecTests.Family, reference, out var clip));
            Assert.Equal(canonical, clip!.Root[frame].Rotation);
            if (i == 0) { identity = id; identityBytes = bytes; }
            else if (i == 1) { Assert.Equal(identity, id); Assert.Equal(identityBytes!, bytes); }
            else { Assert.NotEqual(identity, id); Assert.NotEqual(identityBytes!, bytes); }
            output.WriteLine($"VALID {policy}/{frame}/{i} id={id.A:x16}{id.B:x16}{id.C:x16}{id.D:x16} bytes={bytes.Length} sha256={Convert.ToHexString(SHA256.HashData(bytes))}");
        }
    }

    [Theory]
    [InlineData(RootPolicy.Planar, 0)]
    [InlineData(RootPolicy.FullRigid, 0)]
    [InlineData(RootPolicy.None, 1)]
    [InlineData(RootPolicy.Planar, 1)]
    public void RootCurveMustRemainValidAfterEncoding(RootPolicy policy, int frame)
    {
        var motion = SharedCodecTests.Motion(2);
        var reference = SharedCodecTests.Reference();
        if (policy == RootPolicy.None) motion.Root[1] = RigidPose.Identity;
        var planarBound = policy == RootPolicy.Planar && frame != 0;
        var rotation = planarBound ? new Quaternion(1e-6f, 0, 0, .999999f) : new Quaternion(0, .0015f, 0, .999999f);
        Assert.True(RigidMath.UnitRotation(rotation));
        var canonical = Quaternion.Canonical(rotation);
        Assert.True(RigidMath.UnitRotation(canonical));
        if (planarBound)
        {
            Assert.True(MathF.Abs(rotation.X) <= 1e-6f && MathF.Abs(rotation.Z) <= 1e-6f);
            Assert.True(MathF.Abs(canonical.X) > 1e-6f);
        }
        else
        {
            Assert.True(MathF.Abs(rotation.W) >= .999999f);
            Assert.True(canonical.W < .999999f);
        }
        motion.Root[frame] = new RigidPose(motion.Root[frame].Position, rotation);
        var identityStatus = ContentIdentity.Motion(SharedCodecTests.Family, motion.Samples, 4, 2, 1, false, policy,
            motion.Root, [], [], out var id);
        var encodeStatus = SharedClipEncoder.Encode(SharedCodecTests.Family, SharedCodecTests.Parents, reference, motion.Samples, 2, 1,
            false, policy, motion.Root, [], [], [], false, CompressionLimits.Default, out var bytes, out _);
        AnimationError? readStatus = encodeStatus == AnimationError.None ? SharedClipReader.Load(bytes, SharedCodecTests.Family, reference, out _) : null;
        Assert.True(identityStatus == AnimationError.InvalidFrame && id.IsEmpty && encodeStatus == AnimationError.InvalidFrame && bytes.Length == 0,
            $"policy={policy}, frame={frame}; raw X={rotation.X:R}, canonical X={canonical.X:R}; raw W={rotation.W:R}, canonical W={canonical.W:R}; ContentIdentity={identityStatus}, empty id={id.IsEmpty}; Encode={encodeStatus}, bytes={bytes.Length}; Read={readStatus}");
    }
}
