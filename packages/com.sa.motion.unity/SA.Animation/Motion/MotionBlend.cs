using System;
using SA.Motion.Numerics;

namespace SA.Animation
{
    public static class MotionBlend
    {
        const float SectorAngle = Scalar.Pi / 4f;
        const float HalfTurn = Scalar.Pi - 1e-3f;

        public static void Linear(ReadOnlySpan<float> thresholds, float value, Span<float> weights)
        {
            var count = Math.Min(thresholds.Length, weights.Length);
            Clear(weights);
            var input = Scalar.Finite(value);
            var below = -1;
            var above = -1;
            for (var i = 0; i < count; i++)
            {
                var threshold = thresholds[i];
                if (!Scalar.IsFinite(threshold))
                    continue;
                if (threshold <= input && (below < 0 || threshold > thresholds[below]))
                    below = i;
                if (threshold >= input && (above < 0 || threshold < thresholds[above]))
                    above = i;
            }
            if (below < 0 && above < 0)
                return;
            if (below < 0 || above < 0 || below == above)
            {
                weights[below < 0 ? above : below] = 1f;
                return;
            }
            var span = thresholds[above] - thresholds[below];
            if (span <= Scalar.MagnitudeEpsilon)
            {
                weights[below] = 1f;
                return;
            }
            var towardAbove = Scalar.IsFinite(span)
                ? (input - thresholds[below]) / span
                : (float)(((double)input - thresholds[below]) / ((double)thresholds[above] - thresholds[below]));
            weights[below] = 1f - towardAbove;
            weights[above] = towardAbove;
        }

        public static void Planar(ReadOnlySpan<Float2> points, Float2 value, Span<float> weights)
        {
            var count = Math.Min(points.Length, weights.Length);
            Clear(weights);
            var input = value.IsFinite ? value : Float2.Zero;
            var total = 0f;
            var nearest = -1;
            var nearestDistance = float.PositiveInfinity;
            for (var i = 0; i < count; i++)
            {
                if (!points[i].IsFinite)
                    continue;
                var fromPoint = input - points[i];
                if (fromPoint.LengthSquared < nearestDistance)
                {
                    nearest = i;
                    nearestDistance = fromPoint.LengthSquared;
                }
                var weight = 1f;
                for (var j = 0; j < count && weight > 0f; j++)
                {
                    if (j == i || !points[j].IsFinite)
                        continue;
                    var towardOther = points[j] - points[i];
                    var lengthSquared = towardOther.LengthSquared;
                    if (lengthSquared <= Scalar.MagnitudeEpsilon * Scalar.MagnitudeEpsilon)
                        continue;
                    weight = Scalar.Min(weight, Saturate(1f - Float2.Dot(fromPoint, towardOther) / lengthSquared));
                }
                weights[i] = weight;
                total += weight;
            }
            if (total > Scalar.MagnitudeEpsilon)
            {
                for (var i = 0; i < count; i++)
                    weights[i] /= total;
                return;
            }
            Clear(weights);
            if (nearest >= 0)
                weights[nearest] = 1f;
        }

        public static void Directional(ReadOnlySpan<ClipIndex> headings, ReadOnlySpan<float> referenceSpeeds, bool hasIdle, Float2 velocity, Span<float> weights, out float idleWeight)
        {
            var count = Math.Min(Math.Min(headings.Length, weights.Length), MotionSelect.Headings);
            Clear(weights);
            idleWeight = 0f;
            var input = velocity.IsFinite ? velocity : Float2.Zero;
            var moving = input.LengthSquared > Scalar.MagnitudeEpsilon * Scalar.MagnitudeEpsilon;
            var angle = moving ? (float)Math.Atan2(input.X, input.Y) : 0f;
            var before = -1;
            var after = -1;
            var beforeGap = float.PositiveInfinity;
            var afterGap = float.PositiveInfinity;
            for (var i = 0; i < count; i++)
            {
                if (headings[i].IsNone)
                    continue;
                var behind = Turn(angle - i * SectorAngle);
                var ahead = Turn(i * SectorAngle - angle);
                if (behind < beforeGap)
                {
                    before = i;
                    beforeGap = behind;
                }
                if (ahead < afterGap)
                {
                    after = i;
                    afterGap = ahead;
                }
            }
            if (before < 0)
            {
                idleWeight = hasIdle ? 1f : 0f;
                return;
            }
            var beforeWeight = 0f;
            var afterWeight = 0f;
            if (moving)
            {
                var beforePoint = HeadingPoint(before, referenceSpeeds);
                var afterPoint = HeadingPoint(after, referenceSpeeds);
                if (before == after || beforeGap + afterGap >= HalfTurn)
                {
                    beforeWeight = Share(input, beforePoint);
                    afterWeight = before == after ? 0f : Share(input, afterPoint);
                }
                else
                {
                    var determinant = beforePoint.X * afterPoint.Y - beforePoint.Y * afterPoint.X;
                    beforeWeight = Scalar.Max(0f, (input.X * afterPoint.Y - input.Y * afterPoint.X) / determinant);
                    afterWeight = Scalar.Max(0f, (beforePoint.X * input.Y - beforePoint.Y * input.X) / determinant);
                }
            }
            var headingTotal = beforeWeight + afterWeight;
            if (headingTotal > 1f)
            {
                beforeWeight /= headingTotal;
                afterWeight /= headingTotal;
                headingTotal = 1f;
            }
            weights[before] += beforeWeight;
            weights[after] += afterWeight;
            var rest = 1f - headingTotal;
            if (hasIdle)
            {
                idleWeight = rest;
                return;
            }
            var present = 0;
            for (var i = 0; i < count; i++)
                present += headings[i].IsNone ? 0 : 1;
            for (var i = 0; i < count; i++)
                if (!headings[i].IsNone)
                    weights[i] += rest / present;
        }

        static float Share(Float2 input, Float2 heading) =>
            Scalar.Max(0f, Float2.Dot(input, heading) / Scalar.Max(heading.LengthSquared, Scalar.MagnitudeEpsilon));

        static Float2 HeadingPoint(int heading, ReadOnlySpan<float> referenceSpeeds)
        {
            var speed = heading < referenceSpeeds.Length && Scalar.IsFinite(referenceSpeeds[heading]) && referenceSpeeds[heading] > Scalar.MagnitudeEpsilon ? referenceSpeeds[heading] : 1f;
            var angle = heading * SectorAngle;
            return new Float2((float)Math.Sin(angle) * speed, (float)Math.Cos(angle) * speed);
        }

        static float Turn(float radians)
        {
            var wrapped = radians % Scalar.TwoPi;
            return wrapped < 0f ? wrapped + Scalar.TwoPi : wrapped;
        }

        static float Saturate(float value) => value < 0f ? 0f : value > 1f ? 1f : value;

        static void Clear(Span<float> weights)
        {
            for (var i = 0; i < weights.Length; i++)
                weights[i] = 0f;
        }
    }
}
