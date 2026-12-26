using System;
using System.Runtime.InteropServices;
using SA.Motion.Numerics;

namespace SA.Animation
{
    [StructLayout(LayoutKind.Sequential)]
    public struct MotionFeature32
    {
        public const int Dimensions = 32;

        public Float2 TrajPosNear;
        public Float2 TrajPosMid;
        public Float2 TrajPosFar;
        public Float2 TrajDirNear;
        public Float2 TrajDirMid;
        public Float2 TrajDirFar;
        public Float2 PlanarVelocity;
        public Float3 LeftFootPos;
        public Float3 LeftFootVel;
        public Float3 RightFootPos;
        public Float3 RightFootVel;
        public Float3 HipVelocity;
        public Float3 ChestDirection;

        public static MotionFeature32 Mirror(in MotionFeature32 src) => new MotionFeature32
        {
            TrajPosNear = Mirror2(src.TrajPosNear),
            TrajPosMid = Mirror2(src.TrajPosMid),
            TrajPosFar = Mirror2(src.TrajPosFar),
            TrajDirNear = Mirror2(src.TrajDirNear),
            TrajDirMid = Mirror2(src.TrajDirMid),
            TrajDirFar = Mirror2(src.TrajDirFar),
            PlanarVelocity = Mirror2(src.PlanarVelocity),
            LeftFootPos = Mirror3(src.RightFootPos),
            LeftFootVel = Mirror3(src.RightFootVel),
            RightFootPos = Mirror3(src.LeftFootPos),
            RightFootVel = Mirror3(src.LeftFootVel),
            HipVelocity = Mirror3(src.HipVelocity),
            ChestDirection = Mirror3(src.ChestDirection)
        };

        public static MotionFeature32 Fill(float value)
        {
            var f2 = new Float2(value, value);
            var f3 = new Float3(value, value, value);
            return new MotionFeature32
            {
                TrajPosNear = f2,
                TrajPosMid = f2,
                TrajPosFar = f2,
                TrajDirNear = f2,
                TrajDirMid = f2,
                TrajDirFar = f2,
                PlanarVelocity = f2,
                LeftFootPos = f3,
                LeftFootVel = f3,
                RightFootPos = f3,
                RightFootVel = f3,
                HipVelocity = f3,
                ChestDirection = f3
            };
        }

        public static bool IsFinite(in MotionFeature32 f) =>
            f.TrajPosNear.IsFinite &&
            f.TrajPosMid.IsFinite &&
            f.TrajPosFar.IsFinite &&
            f.TrajDirNear.IsFinite &&
            f.TrajDirMid.IsFinite &&
            f.TrajDirFar.IsFinite &&
            f.PlanarVelocity.IsFinite &&
            f.LeftFootPos.IsFinite &&
            f.LeftFootVel.IsFinite &&
            f.RightFootPos.IsFinite &&
            f.RightFootVel.IsFinite &&
            f.HipVelocity.IsFinite &&
            f.ChestDirection.IsFinite;

        static Float2 Mirror2(Float2 v) => new Float2(-v.X, v.Y);
        static Float3 Mirror3(Float3 v) => new Float3(-v.X, v.Y, v.Z);
    }

    [Flags]
    public enum MotionFrameFlags : byte
    {
        None = 0,
        LeftFootPlanted = 1 << 0,
        RightFootPlanted = 1 << 1,
        Mirrored = 1 << 2,
        DoNotUse = 1 << 3,
        NonLooping = 1 << 4
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct MotionFrameMeta
    {
        public int ClipIndex;
        public float ClipTimeSeconds;
        public float NormalizedPhase;
        public uint Tags;
        public MotionFrameFlags Flags;
    }

    [Serializable]
    [StructLayout(LayoutKind.Sequential)]
    public struct MotionDatabaseWeights
    {
        public float TrajectoryPosition;
        public float TrajectoryDirection;
        public float PlanarVelocity;
        public float FootPosition;
        public float FootVelocity;
        public float HipVelocity;
        public float ChestDirection;
        public float InertialContinueBonus;
        public float MirrorPenalty;
        public float MinJumpWindowSeconds;

        public static MotionDatabaseWeights Default => new MotionDatabaseWeights
        {
            TrajectoryPosition = 1.5f,
            TrajectoryDirection = 1.0f,
            PlanarVelocity = 1.2f,
            FootPosition = 1.25f,
            FootVelocity = 1.0f,
            HipVelocity = 0.8f,
            ChestDirection = 0.6f,
            InertialContinueBonus = 0.25f,
            MirrorPenalty = 0.02f,
            MinJumpWindowSeconds = 0.08f
        };

