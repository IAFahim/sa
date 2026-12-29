using System;
using SA.Animation;
using SA.Motion.Numerics;
using Xunit;

namespace SA.Animation.Tests
{
    public sealed class GameplayTests
    {
        [Fact]
        public void FootPhaseWrapsSynchronizesAndPicksEntry()
        {
            Assert.Equal(0.25f, FootPhase.WrapPhase(1.25f), 4);
            Assert.Equal(0.75f, FootPhase.WrapPhase(-0.25f), 4);
            Assert.Equal(0f, FootPhase.WrapPhase(float.NaN));

            Assert.InRange(FootPhase.ShortestPhaseDelta(0.9f, 0.1f) - 0.2f, -1e-4f, 1e-4f);
            Assert.InRange(FootPhase.ShortestPhaseDelta(0.1f, 0.9f) + 0.2f, -1e-4f, 1e-4f);
            Assert.Equal(0f, FootPhase.InterpolatePhase(0.9f, 0.1f, 0.5f), 4);

            var advanced = FootPhase.AdvancePhase(0.8f, 0.25f, 0.5f, 1f);
            Assert.Equal(0.3f, advanced, 4);

            var contact = FootPhase.EvaluateContact(new FootCycleInput
            {
                CyclePhase = 0.5f,
                LeftContactWeight = 0.6f,
                RightContactWeight = 0.65f,
                LeftPlantThreshold = 0.5f,
                RightPlantThreshold = 0.5f
            });
            Assert.Equal(StanceFoot.Both, contact.Stance);
            Assert.Equal(1, contact.PhaseSynced);
            Assert.Equal(1f, contact.TransitionWindowWeight, 4);

            ReadOnlySpan<float> phases = stackalloc float[] { 0.05f, 0.35f, 0.72f };
            ReadOnlySpan<StanceFoot> stances = stackalloc StanceFoot[] { StanceFoot.Left, StanceFoot.Right, StanceFoot.Right };
            Assert.Equal(1, FootPhase.PickBestEntryPhase(0.4f, StanceFoot.Right, phases, stances));
        }

        [Fact]
        public void ProportionWarpCompensatesHeightStrideAndSpeed()
        {
            var source = RigProportions.HumanoidDefault;
            var tall = new RigProportions
            {
                RootHeight = 1.152f,
                LegLength = 1.08f,
                SpineLength = 0.624f,
                ArmReach = 0.816f,
                ShoulderWidth = 0.48f
            };
            Assert.True(tall.IsValid);

            var scale = ProportionWarp.Compute(source, tall);
            Assert.Equal(1.2f, scale.LegRatio, 4);
            Assert.Equal(1.2f, scale.RootHeightRatio, 4);
            Assert.Equal(1.2f, scale.ArmRatio, 4);

            var warpedDelta = ProportionWarp.WarpTranslation(new Float3(0f, 0.1f, 1.0f), scale);
            Assert.Equal(0.12f, warpedDelta.Y, 4);
            Assert.Equal(1.2f, warpedDelta.Z, 4);

            var scaledSpeed = ProportionWarp.WarpRootSpeed(4.0f, scale, preserveWorldSpeed: 0f);
            Assert.Equal(4.8f, scaledSpeed, 4);
            Assert.Equal(4.0f, ProportionWarp.WarpRootSpeed(4.0f, scale, preserveWorldSpeed: 1f), 4);

            var rate = ProportionWarp.WarpPlaybackRate(1f, desiredWorldSpeed: 6.0f, clipNaturalSpeed: 5.0f, scale);
            Assert.Equal(1.0f, rate, 4);

            var reach = ProportionWarp.WarpReachTarget(new Float3(0f, 1.4f, 0f), new Float3(0f, 1.4f, 0.5f), scale);
            Assert.Equal(0.6f, reach.Z, 4);
        }

