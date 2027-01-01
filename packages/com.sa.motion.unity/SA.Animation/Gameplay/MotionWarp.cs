using System;
using System.Runtime.CompilerServices;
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
            var finalDelta = window.WarpTranslation != 0 && window.TargetPosition.IsFinite
                ? TranslationDelta(safePos, safeDelta, window, stepFraction)
                : safeDelta;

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

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        static Float3 TranslationDelta(Float3 position, Float3 delta, in MotionWarpWindow window, float fraction)
        {
            var error = window.TargetPosition - (position + delta);
            if (window.PreserveVerticalOffset != 0)
                error.Y = 0f;
            var correction = error * fraction;
            var cap = Scalar.Finite(window.MaxTranslationPerStep);
            if (cap > 0f)
            {
                var lengthSquared = correction.LengthSquared;
                if (!Scalar.IsFinite(lengthSquared))
                    return WideTranslationDelta(position, delta, window, fraction, cap);
                var capSquared = cap * cap;
                if (lengthSquared > capSquared && lengthSquared > Scalar.MagnitudeEpsilon * Scalar.MagnitudeEpsilon)
                    correction = correction * (cap / (float)Math.Sqrt(lengthSquared));
                return delta + correction;
            }
            var corrected = delta + correction;
            return corrected.IsFinite ? corrected : WideTranslationDelta(position, delta, window, fraction, cap);
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        static Float3 WideTranslationDelta(Float3 position, Float3 delta, in MotionWarpWindow window, float fraction, float cap)
        {
            var target = window.TargetPosition;
            var x = (double)target.X - position.X - delta.X;
            var y = window.PreserveVerticalOffset == 0 ? (double)target.Y - position.Y - delta.Y : 0d;
            var z = (double)target.Z - position.Z - delta.Z;
            var erasedCandidate = false;
            if (cap > 0f && (x == 0d || y == 0d || z == 0d))
            {
                var recoveredX = RecoverErasedError(x, target.X, position.X, delta.X);
                var recoveredY = window.PreserveVerticalOffset == 0 ? RecoverErasedError(y, target.Y, position.Y, delta.Y) : y;
                var recoveredZ = RecoverErasedError(z, target.Z, position.Z, delta.Z);
                erasedCandidate = recoveredX != x || recoveredY != y || recoveredZ != z;
                if (erasedCandidate
                    && HasCapHeadroom(position.X, delta.X, cap)
                    && HasCapHeadroom(position.Y, delta.Y, cap)
                    && HasCapHeadroom(position.Z, delta.Z, cap)
                    && !HasSubnormal(position) && !HasSubnormal(delta) && !HasSubnormal(target)
                    && !HasSubnormal(fraction) && !HasSubnormal(cap))
                {
                    var recovered = FinishWideDelta(delta, recoveredX * fraction,
                        window.PreserveVerticalOffset == 0 ? recoveredY * fraction : 0d,
                        recoveredZ * fraction, cap);
                    if (IsSafeWideRecovery(position, delta, recovered, cap))
                        return recovered;
                }
            }
            if (cap > 0f && !erasedCandidate
                && (HasPartialPair(x, target.X, position.X, delta.X)
                    || (window.PreserveVerticalOffset == 0 && HasPartialPair(y, target.Y, position.Y, delta.Y))
                    || HasPartialPair(z, target.Z, position.Z, delta.Z))
                && HasCapHeadroom(position.X, delta.X, cap)
                && HasCapHeadroom(position.Y, delta.Y, cap)
                && HasCapHeadroom(position.Z, delta.Z, cap)
                && !HasSubnormal(position) && !HasSubnormal(delta) && !HasSubnormal(target)
                && !HasSubnormal(fraction) && !HasSubnormal(cap))
            {
                var exactY = y;
                if (TryExactWideError(x, target.X, position.X, delta.X, out var exactX)
                    && (window.PreserveVerticalOffset != 0 || TryExactWideError(y, target.Y, position.Y, delta.Y, out exactY))
                    && TryExactWideError(z, target.Z, position.Z, delta.Z, out var exactZ))
                {
                    var recovered = FinishWideDelta(delta, exactX * fraction,
                        window.PreserveVerticalOffset == 0 ? exactY * fraction : 0d,
                        exactZ * fraction, cap);
                    if (IsSafeWideRecovery(position, delta, recovered, cap))
                        return recovered;
                }
            }
            return FinishWideDelta(delta, x * fraction,
                window.PreserveVerticalOffset == 0 ? y * fraction : 0d,
                z * fraction, cap);
        }

        static Float3 FinishWideDelta(Float3 delta, double x, double y, double z, float cap)
        {
            var scale = 1d;
            if (cap > 0f)
            {
                var length = Math.Sqrt(x * x + y * y + z * z);
                const double inwardLengthScale = 1d - 1d / (1L << 50);
                scale = Math.Min(scale, cap * inwardLengthScale / length);
            }
            scale = Math.Min(scale, RepresentableCorrectionScale(x, delta.X));
            scale = Math.Min(scale, RepresentableCorrectionScale(y, delta.Y));
            scale = Math.Min(scale, RepresentableCorrectionScale(z, delta.Z));
            var correctionX = x * scale;
            var correctionY = y * scale;
            var correctionZ = z * scale;
            var corrected = new Float3((float)(delta.X + correctionX), (float)(delta.Y + correctionY), (float)(delta.Z + correctionZ));
            if (cap <= 0f)
                return corrected;
            var appliedX = (double)corrected.X - delta.X;
            var appliedY = (double)corrected.Y - delta.Y;
            var appliedZ = (double)corrected.Z - delta.Z;
            if (appliedX * appliedX + appliedY * appliedY + appliedZ * appliedZ <= (double)cap * cap)
                return corrected;
            return new Float3(RoundWithinCorrection(corrected.X, delta.X, correctionX),
                RoundWithinCorrection(corrected.Y, delta.Y, correctionY), RoundWithinCorrection(corrected.Z, delta.Z, correctionZ));
        }

        static bool IsSafeWideRecovery(Float3 position, Float3 delta, Float3 recovered, float cap)
        {
            if (!recovered.IsFinite || HasSubnormal(recovered) || !(position + recovered).IsFinite)
                return false;
            double x = (double)recovered.X - delta.X;
            double y = (double)recovered.Y - delta.Y;
            double z = (double)recovered.Z - delta.Z;
            const double inwardSquaredScale = 1d - 1d / (1L << 48);
            return x * x + y * y + z * z <= (double)cap * cap * inwardSquaredScale;
        }

        static bool HasSubnormal(Float3 value)
            => HasSubnormal(value.X) || HasSubnormal(value.Y) || HasSubnormal(value.Z);

        static bool HasSubnormal(float value)
        {
            var bits = BitConverter.SingleToInt32Bits(value) & int.MaxValue;
            return bits > 0 && bits < 0x00800000;
        }

        static double RecoverErasedError(double error, float target, float position, float delta)
        {
            if (error != 0d || position == 0f || target == 0f)
                return error;
            var recovered = position == -delta ? (double)target : target == delta ? -(double)position : error;
            return (recovered > 0d && delta < float.MaxValue) || (recovered < 0d && delta > -float.MaxValue)
                ? recovered : error;
        }

        static bool HasPartialPair(double error, float target, float position, float delta)
        {
            if (error == 0d)
                return false;
            var paired = RecoverErasedError(0d, target, position, delta);
            return paired != 0d && paired != error;
        }

        static bool TryExactWideError(double error, float target, float position, float delta, out double exact)
        {
            double t = target, p = position, d = delta;
            exact = error;
            if (!((TryAddExact(p, d, out var pair) && TryAddExact(t, -pair, out exact))
                || (TryAddExact(t, -p, out pair) && TryAddExact(pair, -d, out exact))
                || (TryAddExact(t, -d, out pair) && TryAddExact(pair, -p, out exact))))
                return false;
            if (exact == error)
            {
                exact = error;
                return true;
            }
            return !(exact > 0d && delta == float.MaxValue) && !(exact < 0d && delta == -float.MaxValue);
        }

        static bool TryAddExact(double a, double b, out double sum)
        {
            sum = a + b;
            return Math.Abs(a) >= Math.Abs(b) ? sum - a == b : sum - b == a;
        }

        static bool HasCapHeadroom(float position, float delta, float cap)
            => Math.Abs((double)position + delta) + cap < float.MaxValue;

        static double RepresentableCorrectionScale(double correction, float delta) => correction > 0d
            ? ((double)float.MaxValue - delta) / correction
            : correction < 0d ? ((double)float.MaxValue + delta) / -correction : 1d;

        static float RoundWithinCorrection(float rounded, float delta, double correction)
        {
            if (Math.Abs((double)rounded - delta) <= Math.Abs(correction))
                return rounded;
            if (rounded == 0f)
                return delta > 0f ? float.Epsilon : -float.Epsilon;
            var bits = BitConverter.SingleToInt32Bits(rounded);
            var towardZero = (rounded > 0f) == (rounded > delta);
            return BitConverter.Int32BitsToSingle(towardZero ? bits - 1 : bits + 1);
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
