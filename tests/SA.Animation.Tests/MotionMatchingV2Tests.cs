using System;
using System.Diagnostics;
using System.Runtime.InteropServices;
using SA.Animation;
using SA.Motion.Numerics;
using Xunit;
using Xunit.Abstractions;

namespace SA.Animation.Tests
{
    public sealed class MotionMatchingV2Tests
    {
        readonly ITestOutputHelper output;

        public MotionMatchingV2Tests(ITestOutputHelper output)
        {
            this.output = output;
        }

        [Fact]
        public void MotionFeature32LayoutAndMirrorInvolutionHold()
        {
            Assert.Equal(128, Marshal.SizeOf<MotionFeature32>());
            Assert.Equal(0, Marshal.OffsetOf<MotionFeature32>(nameof(MotionFeature32.TrajPosNear)).ToInt32());
            Assert.Equal(14 * sizeof(float), Marshal.OffsetOf<MotionFeature32>(nameof(MotionFeature32.LeftFootPos)).ToInt32());
            Assert.Equal(20 * sizeof(float), Marshal.OffsetOf<MotionFeature32>(nameof(MotionFeature32.RightFootPos)).ToInt32());
            Assert.Equal(29 * sizeof(float), Marshal.OffsetOf<MotionFeature32>(nameof(MotionFeature32.ChestDirection)).ToInt32());

            var sample = new MotionFeature32
            {
                TrajPosNear = new Float2(0.35f, 0.8f),
                TrajPosMid = new Float2(-0.5f, 1.4f),
                TrajPosFar = new Float2(0.9f, 2.2f),
                TrajDirNear = new Float2(0.2f, 0.98f),
                TrajDirMid = new Float2(-0.4f, 0.916f),
                TrajDirFar = new Float2(0.6f, 0.8f),
                PlanarVelocity = new Float2(1.2f, 3.4f),
                LeftFootPos = new Float3(-0.14f, 0.02f, 0.41f),
                LeftFootVel = new Float3(0.11f, 0.35f, 1.8f),
                RightFootPos = new Float3(0.19f, 0.12f, -0.27f),
                RightFootVel = new Float3(-0.08f, -0.22f, 0.6f),
                HipVelocity = new Float3(0.3f, 0.05f, 3.1f),
                ChestDirection = new Float3(-0.25f, 0.1f, 0.96f)
            };

            var mirrored = MotionFeature32.Mirror(sample);
            Assert.Equal(-0.35f, mirrored.TrajPosNear.X, 6);
            Assert.Equal(0.8f, mirrored.TrajPosNear.Y, 6);
            Assert.Equal(-0.19f, mirrored.LeftFootPos.X, 6);
            Assert.Equal(0.12f, mirrored.LeftFootPos.Y, 6);
            Assert.Equal(-0.27f, mirrored.LeftFootPos.Z, 6);
            Assert.Equal(0.14f, mirrored.RightFootPos.X, 6);
            Assert.Equal(0.02f, mirrored.RightFootPos.Y, 6);
            Assert.Equal(0.41f, mirrored.RightFootPos.Z, 6);
            Assert.Equal(0.08f, mirrored.LeftFootVel.X, 6);
            Assert.Equal(-0.22f, mirrored.LeftFootVel.Y, 6);
            Assert.Equal(0.6f, mirrored.LeftFootVel.Z, 6);
            Assert.Equal(-0.11f, mirrored.RightFootVel.X, 6);
            Assert.Equal(0.35f, mirrored.RightFootVel.Y, 6);
            Assert.Equal(1.8f, mirrored.RightFootVel.Z, 6);
            Assert.Equal(0.25f, mirrored.ChestDirection.X, 6);

            var roundTrip = MotionFeature32.Mirror(mirrored);
            Assert.Equal(sample.TrajPosNear.X, roundTrip.TrajPosNear.X, 6);
            Assert.Equal(sample.LeftFootPos.X, roundTrip.LeftFootPos.X, 6);
            Assert.Equal(sample.RightFootVel.X, roundTrip.RightFootVel.X, 6);
            Assert.Equal(sample.HipVelocity.X, roundTrip.HipVelocity.X, 6);
        }

