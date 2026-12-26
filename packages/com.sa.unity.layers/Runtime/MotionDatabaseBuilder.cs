using System;
using SA.Animation;
using SA.Motion.Numerics;
using Unity.Collections;
using Unity.Entities;
using Unity.Mathematics;

namespace SA.Layers
{
    public struct MotionClipSpec
    {
        public int ClipIndex;
        public uint Tags;
        public byte AllowMirror;
        public byte Looping;
        public byte UseFallbackVelocity;
        public float2 FallbackPlanarVelocity;
        public float FallbackTurnRateRadians;
        public float ExcludeStartSeconds;
        public float ExcludeEndSeconds;

        public static MotionClipSpec Default(int clipIndex, bool looping = true, bool allowMirror = true, uint tags = 0u) => new MotionClipSpec
        {
            ClipIndex = clipIndex,
            Tags = tags,
            AllowMirror = allowMirror ? (byte)1 : (byte)0,
            Looping = looping ? (byte)1 : (byte)0
        };
    }

    public struct MotionDatabaseBuildSettings
    {
        public float SampleRateHz;
        public float3 Horizons;
        public int LeafSize;
        public MotionRigBones RigBones;
        public FootLockParams FootParams;
        public MotionDatabaseWeights DefaultWeights;

        public static MotionDatabaseBuildSettings Default => new MotionDatabaseBuildSettings
        {
            SampleRateHz = 30f,
            Horizons = new float3(0.2f, 0.4f, 0.6f),
            LeafSize = 16,
            RigBones = MotionRigBones.Invalid,
            FootParams = FootLockParams.Default,
            DefaultWeights = MotionDatabaseWeights.Default
        };
    }

    public struct PoseClipSpec
    {
        public int ClipIndex;
        public StandardPoseMainFlags MainFlags;
        public StandardPoseLimbFlags LimbFlags;
        public uint Tags;
        public byte EntryPointOnly;
    }

    public static class MotionDatabaseBuilder
    {
        public static readonly float3 DefaultHorizons = new float3(0.2f, 0.4f, 0.6f);

        public static float3 ResolveHorizons(in float3 horizons) =>
            math.all(math.isfinite(horizons)) && horizons.x > 0f && horizons.y > horizons.x && horizons.z > horizons.y
                ? horizons
                : DefaultHorizons;