        [Fact]
        public void TrajectoryMathSmoothsAndPredictsCurvedPath()
        {
            var angle = TrajectoryMath.WrapAngle(3.5f * Scalar.Pi);
            Assert.InRange(angle - (-Scalar.Pi * 0.5f), -1e-4f, 1e-4f);

            var forward = TrajectoryMath.PlanarDirection(Scalar.Pi * 0.5f);
            var local = TrajectoryMath.WorldToLocalPlanar(forward, Scalar.Pi * 0.5f);
            Assert.Equal(0f, local.X, 4);
            Assert.Equal(1f, local.Y, 4);

            var value = 1.0f;
            var vel = 0.0f;
            TrajectoryMath.CriticallyDampedSpring(ref value, ref vel, 0.0f, 0.25f, 0.25f);
            Assert.InRange(value, 0.48f, 0.52f);

            var turn = TrajectoryMath.ComputeTurnAngle(new Float2(0f, 1f), new Float2(1f, 0f));
            Assert.Equal(Scalar.Pi * 0.5f, turn, 4);

            var input = new TrajectoryInput
            {
                CurrentPosition = Float3.Zero,
                CurrentVelocity = new Float2(0f, 2f),
                DesiredInputDirection = new Float2(1f, 0f),
                DesiredSpeed = 4f,
                CurrentFacingRadians = 0f,
                DesiredFacingRadians = Scalar.Pi * 0.5f,
                HalfLifeSeconds = 0.2f,
                DeltaSeconds = 1f / 60f
            };
            Span<float> offsets = stackalloc float[] { 0.2f, 0.4f, 0.6f };
            Span<TrajectoryPoint> points = stackalloc TrajectoryPoint[3];
            var written = TrajectoryMath.PredictFuture(input, offsets, points);
            Assert.Equal(3, written);
            Assert.True(points[2].LocalPosition.X > points[0].LocalPosition.X);
            Assert.True(points[2].RelativeFacingRadians > 0.5f);

            Span<float> extremeOffsets = stackalloc float[] { 1000000f, 1e12f, 1e30f };
            Span<TrajectoryPoint> extremePoints = stackalloc TrajectoryPoint[3];
            var extremeWritten = TrajectoryMath.PredictFuture(input, extremeOffsets, extremePoints);
            Assert.Equal(3, extremeWritten);
            for (var i = 0; i < 3; i++)
            {
                Assert.True(extremePoints[i].LocalPosition.IsFinite);
                Assert.True(extremePoints[i].LocalVelocity.IsFinite);
                Assert.True(Scalar.IsFinite(extremePoints[i].RelativeFacingRadians));
                Assert.Equal(4f, extremePoints[i].LocalVelocity.X, 3);
                Assert.Equal(0f, extremePoints[i].LocalVelocity.Y, 3);
            }

            var undampedInput = new TrajectoryInput
            {
                CurrentPosition = Float3.Zero,
                CurrentVelocity = new Float2(0f, 1f),
                DesiredInputDirection = new Float2(0f, 1f),
                DesiredSpeed = 1f,
                CurrentFacingRadians = 0f,
                DesiredFacingRadians = 0f,
                HalfLifeSeconds = float.MaxValue,
                DeltaSeconds = 1f / 60f
            };
            Span<float> oneSecond = stackalloc float[] { 1f };
            Span<TrajectoryPoint> undampedPoints = stackalloc TrajectoryPoint[1];
            Assert.Equal(1, TrajectoryMath.PredictFuture(undampedInput, oneSecond, undampedPoints));
            Assert.Equal(1f, undampedPoints[0].LocalPosition.Z, 4);
            Assert.Equal(1f, undampedPoints[0].LocalVelocity.Y, 4);

            undampedInput.DesiredSpeed = 0f;
            undampedInput.CurrentVelocity = new Float2(1f, 0f);
            undampedInput.DesiredInputDirection = Float2.Zero;
            Assert.Equal(1, TrajectoryMath.PredictFuture(undampedInput, oneSecond, undampedPoints));
            Assert.Equal(1f, undampedPoints[0].LocalPosition.X, 4);

            undampedInput.HalfLifeSeconds = 1e20f;
            Assert.Equal(1, TrajectoryMath.PredictFuture(undampedInput, oneSecond, undampedPoints));
            Assert.Equal(1f, undampedPoints[0].LocalPosition.X, 4);
        }

