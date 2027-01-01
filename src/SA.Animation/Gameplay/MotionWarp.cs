using System;
using System.Runtime.InteropServices;
using System.Runtime.CompilerServices;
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
                var cap = window.MaxTranslationPerStep;
                if (Scalar.IsFinite(cap) && cap >= Scalar.MagnitudeEpsilon)
                {
                    var lenSq = correction.LengthSquared;
                    var maxSq = cap * cap;
                    if (lenSq > maxSq && lenSq > Scalar.MagnitudeEpsilon * Scalar.MagnitudeEpsilon)
                        correction = correction * (cap / (float)Math.Sqrt(lenSq));
                    finalDelta = finalDelta + correction;
                }
                else if (cap > 0f && Scalar.IsFinite(cap))
                    finalDelta = SmallCapDelta(finalDelta, correction, cap);
                else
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

        [MethodImpl(MethodImplOptions.NoInlining)]
        static Float3 SmallCapDelta(Float3 delta, Float3 correction, float cap)
        {
            var lengthSquared = correction.LengthSquared;
            var oldCorrection = correction;
            if (lengthSquared > Scalar.MagnitudeEpsilon * Scalar.MagnitudeEpsilon)
                oldCorrection = oldCorrection * (cap / (float)Math.Sqrt(lengthSquared));
            var old = delta + oldCorrection;
            if (!Scalar.IsFinite(lengthSquared))
                return old;
            var bound = (double)cap * cap;
            if (WithinTinyCap(delta, old, cap, bound))
                return old;
            return RepairTinyCap(delta, correction, cap, bound);
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        static Float3 RepairTinyCap(Float3 delta, Float3 correction, float cap, double bound)
        {
            var x = (double)correction.X;
            var y = (double)correction.Y;
            var z = (double)correction.Z;
            var length = Math.Sqrt(x * x + y * y + z * z);
            var factor = Math.Min(1d, cap / length);
            x *= factor;
            y *= factor;
            z *= factor;
            var snapped = new Float3((float)(delta.X + x), (float)(delta.Y + y), (float)(delta.Z + z));
            if (WithinRepairedCap(delta, snapped, cap, bound))
                return snapped;

            var inward = new Float3(InwardAxis(delta.X, snapped.X, x), InwardAxis(delta.Y, snapped.Y, y),
                InwardAxis(delta.Z, snapped.Z, z));
            if (WithinRepairedCap(delta, inward, cap, bound))
                return inward;

            const double inwardSlack = 1d - 1d / (1 << 23);
            x *= inwardSlack;
            y *= inwardSlack;
            z *= inwardSlack;
            var shrunk = new Float3(InwardAxis(delta.X, (float)(delta.X + x), x),
                InwardAxis(delta.Y, (float)(delta.Y + y), y), InwardAxis(delta.Z, (float)(delta.Z + z), z));
            return WithinRepairedCap(delta, shrunk, cap, bound) ? shrunk : delta;
        }

        static bool WithinTinyCap(Float3 delta, Float3 result, float cap, double bound)
        {
            if (SameBits(delta.Y, result.Y))
            {
                if (SameBits(delta.Z, result.Z))
                    return WithinTinyAxis(delta.X, result.X, cap);
                if (SameBits(delta.X, result.X))
                    return WithinTinyAxis(delta.Z, result.Z, cap);
            }
            else if (SameBits(delta.X, result.X) && SameBits(delta.Z, result.Z))
                return WithinTinyAxis(delta.Y, result.Y, cap);

            var x = (double)result.X - delta.X;
            var y = (double)result.Y - delta.Y;
            var z = (double)result.Z - delta.Z;
            return x * x + y * y + z * z <= bound;
        }

        static bool SameBits(float a, float b) =>
            BitConverter.SingleToInt32Bits(a) == BitConverter.SingleToInt32Bits(b);

        static bool WithinTinyAxis(float delta, float result, float cap)
        {
            if (cap >= 7.888609052210118e-31f)
            {
                var magnitude = Math.Abs(result - delta);
                if (magnitude < cap)
                    return true;
                if (magnitude > cap)
                    return false;
            }
            return Math.Abs((double)result - delta) <= cap;
        }

        static bool WithinRepairedCap(Float3 delta, Float3 result, float cap, double bound)
        {
            if (!result.IsFinite)
                return false;
            var x = (double)result.X - delta.X;
            var y = (double)result.Y - delta.Y;
            var z = (double)result.Z - delta.Z;
            if (x == 0d && y == 0d)
                return AxisWithinCap(delta.Z, result.Z, z, cap);
            if (x == 0d && z == 0d)
                return AxisWithinCap(delta.Y, result.Y, y, cap);
            if (y == 0d && z == 0d)
                return AxisWithinCap(delta.X, result.X, x, cap);
            const double margin = 1d - 1d / (1L << 45);
            return x * x + y * y + z * z <= bound * margin;
        }

        static bool AxisWithinCap(float delta, float result, double difference, float cap)
        {
            var magnitude = Math.Abs(difference);
            if (magnitude != cap)
                return magnitude < cap;
            var a = (double)result;
            var b = -(double)delta;
            var tail = difference - a;
            var residual = (a - (difference - tail)) + (b - tail);
            return difference > 0d ? residual <= 0d : residual >= 0d;
        }

        static float InwardAxis(float delta, float snapped, double movement)
        {
            if (Math.Abs((double)snapped - delta) <= Math.Abs(movement))
                return snapped;
            if (snapped == 0f)
                return delta < 0f ? -float.Epsilon : float.Epsilon;
            var bits = BitConverter.SingleToInt32Bits(snapped);
            var nextUp = snapped < delta;
            bits += (snapped > 0f) == nextUp ? 1 : -1;
            return BitConverter.Int32BitsToSingle(bits);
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