        public static BlobAssetReference<MotionDatabaseBlob> Build(
            ref RigBlob rig,
            ReadOnlySpan<ClipAsset> clips,
            ReadOnlySpan<MotionClipSpec> specs,
            in MotionDatabaseBuildSettings settings,
            Allocator allocator)
        {
            var hz = settings.SampleRateHz > 1f ? settings.SampleRateHz : 30f;
            var dt = 1f / hz;
            var horizons = ResolveHorizons(settings.Horizons);
            var leafSize = settings.LeafSize > 0 ? settings.LeafSize : 16;
            var bones = settings.RigBones.PelvisBone >= 0 || settings.RigBones.LeftFootBone >= 0
                ? settings.RigBones
                : MotionPoseSampler.ResolveFromRigHashes(ref rig);
            var footCfg = settings.FootParams.SpeedLockThreshold > 0f ? settings.FootParams : FootLockParams.Default;
            var defWeights = settings.DefaultWeights.TrajectoryPosition > 0f || settings.DefaultWeights.FootPosition > 0f
                ? settings.DefaultWeights
                : MotionDatabaseWeights.Default;

            var canMirror = rig.Mirror.Length == rig.Bones.Length && rig.Bones.Length > 0;
            var rawList = new NativeList<MotionFeature32>(256, Allocator.Temp);
            var metaList = new NativeList<MotionFrameMeta>(256, Allocator.Temp);

            try
            {
                for (var s = 0; s < specs.Length; s++)
                {
                    var spec = specs[s];
                    if ((uint)spec.ClipIndex >= (uint)clips.Length || !clips[spec.ClipIndex].Value.IsCreated)
                        continue;

                    ref var clip = ref clips[spec.ClipIndex].Value.Value;
                    if (clip.RigId != rig.Id || clip.Duration <= 1e-4f || clip.FrameCount < 1)
                        continue;

                    var authoredMirror = clips[spec.ClipIndex].Mirror;
                    var passes = spec.AllowMirror != 0 && canMirror ? 2 : 1;
                    for (var pass = 0; pass < passes; pass++)
                    {
                        var playbackMirror = pass == 1;
                        var sampleMirror = canMirror && (playbackMirror != authoredMirror);
                        AppendClipFrames(ref rig, ref clip, spec, bones, footCfg, horizons, hz, dt, sampleMirror, playbackMirror, ref rawList, ref metaList);
                    }
                }

                var total = rawList.Length;
                var standardized = new NativeArray<MotionFeature32>(total, Allocator.Temp);
                var bvhCap = MotionDatabaseCore.MaxBvhNodes(total, leafSize);
                var bvhNodes = new NativeArray<MotionBvhNode>(math.max(1, bvhCap), Allocator.Temp);
                try
                {
                    var rawSpan = rawList.AsArray().AsReadOnlySpan();
                    var metaSpan = metaList.AsArray().AsReadOnlySpan();
                    MotionDatabaseCore.ComputeStats(rawSpan, metaSpan, out var mean, out var invStd);
                    MotionDatabaseCore.StandardizeAll(rawSpan, mean, invStd, standardized.AsSpan());
                    var nodeCount = total > 0
                        ? MotionDatabaseCore.BuildBvh(standardized.AsReadOnlySpan(), metaSpan, bvhNodes.AsSpan(), leafSize)
                        : 0;

                    using var builder = new BlobBuilder(Allocator.Temp);
                    ref var root = ref builder.ConstructRoot<MotionDatabaseBlob>();
                    root.Mean = mean;
                    root.InvStd = invStd;
                    root.Horizons = horizons;
                    root.RigBones = bones;
                    root.DefaultWeights = defWeights;

                    var legArr = builder.Allocate(ref root.Features, total);
                    var stdArr = builder.Allocate(ref root.StandardizedFeatures, total);
                    var metaArr = builder.Allocate(ref root.FrameMeta, total);
                    var bvhArr = builder.Allocate(ref root.BvhNodes, nodeCount);

                    for (var i = 0; i < total; i++)
                    {
                        var r = rawList[i];
                        var m = metaList[i];
                        stdArr[i] = standardized[i];
                        metaArr[i] = m;
                        legArr[i] = new MotionFeatureDescriptor
                        {
                            TrajPosNear = r.TrajPosNear,
                            TrajPosMid = r.TrajPosMid,
                            TrajPosFar = r.TrajPosFar,
                            TrajDirFar = r.TrajDirFar,
                            PlanarVelocity = r.PlanarVelocity,
                            LeftFootOffset = r.LeftFootPos,
                            RightFootOffset = r.RightFootPos,
                            HipVelocity = r.HipVelocity,
                            Tags = m.Tags,
                            ClipIndex = m.ClipIndex,
                            ClipTimeSeconds = m.ClipTimeSeconds,
                            NormalizedPhase = m.NormalizedPhase,
                            LeftFootPlanted = (byte)((m.Flags & MotionFrameFlags.LeftFootPlanted) != 0 ? 1 : 0),
                            RightFootPlanted = (byte)((m.Flags & MotionFrameFlags.RightFootPlanted) != 0 ? 1 : 0)
                        };
                    }

                    for (var i = 0; i < nodeCount; i++)
                        bvhArr[i] = bvhNodes[i];

                    return builder.CreateBlobAssetReference<MotionDatabaseBlob>(allocator);
                }
                finally
                {
                    if (standardized.IsCreated) standardized.Dispose();
                    if (bvhNodes.IsCreated) bvhNodes.Dispose();
                }
            }
            finally
            {
                if (rawList.IsCreated) rawList.Dispose();
                if (metaList.IsCreated) metaList.Dispose();
            }
        }