        [Fact]
        public void MotionMatchFindsClosestTagFilteredCandidateAndTopK()
        {
            Span<MotionFeatureDescriptor> db = stackalloc MotionFeatureDescriptor[3];
            db[0] = new MotionFeatureDescriptor
            {
                TrajPosNear = new Float2(0f, 0.4f),
                TrajPosMid = new Float2(0f, 0.8f),
                TrajPosFar = new Float2(0f, 1.2f),
                TrajDirFar = new Float2(0f, 1f),
                PlanarVelocity = new Float2(0f, 2f),
                Tags = 1u,
                ClipIndex = 10,
                ClipTimeSeconds = 0.5f,
                NormalizedPhase = 0.5f
            };
            db[1] = new MotionFeatureDescriptor
            {
                TrajPosNear = new Float2(0.4f, 0.2f),
                TrajPosMid = new Float2(0.8f, 0.4f),
                TrajPosFar = new Float2(1.2f, 0.6f),
                TrajDirFar = new Float2(1f, 0f),
                PlanarVelocity = new Float2(1.8f, 1f),
                Tags = 1u,
                ClipIndex = 11,
                ClipTimeSeconds = 0.25f,
                NormalizedPhase = 0.25f
            };
            db[2] = new MotionFeatureDescriptor
            {
                TrajPosNear = new Float2(0.4f, 0.2f),
                TrajPosMid = new Float2(0.8f, 0.4f),
                TrajPosFar = new Float2(1.2f, 0.6f),
                TrajDirFar = new Float2(1f, 0f),
                PlanarVelocity = new Float2(2f, 1f),
                Tags = 3u,
                ClipIndex = 12,
                ClipTimeSeconds = 0.75f,
                NormalizedPhase = 0.75f
            };

            var query = db[2];
            var result = MotionMatch.Search(query, db, MotionFeatureWeights.Default, requiredTags: 1u, forbiddenTags: 2u);
            Assert.Equal(1, result.Found);
            Assert.Equal(11, result.ClipIndex);

            Span<MotionMatchResult> top = stackalloc MotionMatchResult[2];
            var topCount = MotionMatch.TopK(query, db, MotionFeatureWeights.Default, requiredTags: 1u, forbiddenTags: 0u, top);
            Assert.Equal(2, topCount);
            Assert.Equal(12, top[0].ClipIndex);
            Assert.Equal(11, top[1].ClipIndex);
        }

        [Fact]
        public void MotionMatchTakesTheQueryPoseFromThePlayingFrame()
        {
            var stride = new Float3(0.15f, 0f, 0.3f);
            Span<MotionFeatureDescriptor> db = stackalloc MotionFeatureDescriptor[3];
            db[0] = Locomotion(0f, 2f, stride, clip: 1, time: 0.4f);
            db[1] = Locomotion(0f, 1f, stride, clip: 2, time: 0.2f);
            db[2] = Locomotion(0f, 1f, Float3.Zero, clip: 3, time: 0.2f);

            var query = Unposed(Locomotion(0f, 1f, Float3.Zero, clip: -1, time: 0f));
            var result = MotionMatch.Search(query, db, MotionFeatureWeights.Default, currentClipIndex: 1, currentTimeSeconds: 0.41f);

            Assert.Equal(1, result.Found);
            Assert.Equal(2, result.ClipIndex);
        }

        [Fact]
        public void MotionMatchWithoutAPoseRanksByTrajectoryAlone()
        {
            Span<MotionFeatureDescriptor> db = stackalloc MotionFeatureDescriptor[2];
            db[0] = Locomotion(0f, 1.1f, new Float3(0.5f, 0f, 0.5f), clip: 4, time: 0f);
            db[1] = Locomotion(0f, 0.6f, Float3.Zero, clip: 5, time: 0f);

            var query = Unposed(Locomotion(0f, 1f, Float3.Zero, clip: -1, time: 0f));
            var searched = MotionMatch.Search(query, db, MotionFeatureWeights.Default);
            Span<MotionMatchResult> top = stackalloc MotionMatchResult[1];
            var count = MotionMatch.TopK(query, db, MotionFeatureWeights.Default, 0u, 0u, top);

            Assert.Equal(4, searched.ClipIndex);
            Assert.Equal(1, count);
            Assert.Equal(4, top[0].ClipIndex);
        }

        [Fact]
        public void MotionMatchKeepsAPoseTheCallerSupplied()
        {
            Span<MotionFeatureDescriptor> db = stackalloc MotionFeatureDescriptor[1];
            db[0] = Locomotion(0f, 1f, new Float3(0.1f, 0f, 0.2f), clip: 6, time: 0.5f);
            var query = Locomotion(0f, 1f, new Float3(-0.3f, 0f, 0.1f), clip: -1, time: 0f);

            var posed = MotionMatch.WithCurrentPose(query, db, 6, 0.5f);

            Assert.Equal(-0.3f, posed.LeftFootOffset.X);
            Assert.Equal(-1, MotionMatch.FindFrame(db, 7, 0.5f));
            Assert.Equal(0, MotionMatch.FindFrame(db, 6, 0.9f));
        }

