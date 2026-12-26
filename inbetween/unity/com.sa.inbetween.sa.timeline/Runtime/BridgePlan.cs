using System;

namespace SA.Inbetween.Timeline
{
    public enum BridgeAnchor
    {
        Start,
        End,
        Time,
    }

    public readonly struct BridgePlacement
    {
        public readonly double Start;
        public readonly double Duration;
        public readonly double Shift;

        public BridgePlacement(double start, double duration, double shift)
        {
            Start = start;
            Duration = duration;
            Shift = shift;
        }

        public double End => Start + Duration;
    }

    public static class BridgePlan
    {
        public const double MinSeconds = 0.6;

        public const double MaxSeconds = 1.93;

        public const double DefaultSeconds = 1.0;

        public const double Epsilon = 1e-4;

        public static double Gap(double aEnd, double bStart) => bStart - aEnd;

        public static double DurationFor(double gap)
        {
            if (double.IsNaN(gap) || gap <= Epsilon) return DefaultSeconds;
            return Math.Min(MaxSeconds, Math.Max(MinSeconds, gap));
        }

        public static BridgePlacement Place(double aEnd, double bStart, double length)
        {
            if (length <= 0) throw new ArgumentOutOfRangeException(nameof(length), "A bridge needs a positive length.");
            var shift = aEnd + length - bStart;
            if (Math.Abs(shift) < Epsilon) shift = 0;
            return new BridgePlacement(aEnd, length, shift);
        }

        public static bool Ripples(double clipStart, double bStart) => clipStart >= bStart - Epsilon;

        public static double[] Ripple(double[] starts, double bStart, double shift)
        {
            var moved = new double[starts.Length];
            for (var i = 0; i < starts.Length; i++) moved[i] = Ripples(starts[i], bStart) ? starts[i] + shift : starts[i];
            return moved;
        }

        public static double LocalEnd(double clipIn, double duration, double timeScale, double length, bool loop)
        {
            var local = clipIn + duration * (timeScale > 0 ? timeScale : 1.0);
            if (length <= 0) return local;
            if (loop)
            {
                if (local > length + Epsilon)
                {
                    local %= length;
                    if (local < Epsilon) local = length;
                }

                return Math.Min(local, length);
            }

            return Math.Min(local, length);
        }

        public static double LocalStart(double clipIn, double length, bool loop)
        {
            var local = Math.Max(0, clipIn);
            if (length <= 0) return local;
            if (loop && local >= length - Epsilon) local %= length;
            return Math.Min(local, length);
        }

        public static BridgeAnchor Anchor(double local, double length, double frameRate)
        {
            var half = 0.5 / (frameRate > 0 ? frameRate : 30.0);
            if (local <= half) return BridgeAnchor.Start;
            if (length > 0 && local >= length - half) return BridgeAnchor.End;
            return BridgeAnchor.Time;
        }
    }
}
