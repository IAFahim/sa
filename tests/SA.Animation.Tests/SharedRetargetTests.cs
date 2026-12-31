using System.Runtime.InteropServices;
using SA.Motion.Numerics;
using Xunit;

namespace SA.Animation.Tests;

public class SharedRetargetTests
{
    static readonly AssetId Family = new(1, 2, 3, 4);
    static readonly AssetId Target = new(5, 6, 7, 8);
    static Pose At(Float3 p, Quaternion q) => new() { Position = p, Rotation = q, Scale = Float3.One };
    static void Near(Float3 a, Float3 b, float tolerance = 1e-5f) => Assert.InRange((a - b).Length, 0, tolerance);
    static void Near(Quaternion a, Quaternion b) => Assert.InRange(RotationVector.Log(Quaternion.Multiply(a, Quaternion.InverseUnit(b))).Length, 0, 1e-5f);

    [Fact]
    public void CalibratedAPoseRigReturnsItsTPoseAndKeepsItsOwnLengths()
    {
        var parents = new[] { -1, 0, 1, 2 };
        var canonical = new[] { Pose.Identity, At(new Float3(0, 1, 0), Quaternion.Identity), At(new Float3(1, .5f, 0), Quaternion.Identity), At(new Float3(1, 0, 0), Quaternion.Identity) };
        var target = new[] { Pose.Identity, At(new Float3(0, 2, 0), RotationVector.Exp(new Float3(.2f, .1f, -.2f))), At(new Float3(-.5f, .7f, .3f), RotationVector.Exp(new Float3(-.3f, .4f, .2f))), At(new Float3(.8f, .1f, 0), RotationVector.Exp(new Float3(.1f, .1f, .3f))) };
        var map = new[] { 0, 1, 2, 3 };
        var rows = new RetargetRow[4];
        var scratch = new RigidPose[8];
        Assert.Equal(AnimationError.None, RetargetTable.Compile(Family, Target, parents, canonical, parents, target, map, 1, 1, 2f, scratch, rows, out var binding));
        var output = new Pose[4];
        Assert.Equal(AnimationError.None, RetargetTable.Apply(Family, binding, parents, canonical, rows, scratch.AsSpan(0, 4), scratch.AsSpan(4), output));
        for (var i = 0; i < 4; i++) { Near(target[i].Position, output[i].Position); Near(target[i].Rotation, output[i].Rotation); }
        var input = (Pose[])canonical.Clone();
        input[1].Position += new Float3(.2f, -.1f, .3f);
        input[2].Rotation = RotationVector.Exp(new Float3(.4f, -.7f, .3f));
        Assert.Equal(AnimationError.None, RetargetTable.Apply(Family, binding, parents, input, rows, scratch.AsSpan(0, 4), scratch.AsSpan(4), output));
        for (var i = 2; i < 4; i++) Assert.Equal(target[i].Position, output[i].Position);
        Near(target[1].Position + new Float3(.4f, -.2f, .6f), scratch[5].Position);
    }