        static MotionFeatureDescriptor Unposed(MotionFeatureDescriptor descriptor)
        {
            descriptor.LeftFootOffset = Float3.Zero;
            descriptor.RightFootOffset = Float3.Zero;
            descriptor.HipVelocity = Float3.Zero;
            return descriptor;
        }

        static MotionFeatureDescriptor Locomotion(float sideways, float forwardSpeed, Float3 footOffset, int clip, float time) => new MotionFeatureDescriptor
        {
            TrajPosNear = new Float2(sideways, forwardSpeed * 0.2f),
            TrajPosMid = new Float2(sideways, forwardSpeed * 0.4f),
            TrajPosFar = new Float2(sideways, forwardSpeed * 0.6f),
            TrajDirFar = new Float2(0f, 1f),
            PlanarVelocity = new Float2(0f, forwardSpeed),
            LeftFootOffset = footOffset,
            RightFootOffset = new Float3(-footOffset.X, footOffset.Y, -footOffset.Z),
            HipVelocity = new Float3(0f, 0f, forwardSpeed),
            ClipIndex = clip,
            ClipTimeSeconds = time,
            NormalizedPhase = time
        };

        [Theory]
        [InlineData(0.997f, 0.997f)]
        [InlineData(0.997f, 0.996f)]
        [InlineData(0.999f, 0.999f)]
        public void MotionWarpDoesNotCorrectWithoutForwardAlphaProgress(float previous, float next)
        {
            var window = new MotionWarpWindow
            {
                TargetPosition = new Float3(2f, 1f, 3f),
                TargetRotation = Quaternion.AxisAngle(new Float3(0f, 1f, 0f), Scalar.Pi * 0.5f),
                StartPhase = 0f,
                EndPhase = 1f,
                WarpTranslation = 1,
                WarpRotation = 1
            };
            var delta = new Float3(.125f, -.25f, .5f);
            var step = MotionWarp.EvaluateStep(Float3.Zero, Quaternion.Identity, previous, next, window, delta);
            Assert.Equal(delta, step.DeltaPosition);
            Assert.Equal(Quaternion.Identity, step.NewRotation);
            var pose = Pose.Identity;
            for (int i = 0; i < 4; i++)
                pose = MotionWarp.WarpPoseWorld(pose, previous, previous, window);
            Assert.Equal(Float3.Zero, pose.Position);
            Assert.Equal(Quaternion.Identity, pose.Rotation);
        }

        [Fact]
        public void MotionWarpOrdinaryPauseKeepsTheIncomingRotationBits()
        {
            var original = Pose.Identity;
            original.Position = new Float3(1f, -2f, 3f);
            original.Rotation = new Quaternion(0f, BitConverter.Int32BitsToSingle(0x3ba30632), 0f, BitConverter.Int32BitsToSingle(0x3f7fff30));
            Assert.NotEqual(original.Rotation, Quaternion.Normalize(original.Rotation));
            var window = new MotionWarpWindow
            {
                TargetPosition = new Float3(4f, 5f, 6f), TargetRotation = Quaternion.Identity,
                EndPhase = 1f, WarpTranslation = 1, WarpRotation = 1
            };

            var pose = original;
            for (var frame = 0; frame < 512; frame++)
            {
                pose = MotionWarp.WarpPoseWorld(pose, .5f, .5f, window);
                Assert.Equal(original.Position, pose.Position);
                Assert.Equal(original.Rotation, pose.Rotation);
            }
        }

