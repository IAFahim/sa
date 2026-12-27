using SA.Motion.Inertialization;
using SA.Motion.Numerics;
using Xunit;

namespace SA.Animation.Tests;

public class GroundedRecoveryAnchorTests
{
    static readonly Float3 Forward = new(0f, 0f, 1f);
    static readonly Float3 Right = new(1f, 0f, 0f);

    [Fact]
    public void RotatesTheClipOffsetBeforePlacingTheRootOnSupport()
    {
        var clipPelvis = new Float3(2f, 0.75f, 3f);
        var settled = new Float3(10f, 4.75f, 20f);
        Assert.True(GroundedRecoveryAnchor.TryFit(new Float3(8f, 4f, 22f), settled, new Float3(4f, 3f, 0f),
            clipPelvis, new Float3(0f, -2f, 6f), 4f, 2f, 0f, out var root));
        Near(new Float3(7f, 4f, 22f), root.Position);
        Near(Right, Quaternion.Rotate(root.Rotation, Forward));
        Assert.True(RigidMath.TryCompose(root, new RigidPose(clipPelvis, Quaternion.Identity), out var pelvis));
        Near(settled, pelvis.Position);
    }

    [Fact]
    public void LimitsActualThreeDimensionalRootMotionAndPelvisHeightIndependently()
    {
        var settled = new Float3(3f, 4.75f, 0f);
        var hip = new Float3(0f, 1f, 0f);
        Assert.True(GroundedRecoveryAnchor.TryFit(default, settled, Forward, hip, Forward, 4f, 5f, 0.25f, out var root));
        Assert.Equal(4f, root.Position.Y);
        Reject(default, settled, Forward, hip, Forward, 4f, MathF.BitDecrement(5f), 0.25f);
        Reject(default, settled, Forward, hip, Forward, 4f, 5f, MathF.BitDecrement(0.25f));
    }

    [Fact]
    public void RejectsUnusableDirectionsAndNonFiniteOrNegativeBoundsWithoutAResult()
    {
        foreach (var dir in new[] { default, new Float3(0f, 9f, 0f), new Float3(1e-9f, 0f, 0f),
            new Float3(0f, 1e30f, 1f), new Float3(float.NaN, 0f, 1f), new Float3(1f, float.PositiveInfinity, 1f) })
        {
            Reject(default, default, dir, default, Forward);
            Reject(default, default, Forward, default, dir);
        }
        foreach (var value in new[] { float.NaN, float.PositiveInfinity, float.NegativeInfinity })
        {
            var bad = new Float3(0f, value, 0f);
            Reject(bad, default, Forward, default, Forward);
            Reject(default, bad, Forward, default, Forward);
            Reject(default, default, Forward, bad, Forward);
            Reject(default, default, Forward, default, Forward, value);
            Reject(default, default, Forward, default, Forward, 0f, value);
            Reject(default, default, Forward, default, Forward, 0f, 1f, value);
        }
        Reject(default, default, Forward, default, Forward, 0f, -1f);
        Reject(default, default, Forward, default, Forward, 0f, 1f, -1f);
    }

    [Fact]
    public void HandlesOppositeHugeHeadingsButRejectsOverflowAndLostContact()
    {
        var huge = new Float3(float.MaxValue, 0f, float.MaxValue);
        Assert.True(GroundedRecoveryAnchor.TryFit(default, default, huge * -1f, default, huge, 0f, 0f, 0f, out var halfTurn));
        Near(Forward * -1f, Quaternion.Rotate(halfTurn.Rotation, Forward));
        Reject(default, new Float3(0f, float.MaxValue, 0f), Forward, new Float3(0f, float.MaxValue, 0f), Forward,
            float.MaxValue, float.MaxValue, float.MaxValue);
        Reject(default, Right * float.MaxValue, Forward, Right * -float.MaxValue, Forward, 0f, float.MaxValue);
        Reject(default, Right, Forward, Right * 1e20f, Forward, 0f, float.MaxValue);
    }