        [Fact]
        public void ComputeStatsExcludesInvalidFramesAndScalesEachWeightGroupByItsMeanChannelSpread()
        {
            var raw = new MotionFeature32[4];
            var meta = new MotionFrameMeta[4];

            raw[0] = new MotionFeature32
            {
                TrajPosNear = new Float2(0f, 1f),
                PlanarVelocity = new Float2(2f, 4f),
                ChestDirection = new Float3(0f, 0f, 1f)
            };
            meta[0] = new MotionFrameMeta { ClipIndex = 0, ClipTimeSeconds = 0f, Tags = 1u };

            raw[1] = new MotionFeature32
            {
                TrajPosNear = new Float2(4f, 1f),
                PlanarVelocity = new Float2(2f, 8f),
                ChestDirection = new Float3(0f, 0f, 1f)
            };
            meta[1] = new MotionFrameMeta { ClipIndex = 0, ClipTimeSeconds = 0.1f, Tags = 1u };

            raw[2] = new MotionFeature32
            {
                TrajPosNear = new Float2(999f, 999f),
                PlanarVelocity = new Float2(999f, 999f),
                ChestDirection = new Float3(999f, 999f, 999f)
            };
            meta[2] = new MotionFrameMeta { ClipIndex = 0, ClipTimeSeconds = 0.2f, Flags = MotionFrameFlags.DoNotUse };

            raw[3] = new MotionFeature32
            {
                TrajPosNear = new Float2(float.NaN, 1f),
                PlanarVelocity = new Float2(2f, 4f),
                ChestDirection = new Float3(0f, 0f, 1f)
            };
            meta[3] = new MotionFrameMeta { ClipIndex = 0, ClipTimeSeconds = 0.3f };

            MotionDatabaseCore.ComputeStats(raw, meta, out var mean, out var invStd);
            Assert.Equal(2f, mean.TrajPosNear.X, 5);
            Assert.Equal(3f, invStd.TrajPosNear.X, 5);
            Assert.Equal(1f, mean.TrajPosNear.Y, 5);
            Assert.Equal(3f, invStd.TrajPosNear.Y, 5);
            Assert.Equal(3f, invStd.TrajPosFar.X, 5);
            Assert.Equal(6f, mean.PlanarVelocity.Y, 5);
            Assert.Equal(1f, invStd.PlanarVelocity.X, 5);
            Assert.Equal(1f, invStd.PlanarVelocity.Y, 5);
            Assert.Equal(1f, mean.ChestDirection.Z, 5);
            Assert.Equal(1f, invStd.ChestDirection.Z, 5);

            var std0 = MotionDatabaseCore.Standardize(raw[0], mean, invStd);
            Assert.Equal(-6f, std0.TrajPosNear.X, 5);
            Assert.Equal(0f, std0.TrajPosNear.Y, 5);
            Assert.Equal(-2f, std0.PlanarVelocity.Y, 5);
        }

