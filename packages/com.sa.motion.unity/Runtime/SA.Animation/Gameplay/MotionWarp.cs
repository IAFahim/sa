using System;
using System.Runtime.InteropServices;
using SA.Motion.Numerics;

namespace SA.Animation
{
    [StructLayout(LayoutKind.Sequential)]
    public struct MotionWarpWindow
    {
        public Float3 TargetPosition;
        public Quaternion TargetRotation;
        public float StartPhase;
        public float EndPhase;
        public float MaxTranslationPerStep;
        public byte WarpTranslation;
        public byte WarpRotation;
        public byte PreserveVerticalOffset;
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct MotionWarpStep
    {
        public Float3 DeltaPosition;
        public Quaternion NewRotation;
        public float Alpha;
        public byte Active;
    }

    public static class MotionWarp
    {
        const float FullStepRemainingAlpha = 1e-4f;

        public static float SmoothAlpha(float phase, float startPhase, float endPhase)
        {
            if (!Scalar.IsFinite(phase) || !Scalar.IsFinite(startPhase) || !Scalar.IsFinite(endPhase))
                return 0f;
            if (phase <= startPhase)
                return 0f;
            if (endPhase <= startPhase + 1e-5f || phase >= endPhase)
                return phase >= startPhase ? 1f : 0f;
            var t = (phase - startPhase) / (endPhase - startPhase);
            return t * t * (3f - 2f * t);
        }

        public static MotionWarpStep EvaluateStep(
            Float3 currentPosition,
            Quaternion currentRotation,
            float previousPhase,
            float nextPhase,
            in MotionWarpWindow window,
            Float3 unwarpedRootDelta)
        {
            var safePos = currentPosition.IsFinite ? currentPosition : Float3.Zero;
            var safeRot = currentRotation.IsValidRotation ? Quaternion.Normalize(currentRotation) : Quaternion.Identity;
            var safeDelta = unwarpedRootDelta.IsFinite ? unwarpedRootDelta : Float3.Zero;

            var prevAlpha = SmoothAlpha(previousPhase, window.StartPhase, window.EndPhase);
            var nextAlpha = SmoothAlpha(nextPhase, window.StartPhase, window.EndPhase);
            var inWindow = nextAlpha > 0f && prevAlpha < 1f;

            if (!inWindow || nextAlpha <= prevAlpha)
            {
                var heldRotation = inWindow && window.WarpRotation != 0 && 1f - prevAlpha > FullStepRemainingAlpha
                    && window.TargetRotation.IsValidRotation ? Quaternion.Normalize(safeRot) : safeRot;
                return new MotionWarpStep
                {
                    DeltaPosition = safeDelta,
                    NewRotation = heldRotation,
                    Alpha = nextAlpha,
                    Active = inWindow ? (byte)1 : (byte)0
                };
            }

            var remaining = 1f - prevAlpha;
            var stepFraction = remaining > FullStepRemainingAlpha ? Clamp01((nextAlpha - prevAlpha) / remaining) : 1f;
            var finalDelta = safeDelta;

            if (window.WarpTranslation != 0 && window.TargetPosition.IsFinite)
            {
                var predictedPos = safePos + safeDelta;
                var error = window.TargetPosition - predictedPos;
                if (window.PreserveVerticalOffset != 0)
                    error.Y = 0f;
                var correction = error * stepFraction;
                if (Scalar.IsFinite(window.MaxTranslationPerStep) && window.MaxTranslationPerStep > 0f)
                {
                    var lenSq = correction.LengthSquared;
                    var maxSq = window.MaxTranslationPerStep * window.MaxTranslationPerStep;
                    if (lenSq > maxSq && lenSq > Scalar.MagnitudeEpsilon * Scalar.MagnitudeEpsilon)
                        correction = correction * (window.MaxTranslationPerStep / (float)Math.Sqrt(lenSq));
                }
                finalDelta = finalDelta + correction;
            }

            var nextRot = safeRot;
            if (window.WarpRotation != 0 && window.TargetRotation.IsValidRotation)
            {
                var targetRot = Quaternion.Normalize(window.TargetRotation);
                nextRot = Slerp(safeRot, targetRot, stepFraction);
            }

            return new MotionWarpStep
            {
                DeltaPosition = finalDelta,
                NewRotation = nextRot,
                Alpha = nextAlpha,
                Active = 1
            };
        }

        public static Pose WarpPoseWorld(in Pose currentPose, float previousPhase, float nextPhase, in MotionWarpWindow window)
        {
            var step = EvaluateStep(currentPose.Position, currentPose.Rotation, previousPhase, nextPhase, window, Float3.Zero);
            var pos = currentPose.Position.IsFinite ? currentPose.Position + step.DeltaPosition : step.DeltaPosition;
            var scale = currentPose.Scale.IsPositive ? currentPose.Scale : Float3.One;
            return new Pose
            {
                Position = pos,
                Rotation = step.NewRotation,
                Scale = scale
            };
        }

        public static Quaternion Slerp(Quaternion a, Quaternion b, float factor)
        {
            var qa = a.IsValidRotation ? Quaternion.Normalize(a) : Quaternion.Identity;
            var qb = b.IsValidRotation ? Quaternion.Normalize(b) : Quaternion.Identity;
            var t = Scalar.IsFinite(factor) ? Clamp01(factor) : 0f;
            if (t <= 0f)
                return qa;
            if (t >= 1f)
                return qb;

            var dot = Quaternion.Dot(qa, qb);
            if (dot < 0f)
            {
                qb = -qb;
                dot = -dot;
            }

            if (dot > 0.9995f)
            {
                return Quaternion.Normalize(new Quaternion(
                    qa.X + (qb.X - qa.X) * t,
                    qa.Y + (qb.Y - qa.Y) * t,
                    qa.Z + (qb.Z - qa.Z) * t,
                    qa.W + (qb.W - qa.W) * t));
            }

            var theta = (float)Math.Acos(dot < 1f ? dot : 1f);
            var sinTheta = (float)Math.Sin(theta);
            if (sinTheta <= Scalar.MagnitudeEpsilon)
                return qa;
            var w0 = (float)Math.Sin((1f - t) * theta) / sinTheta;
            var w1 = (float)Math.Sin(t * theta) / sinTheta;
            return Quaternion.Normalize(new Quaternion(
                qa.X * w0 + qb.X * w1,
                qa.Y * w0 + qb.Y * w1,
                qa.Z * w0 + qb.Z * w1,
                qa.W * w0 + qb.W * w1));
        }

        static float Clamp01(float value) => value < 0f ? 0f : (value > 1f ? 1f : value);
    }
}
