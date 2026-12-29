using System;
using System.Runtime.InteropServices;
using SA.Motion.Numerics;

namespace SA.Animation
{
    [StructLayout(LayoutKind.Sequential)]
    public struct TrajectorySample
    {
        public Float3 Position;
        public Float2 Velocity;
        public float FacingRadians;
        public float Timestamp;
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct TrajectoryInput
    {
        public Float3 CurrentPosition;
        public Float2 CurrentVelocity;
        public Float2 DesiredInputDirection;
        public float DesiredSpeed;
        public float CurrentFacingRadians;
        public float DesiredFacingRadians;
        public float HalfLifeSeconds;
        public float DeltaSeconds;
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct TrajectoryPoint
    {
        public Float3 LocalPosition;
        public Float2 LocalVelocity;
        public float RelativeFacingRadians;
        public float TimeOffsetSeconds;
    }

    public static class TrajectoryMath
    {
        const float HalfLifeSpringConstant = 1.67834699f;

        public static float WrapAngle(float radians)
        {
            if (!Scalar.IsFinite(radians))
                return 0f;
            var wrapped = (radians + Scalar.Pi) % Scalar.TwoPi;
            if (wrapped < 0f)
                wrapped += Scalar.TwoPi;
            return wrapped - Scalar.Pi;
        }

        public static float ShortestAngleDelta(float fromRadians, float toRadians) =>
            WrapAngle(toRadians - fromRadians);

        public static Float2 PlanarDirection(float radians)
        {
            if (!Scalar.IsFinite(radians))
                return new Float2(0f, 1f);
            return new Float2((float)Math.Sin(radians), (float)Math.Cos(radians));
        }

        public static float HeadingFromPlanar(Float2 vector, float fallbackRadians = 0f)
        {
            if (!vector.IsFinite || vector.LengthSquared <= Scalar.MagnitudeEpsilon * Scalar.MagnitudeEpsilon)
                return WrapAngle(fallbackRadians);
            return (float)Math.Atan2(vector.X, vector.Y);
        }

        public static Float2 WorldToLocalPlanar(Float2 world, float facingRadians)
        {
            if (!world.IsFinite || !Scalar.IsFinite(facingRadians))
                return Float2.Zero;
            var cos = (float)Math.Cos(facingRadians);
            var sin = (float)Math.Sin(facingRadians);
            return new Float2(world.X * cos - world.Y * sin, world.X * sin + world.Y * cos);
        }

        public static Float2 LocalToWorldPlanar(Float2 local, float facingRadians)
        {
            if (!local.IsFinite || !Scalar.IsFinite(facingRadians))
                return Float2.Zero;
            var cos = (float)Math.Cos(facingRadians);
            var sin = (float)Math.Sin(facingRadians);
            return new Float2(local.X * cos + local.Y * sin, -local.X * sin + local.Y * cos);
        }

        public static Float3 WorldToLocal3D(Float3 worldDelta, float facingRadians)
        {
            if (!worldDelta.IsFinite || !Scalar.IsFinite(facingRadians))
                return Float3.Zero;
            var planar = WorldToLocalPlanar(new Float2(worldDelta.X, worldDelta.Z), facingRadians);
            return new Float3(planar.X, worldDelta.Y, planar.Y);
        }

        public static void CriticallyDampedSpring(ref float value, ref float velocity, float target, float halfLifeSeconds, float deltaSeconds)
        {
            if (!Scalar.IsFinite(value))
                value = 0f;
            if (!Scalar.IsFinite(velocity))
                velocity = 0f;
            if (!Scalar.IsFinite(target) || !Scalar.IsFinite(deltaSeconds) || deltaSeconds <= 0f)
                return;
            if (!Scalar.IsFinite(halfLifeSeconds) || halfLifeSeconds <= 1e-4f)
            {
                value = target;
                velocity = 0f;
                return;
            }

            var damping = (double)HalfLifeSpringConstant / halfLifeSeconds;
            var u = damping * deltaSeconds;
            if (u > 60.0)
            {
                value = target;
                velocity = 0f;
                return;
            }
            var decay = Math.Exp(-u);
            var j0 = (double)value - target;
            var j1 = velocity + j0 * damping;
            value = (float)(decay * (j0 + j1 * deltaSeconds) + target);
            velocity = (float)(decay * (velocity - j1 * deltaSeconds * damping));
        }

        public static void CriticallyDampedSpringAngle(ref float angleRadians, ref float angularVelocity, float targetRadians, float halfLifeSeconds, float deltaSeconds)
        {
            var delta = ShortestAngleDelta(targetRadians, angleRadians);
            if (!Scalar.IsFinite(angularVelocity))
                angularVelocity = 0f;
            CriticallyDampedSpring(ref delta, ref angularVelocity, 0f, halfLifeSeconds, deltaSeconds);
            angleRadians = WrapAngle(targetRadians + delta);
        }

        public static float ComputeTurnAngle(Float2 currentForwardOrVelocity, Float2 desiredDirection, float fallbackRadians = 0f)
        {
            var currentAngle = HeadingFromPlanar(currentForwardOrVelocity, fallbackRadians);
            var desiredAngle = HeadingFromPlanar(desiredDirection, currentAngle);
            return ShortestAngleDelta(currentAngle, desiredAngle);
        }

        public static int PredictFuture(in TrajectoryInput input, ReadOnlySpan<float> timeOffsetsSeconds, Span<TrajectoryPoint> output)
        {
            var count = timeOffsetsSeconds.Length < output.Length ? timeOffsetsSeconds.Length : output.Length;
            if (count <= 0)
                return 0;

            var startFacing = WrapAngle(input.CurrentFacingRadians);
            var desiredDir = input.DesiredInputDirection.IsFinite ? input.DesiredInputDirection : Float2.Zero;
            var desiredLenSq = desiredDir.LengthSquared;
            if (desiredLenSq > Scalar.MagnitudeEpsilon * Scalar.MagnitudeEpsilon)
            {
                var invLen = 1f / (float)Math.Sqrt(desiredLenSq);
                desiredDir = desiredDir * invLen;
            }
            else
            {
                desiredDir = Float2.Zero;
            }

            var desiredSpeed = Scalar.IsFinite(input.DesiredSpeed) && input.DesiredSpeed > 0f ? input.DesiredSpeed : 0f;
            var targetVel = desiredDir * desiredSpeed;
            var targetFacing = WrapAngle(input.DesiredFacingRadians);
            var halfLife = Scalar.IsFinite(input.HalfLifeSeconds) && input.HalfLifeSeconds > 1e-4f ? input.HalfLifeSeconds : 0.15f;
            var damping = (double)HalfLifeSpringConstant / halfLife;
            var startVel = input.CurrentVelocity.IsFinite ? input.CurrentVelocity : Float2.Zero;
            var j0Vel = startVel - targetVel;

            for (var i = 0; i < count; i++)
            {
                var targetTime = Scalar.IsFinite(timeOffsetsSeconds[i]) && timeOffsetsSeconds[i] > 0f ? timeOffsetsSeconds[i] : 0f;
                var u = damping * targetTime;
                Float2 simVel;
                Float2 worldDelta;
                if (u > 60.0)
                {
                    simVel = targetVel;
                    var dx = (double)targetVel.X * targetTime + j0Vel.X * (2.0 / damping);
                    var dy = (double)targetVel.Y * targetTime + j0Vel.Y * (2.0 / damping);
                    worldDelta = new Float2(
                        ClampFiniteDisplacement((float)dx, targetVel.X != 0f ? targetVel.X : startVel.X),
                        ClampFiniteDisplacement((float)dy, targetVel.Y != 0f ? targetVel.Y : startVel.Y));
                }
                else
                {
                    var decay = Math.Exp(-u);
                    var velFactor = decay * (1.0 + u);
                    simVel = new Float2((float)(targetVel.X + j0Vel.X * velFactor), (float)(targetVel.Y + j0Vel.Y * velFactor));
                    double dispScale;
                    if (u < 1e-2)
                    {
                        var u2 = u * u;
                        dispScale = 1.0 - u2 * (1.0 / 6.0) + (u2 * u) * (1.0 / 12.0) - (u2 * u2) * (1.0 / 40.0);
                    }
                    else
                    {
                        dispScale = (2.0 - decay * (2.0 + u)) / u;
                    }
                    var dispFactor = targetTime * dispScale;
                    var dx = (double)targetVel.X * targetTime + j0Vel.X * dispFactor;
                    var dy = (double)targetVel.Y * targetTime + j0Vel.Y * dispFactor;
                    worldDelta = new Float2(
                        ClampFiniteDisplacement((float)dx, targetVel.X != 0f ? targetVel.X : startVel.X),
                        ClampFiniteDisplacement((float)dy, targetVel.Y != 0f ? targetVel.Y : startVel.Y));
                }

                var simFacing = startFacing;
                var angVel = 0f;
                CriticallyDampedSpringAngle(ref simFacing, ref angVel, targetFacing, halfLife, targetTime);

                output[i] = new TrajectoryPoint
                {
                    LocalPosition = WorldToLocal3D(new Float3(worldDelta.X, 0f, worldDelta.Y), startFacing),
                    LocalVelocity = WorldToLocalPlanar(simVel, startFacing),
                    RelativeFacingRadians = ShortestAngleDelta(startFacing, simFacing),
                    TimeOffsetSeconds = targetTime
                };
            }

            return count;
        }

        static float ClampFiniteDisplacement(float value, float signSource)
        {
            if (Scalar.IsFinite(value))
                return value;
            return signSource >= 0f ? 1e30f : -1e30f;
        }
    }
}