    [Fact]
    public void RecoversSyntheticAnchorsFromAnIndependentPlanarTransform()
    {
        for (var i = 0; i < 512; i++)
        {
            double facing = i * 0.19, yaw = i * -0.413;
            var clipHeading = new Float3((float)Math.Sin(facing), 0.4f, (float)Math.Cos(facing));
            var heading = new Float3((float)Math.Sin(facing + yaw), -0.7f, (float)Math.Cos(facing + yaw));
            var hip = new Float3((i % 13 - 6) / 4f, 0.75f, (i % 17 - 8) / 4f);
            var anchor = new Float3(i % 19 - 9, i % 7 - 3, i % 23 - 11);
            var settled = anchor + new Float3((float)(Math.Cos(yaw) * hip.X + Math.Sin(yaw) * hip.Z), hip.Y,
                (float)(-Math.Sin(yaw) * hip.X + Math.Cos(yaw) * hip.Z));
            Assert.True(GroundedRecoveryAnchor.TryFit(anchor, settled, heading, hip, clipHeading, anchor.Y, 1e-4f, 0f, out var root));
            Near(anchor, root.Position);
            var direction = Quaternion.Rotate(root.Rotation, new Float3(clipHeading.X, 0f, clipHeading.Z));
            Near(new Float3(heading.X, 0f, heading.Z), direction);
            Assert.True(RigidMath.TryCompose(root, new RigidPose(hip, Quaternion.Identity), out var fitted));
            Near(settled, fitted.Position);
        }
    }

    [Fact]
    public void RebasedVisualBonesKeepTheirWorldPoseThenDecayOntoTheClip()
    {
        var capturedHip = new RigidPose(new Float3(1f, 0.5f, 2f), Quaternion.AxisAngle(Right, 0.8f));
        var capturedChild = new RigidPose(new Float3(0.4f, 0f, -0.3f), Quaternion.AxisAngle(Forward, -0.7f));
        var clipHip = new RigidPose(new Float3(2f, 0.5f, 1f), Quaternion.Identity);
        var clipChild = new RigidPose(new Float3(0f, 0.8f, 0.2f), Quaternion.AxisAngle(Right, -0.3f));
        Assert.True(GroundedRecoveryAnchor.TryFit(default, capturedHip.Position, Right, clipHip.Position, Forward,
            0f, 5f, 0f, out var root));
        Assert.True(RigidMath.TryInverse(root, out var inverse));
        var localHip = Compose(inverse, capturedHip);
        Assert.True(PoseDecay.TryCreate(localHip.ToPose(), default, clipHip.ToPose(), default, out var hipDecay));
        Assert.True(PoseDecay.TryCreate(capturedChild.ToPose(), default, clipChild.ToPose(), default, out var childDecay));
        foreach (var elapsed in new[] { 0f, 0.25f })
        {
            Assert.True(hipDecay.TryApply(clipHip.ToPose(), elapsed, 0.25f, out var hip));
            Assert.True(childDecay.TryApply(clipChild.ToPose(), elapsed, 0.25f, out var child));
            var worldHip = Compose(root, new RigidPose(hip.Position, hip.Rotation));
            var worldChild = Compose(worldHip, new RigidPose(child.Position, child.Rotation));
            var wantHip = elapsed == 0f ? capturedHip : Compose(root, clipHip);
            var wantChild = Compose(wantHip, elapsed == 0f ? capturedChild : clipChild);
            Near(wantHip.Position, worldHip.Position);
            Near(wantChild.Position, worldChild.Position);
            Assert.InRange(Math.Abs(Quaternion.Dot(wantHip.Rotation, worldHip.Rotation)), 0.99999f, 1.00001f);
            Assert.InRange(Math.Abs(Quaternion.Dot(wantChild.Rotation, worldChild.Rotation)), 0.99999f, 1.00001f);
        }
    }

    static RigidPose Compose(RigidPose a, RigidPose b)
    {
        Assert.True(RigidMath.TryCompose(a, b, out var result));
        return result;
    }

    [Fact]
    public void WarmRepeatedFitsAllocateNoManagedBytes()
    {
        bool Fit() => GroundedRecoveryAnchor.TryFit(default, new Float3(1f, 0.5f, 2f), Right,
            new Float3(2f, 0.5f, 1f), Forward, 0f, 5f, 0f, out _);
        Assert.True(Fit());
        var before = GC.GetAllocatedBytesForCurrentThread();
        var successes = 0;
        for (var i = 0; i < 4096; i++)
            if (Fit()) successes++;
        var allocated = GC.GetAllocatedBytesForCurrentThread() - before;
        Assert.Equal(4096, successes);
        Assert.Equal(0L, allocated);
    }

    static void Reject(Float3 current, Float3 pelvis, Float3 heading, Float3 hip, Float3 clipHeading,
        float support = 0f, float move = 1f, float height = 0f)
    {
        Assert.False(GroundedRecoveryAnchor.TryFit(current, pelvis, heading, hip, clipHeading, support, move, height, out var root));
        Assert.Equal(RigidPose.Identity, root);
    }

    static void Near(Float3 expected, Float3 actual) => Assert.InRange((expected - actual).Length, 0f, 5e-5f);
}