        [Fact]
        public void MotionWarpWithoutAlphaProgressReturnsOnlyFiniteRootMotionAndNormalizesRotation()
        {
            var position = new Float3(-float.MaxValue, 1f, 2f);
            var rotation = new Quaternion(-.4f, .6f, .8f, .3f);
            var delta = new Float3(.125f, -.25f, .5f);
            var window = new MotionWarpWindow
            {
                TargetPosition = new Float3(float.MaxValue, 3f, 4f), TargetRotation = Quaternion.Identity,
                EndPhase = 1f, WarpTranslation = 1, WarpRotation = 1
            };
            var held = MotionWarp.EvaluateStep(position, rotation, .997f, .997f, window, delta);
            Assert.Equal(delta, held.DeltaPosition);
            Assert.Equal(Quaternion.Normalize(rotation), held.NewRotation);
            Assert.Equal((byte)1, held.Active);
            Assert.Equal(MotionWarp.SmoothAlpha(.997f, 0f, 1f), held.Alpha);

            window.TargetPosition = new Float3(4f, 0f, 0f);
            var advanced = MotionWarp.EvaluateStep(Float3.Zero, rotation, .997f, 1f, window, delta);
            Assert.Equal(window.TargetPosition, advanced.DeltaPosition);
            Assert.Equal(Quaternion.Identity, advanced.NewRotation);
        }

        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public void AdvancingWarpCapsLargeMixedAxisCorrection(bool oppositeExtremes)
        {
            var position = oppositeExtremes ? new Float3(-.75f * float.MaxValue, -float.MaxValue, 0f) : Float3.Zero;
            var target = oppositeExtremes
                ? new Float3(.75f * float.MaxValue, float.MaxValue, 0f)
                : new Float3(3e20f, 4e20f, 0f);
            var window = new MotionWarpWindow
            {
                TargetPosition = target, EndPhase = 1f, WarpTranslation = 1, MaxTranslationPerStep = 10f
            };

            var step = MotionWarp.EvaluateStep(position, Quaternion.Identity, 0f, .5f, window, Float3.Zero);

            Assert.True(step.DeltaPosition.IsFinite);
            Assert.Equal(6f, step.DeltaPosition.X, 5);
            Assert.Equal(8f, step.DeltaPosition.Y, 5);
            Assert.Equal(0f, step.DeltaPosition.Z);
            Assert.InRange(step.DeltaPosition.LengthSquared, 99.9999f, 100.0001f);
            Assert.Equal(.5f, step.Alpha);
            Assert.Equal((byte)1, step.Active);
        }

        [Theory]
        [InlineData(1f)]
        [InlineData(float.Epsilon)]
        public void AdvancingWideWarpKeepsItsRoundedCorrectionWithinTheCap(float cap)
        {
            var window = new MotionWarpWindow
            {
                TargetPosition = new Float3(3e20f, 4e20f, 0f), EndPhase = 1f, WarpTranslation = 1, MaxTranslationPerStep = cap
            };

            var step = MotionWarp.EvaluateStep(Float3.Zero, Quaternion.Identity, 0f, .5f, window, Float3.Zero);

            var delta = step.DeltaPosition;
            var lengthSquared = (double)delta.X * delta.X + (double)delta.Y * delta.Y + (double)delta.Z * delta.Z;
            var capSquared = (double)cap * cap;
            Assert.InRange(lengthSquared, cap == 1f ? .9999998d : 0d, capSquared);
        }

        [Fact]
        public void AdvancingWideWarpKeepsTheRoundedChangeToRootDeltaWithinTheCap()
        {
            var delta = new Float3(16777216f, .25f, 0f);
            var window = new MotionWarpWindow
            {
                TargetPosition = new Float3(3e20f, 4e20f, 0f), EndPhase = 1f, WarpTranslation = 1,
                PreserveVerticalOffset = 1, MaxTranslationPerStep = 1.1f
            };

            var step = MotionWarp.EvaluateStep(Float3.Zero, Quaternion.Identity, 0f, .5f, window, delta);

            Assert.Equal(delta, step.DeltaPosition);
        }

        [Fact]
        public void AdvancingUncappedWarpReturnsTheRepresentablePartOfItsCorrection()
        {
            var window = new MotionWarpWindow
            {
                TargetPosition = new Float3(float.MaxValue, 0f, 0f), EndPhase = 1f, WarpTranslation = 1
            };
            var position = new Float3(-float.MaxValue, 0f, 0f);

            var partial = MotionWarp.EvaluateStep(position, Quaternion.Identity, 0f, .25f, window, Float3.Zero);
            var finished = MotionWarp.EvaluateStep(position, Quaternion.Identity, 0f, 1f, window, Float3.Zero);

            Assert.Equal(new Float3(float.MaxValue * .3125f, 0f, 0f), partial.DeltaPosition);
            Assert.Equal(new Float3(float.MaxValue, 0f, 0f), finished.DeltaPosition);
        }