        [Fact]
        public void SearchBvhMatchesBruteForceExactlyAcross20kFramesAnd150Queries()
        {
            const int clipCount = 40;
            const int framesPerClip = 500;
            const int totalFrames = clipCount * framesPerClip;

            var raw = new MotionFeature32[totalFrames];
            var meta = new MotionFrameMeta[totalFrames];

            var idx = 0;
            for (var c = 0; c < clipCount; c++)
            {
                var baseClip = c / 2;
                var isMirror = (c & 1) == 1;
                var baseAngle = baseClip * 0.31f;
                var speed = 1.2f + (baseClip % 7) * 0.65f;
                var tagBit = 1u << (baseClip % 5);

                for (var f = 0; f < framesPerClip; f++)
                {
                    var t = f / 30f;
                    var phase = f / (float)framesPerClip;
                    var turn = (float)Math.Sin(baseAngle + f * 0.037f) * 0.8f;
                    var velX = (float)Math.Sin(baseAngle + turn * 0.25f) * speed;
                    var velZ = (float)Math.Cos(baseAngle + turn * 0.25f) * speed;
                    var stride = (float)Math.Sin(f * 0.22f + c * 0.1f) * 0.42f;
                    var leftLift = Math.Max(0f, (float)Math.Sin(f * 0.22f) * 0.18f);
                    var rightLift = Math.Max(0f, -(float)Math.Sin(f * 0.22f) * 0.18f);

                    var feat = new MotionFeature32
                    {
                        TrajPosNear = new Float2(velX * 0.2f, velZ * 0.2f),
                        TrajPosMid = new Float2(velX * 0.4f + turn * 0.06f, velZ * 0.4f),
                        TrajPosFar = new Float2(velX * 0.6f + turn * 0.18f, velZ * 0.6f),
                        TrajDirNear = TrajectoryMath.PlanarDirection(turn * 0.2f),
                        TrajDirMid = TrajectoryMath.PlanarDirection(turn * 0.5f),
                        TrajDirFar = TrajectoryMath.PlanarDirection(turn),
                        PlanarVelocity = new Float2(velX, velZ),
                        LeftFootPos = new Float3(-0.14f, leftLift, stride),
                        LeftFootVel = new Float3(velX * 0.1f, (float)Math.Cos(f * 0.22f) * 0.8f, velZ),
                        RightFootPos = new Float3(0.14f, rightLift, -stride),
                        RightFootVel = new Float3(velX * 0.1f, -(float)Math.Cos(f * 0.22f) * 0.8f, velZ),
                        HipVelocity = new Float3(velX, 0.05f * (float)Math.Cos(f * 0.44f), velZ),
                        ChestDirection = new Float3((float)Math.Sin(turn * 0.3f), 0.1f, (float)Math.Cos(turn * 0.3f))
                    };

                    if (isMirror)
                        feat = MotionFeature32.Mirror(feat);

                    var flags = MotionFrameFlags.None;
                    if (isMirror)
                        flags |= MotionFrameFlags.Mirrored;
                    if (f >= framesPerClip - 4)
                        flags |= MotionFrameFlags.DoNotUse;
                    else if (leftLift < 0.02f)
                        flags |= MotionFrameFlags.LeftFootPlanted;

                    raw[idx] = feat;
                    meta[idx] = new MotionFrameMeta
                    {
                        ClipIndex = c,
                        ClipTimeSeconds = t,
                        NormalizedPhase = phase,
                        Tags = tagBit | ((baseClip % 3 == 0) ? 32u : 0u),
                        Flags = flags
                    };
                    idx++;
                }
            }

            MotionDatabaseCore.ComputeStats(raw, meta, out var mean, out var invStd);
            var standardized = new MotionFeature32[totalFrames];
            MotionDatabaseCore.StandardizeAll(raw, mean, invStd, standardized);

            var nodes = new MotionBvhNode[MotionDatabaseCore.MaxBvhNodes(totalFrames, 16)];
            var nodeCount = MotionDatabaseCore.BuildBvh(standardized, meta, nodes, 16);
            Assert.True(nodeCount > 0 && nodeCount <= nodes.Length);

            var queries = new MotionFeature32[150];
            var qReq = new uint[150];
            var qForb = new uint[150];
            var qClip = new int[150];
            var qTime = new float[150];
            var qHint = new int[150];
            var qMirror = new byte[150];
            var qWeights = new MotionDatabaseWeights[150];

            for (var q = 0; q < 150; q++)
            {
                var src = (q * 131 + 17) % totalFrames;
                var f = raw[src];
                var perturb = (q % 9) * 0.11f;
                f.TrajPosFar = f.TrajPosFar + new Float2(perturb - 0.3f, perturb * 0.5f);
                f.PlanarVelocity = f.PlanarVelocity + new Float2((q % 5 - 2) * 0.25f, (q % 3 - 1) * 0.2f);
                f.LeftFootPos = f.LeftFootPos + new Float3(0.01f * (q % 3), 0f, -0.05f + 0.02f * (q % 4));
                queries[q] = f;

                qReq[q] = q % 4 == 0 ? 1u : (q % 7 == 0 ? 32u : 0u);
                qForb[q] = q % 5 == 0 ? 16u : 0u;
                qClip[q] = q % 3 == 0 ? meta[src].ClipIndex : -1;
                qTime[q] = meta[src].ClipTimeSeconds;
                qHint[q] = q % 2 == 0 ? src : -1;
                qMirror[q] = qClip[q] >= 0 ? (byte)(q % 2) : (byte)0;

                var w = MotionDatabaseWeights.Default;
                if (q % 6 == 0)
                {
                    w.TrajectoryPosition = 2.2f;
                    w.FootPosition = 0.5f;
                    w.InertialContinueBonus = 0.45f;
                    w.MirrorPenalty = 0.1f;
                }
                else if (q % 6 == 1)
                {
                    w.TrajectoryPosition = 0f;
                    w.FootVelocity = 2.0f;
                }
                qWeights[q] = w;
            }

            var bvhSpan = new ReadOnlySpan<MotionBvhNode>(nodes, 0, nodeCount);

            var linearResults = new MotionSearchResult[150];
            var bvhResults = new MotionSearchResult[150];

            MotionDatabaseCore.SearchLinear(queries[0], standardized, meta, mean, invStd, qWeights[0], qReq[0], qForb[0], qClip[0], qTime[0], qMirror[0]);
            MotionDatabaseCore.SearchBvh(queries[0], standardized, meta, bvhSpan, mean, invStd, qWeights[0], qReq[0], qForb[0], qClip[0], qTime[0], qHint[0], qMirror[0]);

            var swLinear = Stopwatch.StartNew();
            for (var q = 0; q < 150; q++)
            {
                linearResults[q] = MotionDatabaseCore.SearchLinear(
                    queries[q], standardized, meta, mean, invStd, qWeights[q], qReq[q], qForb[q], qClip[q], qTime[q], qMirror[q]);
            }
            swLinear.Stop();

            var swBvh = Stopwatch.StartNew();
            for (var q = 0; q < 150; q++)
            {
                bvhResults[q] = MotionDatabaseCore.SearchBvh(
                    queries[q], standardized, meta, bvhSpan, mean, invStd, qWeights[q], qReq[q], qForb[q], qClip[q], qTime[q], qHint[q], qMirror[q]);
            }
            swBvh.Stop();

            for (var q = 0; q < 150; q++)
            {
                Assert.Equal(linearResults[q].Found, bvhResults[q].Found);
                Assert.Equal(linearResults[q].CandidateIndex, bvhResults[q].CandidateIndex);
                Assert.Equal(linearResults[q].ClipIndex, bvhResults[q].ClipIndex);
                Assert.Equal(linearResults[q].Flags, bvhResults[q].Flags);
                Assert.Equal(linearResults[q].Cost, bvhResults[q].Cost, 5);
                Assert.True((bvhResults[q].Flags & MotionFrameFlags.DoNotUse) == 0);
            }

            output.WriteLine($"20k_150queries linear={swLinear.Elapsed.TotalMilliseconds:F2} ms bvh={swBvh.Elapsed.TotalMilliseconds:F2} ms speedup={swLinear.Elapsed.TotalMilliseconds / Math.Max(0.01, swBvh.Elapsed.TotalMilliseconds):F2}x");
            Assert.True(swBvh.Elapsed < swLinear.Elapsed, $"Expected BVH ({swBvh.Elapsed.TotalMilliseconds:F2}ms) < Linear ({swLinear.Elapsed.TotalMilliseconds:F2}ms)");
        }

