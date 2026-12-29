using System.Runtime.InteropServices;
using SA.Motion.Numerics;

namespace SA.Animation
{
    [StructLayout(LayoutKind.Sequential)]
    public struct RigProportions
    {
        public float RootHeight;
        public float LegLength;
        public float SpineLength;
        public float ArmReach;
        public float ShoulderWidth;

        public static RigProportions HumanoidDefault => new RigProportions
        {
            RootHeight = 0.96f,
            LegLength = 0.90f,
            SpineLength = 0.52f,
            ArmReach = 0.68f,
            ShoulderWidth = 0.40f
        };

        public bool IsValid =>
            Scalar.IsFinite(RootHeight) && RootHeight > Scalar.MagnitudeEpsilon &&
            Scalar.IsFinite(LegLength) && LegLength > Scalar.MagnitudeEpsilon &&
            Scalar.IsFinite(SpineLength) && SpineLength > Scalar.MagnitudeEpsilon &&
            Scalar.IsFinite(ArmReach) && ArmReach > Scalar.MagnitudeEpsilon &&
            Scalar.IsFinite(ShoulderWidth) && ShoulderWidth > Scalar.MagnitudeEpsilon;
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct ProportionScale
    {
        public float LegRatio;
        public float RootHeightRatio;
        public float SpineRatio;
        public float ArmRatio;
        public float ShoulderRatio;
        public float SpeedCompensation;

        public static ProportionScale Identity => new ProportionScale
        {
            LegRatio = 1f,
            RootHeightRatio = 1f,
            SpineRatio = 1f,
            ArmRatio = 1f,
            ShoulderRatio = 1f,
            SpeedCompensation = 1f
        };
    }

    public static class ProportionWarp
    {
        public static float SafeRatio(float target, float source, float minRatio = 0.25f, float maxRatio = 4.0f)
        {
            if (!Scalar.IsFinite(target) || !Scalar.IsFinite(source)
                || target <= Scalar.MagnitudeEpsilon || source <= Scalar.MagnitudeEpsilon)
                return 1f;
            var low = Scalar.IsFinite(minRatio) && minRatio > 0f ? minRatio : 0.25f;
            var high = Scalar.IsFinite(maxRatio) && maxRatio >= low ? maxRatio : 4.0f;
            var raw = target / source;
            return raw < low ? low : (raw > high ? high : raw);
        }

        public static ProportionScale Compute(in RigProportions source, in RigProportions target, float minRatio = 0.25f, float maxRatio = 4.0f)
        {
            var legRatio = SafeRatio(target.LegLength, source.LegLength, minRatio, maxRatio);
            return new ProportionScale
            {
                LegRatio = legRatio,
                RootHeightRatio = SafeRatio(target.RootHeight, source.RootHeight, minRatio, maxRatio),
                SpineRatio = SafeRatio(target.SpineLength, source.SpineLength, minRatio, maxRatio),
                ArmRatio = SafeRatio(target.ArmReach, source.ArmReach, minRatio, maxRatio),
                ShoulderRatio = SafeRatio(target.ShoulderWidth, source.ShoulderWidth, minRatio, maxRatio),
                SpeedCompensation = SafeRatio(1f, legRatio, minRatio, maxRatio)
            };
        }

        public static Float3 WarpTranslation(Float3 localDelta, in ProportionScale scale, float strideScaleBias = 1f)
        {
            if (!localDelta.IsFinite)
                return Float3.Zero;
            var bias = Scalar.IsFinite(strideScaleBias) && strideScaleBias > 0f ? strideScaleBias : 1f;
            var leg = Scalar.IsFinite(scale.LegRatio) && scale.LegRatio > 0f ? scale.LegRatio * bias : 1f;
            var rootY = Scalar.IsFinite(scale.RootHeightRatio) && scale.RootHeightRatio > 0f ? scale.RootHeightRatio : 1f;
            return new Float3(localDelta.X * leg, localDelta.Y * rootY, localDelta.Z * leg);
        }

        public static float WarpRootSpeed(float sourceMetersPerSecond, in ProportionScale scale, float preserveWorldSpeed = 0f)
        {
            if (!Scalar.IsFinite(sourceMetersPerSecond))
                return 0f;
            var leg = Scalar.IsFinite(scale.LegRatio) && scale.LegRatio > 0f ? scale.LegRatio : 1f;
            var scaled = sourceMetersPerSecond * leg;
            var preserve = Scalar.IsFinite(preserveWorldSpeed) ? (preserveWorldSpeed < 0f ? 0f : (preserveWorldSpeed > 1f ? 1f : preserveWorldSpeed)) : 0f;
            return scaled + (sourceMetersPerSecond - scaled) * preserve;
        }

        public static float WarpPlaybackRate(float baseRate, float desiredWorldSpeed, float clipNaturalSpeed, in ProportionScale scale)
        {
            var safeBase = Scalar.IsFinite(baseRate) ? baseRate : 1f;
            var leg = Scalar.IsFinite(scale.LegRatio) && scale.LegRatio > 0f ? scale.LegRatio : 1f;
            if (!Scalar.IsFinite(desiredWorldSpeed) || !Scalar.IsFinite(clipNaturalSpeed)
                || clipNaturalSpeed <= Scalar.MagnitudeEpsilon)
                return safeBase;
            var expectedSpeed = clipNaturalSpeed * leg;
            if (expectedSpeed <= Scalar.MagnitudeEpsilon)
                return safeBase;
            var ratio = desiredWorldSpeed / expectedSpeed;
            if (ratio < 0.1f)
                ratio = 0.1f;
            else if (ratio > 4.0f)
                ratio = 4.0f;
            return safeBase * ratio;
        }

        public static Float3 WarpReachTarget(Float3 shoulderPivot, Float3 sourceTarget, in ProportionScale scale)
        {
            if (!shoulderPivot.IsFinite || !sourceTarget.IsFinite)
                return shoulderPivot.IsFinite ? shoulderPivot : Float3.Zero;
            var arm = Scalar.IsFinite(scale.ArmRatio) && scale.ArmRatio > 0f ? scale.ArmRatio : 1f;
            return shoulderPivot + (sourceTarget - shoulderPivot) * arm;
        }
    }
}
