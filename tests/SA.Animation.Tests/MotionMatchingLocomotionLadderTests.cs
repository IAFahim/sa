using System;
using System.Globalization;
using System.IO;
using SA.Animation;
using SA.Motion.Numerics;
using Xunit;

namespace SA.Animation.Tests
{
    public sealed class MotionMatchingLocomotionLadderTests
    {
        const int Idle = 0;
        const int Walk = 42;
        const int Jog = 13;
        const int Sprint = 36;

        static Float2 ReadFloat2(string cell)
        {
            var parts = cell.Split(',');
            return new Float2(float.Parse(parts[0], CultureInfo.InvariantCulture), float.Parse(parts[1], CultureInfo.InvariantCulture));
        }

        static Float3 ReadFloat3(string cell)
        {
            var parts = cell.Split(',');
            return new Float3(float.Parse(parts[0], CultureInfo.InvariantCulture), float.Parse(parts[1], CultureInfo.InvariantCulture), float.Parse(parts[2], CultureInfo.InvariantCulture));
        }

        static (MotionFeature32[] rawFrames, MotionFrameMeta[] meta) ReadMannequinDatabase()
        {
            var lines = File.ReadAllLines(Path.Combine(AppContext.BaseDirectory, "Fixtures", "humanoid-clips-locomotion-features.csv"));
            var rawFrames = new MotionFeature32[lines.Length - 1];
            var meta = new MotionFrameMeta[lines.Length - 1];
            for (var row = 1; row < lines.Length; row++)
            {
                var cells = lines[row].Split(';');
                meta[row - 1] = new MotionFrameMeta
                {
                    ClipIndex = int.Parse(cells[0], CultureInfo.InvariantCulture),
                    ClipTimeSeconds = float.Parse(cells[1], CultureInfo.InvariantCulture),
                    NormalizedPhase = float.Parse(cells[2], CultureInfo.InvariantCulture),
                    Flags = (MotionFrameFlags)int.Parse(cells[3], CultureInfo.InvariantCulture)
                };
                rawFrames[row - 1] = new MotionFeature32
                {
                    TrajPosNear = ReadFloat2(cells[4]),
                    TrajPosMid = ReadFloat2(cells[5]),
                    TrajPosFar = ReadFloat2(cells[6]),
                    TrajDirNear = ReadFloat2(cells[7]),
                    TrajDirMid = ReadFloat2(cells[8]),
                    TrajDirFar = ReadFloat2(cells[9]),
                    PlanarVelocity = ReadFloat2(cells[10]),
                    LeftFootPos = ReadFloat3(cells[11]),
                    LeftFootVel = ReadFloat3(cells[12]),
                    RightFootPos = ReadFloat3(cells[13]),
                    RightFootVel = ReadFloat3(cells[14]),
                    HipVelocity = ReadFloat3(cells[15]),
                    ChestDirection = ReadFloat3(cells[16])
                };
            }
            return (rawFrames, meta);
        }

        static MotionFeature32 PlayingPoseAskingForGait(in MotionFeature32 playingFrame, in MotionFeature32 askedGaitFrame)
        {
            var query = playingFrame;
            query.TrajPosNear = askedGaitFrame.TrajPosNear;
            query.TrajPosMid = askedGaitFrame.TrajPosMid;
            query.TrajPosFar = askedGaitFrame.TrajPosFar;
            query.TrajDirNear = askedGaitFrame.TrajDirNear;
            query.TrajDirMid = askedGaitFrame.TrajDirMid;
            query.TrajDirFar = askedGaitFrame.TrajDirFar;
            query.PlanarVelocity = askedGaitFrame.PlanarVelocity;
            var hip = playingFrame.HipVelocity;
            if (hip.X * hip.X + hip.Z * hip.Z < 1e-5f)
                query.HipVelocity = new Float3(askedGaitFrame.PlanarVelocity.X, hip.Y, askedGaitFrame.PlanarVelocity.Y);
            return query;
        }