        [Fact]
        public void PoseMatchClassifiesPosturesSettlesAndSelectsClosestGetupFrame()
        {
            PoseMatch.ClassifyPose(
                new Float3(0f, 0.15f, 0f),
                new Float3(0f, 0.95f, 0.1f),
                new Float3(1f, 0f, 0f),
                new Float3(0f, 0.18f, -0.6f),
                new Float3(-0.15f, 0.1f, 0.6f),
                new Float3(0.15f, 0.1f, 0.55f),
                new Float3(-0.3f, 0.35f, 0f),
                new Float3(0.3f, 0.05f, 0f),
                new Float3(-0.2f, 0.15f, -0.35f),
                new Float3(0.2f, 0.15f, -0.35f),
                out var backMain,
                out var backLimb);
            Assert.Equal(StandardPoseMainFlags.LyingBack, backMain);
            Assert.True((backLimb & StandardPoseLimbFlags.LeftArmUp) != 0);
            Assert.True((backLimb & StandardPoseLimbFlags.RightArmUp) == 0);

            PoseMatch.ClassifyPose(
                new Float3(0f, 0.15f, 0f),
                new Float3(0f, -0.95f, 0.1f),
                new Float3(1f, 0f, 0f),
                new Float3(0f, 0.18f, 0.6f),
                new Float3(-0.15f, 0.1f, -0.6f),
                new Float3(0.15f, 0.1f, -0.55f),
                Float3.Zero, Float3.Zero, Float3.Zero, Float3.Zero,
                out var frontMain,
                out _);
            Assert.Equal(StandardPoseMainFlags.LyingFront, frontMain);

            PoseMatch.ClassifyPose(
                new Float3(0f, 0.95f, 0f),
                new Float3(0f, 0f, 1f),
                new Float3(1f, 0f, 0f),
                new Float3(0f, 1.7f, 0f),
                new Float3(-0.15f, 0.05f, 0.35f),
                new Float3(0.15f, 0.05f, -0.1f),
                Float3.Zero, Float3.Zero, Float3.Zero, Float3.Zero,
                out var standMain,
                out var standLimb);
            Assert.Equal(StandardPoseMainFlags.Standing, standMain);
            Assert.True((standLimb & StandardPoseLimbFlags.LeftFootForward) != 0);

            var timer = 0f;
            Assert.False(PoseMatch.UpdateSettle(0.1f, 0.2f, 0.35f, 0.2f, 0.5f, 0.6f, ref timer));
            Assert.Equal(0.35f, timer, 5);
            Assert.False(PoseMatch.UpdateSettle(0.35f, 0.2f, 0.1f, 0.2f, 0.5f, 0.6f, ref timer));
            Assert.Equal(0f, timer, 5);
            Assert.False(PoseMatch.UpdateSettle(0.05f, 0.1f, 0.3f, 0.2f, 0.5f, 0.6f, ref timer));
            Assert.True(PoseMatch.UpdateSettle(0.05f, 0.1f, 0.35f, 0.2f, 0.5f, 0.6f, ref timer));

            var query = new PoseFeature14
            {
                BoneCount = 4,
                HasVelocities = 0,
                MainFlags = StandardPoseMainFlags.LyingBack,
                LimbFlags = StandardPoseLimbFlags.LeftArmUp
            };
            query.SetPosition(0, new Float3(0f, 0.15f, 0f));
            query.SetPosition(1, new Float3(0f, 0.18f, -0.6f));
            query.SetPosition(2, new Float3(-0.15f, 0.1f, 0.6f));
            query.SetPosition(3, new Float3(-0.3f, 0.35f, 0f));

            var db = new PoseFeature14[2];
            db[0] = query;
            db[0].MainFlags = StandardPoseMainFlags.LyingFront;
            db[0].ClipIndex = 0;

            db[1] = query;
            db[1].MainFlags = StandardPoseMainFlags.LyingBack;
            db[1].ClipIndex = 1;
            db[1].ClipTimeSeconds = 0.08f;
            db[1].NormalizedPhase = 0.04f;
            db[1].SetPosition(1, new Float3(0.01f, 0.18f, -0.59f));

            var match = PoseMatch.Search(query, db);
            Assert.Equal(1, match.Found);
            Assert.Equal(1, match.CandidateIndex);
            Assert.Equal(1, match.ClipIndex);
            Assert.True(match.Cost < 0.01f);
        }