        static void AppendClipFrames(
            ref RigBlob rig,
            ref Clip clip,
            in MotionClipSpec spec,
            in MotionRigBones bones,
            in FootLockParams footCfg,
            in float3 horizons,
            float hz,
            float dt,
            bool sampleMirror,
            bool playbackMirror,
            ref NativeList<MotionFeature32> rawList,
            ref NativeList<MotionFrameMeta> metaList)
        {
            var duration = clip.Duration;
            var frameCount = math.max(1, (int)math.floor(duration * hz + 1e-4f));
            var lastClipFrame = math.max(0, clip.FrameCount - 1);
            var loop = spec.Looping != 0;
            if (!loop && (frameCount - 1) * dt < duration - 1e-4f)
                frameCount++;

            var rootStart = bones.RootBone >= 0
                ? MotionPoseSampler.SampleClipObjectPose(ref rig, ref clip, bones.RootBone, 0f, sampleMirror)
                : PoseAlgebra.Affine(BonePose.Identity);
            var rootMid = bones.RootBone >= 0
                ? MotionPoseSampler.SampleClipObjectPose(ref rig, ref clip, bones.RootBone, lastClipFrame * 0.5f, sampleMirror)
                : PoseAlgebra.Affine(BonePose.Identity);
            var rootEnd = bones.RootBone >= 0
                ? MotionPoseSampler.SampleClipObjectPose(ref rig, ref clip, bones.RootBone, lastClipFrame, sampleMirror)
                : PoseAlgebra.Affine(BonePose.Identity);

            var rootStartYaw = MotionPoseSampler.PlanarHeadingRadians(rootStart);
            var rootEndYaw = MotionPoseSampler.PlanarHeadingRadians(rootEnd);
            var loopDispLocal = MotionPoseSampler.ToPlanarRootLocal(rootEnd.c3, rootStart.c3, rootStartYaw);
            var midDispLocal = MotionPoseSampler.ToPlanarRootLocal(rootMid.c3, rootStart.c3, rootStartYaw);
            var loopYawDelta = TrajectoryMath.ShortestAngleDelta(rootStartYaw, rootEndYaw);
            var hasRootMotion = bones.RootBone >= 0 && spec.UseFallbackVelocity == 0
                && (math.lengthsq(new float2(loopDispLocal.X, loopDispLocal.Z)) > 1e-6f
                    || math.lengthsq(new float2(midDispLocal.X, midDispLocal.Z)) > 1e-6f
                    || math.abs(loopYawDelta) > 1e-3f);

            byte prevLeftPlanted = 0;
            byte prevRightPlanted = 0;

            for (var f = 0; f < frameCount; f++)
            {
                var t = math.clamp(f * dt, 0f, duration);
                var phase = duration > 1e-5f ? t / duration : 0f;
                var frameCur = phase * lastClipFrame;

                var forwardDiff = f == 0 && frameCount > 1;
                var hasDiff = forwardDiff || f > 0;
                var tOther = forwardDiff ? math.min(duration, dt) : math.max(0f, t - dt);
                var dtSample = math.max(1e-4f, math.abs(tOther - t));
                var frameOther = (tOther / duration) * lastClipFrame;
                var velSign = forwardDiff ? -1f : 1f;

                var rootCur = bones.RootBone >= 0
                    ? MotionPoseSampler.SampleClipObjectPose(ref rig, ref clip, bones.RootBone, frameCur, sampleMirror)
                    : PoseAlgebra.Affine(BonePose.Identity);
                var rootPosCur = bones.RootBone >= 0 ? rootCur.c3 : float3.zero;
                var rootYawCur = bones.RootBone >= 0 ? MotionPoseSampler.PlanarHeadingRadians(rootCur) : 0f;

                var lPos = Float3.Zero;
                var lVel = Float3.Zero;
                var lWorldY = 0f;
                var rPos = Float3.Zero;
                var rVel = Float3.Zero;
                var rWorldY = 0f;
                var hVel = Float3.Zero;
                var chestDir = new Float3(0f, 0f, 1f);

                if (bones.LeftFootBone >= 0)
                {
                    var mCur = MotionPoseSampler.SampleClipObjectPose(ref rig, ref clip, bones.LeftFootBone, frameCur, sampleMirror);
                    lWorldY = mCur.c3.y;
                    lPos = MotionPoseSampler.ToPlanarRootLocal(mCur.c3, rootPosCur, rootYawCur);
                    if (hasDiff)
                    {
                        var mOther = MotionPoseSampler.SampleClipObjectPose(ref rig, ref clip, bones.LeftFootBone, frameOther, sampleMirror);
                        var otherPos = MotionPoseSampler.ToPlanarRootLocal(mOther.c3, rootPosCur, rootYawCur);
                        lVel = (lPos - otherPos) * (velSign / dtSample);
                    }
                }
                if (bones.RightFootBone >= 0)
                {
                    var mCur = MotionPoseSampler.SampleClipObjectPose(ref rig, ref clip, bones.RightFootBone, frameCur, sampleMirror);
                    rWorldY = mCur.c3.y;
                    rPos = MotionPoseSampler.ToPlanarRootLocal(mCur.c3, rootPosCur, rootYawCur);
                    if (hasDiff)
                    {
                        var mOther = MotionPoseSampler.SampleClipObjectPose(ref rig, ref clip, bones.RightFootBone, frameOther, sampleMirror);
                        var otherPos = MotionPoseSampler.ToPlanarRootLocal(mOther.c3, rootPosCur, rootYawCur);
                        rVel = (rPos - otherPos) * (velSign / dtSample);
                    }
                }
                if (bones.PelvisBone >= 0)
                {
                    var mCur = MotionPoseSampler.SampleClipObjectPose(ref rig, ref clip, bones.PelvisBone, frameCur, sampleMirror);
                    var pCur = MotionPoseSampler.ToPlanarRootLocal(mCur.c3, rootPosCur, rootYawCur);
                    if (hasDiff)
                    {
                        var mOther = MotionPoseSampler.SampleClipObjectPose(ref rig, ref clip, bones.PelvisBone, frameOther, sampleMirror);
                        var pOther = MotionPoseSampler.ToPlanarRootLocal(mOther.c3, rootPosCur, rootYawCur);
                        hVel = (pCur - pOther) * (velSign / dtSample);
                    }
                }
                if (bones.ChestBone >= 0)
                {
                    var cMat = MotionPoseSampler.SampleClipObjectPose(ref rig, ref clip, bones.ChestBone, frameCur, sampleMirror);
                    var d = MotionPoseSampler.RotateDirToPlanarRootLocal(cMat.c2, rootYawCur);
                    var len = d.Length;
                    chestDir = len > 1e-4f ? d / len : new Float3(0f, 0f, 1f);
                }

                Float2 trajPosNear, trajPosMid, trajPosFar;
                Float2 trajDirNear, trajDirMid, trajDirFar;
                Float2 planarVel;

                if (hasRootMotion)
                {
                    SampleRootFuture(ref rig, ref clip, bones.RootBone, t, horizons.x, loop, rootPosCur, rootYawCur, rootStart.c3, rootStartYaw, loopDispLocal, loopYawDelta, sampleMirror, out trajPosNear, out trajDirNear);
                    SampleRootFuture(ref rig, ref clip, bones.RootBone, t, horizons.y, loop, rootPosCur, rootYawCur, rootStart.c3, rootStartYaw, loopDispLocal, loopYawDelta, sampleMirror, out trajPosMid, out trajDirMid);
                    SampleRootFuture(ref rig, ref clip, bones.RootBone, t, horizons.z, loop, rootPosCur, rootYawCur, rootStart.c3, rootStartYaw, loopDispLocal, loopYawDelta, sampleMirror, out trajPosFar, out trajDirFar);

                    if (hasDiff)
                    {
                        var rootOther = MotionPoseSampler.SampleClipObjectPose(ref rig, ref clip, bones.RootBone, frameOther, sampleMirror);
                        var rootDelta = MotionPoseSampler.ToPlanarRootLocal(rootOther.c3, rootPosCur, rootYawCur);
                        planarVel = new Float2(-rootDelta.X * (velSign / dtSample), -rootDelta.Z * (velSign / dtSample));
                    }
                    else
                    {
                        planarVel = Float2.Zero;
                    }
                }
                else
                {
                    var v = spec.FallbackPlanarVelocity;
                    var w = spec.FallbackTurnRateRadians;
                    if (sampleMirror)
                    {
                        v.x = -v.x;
                        w = -w;
                    }
                    planarVel = new Float2(v.x, v.y);
                    SynthesizeArcFuture(planarVel, w, horizons.x, out trajPosNear, out trajDirNear);
                    SynthesizeArcFuture(planarVel, w, horizons.y, out trajPosMid, out trajDirMid);
                    SynthesizeArcFuture(planarVel, w, horizons.z, out trajPosFar, out trajDirFar);
                    if (math.lengthsq(new float2(hVel.X, hVel.Z)) < 1e-5f)
                        hVel = new Float3(planarVel.X, hVel.Y, planarVel.Y);
                }

                var flags = playbackMirror ? MotionFrameFlags.Mirrored : MotionFrameFlags.None;
                if (!loop)
                    flags |= MotionFrameFlags.NonLooping;
                var hasGroundRoot = bones.RootBone >= 0 && bones.RootBone != bones.PelvisBone;
                if (bones.LeftFootBone >= 0)
                {
                    var leftSpeed = hasRootMotion
                        ? lVel.Length
                        : new Float3(lVel.X + planarVel.X, lVel.Y, lVel.Z + planarVel.Y).Length;
                    var leftHeight = hasGroundRoot ? lPos.Y : lWorldY;
                    var leftPlanted = FootLockMath.DetectContact(leftSpeed, leftHeight, prevLeftPlanted, footCfg);
                    prevLeftPlanted = leftPlanted;
                    if (leftPlanted != 0)
                        flags |= MotionFrameFlags.LeftFootPlanted;
                }
                if (bones.RightFootBone >= 0)
                {
                    var rightSpeed = hasRootMotion
                        ? rVel.Length
                        : new Float3(rVel.X + planarVel.X, rVel.Y, rVel.Z + planarVel.Y).Length;
                    var rightHeight = hasGroundRoot ? rPos.Y : rWorldY;
                    var rightPlanted = FootLockMath.DetectContact(rightSpeed, rightHeight, prevRightPlanted, footCfg);
                    prevRightPlanted = rightPlanted;
                    if (rightPlanted != 0)
                        flags |= MotionFrameFlags.RightFootPlanted;
                }
                if (!loop && ((spec.ExcludeStartSeconds > 0f && t < spec.ExcludeStartSeconds)
                    || (spec.ExcludeEndSeconds > 0f && t > duration - spec.ExcludeEndSeconds)))
                {
                    flags |= MotionFrameFlags.DoNotUse;
                }

                rawList.Add(new MotionFeature32
                {
                    TrajPosNear = trajPosNear,
                    TrajPosMid = trajPosMid,
                    TrajPosFar = trajPosFar,
                    TrajDirNear = trajDirNear,
                    TrajDirMid = trajDirMid,
                    TrajDirFar = trajDirFar,
                    PlanarVelocity = planarVel,
                    LeftFootPos = lPos,
                    LeftFootVel = lVel,
                    RightFootPos = rPos,
                    RightFootVel = rVel,
                    HipVelocity = hVel,
                    ChestDirection = chestDir
                });

                metaList.Add(new MotionFrameMeta
                {
                    ClipIndex = spec.ClipIndex,
                    ClipTimeSeconds = t,
                    NormalizedPhase = phase,
                    Tags = spec.Tags,
                    Flags = flags
                });
            }
        }

