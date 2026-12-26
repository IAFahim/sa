using System;
using System.Runtime.InteropServices;
using SA.Motion.Numerics;

namespace SA.Animation
{
    [StructLayout(LayoutKind.Sequential)]
    public struct MotionFeatureDescriptor
    {
        public Float2 TrajPosNear;
        public Float2 TrajPosMid;
        public Float2 TrajPosFar;
        public Float2 TrajDirFar;
        public Float2 PlanarVelocity;
        public Float3 LeftFootOffset;
        public Float3 RightFootOffset;
        public Float3 HipVelocity;
        public uint Tags;
        public int ClipIndex;
        public float ClipTimeSeconds;
        public float NormalizedPhase;
        public byte LeftFootPlanted;
        public byte RightFootPlanted;
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct MotionFeatureWeights
    {
        public float TrajectoryPosition;
        public float TrajectoryDirection;
        public float Velocity;
        public float FootPosition;
        public float HipVelocity;
        public float InertialContinueBonus;

        public static MotionFeatureWeights Default => new MotionFeatureWeights
        {
            TrajectoryPosition = 1.5f,
            TrajectoryDirection = 1.0f,
            Velocity = 1.2f,
            FootPosition = 1.0f,
            HipVelocity = 0.8f,
            InertialContinueBonus = 0.25f
        };
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct MotionMatchResult
    {
        public int CandidateIndex;
        public int ClipIndex;
        public float ClipTimeSeconds;
        public float NormalizedPhase;
        public float Cost;
        public byte Found;
    }

    public static class MotionMatch
    {
        public static bool MatchesTags(uint candidateTags, uint requiredTags, uint forbiddenTags) =>
            (candidateTags & requiredTags) == requiredTags && (candidateTags & forbiddenTags) == 0u;

        public static float SquaredCost(in MotionFeatureDescriptor query, in MotionFeatureDescriptor candidate, in MotionFeatureWeights weights)
        {
            var posCost =
                (query.TrajPosNear - candidate.TrajPosNear).LengthSquared +
                (query.TrajPosMid - candidate.TrajPosMid).LengthSquared +
                (query.TrajPosFar - candidate.TrajPosFar).LengthSquared;
            var dirCost = (query.TrajDirFar - candidate.TrajDirFar).LengthSquared;
            var velCost = (query.PlanarVelocity - candidate.PlanarVelocity).LengthSquared;
            var footCost =
                (query.LeftFootOffset - candidate.LeftFootOffset).LengthSquared +
                (query.RightFootOffset - candidate.RightFootOffset).LengthSquared;
            var hipCost = (query.HipVelocity - candidate.HipVelocity).LengthSquared;

            var total =
                posCost * NonNegative(weights.TrajectoryPosition) +
                dirCost * NonNegative(weights.TrajectoryDirection) +
                velCost * NonNegative(weights.Velocity) +
                footCost * NonNegative(weights.FootPosition) +
                hipCost * NonNegative(weights.HipVelocity);

            return Scalar.IsFinite(total) ? total : float.PositiveInfinity;
        }

        public static MotionMatchResult Search(
            in MotionFeatureDescriptor query,
            ReadOnlySpan<MotionFeatureDescriptor> database,
            in MotionFeatureWeights weights,
            uint requiredTags = 0u,
            uint forbiddenTags = 0u,
            int currentClipIndex = -1,
            float currentTimeSeconds = 0f,
            float minJumpWindowSeconds = 0.08f)
        {
            if (database.IsEmpty)
                return default;

            var window = Scalar.IsFinite(minJumpWindowSeconds) && minJumpWindowSeconds > 0f ? minJumpWindowSeconds : 0f;
            var bonus = NonNegative(weights.InertialContinueBonus);
            var posed = WithCurrentPose(query, database, currentClipIndex, currentTimeSeconds);
            var effective = HasPose(posed) ? weights : WithoutPose(weights);
            var bestIndex = -1;
            var bestAdjustedCost = float.PositiveInfinity;
            var bestRawCost = float.PositiveInfinity;

            for (var i = 0; i < database.Length; i++)
            {
                var candidate = database[i];
                if (!MatchesTags(candidate.Tags, requiredTags, forbiddenTags))
                    continue;
                var rawCost = SquaredCost(posed, candidate, effective);
                if (!Scalar.IsFinite(rawCost))
                    continue;

                var adjusted = rawCost;
                if (currentClipIndex >= 0 && candidate.ClipIndex == currentClipIndex
                    && Scalar.IsFinite(currentTimeSeconds) && Scalar.IsFinite(candidate.ClipTimeSeconds))
                {
                    var dt = candidate.ClipTimeSeconds - currentTimeSeconds;
                    if (dt >= -0.02f && dt <= window + 0.04f)
                        adjusted = rawCost > bonus ? rawCost - bonus : 0f;
                }

                if (adjusted < bestAdjustedCost)
                {
                    bestAdjustedCost = adjusted;
                    bestRawCost = rawCost;
                    bestIndex = i;
                }
            }

            if (bestIndex < 0)
                return default;

            var chosen = database[bestIndex];
            return new MotionMatchResult
            {
                CandidateIndex = bestIndex,
                ClipIndex = chosen.ClipIndex,
                ClipTimeSeconds = chosen.ClipTimeSeconds,
                NormalizedPhase = chosen.NormalizedPhase,
                Cost = bestRawCost,
                Found = 1
            };
        }

        public static int TopK(
            in MotionFeatureDescriptor query,
            ReadOnlySpan<MotionFeatureDescriptor> database,
            in MotionFeatureWeights weights,
            uint requiredTags,
            uint forbiddenTags,
            Span<MotionMatchResult> results)
        {
            if (database.IsEmpty || results.IsEmpty)
                return 0;

            var effective = HasPose(query) ? weights : WithoutPose(weights);
            var filled = 0;
            for (var i = 0; i < database.Length; i++)
            {
                var candidate = database[i];
                if (!MatchesTags(candidate.Tags, requiredTags, forbiddenTags))
                    continue;
                var cost = SquaredCost(query, candidate, effective);
                if (!Scalar.IsFinite(cost))
                    continue;

                if (filled == results.Length && cost >= results[filled - 1].Cost)
                    continue;

                var entry = new MotionMatchResult
                {
                    CandidateIndex = i,
                    ClipIndex = candidate.ClipIndex,
                    ClipTimeSeconds = candidate.ClipTimeSeconds,
                    NormalizedPhase = candidate.NormalizedPhase,
                    Cost = cost,
                    Found = 1
                };

                var insertAt = filled < results.Length ? filled++ : filled - 1;
                while (insertAt > 0 && cost < results[insertAt - 1].Cost)
                {
                    results[insertAt] = results[insertAt - 1];
                    insertAt--;
                }
                results[insertAt] = entry;
            }

            return filled;
        }

        public static bool HasPose(in MotionFeatureDescriptor descriptor) =>
            descriptor.LeftFootOffset.LengthSquared > 0f
            || descriptor.RightFootOffset.LengthSquared > 0f
            || descriptor.HipVelocity.LengthSquared > 0f;

        public static int FindFrame(ReadOnlySpan<MotionFeatureDescriptor> database, int clipIndex, float timeSeconds)
        {
            if (clipIndex < 0 || !Scalar.IsFinite(timeSeconds))
                return -1;
            var best = -1;
            var bestError = float.PositiveInfinity;
            for (var i = 0; i < database.Length; i++)
            {
                if (database[i].ClipIndex != clipIndex || !Scalar.IsFinite(database[i].ClipTimeSeconds))
                    continue;
                var error = Scalar.Abs(database[i].ClipTimeSeconds - timeSeconds);
                if (error < bestError)
                {
                    bestError = error;
                    best = i;
                }
            }
            return best;
        }

        public static MotionFeatureDescriptor WithCurrentPose(
            in MotionFeatureDescriptor query,
            ReadOnlySpan<MotionFeatureDescriptor> database,
            int currentClipIndex,
            float currentTimeSeconds)
        {
            if (HasPose(query))
                return query;
            var frame = FindFrame(database, currentClipIndex, currentTimeSeconds);
            if (frame < 0)
                return query;
            var posed = query;
            posed.LeftFootOffset = database[frame].LeftFootOffset;
            posed.RightFootOffset = database[frame].RightFootOffset;
            posed.HipVelocity = database[frame].HipVelocity;
            return posed;
        }

        public static MotionFeatureWeights WithoutPose(in MotionFeatureWeights weights)
        {
            var trajectoryOnly = weights;
            trajectoryOnly.FootPosition = 0f;
            trajectoryOnly.HipVelocity = 0f;
            return trajectoryOnly;
        }

        static float NonNegative(float value) => Scalar.IsFinite(value) && value > 0f ? value : 0f;
    }
}