        [Fact]
        public void FootLockMathPreservesHysteresisStretchLimitAndSmoothUnlock()
        {
            var cfg = FootLockParams.Default;

            Assert.Equal((byte)0, FootLockMath.DetectContact(0.50f, 0.05f, 0, cfg));
            Assert.Equal((byte)1, FootLockMath.DetectContact(0.25f, 0.05f, 0, cfg));
            Assert.Equal((byte)1, FootLockMath.DetectContact(0.50f, 0.05f, 1, cfg));
            Assert.Equal((byte)0, FootLockMath.DetectContact(0.75f, 0.05f, 1, cfg));

            var state = default(FootAnchorState);
            var planted1 = FootLockMath.UpdateAnchor(new Float3(1f, 0f, 2f), 1, 1f / 60f, cfg, ref state);
            Assert.Equal(1f, planted1.X, 5);
            Assert.Equal(2f, planted1.Z, 5);

            var planted2 = FootLockMath.UpdateAnchor(new Float3(1.1f, 0f, 2.1f), 1, 1f / 60f, cfg, ref state);
            Assert.Equal(1f, planted2.X, 5);
            Assert.Equal(2f, planted2.Z, 5);

            var stretched = FootLockMath.UpdateAnchor(new Float3(2f, 0f, 2f), 1, 1f / 60f, cfg, ref state);
            Assert.InRange((stretched - new Float3(2f, 0f, 2f)).Length, 0.249f, 0.251f);

            var animNext = new Float3(2.4f, 0.2f, 2f);
            var unlockMid = FootLockMath.UpdateAnchor(animNext, 0, 0.06f, cfg, ref state);
            Assert.Equal((byte)0, state.Locked);
            Assert.Equal(0.5f, state.LockWeight, 4);
            Assert.True(unlockMid.X > stretched.X && unlockMid.X < animNext.X);

            var unlockEnd = FootLockMath.UpdateAnchor(animNext, 0, 0.06f, cfg, ref state);
            Assert.Equal(0f, state.LockWeight, 5);
            Assert.Equal(animNext.X, unlockEnd.X, 5);
            Assert.Equal(animNext.Y, unlockEnd.Y, 5);

            var clamped = FootLockMath.ClampRootOffset(new Float3(3f, 1.2f, 4f), new Float3(0f, 0f, 0f), 0.5f);
            Assert.Equal(0.3f, clamped.X, 4);
            Assert.Equal(1.2f, clamped.Y, 4);
            Assert.Equal(0.4f, clamped.Z, 4);

            var snapState = default(FootAnchorState);
            FootLockMath.UpdateAnchor(Float3.Zero, 1, 1f / 60f, cfg, ref snapState);
            var driftedFoot = new Float3(0.24f, 0f, 0f);
            var prevTarget = Float3.Zero;
            for (var tick = 0; tick < 6; tick++)
                prevTarget = FootLockMath.UpdateAnchor(driftedFoot, 0, 1f / 60f, cfg, ref snapState);
            Assert.InRange(prevTarget.X, 0.19f, 0.21f);
            var replanted = FootLockMath.UpdateAnchor(driftedFoot, 1, 1f / 60f, cfg, ref snapState);
            Assert.Equal(prevTarget.X, replanted.X, 4);
            Assert.Equal(1f, snapState.LockWeight, 5);

            var wideState = default(FootAnchorState);
            FootLockMath.UpdateAnchor(Float3.Zero, 1, 1f / 60f, cfg, ref wideState);
            var wideFoot = new Float3(0.50f, 0f, 0f);
            var widePrev = Float3.Zero;
            for (var tick = 0; tick < 4; tick++)
                widePrev = FootLockMath.UpdateAnchor(wideFoot, 0, 1f / 60f, cfg, ref wideState);
            var wideReplanted = FootLockMath.UpdateAnchor(wideFoot, 1, 1f / 60f, cfg, ref wideState);
            Assert.Equal(widePrev.X, wideReplanted.X, 4);
            Assert.Equal(1f, wideState.LockWeight, 5);
        }