        [Fact]
        public void AdvancingUncappedWarpPreservesDirectionWhenSaturatingTheDelta()
        {
            var position = new Float3(-float.MaxValue, 0f, 0f);
            var window = new MotionWarpWindow
            {
                TargetPosition = new Float3(float.MaxValue, float.MaxValue, 0f), EndPhase = 1f, WarpTranslation = 1
            };

            var step = MotionWarp.EvaluateStep(position, Quaternion.Identity, 0f, 1f, window, Float3.Zero);

            Assert.Equal(new Float3(float.MaxValue, float.MaxValue * .5f, 0f), step.DeltaPosition);
        }

        [Fact]
        public void AdvancingWarpPreservesVerticalMotionAndHandlesAnOverflowingPredictedPosition()
        {
            var position = new Float3(float.MaxValue, -float.MaxValue, 0f);
            var delta = new Float3(float.MaxValue, .25f, 0f);
            var window = new MotionWarpWindow
            {
                TargetPosition = new Float3(float.MaxValue, float.MaxValue, 0f), EndPhase = 1f,
                WarpTranslation = 1, PreserveVerticalOffset = 1
            };

            var step = MotionWarp.EvaluateStep(position, Quaternion.Identity, 0f, 1f, window, delta);

            Assert.Equal(new Float3(0f, delta.Y, 0f), step.DeltaPosition);
        }

        [Theory]
        [InlineData(0f)]
        [InlineData(10f)]
        public void AdvancingWarpWithNoPositionErrorPreservesRootDelta(float cap)
        {
            var position = new Float3(1f, -2f, 3f);
            var delta = new Float3(.125f, .25f, -.5f);
            var window = new MotionWarpWindow
            {
                TargetPosition = position + delta, EndPhase = 1f, WarpTranslation = 1, MaxTranslationPerStep = cap
            };

            var step = MotionWarp.EvaluateStep(position, Quaternion.Identity, 0f, .5f, window, delta);

            Assert.Equal(delta, step.DeltaPosition);
        }

        [Theory]
        [InlineData(0f, 7f, 6f)]
        [InlineData(5f, 4f, 2f)]
        public void AdvancingWarpPreservesOrdinaryFloatCorrection(float cap, float expectedX, float expectedY)
        {
            var position = new Float3(2f, -7f, 3f);
            var delta = new Float3(1f, -2f, 1f);
            var window = new MotionWarpWindow
            {
                TargetPosition = new Float3(15f, 7f, 4f), EndPhase = 1f, WarpTranslation = 1, MaxTranslationPerStep = cap
            };

            var step = MotionWarp.EvaluateStep(position, Quaternion.Identity, 0f, .5f, window, delta);

            Assert.Equal(new Float3(expectedX, expectedY, 1f), step.DeltaPosition);
        }

        [Fact]
        public void MotionWarpWaitsForRoundedAlphaToAdvanceNearTheEnd()
        {
            var previous = .997f;
            var next = BitConverter.Int32BitsToSingle(BitConverter.SingleToInt32Bits(previous) + 1);
            var target = new Float3(2f, 1f, 3f);
            var rotation = Quaternion.AxisAngle(new Float3(0f, 1f, 0f), Scalar.Pi * 0.5f);
            var window = new MotionWarpWindow
            {
                TargetPosition = target,
                TargetRotation = rotation,
                StartPhase = 0f,
                EndPhase = 1f,
                WarpTranslation = 1,
                WarpRotation = 1
            };
            var alpha = MotionWarp.SmoothAlpha(previous, window.StartPhase, window.EndPhase);
            Assert.True(next > previous);
            Assert.True(alpha < 1f && 1f - alpha <= 1e-4f);
            Assert.Equal(alpha, MotionWarp.SmoothAlpha(next, window.StartPhase, window.EndPhase));

            var held = MotionWarp.WarpPoseWorld(Pose.Identity, previous, next, window);
            Assert.Equal(Float3.Zero, held.Position);
            Assert.Equal(Quaternion.Identity, held.Rotation);
            var finished = MotionWarp.WarpPoseWorld(held, next, 1f, window);
            Assert.Equal(target, finished.Position);
            Assert.True(Scalar.Abs(Quaternion.Dot(rotation, finished.Rotation)) > .99999f);
        }