        static int FirstFrameOf(MotionFrameMeta[] meta, int clip)
        {
            for (var i = 0; i < meta.Length; i++)
                if (meta[i].ClipIndex == clip)
                    return i;
            return -1;
        }

        static MotionDatabaseWeights TrajectoryLedWeights()
        {
            var weights = MotionDatabaseWeights.Default;
            weights.TrajectoryPosition = 3f;
            weights.FootPosition = 0.5f;
            weights.FootVelocity = 0.5f;
            return weights;
        }

        static void AssertEveryPlayingFramePicks(int playingClip, int askedClip, int expectedClip, in MotionDatabaseWeights weights)
        {
            var (rawFrames, meta) = ReadMannequinDatabase();
            MotionDatabaseCore.ComputeStats(rawFrames, meta, out var mean, out var invStd);
            var standardized = new MotionFeature32[rawFrames.Length];
            MotionDatabaseCore.StandardizeAll(rawFrames, mean, invStd, standardized);
            var nodes = new MotionBvhNode[MotionDatabaseCore.MaxBvhNodes(rawFrames.Length)];
            var used = MotionDatabaseCore.BuildBvh(standardized, meta, nodes);
            var bvh = new ReadOnlySpan<MotionBvhNode>(nodes, 0, used);
            var askedGaitFrame = rawFrames[FirstFrameOf(meta, askedClip)];
            var checkedFrames = 0;
            for (var i = 0; i < rawFrames.Length; i++)
            {
                if (meta[i].ClipIndex != playingClip)
                    continue;
                var query = PlayingPoseAskingForGait(rawFrames[i], askedGaitFrame);
                var linear = MotionDatabaseCore.SearchLinear(query, standardized, meta, mean, invStd, weights, 0u, 0u, playingClip, meta[i].ClipTimeSeconds);
                var tree = MotionDatabaseCore.SearchBvh(query, standardized, meta, bvh, mean, invStd, weights, 0u, 0u, playingClip, meta[i].ClipTimeSeconds, i);
                Assert.True(linear.ClipIndex == expectedClip, $"playing clip {playingClip} at {meta[i].ClipTimeSeconds:F2} s asked for clip {askedClip}: linear search picked clip {linear.ClipIndex}, expected {expectedClip}");
                Assert.Equal(linear.ClipIndex, tree.ClipIndex);
                checkedFrames++;
            }
            Assert.True(checkedFrames > 0);
        }

        [Theory]
        [InlineData(Idle, Walk)]
        [InlineData(Walk, Jog)]
        [InlineData(Jog, Sprint)]
        [InlineData(Sprint, Jog)]
        [InlineData(Jog, Walk)]
        [InlineData(Walk, Idle)]
        public void EveryFrameOfOneGaitSwitchesToTheNextGaitItsTrajectoryAsksFor(int playingClip, int askedClip) =>
            AssertEveryPlayingFramePicks(playingClip, askedClip, askedClip, TrajectoryLedWeights());

        [Theory]
        [InlineData(Idle)]
        [InlineData(Walk)]
        [InlineData(Jog)]
        [InlineData(Sprint)]
        public void EveryFrameOfAGaitStaysOnItWhenItsOwnTrajectoryIsAsked(int playingClip) =>
            AssertEveryPlayingFramePicks(playingClip, playingClip, playingClip, TrajectoryLedWeights());

        [Fact]
        public void IdleSwitchesToWalkWithTheDefaultWeights() =>
            AssertEveryPlayingFramePicks(Idle, Walk, Walk, MotionDatabaseWeights.Default);

        [Fact]
        public void TheFeetSidewaysAxisIsScaledLikeTheOtherFootAxes()
        {
            var (rawFrames, meta) = ReadMannequinDatabase();
            MotionDatabaseCore.ComputeStats(rawFrames, meta, out _, out var invStd);
            Assert.Equal(invStd.LeftFootPos.Y, invStd.LeftFootPos.X);
            Assert.Equal(invStd.LeftFootPos.Z, invStd.RightFootPos.X);
            Assert.InRange(invStd.LeftFootPos.X, 1f, 8f);
        }
    }
}