        [Fact]
        public void BuildBvhHandlesAsymmetricClipBoundariesAndShortCallerSpans()
        {
            const int frameCount = 288;
            var raw = new MotionFeature32[frameCount];
            var meta = new MotionFrameMeta[frameCount];
            var clipPattern = new[] { 1, 16, 1 };
            var cursor = 0;
            var clipId = 0;
            while (cursor < frameCount)
            {
                var len = clipPattern[clipId % 3];
                for (var k = 0; k < len && cursor < frameCount; k++)
                {
                    raw[cursor] = new MotionFeature32
                    {
                        TrajPosNear = new Float2(cursor * 0.01f, clipId * 0.2f),
                        TrajPosFar = new Float2(cursor * 0.03f, 1f + clipId * 0.1f),
                        PlanarVelocity = new Float2(clipId % 5 - 2f, 2f + (k % 3) * 0.5f),
                        ChestDirection = new Float3(0f, 0f, 1f)
                    };
                    meta[cursor] = new MotionFrameMeta
                    {
                        ClipIndex = clipId,
                        ClipTimeSeconds = k / 30f,
                        NormalizedPhase = len > 1 ? k / (float)(len - 1) : 0f,
                        Tags = 1u | (1u << (clipId % 4))
                    };
                    cursor++;
                }
                clipId++;
            }
            Assert.Equal(48, clipId);

            MotionDatabaseCore.ComputeStats(raw, meta, out var mean, out var invStd);
            var standardized = new MotionFeature32[frameCount];
            MotionDatabaseCore.StandardizeAll(raw, mean, invStd, standardized);

            var fullCap = MotionDatabaseCore.MaxBvhNodes(frameCount, 16);
            var fullNodes = new MotionBvhNode[fullCap];
            var fullUsed = MotionDatabaseCore.BuildBvh(standardized, meta, fullNodes, 16);
            Assert.True(fullUsed > 0 && fullUsed <= fullCap);

            int[] shortCapacities = { 1, 2, 3, 5, 17, 50, 80 };
            foreach (var cap in shortCapacities)
            {
                var shortNodes = new MotionBvhNode[cap];
                var used = MotionDatabaseCore.BuildBvh(standardized, meta, shortNodes, 16);
                Assert.True(used >= 1 && used <= cap);

                for (var q = 0; q < 24; q++)
                {
                    var probe = raw[(q * 11 + 5) % frameCount];
                    probe.TrajPosNear = probe.TrajPosNear + new Float2(0.02f * (q % 3 - 1), -0.03f);
                    var req = q % 3 == 0 ? 1u : (1u | (1u << (q % 4)));
                    var lin = MotionDatabaseCore.SearchLinear(probe, standardized, meta, mean, invStd, MotionDatabaseWeights.Default, req);
                    var bvh = MotionDatabaseCore.SearchBvh(probe, standardized, meta, new ReadOnlySpan<MotionBvhNode>(shortNodes, 0, used), mean, invStd, MotionDatabaseWeights.Default, req);
                    Assert.Equal(lin.Found, bvh.Found);
                    Assert.Equal(lin.CandidateIndex, bvh.CandidateIndex);
                    Assert.Equal(lin.Cost, bvh.Cost, 5);
                }
            }
        }