        public static MotionFeature32 ExpandWeights(in MotionDatabaseWeights w)
        {
            var tp = NonNeg(w.TrajectoryPosition);
            var td = NonNeg(w.TrajectoryDirection);
            var pv = NonNeg(w.PlanarVelocity);
            var fp = NonNeg(w.FootPosition);
            var fv = NonNeg(w.FootVelocity);
            var hv = NonNeg(w.HipVelocity);
            var cd = NonNeg(w.ChestDirection);
            return new MotionFeature32
            {
                TrajPosNear = new Float2(tp, tp),
                TrajPosMid = new Float2(tp, tp),
                TrajPosFar = new Float2(tp, tp),
                TrajDirNear = new Float2(td, td),
                TrajDirMid = new Float2(td, td),
                TrajDirFar = new Float2(td, td),
                PlanarVelocity = new Float2(pv, pv),
                LeftFootPos = new Float3(fp, fp, fp),
                LeftFootVel = new Float3(fv, fv, fv),
                RightFootPos = new Float3(fp, fp, fp),
                RightFootVel = new Float3(fv, fv, fv),
                HipVelocity = new Float3(hv, hv, hv),
                ChestDirection = new Float3(cd, cd, cd)
            };
        }

        internal static float NonNeg(float v) => Scalar.IsFinite(v) && v > 0f ? v : 0f;
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct MotionBvhNode
    {
        public MotionFeature32 Min;
        public MotionFeature32 Max;
        public int LeftChild;
        public int RightChild;
        public int FirstFrame;
        public int FrameCount;
        public int MinClipIndex;
        public int MaxClipIndex;
        public uint AnyTagMask;
        public uint AllTagMask;
        public byte HasUsableFrames;
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct MotionSearchResult
    {
        public int CandidateIndex;
        public int ClipIndex;
        public float ClipTimeSeconds;
        public float NormalizedPhase;
        public float Cost;
        public MotionFrameFlags Flags;
        public byte Found;
    }

    public static class MotionDatabaseCore
    {
        public static void ComputeStats(
            ReadOnlySpan<MotionFeature32> rawFeatures,
            ReadOnlySpan<MotionFrameMeta> meta,
            out MotionFeature32 mean,
            out MotionFeature32 invStd)
        {
            var count = rawFeatures.Length < meta.Length ? rawFeatures.Length : meta.Length;
            Span<double> sum = stackalloc double[MotionFeature32.Dimensions];
            Span<double> sumSq = stackalloc double[MotionFeature32.Dimensions];
            Span<float> channels = stackalloc float[MotionFeature32.Dimensions];

            var usable = 0;
            for (var i = 0; i < count; i++)
            {
                if ((meta[i].Flags & MotionFrameFlags.DoNotUse) != 0 || !MotionFeature32.IsFinite(rawFeatures[i]))
                    continue;
                ReadChannels(rawFeatures[i], channels);
                for (var d = 0; d < MotionFeature32.Dimensions; d++)
                {
                    double v = channels[d];
                    sum[d] += v;
                    sumSq[d] += v * v;
                }
                usable++;
            }

            if (usable == 0)
            {
                mean = default;
                invStd = MotionFeature32.Fill(1f);
                return;
            }

            Span<float> meanOut = stackalloc float[MotionFeature32.Dimensions];
            Span<double> channelStd = stackalloc double[MotionFeature32.Dimensions];
            var invN = 1.0 / usable;
            for (var d = 0; d < MotionFeature32.Dimensions; d++)
            {
                var m = sum[d] * invN;
                var variance = sumSq[d] * invN - m * m;
                if (variance < 0.0)
                    variance = 0.0;
                channelStd[d] = Math.Sqrt(variance);
                meanOut[d] = (float)m;
            }

            Span<float> invStdOut = stackalloc float[MotionFeature32.Dimensions];
            for (var d = 0; d < MotionFeature32.Dimensions; d++)
            {
                var group = WeightGroupOfChannel(d);
                var groupStdSum = 0.0;
                var groupChannels = 0;
                for (var other = 0; other < MotionFeature32.Dimensions; other++)
                {
                    if (WeightGroupOfChannel(other) != group)
                        continue;
                    groupStdSum += channelStd[other];
                    groupChannels++;
                }
                var groupStd = groupStdSum / groupChannels;
                invStdOut[d] = groupStd > 1e-3 ? (float)(1.0 / groupStd) : 1f;
            }

            WriteChannels(meanOut, out mean);
            WriteChannels(invStdOut, out invStd);
        }

        public static MotionFeature32 Standardize(in MotionFeature32 raw, in MotionFeature32 mean, in MotionFeature32 invStd) => new MotionFeature32
        {
            TrajPosNear = Std2(raw.TrajPosNear, mean.TrajPosNear, invStd.TrajPosNear),
            TrajPosMid = Std2(raw.TrajPosMid, mean.TrajPosMid, invStd.TrajPosMid),
            TrajPosFar = Std2(raw.TrajPosFar, mean.TrajPosFar, invStd.TrajPosFar),
            TrajDirNear = Std2(raw.TrajDirNear, mean.TrajDirNear, invStd.TrajDirNear),
            TrajDirMid = Std2(raw.TrajDirMid, mean.TrajDirMid, invStd.TrajDirMid),
            TrajDirFar = Std2(raw.TrajDirFar, mean.TrajDirFar, invStd.TrajDirFar),
            PlanarVelocity = Std2(raw.PlanarVelocity, mean.PlanarVelocity, invStd.PlanarVelocity),
            LeftFootPos = Std3(raw.LeftFootPos, mean.LeftFootPos, invStd.LeftFootPos),
            LeftFootVel = Std3(raw.LeftFootVel, mean.LeftFootVel, invStd.LeftFootVel),
            RightFootPos = Std3(raw.RightFootPos, mean.RightFootPos, invStd.RightFootPos),
            RightFootVel = Std3(raw.RightFootVel, mean.RightFootVel, invStd.RightFootVel),
            HipVelocity = Std3(raw.HipVelocity, mean.HipVelocity, invStd.HipVelocity),
            ChestDirection = Std3(raw.ChestDirection, mean.ChestDirection, invStd.ChestDirection)
        };

        public static void StandardizeAll(
            ReadOnlySpan<MotionFeature32> raw,
            in MotionFeature32 mean,
            in MotionFeature32 invStd,
            Span<MotionFeature32> dst)
        {
            var count = raw.Length < dst.Length ? raw.Length : dst.Length;
            for (var i = 0; i < count; i++)
                dst[i] = MotionFeature32.IsFinite(raw[i]) ? Standardize(raw[i], mean, invStd) : raw[i];
        }

        public static float WeightedSquaredDistance(in MotionFeature32 qz, in MotionFeature32 cz, in MotionFeature32 w32)
        {
            var sum =
                DistSq2(qz.TrajPosNear, cz.TrajPosNear, w32.TrajPosNear) +
                DistSq2(qz.TrajPosMid, cz.TrajPosMid, w32.TrajPosMid) +
                DistSq2(qz.TrajPosFar, cz.TrajPosFar, w32.TrajPosFar) +
                DistSq2(qz.TrajDirNear, cz.TrajDirNear, w32.TrajDirNear) +
                DistSq2(qz.TrajDirMid, cz.TrajDirMid, w32.TrajDirMid) +
                DistSq2(qz.TrajDirFar, cz.TrajDirFar, w32.TrajDirFar) +
                DistSq2(qz.PlanarVelocity, cz.PlanarVelocity, w32.PlanarVelocity) +
                DistSq3(qz.LeftFootPos, cz.LeftFootPos, w32.LeftFootPos) +
                DistSq3(qz.LeftFootVel, cz.LeftFootVel, w32.LeftFootVel) +
                DistSq3(qz.RightFootPos, cz.RightFootPos, w32.RightFootPos) +
                DistSq3(qz.RightFootVel, cz.RightFootVel, w32.RightFootVel) +
                DistSq3(qz.HipVelocity, cz.HipVelocity, w32.HipVelocity) +
                DistSq3(qz.ChestDirection, cz.ChestDirection, w32.ChestDirection);
            return Scalar.IsFinite(sum) ? sum : float.PositiveInfinity;
        }

        public static float BoxLowerBoundSquared(in MotionFeature32 qz, in MotionFeature32 min, in MotionFeature32 max, in MotionFeature32 w32)
        {
            var sum =
                BoxSq2(qz.TrajPosNear, min.TrajPosNear, max.TrajPosNear, w32.TrajPosNear) +
                BoxSq2(qz.TrajPosMid, min.TrajPosMid, max.TrajPosMid, w32.TrajPosMid) +
                BoxSq2(qz.TrajPosFar, min.TrajPosFar, max.TrajPosFar, w32.TrajPosFar) +
                BoxSq2(qz.TrajDirNear, min.TrajDirNear, max.TrajDirNear, w32.TrajDirNear) +
                BoxSq2(qz.TrajDirMid, min.TrajDirMid, max.TrajDirMid, w32.TrajDirMid) +
                BoxSq2(qz.TrajDirFar, min.TrajDirFar, max.TrajDirFar, w32.TrajDirFar) +
                BoxSq2(qz.PlanarVelocity, min.PlanarVelocity, max.PlanarVelocity, w32.PlanarVelocity) +
                BoxSq3(qz.LeftFootPos, min.LeftFootPos, max.LeftFootPos, w32.LeftFootPos) +
                BoxSq3(qz.LeftFootVel, min.LeftFootVel, max.LeftFootVel, w32.LeftFootVel) +
                BoxSq3(qz.RightFootPos, min.RightFootPos, max.RightFootPos, w32.RightFootPos) +
                BoxSq3(qz.RightFootVel, min.RightFootVel, max.RightFootVel, w32.RightFootVel) +
                BoxSq3(qz.HipVelocity, min.HipVelocity, max.HipVelocity, w32.HipVelocity) +
                BoxSq3(qz.ChestDirection, min.ChestDirection, max.ChestDirection, w32.ChestDirection);
            return Scalar.IsFinite(sum) ? sum : float.PositiveInfinity;
        }

        public static int MaxBvhNodes(int frameCount, int leafSize = 16) =>
            frameCount <= 0 ? 0 : frameCount * 2 - 1;

        public static int BuildBvh(
            ReadOnlySpan<MotionFeature32> standardized,
            ReadOnlySpan<MotionFrameMeta> meta,
            Span<MotionBvhNode> nodes,
            int leafSize = 16)
        {
            var count = standardized.Length < meta.Length ? standardized.Length : meta.Length;
            if (count <= 0 || nodes.IsEmpty)
                return 0;
            var ls = leafSize > 0 ? leafSize : 1;
            var nextNode = 1;
            BuildRecursive(standardized, meta, nodes, ls, 0, count, 0, 0, ref nextNode);
            return nextNode;
        }

        static void BuildRecursive(
            ReadOnlySpan<MotionFeature32> standardized,
            ReadOnlySpan<MotionFrameMeta> meta,
            Span<MotionBvhNode> nodes,
            int leafSize,
            int start,
            int count,
            int depth,
            int nodeIndex,
            ref int nextNode)
        {
            var canSplit = count > leafSize && depth < 48 && nextNode + 2 <= nodes.Length;
            if (!canSplit)
            {
                nodes[nodeIndex] = BuildLeaf(standardized, meta, start, count);
                return;
            }

            var split = FindSplitPoint(meta, start, count);
            var leftCount = split - start;
            var rightCount = count - leftCount;
            if (leftCount <= 0 || rightCount <= 0)
            {
                nodes[nodeIndex] = BuildLeaf(standardized, meta, start, count);
                return;
            }

            var left = nextNode++;
            var right = nextNode++;
            BuildRecursive(standardized, meta, nodes, leafSize, start, leftCount, depth + 1, left, ref nextNode);
            BuildRecursive(standardized, meta, nodes, leafSize, split, rightCount, depth + 1, right, ref nextNode);
            nodes[nodeIndex] = MergeInternal(nodes[left], nodes[right], left, right);
        }

        static int FindSplitPoint(ReadOnlySpan<MotionFrameMeta> meta, int start, int count)
        {
            var mid = start + count / 2;
            var best = -1;
            var bestDist = int.MaxValue;
            var end = start + count;
            for (var i = start + 1; i < end; i++)
            {
                if (meta[i].ClipIndex == meta[i - 1].ClipIndex)
                    continue;
                var dist = i > mid ? i - mid : mid - i;
                if (dist < bestDist)
                {
                    bestDist = dist;
                    best = i;
                }
            }
            return best > start ? best : mid;
        }

        static MotionBvhNode BuildLeaf(ReadOnlySpan<MotionFeature32> standardized, ReadOnlySpan<MotionFrameMeta> meta, int start, int count)
        {
            var min = default(MotionFeature32);
            var max = default(MotionFeature32);
            var minClip = int.MaxValue;
            var maxClip = int.MinValue;
            var anyTags = 0u;
            var allTags = uint.MaxValue;
            var hasUsable = (byte)0;

            var end = start + count;
            for (var i = start; i < end; i++)
            {
                var m = meta[i];
                if ((m.Flags & MotionFrameFlags.DoNotUse) != 0)
                    continue;
                var f = standardized[i];
                if (!MotionFeature32.IsFinite(f))
                    continue;
                if (hasUsable == 0)
                {
                    min = f;
                    max = f;
                    minClip = m.ClipIndex;
                    maxClip = m.ClipIndex;
                    anyTags = m.Tags;
                    allTags = m.Tags;
                    hasUsable = 1;
                }
                else
                {
                    ExpandMin(ref min, f);
                    ExpandMax(ref max, f);
                    if (m.ClipIndex < minClip) minClip = m.ClipIndex;
                    if (m.ClipIndex > maxClip) maxClip = m.ClipIndex;
                    anyTags |= m.Tags;
                    allTags &= m.Tags;
                }
            }

            if (hasUsable == 0)
            {
                allTags = 0u;
                minClip = 0;
                maxClip = -1;
            }

            return new MotionBvhNode
            {
                Min = min,
                Max = max,
                LeftChild = -1,
                RightChild = -1,
                FirstFrame = start,
                FrameCount = count,
                MinClipIndex = minClip,
                MaxClipIndex = maxClip,
                AnyTagMask = anyTags,
                AllTagMask = allTags,
                HasUsableFrames = hasUsable
            };
        }

        static MotionBvhNode MergeInternal(in MotionBvhNode a, in MotionBvhNode b, int leftIdx, int rightIdx)
        {
            if (a.HasUsableFrames == 0 && b.HasUsableFrames == 0)
            {
                return new MotionBvhNode
                {
                    LeftChild = leftIdx,
                    RightChild = rightIdx,
                    FirstFrame = a.FirstFrame,
                    FrameCount = 0,
                    MinClipIndex = 0,
                    MaxClipIndex = -1,
                    AnyTagMask = 0u,
                    AllTagMask = 0u,
                    HasUsableFrames = 0
                };
            }
            if (a.HasUsableFrames == 0)
            {
                var res = b;
                res.LeftChild = leftIdx;
                res.RightChild = rightIdx;
                res.FirstFrame = a.FirstFrame;
                res.FrameCount = 0;
                return res;
            }
            if (b.HasUsableFrames == 0)
            {
                var res = a;
                res.LeftChild = leftIdx;
                res.RightChild = rightIdx;
                res.FirstFrame = a.FirstFrame;
                res.FrameCount = 0;
                return res;
            }

            var min = a.Min;
            var max = a.Max;
            ExpandMin(ref min, b.Min);
            ExpandMax(ref max, b.Max);
            return new MotionBvhNode
            {
                Min = min,
                Max = max,
                LeftChild = leftIdx,
                RightChild = rightIdx,
                FirstFrame = a.FirstFrame,
                FrameCount = 0,
                MinClipIndex = a.MinClipIndex < b.MinClipIndex ? a.MinClipIndex : b.MinClipIndex,
                MaxClipIndex = a.MaxClipIndex > b.MaxClipIndex ? a.MaxClipIndex : b.MaxClipIndex,
                AnyTagMask = a.AnyTagMask | b.AnyTagMask,
                AllTagMask = a.AllTagMask & b.AllTagMask,
                HasUsableFrames = 1
            };
        }

        public static MotionSearchResult SearchLinear(
            in MotionFeature32 rawQuery,
            ReadOnlySpan<MotionFeature32> standardized,
            ReadOnlySpan<MotionFrameMeta> meta,
            in MotionFeature32 mean,
            in MotionFeature32 invStd,
            in MotionDatabaseWeights weights,
            uint requiredTags = 0u,
            uint forbiddenTags = 0u,
            int currentClipIndex = -1,
            float currentTimeSeconds = 0f,
            byte currentMirrored = 0)
        {
            var count = standardized.Length < meta.Length ? standardized.Length : meta.Length;
            if (count <= 0)
                return default;

            var qz = Standardize(rawQuery, mean, invStd);
            var w32 = MotionDatabaseWeights.ExpandWeights(weights);
            var bonus = MotionDatabaseWeights.NonNeg(weights.InertialContinueBonus);
            var mirrorPenalty = MotionDatabaseWeights.NonNeg(weights.MirrorPenalty);
            var window = MotionDatabaseWeights.NonNeg(weights.MinJumpWindowSeconds);

            var bestIndex = -1;
            var bestAdjusted = float.PositiveInfinity;
            var bestRaw = float.PositiveInfinity;

            for (var i = 0; i < count; i++)
            {
                EvaluateCandidate(
                    i,
                    qz,
                    standardized[i],
                    meta[i],
                    w32,
                    requiredTags,
                    forbiddenTags,
                    currentClipIndex,
                    currentTimeSeconds,
                    currentMirrored,
                    window,
                    bonus,
                    mirrorPenalty,
                    ref bestIndex,
                    ref bestAdjusted,
                    ref bestRaw);
            }

            if (bestIndex < 0)
                return default;

            var chosen = meta[bestIndex];
            return new MotionSearchResult
            {
                CandidateIndex = bestIndex,
                ClipIndex = chosen.ClipIndex,
                ClipTimeSeconds = chosen.ClipTimeSeconds,
                NormalizedPhase = chosen.NormalizedPhase,
                Cost = bestRaw,
                Flags = chosen.Flags,
                Found = 1
            };
        }

        public static MotionSearchResult SearchBvh(
            in MotionFeature32 rawQuery,
            ReadOnlySpan<MotionFeature32> standardized,
            ReadOnlySpan<MotionFrameMeta> meta,
            ReadOnlySpan<MotionBvhNode> nodes,
            in MotionFeature32 mean,
            in MotionFeature32 invStd,
            in MotionDatabaseWeights weights,
            uint requiredTags = 0u,
            uint forbiddenTags = 0u,
            int currentClipIndex = -1,
            float currentTimeSeconds = 0f,
            int currentCandidateHint = -1,
            byte currentMirrored = 0)
        {
            var count = standardized.Length < meta.Length ? standardized.Length : meta.Length;
            if (count <= 0 || nodes.IsEmpty)
                return default;

            var qz = Standardize(rawQuery, mean, invStd);
            var w32 = MotionDatabaseWeights.ExpandWeights(weights);
            var bonus = MotionDatabaseWeights.NonNeg(weights.InertialContinueBonus);
            var mirrorPenalty = MotionDatabaseWeights.NonNeg(weights.MirrorPenalty);
            var window = MotionDatabaseWeights.NonNeg(weights.MinJumpWindowSeconds);

            var bestIndex = -1;
            var bestAdjusted = float.PositiveInfinity;
            var bestRaw = float.PositiveInfinity;

            if (currentCandidateHint >= 0 && currentCandidateHint < count)
            {
                EvaluateCandidate(
                    currentCandidateHint,
                    qz,
                    standardized[currentCandidateHint],
                    meta[currentCandidateHint],
                    w32,
                    requiredTags,
                    forbiddenTags,
                    currentClipIndex,
                    currentTimeSeconds,
                    currentMirrored,
                    window,
                    bonus,
                    mirrorPenalty,
                    ref bestIndex,
                    ref bestAdjusted,
                    ref bestRaw);
            }
            if (currentCandidateHint >= -1 && currentCandidateHint + 1 < count)
            {
                var nextHint = currentCandidateHint + 1;
                EvaluateCandidate(
                    nextHint,
                    qz,
                    standardized[nextHint],
                    meta[nextHint],
                    w32,
                    requiredTags,
                    forbiddenTags,
                    currentClipIndex,
                    currentTimeSeconds,
                    currentMirrored,
                    window,
                    bonus,
                    mirrorPenalty,
                    ref bestIndex,
                    ref bestAdjusted,
                    ref bestRaw);
            }

            Span<int> stack = stackalloc int[64];
            var sp = 0;
            stack[sp++] = 0;

            while (sp > 0)
            {
                var nodeIdx = stack[--sp];
                ref readonly var node = ref nodes[nodeIdx];
                if (node.HasUsableFrames == 0)
                    continue;
                if ((node.AnyTagMask & requiredTags) != requiredTags)
                    continue;
                if ((node.AllTagMask & forbiddenTags) != 0u)
                    continue;

                var maxBonus = currentClipIndex >= 0 && currentClipIndex >= node.MinClipIndex && currentClipIndex <= node.MaxClipIndex ? bonus : 0f;
                var lb = BoxLowerBoundSquared(qz, node.Min, node.Max, w32);
                var minPossible = lb - maxBonus;
                if (minPossible < 0f)
                    minPossible = 0f;
                if (minPossible > bestAdjusted)
                    continue;

                if (node.LeftChild < 0)
                {
                    var end = node.FirstFrame + node.FrameCount;
                    if (end > count)
                        end = count;
                    for (var i = node.FirstFrame; i < end; i++)
                    {
                        EvaluateCandidate(
                            i,
                            qz,
                            standardized[i],
                            meta[i],
                            w32,
                            requiredTags,
                            forbiddenTags,
                            currentClipIndex,
                            currentTimeSeconds,
                            currentMirrored,
                            window,
                            bonus,
                            mirrorPenalty,
                            ref bestIndex,
                            ref bestAdjusted,
                            ref bestRaw);
                    }
                    continue;
                }

                var leftIdx = node.LeftChild;
                var rightIdx = node.RightChild;
                var lbLeft = LowerBoundWithClipBonus(qz, nodes[leftIdx], w32, currentClipIndex, bonus);
                var lbRight = LowerBoundWithClipBonus(qz, nodes[rightIdx], w32, currentClipIndex, bonus);

                if (lbLeft <= lbRight)
                {
                    if (lbRight <= bestAdjusted && sp < stack.Length)
                        stack[sp++] = rightIdx;
                    if (lbLeft <= bestAdjusted && sp < stack.Length)
                        stack[sp++] = leftIdx;
                }
                else
                {
                    if (lbLeft <= bestAdjusted && sp < stack.Length)
                        stack[sp++] = leftIdx;
                    if (lbRight <= bestAdjusted && sp < stack.Length)
                        stack[sp++] = rightIdx;
                }
            }

            if (bestIndex < 0)
                return default;

            var chosen = meta[bestIndex];
            return new MotionSearchResult
            {
                CandidateIndex = bestIndex,
                ClipIndex = chosen.ClipIndex,
                ClipTimeSeconds = chosen.ClipTimeSeconds,
                NormalizedPhase = chosen.NormalizedPhase,
                Cost = bestRaw,
                Flags = chosen.Flags,
                Found = 1
            };
        }

        static float LowerBoundWithClipBonus(
            in MotionFeature32 qz,
            in MotionBvhNode node,
            in MotionFeature32 w32,
            int currentClipIndex,
            float bonus)
        {
            if (node.HasUsableFrames == 0)
                return float.PositiveInfinity;
            var lb = BoxLowerBoundSquared(qz, node.Min, node.Max, w32);
            var maxBonus = currentClipIndex >= 0 && currentClipIndex >= node.MinClipIndex && currentClipIndex <= node.MaxClipIndex ? bonus : 0f;
            var res = lb - maxBonus;
            return res > 0f ? res : 0f;
        }

        static void EvaluateCandidate(
            int index,
            in MotionFeature32 qz,
            in MotionFeature32 cz,
            in MotionFrameMeta m,
            in MotionFeature32 w32,
            uint requiredTags,
            uint forbiddenTags,
            int currentClipIndex,
            float currentTimeSeconds,
            byte currentMirrored,
            float window,
            float bonus,
            float mirrorPenalty,
            ref int bestIndex,
            ref float bestAdjusted,
            ref float bestRaw)
        {
            if ((m.Flags & MotionFrameFlags.DoNotUse) != 0)
                return;
            if (!MotionMatch.MatchesTags(m.Tags, requiredTags, forbiddenTags))
                return;
            if (!MotionFeature32.IsFinite(cz))
                return;

            var rawCost = WeightedSquaredDistance(qz, cz, w32);
            if (!Scalar.IsFinite(rawCost))
                return;

            var candMirrored = (m.Flags & MotionFrameFlags.Mirrored) != 0 ? (byte)1 : (byte)0;
            var adjusted = rawCost + (candMirrored != 0 ? mirrorPenalty : 0f);
            if (currentClipIndex >= 0 && m.ClipIndex == currentClipIndex
                && candMirrored == currentMirrored
                && Scalar.IsFinite(currentTimeSeconds) && Scalar.IsFinite(m.ClipTimeSeconds))
            {
                var dt = m.ClipTimeSeconds - currentTimeSeconds;
                if (dt >= -0.02f && dt <= window + 0.04f)
                    adjusted = adjusted > bonus ? adjusted - bonus : 0f;
            }

            if (adjusted < bestAdjusted || (adjusted == bestAdjusted && (bestIndex < 0 || index < bestIndex)))
            {
                bestAdjusted = adjusted;
                bestRaw = rawCost;
                bestIndex = index;
            }
        }

        static Float2 Std2(Float2 v, Float2 mean, Float2 invStd) => new Float2(
            (Scalar.Finite(v.X) - mean.X) * invStd.X,
            (Scalar.Finite(v.Y) - mean.Y) * invStd.Y);

        static Float3 Std3(Float3 v, Float3 mean, Float3 invStd) => new Float3(
            (Scalar.Finite(v.X) - mean.X) * invStd.X,
            (Scalar.Finite(v.Y) - mean.Y) * invStd.Y,
            (Scalar.Finite(v.Z) - mean.Z) * invStd.Z);

        static float DistSq2(Float2 q, Float2 c, Float2 w)
        {
            var dx = q.X - c.X;
            var dy = q.Y - c.Y;
            return dx * dx * w.X + dy * dy * w.Y;
        }

        static float DistSq3(Float3 q, Float3 c, Float3 w)
        {
            var dx = q.X - c.X;
            var dy = q.Y - c.Y;
            var dz = q.Z - c.Z;
            return dx * dx * w.X + dy * dy * w.Y + dz * dz * w.Z;
        }

        static float BoxSq1(float q, float lo, float hi, float w)
        {
            var d = q < lo ? lo - q : (q > hi ? q - hi : 0f);
            return d * d * w;
        }

        static float BoxSq2(Float2 q, Float2 lo, Float2 hi, Float2 w) =>
            BoxSq1(q.X, lo.X, hi.X, w.X) + BoxSq1(q.Y, lo.Y, hi.Y, w.Y);

        static float BoxSq3(Float3 q, Float3 lo, Float3 hi, Float3 w) =>
            BoxSq1(q.X, lo.X, hi.X, w.X) + BoxSq1(q.Y, lo.Y, hi.Y, w.Y) + BoxSq1(q.Z, lo.Z, hi.Z, w.Z);

        static void ExpandMin(ref MotionFeature32 acc, in MotionFeature32 v)
        {
            acc.TrajPosNear = Min2(acc.TrajPosNear, v.TrajPosNear);
            acc.TrajPosMid = Min2(acc.TrajPosMid, v.TrajPosMid);
            acc.TrajPosFar = Min2(acc.TrajPosFar, v.TrajPosFar);
            acc.TrajDirNear = Min2(acc.TrajDirNear, v.TrajDirNear);
            acc.TrajDirMid = Min2(acc.TrajDirMid, v.TrajDirMid);
            acc.TrajDirFar = Min2(acc.TrajDirFar, v.TrajDirFar);
            acc.PlanarVelocity = Min2(acc.PlanarVelocity, v.PlanarVelocity);
            acc.LeftFootPos = Min3(acc.LeftFootPos, v.LeftFootPos);
            acc.LeftFootVel = Min3(acc.LeftFootVel, v.LeftFootVel);
            acc.RightFootPos = Min3(acc.RightFootPos, v.RightFootPos);
            acc.RightFootVel = Min3(acc.RightFootVel, v.RightFootVel);
            acc.HipVelocity = Min3(acc.HipVelocity, v.HipVelocity);
            acc.ChestDirection = Min3(acc.ChestDirection, v.ChestDirection);
        }

        static void ExpandMax(ref MotionFeature32 acc, in MotionFeature32 v)
        {
            acc.TrajPosNear = Max2(acc.TrajPosNear, v.TrajPosNear);
            acc.TrajPosMid = Max2(acc.TrajPosMid, v.TrajPosMid);
            acc.TrajPosFar = Max2(acc.TrajPosFar, v.TrajPosFar);
            acc.TrajDirNear = Max2(acc.TrajDirNear, v.TrajDirNear);
            acc.TrajDirMid = Max2(acc.TrajDirMid, v.TrajDirMid);
            acc.TrajDirFar = Max2(acc.TrajDirFar, v.TrajDirFar);
            acc.PlanarVelocity = Max2(acc.PlanarVelocity, v.PlanarVelocity);
            acc.LeftFootPos = Max3(acc.LeftFootPos, v.LeftFootPos);
            acc.LeftFootVel = Max3(acc.LeftFootVel, v.LeftFootVel);
            acc.RightFootPos = Max3(acc.RightFootPos, v.RightFootPos);
            acc.RightFootVel = Max3(acc.RightFootVel, v.RightFootVel);
            acc.HipVelocity = Max3(acc.HipVelocity, v.HipVelocity);
            acc.ChestDirection = Max3(acc.ChestDirection, v.ChestDirection);
        }

        static Float2 Min2(Float2 a, Float2 b) => new Float2(Scalar.Min(a.X, b.X), Scalar.Min(a.Y, b.Y));
        static Float2 Max2(Float2 a, Float2 b) => new Float2(Scalar.Max(a.X, b.X), Scalar.Max(a.Y, b.Y));
        static Float3 Min3(Float3 a, Float3 b) => new Float3(Scalar.Min(a.X, b.X), Scalar.Min(a.Y, b.Y), Scalar.Min(a.Z, b.Z));
        static Float3 Max3(Float3 a, Float3 b) => new Float3(Scalar.Max(a.X, b.X), Scalar.Max(a.Y, b.Y), Scalar.Max(a.Z, b.Z));

        static int WeightGroupOfChannel(int channel)
        {
            if (channel < 6)
                return 0;
            if (channel < 12)
                return 1;
            if (channel < 14)
                return 2;
            if (channel < 17 || (channel >= 20 && channel < 23))
                return 3;
            if (channel < 26)
                return 4;
            if (channel < 29)
                return 5;
            return 6;
        }

        static void ReadChannels(in MotionFeature32 f, Span<float> dst)
        {
            dst[0] = f.TrajPosNear.X; dst[1] = f.TrajPosNear.Y;
            dst[2] = f.TrajPosMid.X; dst[3] = f.TrajPosMid.Y;
            dst[4] = f.TrajPosFar.X; dst[5] = f.TrajPosFar.Y;
            dst[6] = f.TrajDirNear.X; dst[7] = f.TrajDirNear.Y;
            dst[8] = f.TrajDirMid.X; dst[9] = f.TrajDirMid.Y;
            dst[10] = f.TrajDirFar.X; dst[11] = f.TrajDirFar.Y;
            dst[12] = f.PlanarVelocity.X; dst[13] = f.PlanarVelocity.Y;
            dst[14] = f.LeftFootPos.X; dst[15] = f.LeftFootPos.Y; dst[16] = f.LeftFootPos.Z;
            dst[17] = f.LeftFootVel.X; dst[18] = f.LeftFootVel.Y; dst[19] = f.LeftFootVel.Z;
            dst[20] = f.RightFootPos.X; dst[21] = f.RightFootPos.Y; dst[22] = f.RightFootPos.Z;
            dst[23] = f.RightFootVel.X; dst[24] = f.RightFootVel.Y; dst[25] = f.RightFootVel.Z;
            dst[26] = f.HipVelocity.X; dst[27] = f.HipVelocity.Y; dst[28] = f.HipVelocity.Z;
            dst[29] = f.ChestDirection.X; dst[30] = f.ChestDirection.Y; dst[31] = f.ChestDirection.Z;
        }

        static void WriteChannels(ReadOnlySpan<float> src, out MotionFeature32 dst)
        {
            dst = new MotionFeature32
            {
                TrajPosNear = new Float2(src[0], src[1]),
                TrajPosMid = new Float2(src[2], src[3]),
                TrajPosFar = new Float2(src[4], src[5]),
                TrajDirNear = new Float2(src[6], src[7]),
                TrajDirMid = new Float2(src[8], src[9]),
                TrajDirFar = new Float2(src[10], src[11]),
                PlanarVelocity = new Float2(src[12], src[13]),
                LeftFootPos = new Float3(src[14], src[15], src[16]),
                LeftFootVel = new Float3(src[17], src[18], src[19]),
                RightFootPos = new Float3(src[20], src[21], src[22]),
                RightFootVel = new Float3(src[23], src[24], src[25]),
                HipVelocity = new Float3(src[26], src[27], src[28]),
                ChestDirection = new Float3(src[29], src[30], src[31])
            };
        }
    }
}