        static void SampleRootFuture(
            ref RigBlob rig,
            ref Clip clip,
            int rootBone,
            float curTime,
            float offset,
            bool loop,
            in float3 rootPosCur,
            float rootYawCur,
            in float3 rootStartPos,
            float rootStartYaw,
            in Float3 loopDispLocal,
            float loopYawDelta,
            bool mirror,
            out Float2 outPos,
            out Float2 outDir)
        {
            var duration = clip.Duration;
            var lastClipFrame = math.max(0, clip.FrameCount - 1);
            var targetTime = curTime + offset;
            float3 worldFut;
            float yawFut;

            if (loop && targetTime >= duration)
            {
                var cycles = (int)math.floor(targetTime / duration);
                var rem = targetTime - cycles * duration;
                var remMat = MotionPoseSampler.SampleClipObjectPose(ref rig, ref clip, rootBone, (rem / duration) * lastClipFrame, mirror);
                var remLocal = MotionPoseSampler.ToPlanarRootLocal(remMat.c3, rootStartPos, rootStartYaw);
                var remYaw = TrajectoryMath.ShortestAngleDelta(rootStartYaw, MotionPoseSampler.PlanarHeadingRadians(remMat));

                var accPos = float3.zero;
                var accYaw = rootStartYaw;
                for (var c = 0; c < cycles; c++)
                {
                    var s = math.sin(accYaw);
                    var cs = math.cos(accYaw);
                    accPos += new float3(loopDispLocal.X * cs + loopDispLocal.Z * s, loopDispLocal.Y, -loopDispLocal.X * s + loopDispLocal.Z * cs);
                    accYaw = TrajectoryMath.WrapAngle(accYaw + loopYawDelta);
                }
                var sr = math.sin(accYaw);
                var cr = math.cos(accYaw);
                worldFut = rootStartPos + accPos + new float3(remLocal.X * cr + remLocal.Z * sr, remLocal.Y, -remLocal.X * sr + remLocal.Z * cr);
                yawFut = TrajectoryMath.WrapAngle(accYaw + remYaw);
            }
            else if (targetTime > duration)
            {
                var matEnd = MotionPoseSampler.SampleClipObjectPose(ref rig, ref clip, rootBone, lastClipFrame, mirror);
                var prevT = math.max(0f, duration - 0.05f);
                var matPrev = MotionPoseSampler.SampleClipObjectPose(ref rig, ref clip, rootBone, (prevT / duration) * lastClipFrame, mirror);
                var dt = math.max(1e-3f, duration - prevT);
                var extra = targetTime - duration;
                var endVel = (matEnd.c3 - matPrev.c3) / dt;
                yawFut = MotionPoseSampler.PlanarHeadingRadians(matEnd);
                var yawRate = TrajectoryMath.ShortestAngleDelta(MotionPoseSampler.PlanarHeadingRadians(matPrev), yawFut) / dt;
                worldFut = matEnd.c3 + endVel * extra;
                yawFut = TrajectoryMath.WrapAngle(yawFut + yawRate * extra);
            }
            else
            {
                var matFut = MotionPoseSampler.SampleClipObjectPose(ref rig, ref clip, rootBone, (targetTime / duration) * lastClipFrame, mirror);
                worldFut = matFut.c3;
                yawFut = MotionPoseSampler.PlanarHeadingRadians(matFut);
            }

            var relPos = MotionPoseSampler.ToPlanarRootLocal(worldFut, rootPosCur, rootYawCur);
            outPos = new Float2(relPos.X, relPos.Z);
            outDir = TrajectoryMath.PlanarDirection(TrajectoryMath.ShortestAngleDelta(rootYawCur, yawFut));
        }