        [Fact]
        public void MotionSearchEnforcesIndependentTieBreakContinueBonusAndPoseScoring()
        {
            var raw = new MotionFeature32[4];
            var meta = new MotionFrameMeta[4];
            raw[0] = new MotionFeature32 { PlanarVelocity = new Float2(0f, 5f), ChestDirection = new Float3(0f, 0f, 1f) };
            meta[0] = new MotionFrameMeta { ClipIndex = 0, ClipTimeSeconds = 0.2f, Tags = 1u };

            raw[1] = new MotionFeature32 { PlanarVelocity = new Float2(0f, 2f), ChestDirection = new Float3(0f, 0f, 1f) };
            meta[1] = new MotionFrameMeta { ClipIndex = 1, ClipTimeSeconds = 0.2f, Tags = 1u };

            raw[2] = raw[1];
            meta[2] = new MotionFrameMeta { ClipIndex = 2, ClipTimeSeconds = 0.2f, Tags = 1u };

            raw[3] = new MotionFeature32 { PlanarVelocity = new Float2(0f, 2.25f), ChestDirection = new Float3(0f, 0f, 1f) };
            meta[3] = new MotionFrameMeta { ClipIndex = 3, ClipTimeSeconds = 0.3f, Tags = 1u };

            var mean = MotionFeature32.Fill(0f);
            var invStd = MotionFeature32.Fill(1f);
            var std = new MotionFeature32[4];
            MotionDatabaseCore.StandardizeAll(raw, mean, invStd, std);
            var nodes = new MotionBvhNode[MotionDatabaseCore.MaxBvhNodes(4, 1)];
            var used = MotionDatabaseCore.BuildBvh(std, meta, nodes, 1);
            var bvhSpan = new ReadOnlySpan<MotionBvhNode>(nodes, 0, used);
            var weights = MotionDatabaseWeights.Default;

            var tieQuery = new MotionFeature32 { PlanarVelocity = new Float2(0f, 2f), ChestDirection = new Float3(0f, 0f, 1f) };
            var tieLin = MotionDatabaseCore.SearchLinear(tieQuery, std, meta, mean, invStd, weights);
            var tieBvh = MotionDatabaseCore.SearchBvh(tieQuery, std, meta, bvhSpan, mean, invStd, weights);
            Assert.Equal(1, tieLin.CandidateIndex);
            Assert.Equal(1, tieBvh.CandidateIndex);

            var bonusQuery = new MotionFeature32 { PlanarVelocity = new Float2(0f, 2.1f), ChestDirection = new Float3(0f, 0f, 1f) };
            var noCont = MotionDatabaseCore.SearchBvh(bonusQuery, std, meta, bvhSpan, mean, invStd, weights, currentClipIndex: -1);
            Assert.Equal(1, noCont.CandidateIndex);

            var withCont = MotionDatabaseCore.SearchBvh(bonusQuery, std, meta, bvhSpan, mean, invStd, weights, currentClipIndex: 3, currentTimeSeconds: 0.25f, currentMirrored: 0);
            Assert.Equal(3, withCont.CandidateIndex);

            var wrongMirror = MotionDatabaseCore.SearchBvh(bonusQuery, std, meta, bvhSpan, mean, invStd, weights, currentClipIndex: 3, currentTimeSeconds: 0.25f, currentMirrored: 1);
            Assert.Equal(1, wrongMirror.CandidateIndex);

            var sameFlagsQuery = new PoseFeature14
            {
                BoneCount = 2,
                MainFlags = StandardPoseMainFlags.LyingBack,
                LimbFlags = StandardPoseLimbFlags.LeftArmUp
            };
            sameFlagsQuery.SetPosition(0, new Float3(0f, 0f, 0f));
            sameFlagsQuery.SetPosition(1, new Float3(0f, 0.5f, 0f));

            var sameFlagsDb = new PoseFeature14[2];
            sameFlagsDb[0] = sameFlagsQuery;
            sameFlagsDb[0].ClipIndex = 0;
            sameFlagsDb[0].SetPosition(1, new Float3(0f, 1.0f, 0f));
            sameFlagsDb[1] = sameFlagsQuery;
            sameFlagsDb[1].ClipIndex = 1;
            sameFlagsDb[1].SetPosition(1, new Float3(0f, 0.6f, 0f));

            var posWin = PoseMatch.Search(sameFlagsQuery, sameFlagsDb);
            Assert.Equal(1, posWin.CandidateIndex);
            Assert.True(posWin.Cost > 0f);

            var armDb = new PoseFeature14[2];
            armDb[0] = sameFlagsQuery;
            armDb[0].LimbFlags = StandardPoseLimbFlags.RightArmUp;
            armDb[0].ClipIndex = 0;
            armDb[1] = sameFlagsQuery;
            armDb[1].LimbFlags = StandardPoseLimbFlags.LeftArmUp;
            armDb[1].ClipIndex = 1;

            var armWin = PoseMatch.Search(sameFlagsQuery, armDb);
            Assert.Equal(1, armWin.CandidateIndex);
            Assert.Equal(0f, armWin.Cost, 6);

            var maskQuery = sameFlagsQuery;
            maskQuery.ValidBoneMask = 1;
            var maskDb = new PoseFeature14[2];
            maskDb[0] = sameFlagsQuery;
            maskDb[0].ClipIndex = 0;
            maskDb[0].SetPosition(0, new Float3(1f, 0f, 0f));
            maskDb[0].SetPosition(1, new Float3(0f, 0.5f, 0f));
            maskDb[1] = sameFlagsQuery;
            maskDb[1].ClipIndex = 1;
            maskDb[1].SetPosition(0, new Float3(0f, 0f, 0f));
            maskDb[1].SetPosition(1, new Float3(99f, 99f, 99f));

            var maskWin = PoseMatch.Search(maskQuery, maskDb);
            Assert.Equal(1, maskWin.CandidateIndex);
            Assert.Equal(0f, maskWin.Cost, 6);
        }
    }
}