    [Fact]
    public void NonHipTranslationMatchesThePreviousSecondPassBitForBit()
    {
        var canonicalParents = new[] { -1, 0, 1, 2, 2 };
        var targetParents = new[] { -1, 0, 1, 2, 3, 3 };
        var map = new[] { 0, 1, -1, 2, 3, 4 };
        var random = new Random(9142);
        Pose[] Poses(int count) => Enumerable.Range(0, count).Select(i => i == 0
            ? Pose.Identity : At(PoseFixtures.RandomVector(random, -.5f, .5f), PoseFixtures.RandomRotation(random))).ToArray();
        var reference = Poses(canonicalParents.Length);
        var target = Poses(targetParents.Length);
        var rows = new RetargetRow[target.Length];
        var compileScratch = new RigidPose[reference.Length + target.Length];
        Assert.Equal(AnimationError.None, RetargetTable.Compile(Family, Target, canonicalParents, reference,
            targetParents, target, map, 1, 1, 1.7f, compileScratch, rows, out var binding));

        var sourceModel = new RigidPose[reference.Length];
        var targetModel = new RigidPose[target.Length];
        var oldModel = new RigidPose[target.Length];
        var expected = new Pose[target.Length];
        var actual = new Pose[target.Length];
        for (var trial = 0; trial < 128; trial++)
        {
            var animated = Poses(reference.Length);
            animated[3].Position = reference[3].Position;
            Assert.Equal(AnimationError.None, RetargetTable.Apply(Family, binding, canonicalParents, animated, rows,
                sourceModel, oldModel, expected));
            for (var i = 1; i < rows.Length; i++)
            {
                var source = rows[i].Source;
                if (source <= 0 || source == binding.SourceHips || i == binding.TargetHips)
                    continue;
                var offset = animated[source].Position - reference[source].Position;
                if (!offset.IsFinite || offset.LengthSquared <= 1e-14f)
                    continue;
                var world = Quaternion.Rotate(Quaternion.Normalize(sourceModel[canonicalParents[source]].Rotation), offset) * binding.HeightRatio;
                var local = Quaternion.Rotate(Quaternion.InverseUnit(Quaternion.Normalize(oldModel[rows[i].Parent].Rotation)), world);
                expected[i].Position += local.IsFinite ? local : Float3.Zero;
            }

            Assert.Equal(AnimationError.None, RetargetTable.ApplyWithTranslations(Family, binding, canonicalParents,
                animated, reference, rows, sourceModel, targetModel, actual));
            Assert.True(MemoryMarshal.AsBytes(expected.AsSpan()).SequenceEqual(MemoryMarshal.AsBytes(actual.AsSpan())));
            Assert.True(MemoryMarshal.AsBytes(oldModel.AsSpan()).SequenceEqual(MemoryMarshal.AsBytes(targetModel.AsSpan())));
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void AnimatedAncestorTranslationDoesNotMoveHipsTwice(bool nested)
    {
        var parents = new[] { -1, 0, 1, 2 };
        var reference = new[] { Pose.Identity, At(new Float3(0, .2f, 0), Quaternion.Identity),
            At(new Float3(0, .8f, 0), Quaternion.Identity), At(new Float3(.5f, 0, 0), Quaternion.Identity) };
        var hips = nested ? 2 : 1;
        var other = nested ? 1 : 2;
        foreach (var ratio in new[] { .75f, 1f, 2f })
        {
            var calibration = reference.Select(p => At(p.Position * ratio, p.Rotation)).ToArray();
            var rows = new RetargetRow[4];
            Assert.Equal(AnimationError.None, RetargetTable.Compile(Family, Target, parents, reference, parents,
                calibration, [0, 1, 2, 3], hips, hips, ratio, new RigidPose[8], rows, out var binding));
            foreach (var otherMotion in new[] { -.1f, 0f, .1f })
            foreach (var hipMotion in new[] { -.06f, 0f, .06f })
            {
                var animated = (Pose[])reference.Clone();
                animated[other].Position.X += otherMotion;
                animated[hips].Position.X += hipMotion;
                var sourceModel = new RigidPose[4];
                var firstPass = new RigidPose[4];
                var output = new Pose[4];
                Assert.Equal(AnimationError.None, RetargetTable.ApplyWithTranslations(Family, binding, parents,
                    animated, reference, rows, sourceModel, firstPass, output));
                var actual = new RigidPose[4];
                Assert.Equal(AnimationError.None, RigidMath.Model(parents, output, actual));
                var expectedHip = binding.TargetHipReference + (sourceModel[hips].Position - binding.SourceHipReference) * ratio;
                Near(expectedHip, firstPass[hips].Position);
                Near(expectedHip, actual[hips].Position);
                Near(calibration[other].Position + new Float3(ratio * otherMotion, 0, 0), output[other].Position);
            }
        }
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    public void NestedHipsAndStaticHelpersKeepFirstPassModelAndOtherLocalBits(int ancestorMask)
    {
        int[] canonicalParents = [-1, 0, 1, 2, 3, 3];
        int[] targetParents = [-1, 0, 1, 2, 3, 4, 4];
        int[] map = [0, 1, -1, 2, 3, 4, 5];
        const int sourceHips = 3;
        const int targetHips = 4;
        var random = new Random(924836 + ancestorMask);
        Pose[] Poses(int count) => Enumerable.Range(0, count).Select(i => i == 0 ? Pose.Identity
            : At(PoseFixtures.RandomVector(random, -.5f, .5f), PoseFixtures.RandomRotation(random))).ToArray();
        for (var trial = 0; trial < 80; trial++)
        {
            var reference = Poses(canonicalParents.Length);
            var calibration = Poses(targetParents.Length);
            var animated = Poses(canonicalParents.Length);
            for (var i = 1; i < animated.Length; i++) animated[i].Position = reference[i].Position;
            if ((ancestorMask & 1) != 0) animated[1].Position += new Float3(.08f, -.03f, .05f);
            if ((ancestorMask & 2) != 0) animated[2].Position += new Float3(-.04f, .09f, .02f);
            animated[sourceHips].Position += new Float3(.03f, .06f, -.07f);
            animated[4].Position += new Float3(.12f, .02f, -.03f);
            animated[5].Position += new Float3(-.07f, .03f, .08f);

            var ratio = .6f + (float)random.NextDouble() * 1.7f;
            var rows = new RetargetRow[calibration.Length];
            Assert.Equal(AnimationError.None, RetargetTable.Compile(Family, Target, canonicalParents, reference,
                targetParents, calibration, map, sourceHips, targetHips, ratio,
                new RigidPose[reference.Length + calibration.Length], rows, out var binding));
            var sourceModel = new RigidPose[reference.Length];
            var oldModel = new RigidPose[calibration.Length];
            var targetModel = new RigidPose[calibration.Length];
            var expected = new Pose[calibration.Length];
            var actual = new Pose[calibration.Length];
            Assert.Equal(AnimationError.None, RetargetTable.Apply(Family, binding, canonicalParents, animated,
                rows, sourceModel, oldModel, expected));
            for (var i = 1; i < rows.Length; i++)
            {
                var source = rows[i].Source;
                if (source <= 0 || source == sourceHips || i == targetHips)
                    continue;
                var offset = animated[source].Position - reference[source].Position;
                if (offset.LengthSquared <= 1e-14f)
                    continue;
                var world = Quaternion.Rotate(Quaternion.Normalize(sourceModel[canonicalParents[source]].Rotation), offset) * ratio;
                expected[i].Position += Quaternion.Rotate(Quaternion.InverseUnit(Quaternion.Normalize(oldModel[rows[i].Parent].Rotation)), world);
            }
            Assert.Equal(AnimationError.None, RetargetTable.ApplyWithTranslations(Family, binding, canonicalParents,
                animated, reference, rows, sourceModel, targetModel, actual));
            Assert.True(MemoryMarshal.AsBytes(oldModel.AsSpan()).SequenceEqual(MemoryMarshal.AsBytes(targetModel.AsSpan())));
            for (var i = 0; i < rows.Length; i++)
            {
                if (i == targetHips && ancestorMask != 0)
                {
                    Assert.Equal(expected[i].Rotation, actual[i].Rotation);
                    Assert.Equal(expected[i].Scale, actual[i].Scale);
                    continue;
                }
                Assert.True(MemoryMarshal.AsBytes(expected.AsSpan(i, 1)).SequenceEqual(MemoryMarshal.AsBytes(actual.AsSpan(i, 1))));
            }
            var recomposed = new RigidPose[calibration.Length];
            Assert.Equal(AnimationError.None, RigidMath.Model(targetParents, actual, recomposed));
            var expectedHip = binding.TargetHipReference + (sourceModel[sourceHips].Position - binding.SourceHipReference) * ratio;
            Near(expectedHip, targetModel[targetHips].Position);
            Near(expectedHip, recomposed[targetHips].Position);
        }
    }

    [Theory]
    [InlineData(.75f)]
    [InlineData(1f)]
    [InlineData(2f)]
    public void OppositeAncestorTranslationsCancelWithoutRewritingHips(float ratio)
    {
        int[] parents = [-1, 0, 1, 2, 3];
        var reference = Enumerable.Repeat(Pose.Identity, parents.Length).ToArray();
        reference[1].Position.Y = .2f;
        reference[2].Position.Y = .3f;
        reference[3].Position.Y = .5f;
        reference[4].Position.Y = .2f;
        var calibration = reference.Select(p => At(p.Position * ratio, p.Rotation)).ToArray();
        var animated = (Pose[])reference.Clone();
        animated[1].Position.X = .125f;
        animated[2].Position.X = -.125f;
        animated[4].Position.Z = .06f;
        var rows = new RetargetRow[parents.Length];
        var sourceModel = new RigidPose[parents.Length];
        var targetModel = new RigidPose[parents.Length];
        var first = new Pose[parents.Length];
        var actual = new Pose[parents.Length];
        Assert.Equal(AnimationError.None, RetargetTable.Compile(Family, Target, parents, reference, parents,
            calibration, [0, 1, 2, 3, 4], 3, 3, ratio, new RigidPose[parents.Length * 2], rows, out var binding));
        Assert.Equal(AnimationError.None, RetargetTable.Apply(Family, binding, parents, animated, rows, sourceModel, targetModel, first));
        Assert.Equal(AnimationError.None, RetargetTable.ApplyWithTranslations(Family, binding, parents, animated,
            reference, rows, sourceModel, targetModel, actual));
        Assert.True(MemoryMarshal.AsBytes(first.AsSpan(3, 1)).SequenceEqual(MemoryMarshal.AsBytes(actual.AsSpan(3, 1))));
        var recomposed = new RigidPose[parents.Length];
        Assert.Equal(AnimationError.None, RigidMath.Model(parents, actual, recomposed));
        Near(targetModel[3].Position, recomposed[3].Position);
    }

    [Fact]
    public void GeneralAndCompiledRowsAgreeOnNonIdentityFramesAndMissingNodes()
    {
        var random = new Random(20261103);
        var cp = new[] { -1, 0, 1, 2, 3, 3, 5, 6, 3, 8, 9 };
        var tp = new[] { -1, 0, 1, 2, 3, 3, 5, 6, 3, 8, 9, 10 };
        var map = new[] { 0, 1, -1, 2, 4, 5, -1, 7, 8, -1, 9, 10 };
        for (var trial = 0; trial < 100; trial++)
        {
            Pose[] Poses(int count) => Enumerable.Range(0, count).Select(i => i == 0 ? Pose.Identity : At(PoseFixtures.RandomVector(random, -.5f, .5f), PoseFixtures.RandomRotation(random))).ToArray();
            var c0 = Poses(cp.Length);
            var t0 = Poses(tp.Length);
            var animated = Poses(cp.Length);
            var rows = new RetargetRow[tp.Length];
            var compileScratch = new RigidPose[cp.Length + tp.Length];
            Assert.Equal(AnimationError.None, RetargetTable.Compile(Family, Target, cp, c0, tp, t0, map, 1, 1, 1.7f, compileScratch, rows, out var binding));
            var cModel = new RigidPose[cp.Length];
            var tModel = new RigidPose[tp.Length];
            var result = new Pose[tp.Length];
            var reference = new Pose[tp.Length];
            Assert.Equal(AnimationError.None, RetargetTable.Apply(Family, binding, cp, animated, rows, cModel, tModel, result));
            Assert.Equal(AnimationError.None, RetargetTable.ApplyReference(Family, binding, cp, animated, rows, cModel, tModel, reference));
            for (var i = 0; i < tp.Length; i++)
            {
                Near(result[i].Rotation, reference[i].Rotation);
                Near(result[i].Position, reference[i].Position);
                if (i != 1) Assert.Equal(t0[i].Position, result[i].Position);
                if (map[i] >= 0) Near(Quaternion.Multiply(cModel[map[i]].Rotation, rows[i].Correction), tModel[i].Rotation);
            }
        }
    }

    [Theory]
    [InlineData(64, 63)]
    [InlineData(65, 64)]
    [InlineData(66, 65)]
    [InlineData(129, 128)]
    [InlineData(1024, 1023)]
    public void RetargetCompileSeparatesSourceBitsAndRejectsTheLastDuplicate(int sourceCount, int boundary)
    {
        int[] sourceParents = new int[sourceCount];
        sourceParents[0] = -1;
        int[] targetParents = [-1, 0, 0, 0, 0, 0];
        var source = Enumerable.Repeat(Pose.Identity, sourceCount).ToArray();
        var target = Enumerable.Repeat(Pose.Identity, targetParents.Length).ToArray();
        int[] map = [0, boundary, -1, boundary > 64 ? boundary - 64 : 1, -1, 33];
        var rows = new RetargetRow[map.Length];
        var models = new RigidPose[source.Length + target.Length];

        AnimationError Compile(out RetargetBinding binding) => RetargetTable.Compile(Family, Target, sourceParents, source,
            targetParents, target, map, -1, -1, 1, models, rows, out binding);

        Assert.Equal(AnimationError.None, Compile(out var valid));
        Assert.Equal(Family, valid.Family);
        Assert.Equal(map, rows.Select(row => row.Source));
        Assert.Equal(RetargetRowMode.Static, rows[4].Mode);

        var previous = (RetargetRow[])rows.Clone();
        map[^1] = boundary;
        Assert.Equal(AnimationError.InvalidTable, Compile(out var invalid));
        Assert.Equal(default, invalid.Family);
        Assert.Equal(previous, rows);
    }

    [Fact]
    public void CyclesDuplicateMappingWrongFamilyAndAliasingAreRejected()
    {
        var parents = new[] { -1, 0, 1 };
        var poses = new[] { Pose.Identity, At(new Float3(0, 1, 0), Quaternion.Identity), At(new Float3(0, 1, 0), Quaternion.Identity) };
        var rows = new RetargetRow[3];
        var scratch = new RigidPose[6];
        Assert.Equal(AnimationError.InvalidTable, RetargetTable.Compile(Family, Target, parents, poses, parents, poses, new[] { 0, 1, 1 }, 1, 1, 1, scratch, rows, out _));
        Assert.Equal(AnimationError.InvalidTable, RetargetTable.Compile(Family, Target, new[] { -1, 2, 1 }, poses, parents, poses, new[] { 0, 1, 2 }, 1, 1, 1, scratch, rows, out _));
        Assert.Equal(AnimationError.None, RetargetTable.Compile(Family, Target, parents, poses, parents, poses, new[] { 0, 1, 2 }, 1, 1, 1, scratch, rows, out var binding));
        var output = new Pose[3];
        Assert.Equal(AnimationError.FamilyMismatch, RetargetTable.Apply(Target, binding, parents, poses, rows, scratch.AsSpan(0, 3), scratch.AsSpan(3), output));
        Assert.Equal(AnimationError.AliasedBuffers, RetargetTable.Apply(Family, binding, parents, poses, rows, scratch.AsSpan(0, 3), scratch.AsSpan(0, 3), output));
        Assert.Equal(AnimationError.AliasedBuffers, RetargetTable.Apply(Family, binding, parents, poses, rows, scratch.AsSpan(0, 3), scratch.AsSpan(3), poses));
        Assert.All(output, x => Assert.Equal(default, x));
    }

    [Fact]
    public void CanonicalDraftIsTopologicalSymmetricAndOneMetreAtHips()
    {
        var parents = new int[56];
        var local = new Pose[56];
        var model = new RigidPose[56];
        Assert.Equal(AnimationError.None, CanonicalHumanoid.WriteReference(parents, local));
        Assert.Equal(AnimationError.None, RigidMath.Model(parents, local, model));
        Assert.Equal(-1, parents[0]);
        Assert.Equal(new Float3(0, 1, 0), model[1].Position);
        for (var i = 1; i < 56; i++) Assert.InRange(parents[i], 0, i - 1);
        Near(new Float3(-.095f, .035f, .16f), model[51].Position);
        Near(new Float3(.095f, .035f, .16f), model[55].Position);
        for (var i = 0; i < 15; i++)
        {
            var l = model[14 + i].Position;
            var r = model[33 + i].Position;
            Near(new Float3(-l.X, l.Y, l.Z), r);
        }
    }

    [Theory]
    [InlineData(2d)]
    [InlineData(3d)]
    [InlineData(20d)]
    [InlineData(60d)]
    [InlineData(3600d)]
    public void AFiniteNegativeSubnormalSeekKeepsThePreviousLoopCycle(double duration)
    {
        const int samples = 61;
        Assert.Equal(AnimationError.None, SampleLocator.Locate(duration, samples, -double.Epsilon, true, out var negative));
        Assert.Equal(-1L, negative.Cycle);
        Assert.Equal(samples - 1, negative.First);
        Assert.Equal(samples - 1, negative.Second);
        Assert.Equal(0f, negative.Alpha);
        Assert.Equal(SampleLocator.SegmentCount(samples) - 1, negative.Segment);
    }

    [Fact]
    public void LoopSeamRetainsSignedZeroAndOrdinaryBoundarySemantics()
    {
        const double duration = 20;
        const int samples = 61;
        var negativeZero = BitConverter.Int64BitsToDouble(long.MinValue);
        foreach (var time in new[] { negativeZero, 0d, double.Epsilon })
        {
            Assert.Equal(AnimationError.None, SampleLocator.Locate(duration, samples, time, true, out var start));
            Assert.Equal(0L, start.Cycle);
            Assert.Equal(0, start.First);
            Assert.Equal(0, start.Segment);
        }
        Assert.Equal(AnimationError.None, SampleLocator.Locate(duration, samples, -double.Epsilon, false, out var clamped));
        Assert.Equal(0L, clamped.Cycle);
        Assert.Equal(0, clamped.First);
        Assert.Equal(AnimationError.None, SampleLocator.Locate(duration, samples, -duration, true, out var previous));
        Assert.Equal(-1L, previous.Cycle);
        Assert.Equal(0, previous.First);
        Assert.Equal(AnimationError.None, SampleLocator.Locate(duration, samples, -duration * .25, true, out var ordinary));
        Assert.Equal(-1L, ordinary.Cycle);
        Assert.Equal(45, ordinary.First);
        Assert.Equal(AnimationError.None, SampleLocator.Locate(duration, samples, duration, true, out var next));
        Assert.Equal(1L, next.Cycle);
        Assert.Equal(0, next.First);
    }

    [Fact]
    public void SegmentWindowsIncludeBothEndpointsAndNegativeLoops()
    {
        foreach (var count in new[] { 1, 2, 16, 17, 18, 32, 33, 34, 1001 })
        {
            var duration = count == 1 ? 0 : 1d;
            for (var sample = 0; sample < count; sample++)
            {
                Assert.Equal(AnimationError.None, SampleLocator.Locate(duration, count, count == 1 ? 0 : sample / (double)(count - 1), false, out var window));
                Assert.InRange(window.First, window.Segment * 16, Math.Min(window.Segment * 16 + 16, count - 1));
                Assert.InRange(window.Second, window.Segment * 16, Math.Min(window.Segment * 16 + 16, count - 1));
            }
        }
        Assert.Equal(AnimationError.None, SampleLocator.Locate(1, 61, -.25, true, out var negative));
        Assert.Equal(-1, negative.Cycle);
        Assert.Equal(45, negative.First);
        Assert.Equal(AnimationError.TimeOutOfRange, SampleLocator.Locate(1, 61, 1e20, true, out _));
        Assert.Equal(AnimationError.InvalidFrame, SampleLocator.Locate(double.NaN, 61, 0, true, out _));
    }

    [Fact]
    public void TurningRootComposesCyclesAndCancelsLargeCommonPrefixes()
    {
        var root = new[] { RigidPose.Identity, new RigidPose(new Float3(1, 0, 1), RotationVector.Exp(new Float3(0, Scalar.Pi / 2, 0))) };
        Assert.Equal(AnimationError.None, RootMotion.Delta(root, 1, 0, 2, true, 1, out var two));
        Near(new Float3(2, 0, 0), two.Position);
        Assert.Equal(AnimationError.None, RootMotion.Delta(root, 1, 0, 4, true, 1, out var four));
        Near(Float3.Zero, four.Position);
        Near(Quaternion.Identity, four.Rotation);
        Assert.Equal(AnimationError.None, RootMotion.Delta(root, 1, -.25, 2.3, true, 2, out var forward));
        Assert.Equal(AnimationError.None, RootMotion.Delta(root, 1, 2.3, -.25, true, 2, out var backward));
        Assert.True(RigidMath.TryCompose(forward, backward, out var cancelled));
        Near(Float3.Zero, cancelled.Position);
        Near(Quaternion.Identity, cancelled.Rotation);
        Assert.Equal(AnimationError.None, RootMotion.Delta(root, 1, 1000000.25, 1000000.5, true, 1, out var large));
        Assert.Equal(AnimationError.None, RootMotion.Delta(root, 1, .25, .5, true, 1, out var small));
        Near(small.Position, large.Position);
        Near(small.Rotation, large.Rotation);
        Assert.True(RigidMath.TryCompose(root[1], root[1], out var alias));
        Assert.True(RigidMath.TryCompose(alias, RigidPose.Identity, out alias));
        Near(two.Position, alias.Position);
    }
}