        [Fact]
        public void MotionWarpPausedFramesKeepPoseAcrossWindowBoundariesAndCaps()
        {
            var window = new MotionWarpWindow
            {
                TargetPosition = new Float3(2f, 1f, 3f),
                TargetRotation = Quaternion.AxisAngle(new Float3(0f, 1f, 0f), Scalar.Pi * 0.5f),
                StartPhase = .2f,
                EndPhase = .8f,
                WarpTranslation = 1,
                WarpRotation = 1
            };
            int nearEnd = 0;
            for (int i = 0; i <= 4096; i++)
            {
                float phase = i / 4096f;
                var alpha = MotionWarp.SmoothAlpha(phase, window.StartPhase, window.EndPhase);
                if (alpha < 1f && 1f - alpha <= 1e-4f) nearEnd++;
                foreach (float cap in new[] { 0f, .01f })
                {
                    window.MaxTranslationPerStep = cap;
                    var pose = MotionWarp.WarpPoseWorld(Pose.Identity, phase, phase, window);
                    Assert.Equal(Float3.Zero, pose.Position);
                    Assert.Equal(Quaternion.Identity, pose.Rotation);
                }
            }
            Assert.True(nearEnd > 0);
            window.MaxTranslationPerStep = 0f;
            var end = MotionWarp.WarpPoseWorld(Pose.Identity, .799f, .8f, window);
            Assert.Equal(window.TargetPosition, end.Position);
            Assert.True(Scalar.Abs(Quaternion.Dot(window.TargetRotation, end.Rotation)) > .99999f);
        }

        [Fact]
        public void MotionWarpConvergesExactlyToTargetTransformAtWindowEnd()
        {
            var window = new MotionWarpWindow
            {
                TargetPosition = new Float3(2f, 1f, 3f),
                TargetRotation = Quaternion.AxisAngle(new Float3(0f, 1f, 0f), Scalar.Pi * 0.5f),
                StartPhase = 0.2f,
                EndPhase = 0.8f,
                WarpTranslation = 1,
                WarpRotation = 1
            };

            var pose = Pose.Identity;
            for (var step = 0; step < 10; step++)
            {
                var prev = step * 0.1f;
                var next = (step + 1) * 0.1f;
                pose = MotionWarp.WarpPoseWorld(pose, prev, next, window);
            }

            Assert.Equal(window.TargetPosition.X, pose.Position.X, 3);
            Assert.Equal(window.TargetPosition.Y, pose.Position.Y, 3);
            Assert.Equal(window.TargetPosition.Z, pose.Position.Z, 3);
            Assert.True(Scalar.Abs(Quaternion.Dot(window.TargetRotation, pose.Rotation)) > 0.999f);
        }

        [Fact]
        public void LayerArbitrationHandlesActionSuppressionHitReactionAndRagdoll()
        {
            Span<LayerRequest> requests = stackalloc LayerRequest[4];
            requests[0] = new LayerRequest { Slot = AnimationLayerSlot.Locomotion, Weight = 1f, Active = 1 };
            requests[1] = new LayerRequest { Slot = AnimationLayerSlot.CoverPosture, Weight = 0.8f, Active = 1 };
            requests[2] = new LayerRequest { Slot = AnimationLayerSlot.AdditiveBreathing, Weight = 1f, Active = 1 };
            requests[3] = new LayerRequest { Slot = AnimationLayerSlot.HitReaction, Weight = 0.5f, Active = 1 };

            var normal = LayerArbitration.ResolveWeights(requests, ragdollActive: false, hitReactionWeight: 0f, fullBodyActionWeight: 0f);
            Assert.Equal(1f, normal.Slot0, 4);
            Assert.Equal(0.8f, normal.Slot3, 4);
            Assert.True(normal.Slot4 < 0.7f);
            Assert.Equal(AnimationLayerSlot.Locomotion, LayerArbitration.DominantSlot(normal));

            var action = LayerArbitration.ResolveWeights(requests, ragdollActive: false, hitReactionWeight: 0f, fullBodyActionWeight: 1f);
            Assert.Equal(0f, action.Slot0);
            Assert.Equal(0f, action.Slot3);
            Assert.Equal(1, action.ForcedActionOverride);

            var ragdoll = LayerArbitration.ResolveWeights(requests, ragdollActive: true, hitReactionWeight: 1f, fullBodyActionWeight: 1f);
            Assert.Equal(0f, ragdoll.Slot0);
            Assert.Equal(0f, ragdoll.Slot1);
            Assert.Equal(0f, ragdoll.Slot7);
            Assert.Equal(ClipMode.Additive, LayerArbitration.DefaultBlendMode(AnimationLayerSlot.AimLookAt));
        }
    }
}