        static void SynthesizeArcFuture(in Float2 localVel, float turnRateRadians, float horizon, out Float2 outPos, out Float2 outDir)
        {
            var angle = turnRateRadians * horizon;
            outDir = TrajectoryMath.PlanarDirection(angle);
            if (math.abs(turnRateRadians) < 1e-4f)
            {
                outPos = new Float2(localVel.X * horizon, localVel.Y * horizon);
                return;
            }
            var midAngle = angle * 0.5f;
            var s = math.sin(midAngle);
            var c = math.cos(midAngle);
            var vx = localVel.X * c + localVel.Y * s;
            var vz = -localVel.X * s + localVel.Y * c;
            outPos = new Float2(vx * horizon, vz * horizon);
        }
    }

    public static class PoseDatabaseBuilder
    {
        public static BlobAssetReference<PoseDatabaseBlob> Build(
            ref RigBlob rig,
            ReadOnlySpan<ClipAsset> clips,
            ReadOnlySpan<PoseClipSpec> specs,
            ReadOnlySpan<int> boneIndices,
            float sampleRateHz,
            Allocator allocator)
        {
            var hz = sampleRateHz > 1f ? sampleRateHz : 30f;
            var dt = 1f / hz;
            var sampledBones = math.min(boneIndices.Length, PoseFeature14.MaxBones);
            var canMirror = rig.Mirror.Length == rig.Bones.Length && rig.Bones.Length > 0;
            var list = new NativeList<PoseFeature14>(64, Allocator.Temp);

            try
            {
                for (var s = 0; s < specs.Length; s++)
                {
                    var spec = specs[s];
                    if ((uint)spec.ClipIndex >= (uint)clips.Length || !clips[spec.ClipIndex].Value.IsCreated)
                        continue;

                    ref var clip = ref clips[spec.ClipIndex].Value.Value;
                    if (clip.RigId != rig.Id || clip.Duration <= 1e-4f || clip.FrameCount < 1)
                        continue;

                    var sampleMirror = canMirror && clips[spec.ClipIndex].Mirror;
                    var lastClipFrame = math.max(0, clip.FrameCount - 1);
                    var count = spec.EntryPointOnly != 0 ? 1 : math.max(1, (int)math.floor(clip.Duration * hz + 1e-4f));
                    for (var f = 0; f < count; f++)
                    {
                        var t = math.clamp(f * dt, 0f, clip.Duration);
                        var phase = t / clip.Duration;
                        var frame = phase * lastClipFrame;
                        var framePrev = math.max(0f, (t - dt) / clip.Duration * lastClipFrame);
                        var dtPrev = math.max(1e-4f, t - math.max(0f, t - dt));

                        var rootBone = sampledBones > 0 && boneIndices[0] >= 0 ? boneIndices[0] : 0;
                        var rootMat = MotionPoseSampler.SampleClipObjectPose(ref rig, ref clip, rootBone, frame, sampleMirror);
                        var rootPos = rootMat.c3;
                        var rootYaw = MotionPoseSampler.PlanarHeadingRadians(rootMat);

                        var entry = new PoseFeature14
                        {
                            BoneCount = (byte)sampledBones,
                            HasVelocities = (byte)(f > 0 ? 1 : 0),
                            MainFlags = spec.MainFlags,
                            LimbFlags = spec.LimbFlags,
                            ClipIndex = spec.ClipIndex,
                            ClipTimeSeconds = t,
                            NormalizedPhase = phase,
                            Tags = spec.Tags
                        };

                        for (var b = 0; b < sampledBones; b++)
                        {
                            var bIdx = boneIndices[b];
                            if ((uint)bIdx >= (uint)rig.Bones.Length)
                                continue;
                            var matCur = MotionPoseSampler.SampleClipObjectPose(ref rig, ref clip, bIdx, frame, sampleMirror);
                            var relCur = MotionPoseSampler.ToPlanarRootLocal(matCur.c3, rootPos, rootYaw);
                            entry.SetPosition(b, relCur);
                            if (f > 0)
                            {
                                var matPrev = MotionPoseSampler.SampleClipObjectPose(ref rig, ref clip, bIdx, framePrev, sampleMirror);
                                var relPrev = MotionPoseSampler.ToPlanarRootLocal(matPrev.c3, rootPos, rootYaw);
                                entry.SetVelocity(b, (relCur - relPrev) / dtPrev);
                            }
                        }

                        list.Add(entry);
                    }
                }

                using var builder = new BlobBuilder(Allocator.Temp);
                ref var root = ref builder.ConstructRoot<PoseDatabaseBlob>();
                var entries = builder.Allocate(ref root.Entries, list.Length);
                for (var i = 0; i < list.Length; i++)
                    entries[i] = list[i];
                var bArr = builder.Allocate(ref root.BoneIndices, sampledBones);
                for (var i = 0; i < sampledBones; i++)
                    bArr[i] = boneIndices[i];
                return builder.CreateBlobAssetReference<PoseDatabaseBlob>(allocator);
            }
            finally
            {
                if (list.IsCreated) list.Dispose();
            }
        }
    }
}
