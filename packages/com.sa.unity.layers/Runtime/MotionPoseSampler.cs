using System;
using SA.Animation;
using SA.Motion.Numerics;
using Unity.Collections;
using Unity.Mathematics;

namespace SA.Layers
{
    public static class MotionPoseSampler
    {
        public static float3x4 SampleClipObjectPose(ref RigBlob rig, ref Clip clip, int boneIndex, float frame, bool mirror)
        {
            if ((uint)boneIndex >= (uint)rig.Bones.Length)
                return PoseAlgebra.Affine(BonePose.Identity);

            Span<int> chain = stackalloc int[64];
            var count = 0;
            var cursor = boneIndex;
            while (cursor >= 0 && cursor < rig.Bones.Length && count < 64)
            {
                chain[count++] = cursor;
                cursor = rig.Bones[cursor].Parent;
            }

            var boneCount = rig.Bones.Length;
            var hasMirror = mirror && rig.Mirror.Length == boneCount;
            var result = PoseAlgebra.Affine(BonePose.Identity);
            for (var i = count - 1; i >= 0; i--)
            {
                var b = chain[i];
                var src = hasMirror ? Mirroring.Source(ref rig, b) : -1;
                var local = src < 0
                    ? Sampling.At(ref clip, boneCount, b, frame)
                    : Mirroring.Apply(rig.Mirror[b], Sampling.At(ref clip, boneCount, src, frame));
                result = PoseAlgebra.Mul(result, PoseAlgebra.Affine(local));
            }
            return result;
        }

        public static float3x4 SampleLiveObjectPose(
            ref RigBlob rig,
            ReadOnlySpan<ClipAsset> clips,
            ReadOnlySpan<MaskAsset> masks,
            ReadOnlySpan<ClipState> states,
            int boneIndex)
        {
            if ((uint)boneIndex >= (uint)rig.Bones.Length)
                return PoseAlgebra.Affine(BonePose.Identity);

            Span<int> chain = stackalloc int[64];
            var count = 0;
            var cursor = boneIndex;
            while (cursor >= 0 && cursor < rig.Bones.Length && count < 64)
            {
                chain[count++] = cursor;
                cursor = rig.Bones[cursor].Parent;
            }

            var result = PoseAlgebra.Affine(BonePose.Identity);
            for (var i = count - 1; i >= 0; i--)
            {
                var b = chain[i];
                var local = Evaluation.Bone(ref rig, clips, masks, states, b);
                result = PoseAlgebra.Mul(result, PoseAlgebra.Affine(local));
            }
            return result;
        }

        public static float PlanarHeadingRadians(in float3x4 matrix)
        {
            var fx = matrix.c2.x;
            var fz = matrix.c2.z;
            if (fx * fx + fz * fz > 1e-6f)
                return math.atan2(fx, fz);
            var ux = matrix.c1.x;
            var uz = matrix.c1.z;
            if (ux * ux + uz * uz > 1e-6f)
                return math.atan2(ux, uz);
            return 0f;
        }

        public static Float3 ToPlanarRootLocal(in float3 point, in float3 rootPos, float rootHeadingRadians)
        {
            var dx = point.x - rootPos.x;
            var dy = point.y - rootPos.y;
            var dz = point.z - rootPos.z;
            var c = math.cos(rootHeadingRadians);
            var s = math.sin(rootHeadingRadians);
            return new Float3(dx * c - dz * s, dy, dx * s + dz * c);
        }

        public static Float3 RotateDirToPlanarRootLocal(in float3 dir, float rootHeadingRadians)
        {
            var c = math.cos(rootHeadingRadians);
            var s = math.sin(rootHeadingRadians);
            return new Float3(dir.x * c - dir.z * s, dir.y, dir.x * s + dir.z * c);
        }

        public static void SampleLivePoseFeatures(
            ref RigBlob rig,
            ReadOnlySpan<ClipAsset> clips,
            ReadOnlySpan<MaskAsset> masks,
            ReadOnlySpan<ClipState> states,
            in MotionRigBones bones,
            float sampleDt,
            out Float3 leftFootPos,
            out Float3 leftFootVel,
            out Float3 rightFootPos,
            out Float3 rightFootVel,
            out Float3 hipVel,
            out Float3 chestDir)
        {
            leftFootPos = Float3.Zero;
            leftFootVel = Float3.Zero;
            rightFootPos = Float3.Zero;
            rightFootVel = Float3.Zero;
            hipVel = Float3.Zero;
            chestDir = new Float3(0f, 0f, 1f);

            if (rig.Bones.Length == 0 || states.Length == 0)
                return;

            var rootMat = bones.RootBone >= 0
                ? SampleLiveObjectPose(ref rig, clips, masks, states, bones.RootBone)
                : PoseAlgebra.Affine(BonePose.Identity);
            var rootPos = bones.RootBone >= 0 ? rootMat.c3 : float3.zero;
            var rootYaw = bones.RootBone >= 0 ? PlanarHeadingRadians(rootMat) : 0f;

            var lCurMat = bones.LeftFootBone >= 0
                ? SampleLiveObjectPose(ref rig, clips, masks, states, bones.LeftFootBone)
                : PoseAlgebra.Affine(BonePose.Identity);
            var rCurMat = bones.RightFootBone >= 0
                ? SampleLiveObjectPose(ref rig, clips, masks, states, bones.RightFootBone)
                : PoseAlgebra.Affine(BonePose.Identity);
            var pCurMat = bones.PelvisBone >= 0
                ? SampleLiveObjectPose(ref rig, clips, masks, states, bones.PelvisBone)
                : PoseAlgebra.Affine(BonePose.Identity);

            if (bones.LeftFootBone >= 0)
                leftFootPos = ToPlanarRootLocal(lCurMat.c3, rootPos, rootYaw);
            if (bones.RightFootBone >= 0)
                rightFootPos = ToPlanarRootLocal(rCurMat.c3, rootPos, rootYaw);

            if (bones.ChestBone >= 0)
            {
                var cMat = SampleLiveObjectPose(ref rig, clips, masks, states, bones.ChestBone);
                var dir = RotateDirToPlanarRootLocal(cMat.c2, rootYaw);
                var len = dir.Length;
                chestDir = len > 1e-4f ? dir / len : new Float3(0f, 0f, 1f);
            }

            var dt = sampleDt > 1e-4f ? sampleDt : 1f / 30f;
            var prevCount = math.min(states.Length, 16);
            var useForward = false;
            for (var i = 0; i < prevCount; i++)
            {
                var st = states[i];
                if (st.Layer == 0 && !st.Clip.IsNone && st.Clip.Index < clips.Length && clips[st.Clip.Index].Value.IsCreated)
                {
                    var dur = clips[st.Clip.Index].Value.Value.Duration;
                    if (dur > 1e-4f)
                    {
                        var rate = st.Synced ? Playback.SyncedRate(clips, states, st.Layer) : Playback.Rate(clips, st);
                        var dPhase = math.abs(rate * dt);
                        if (Sampling.Shape(st.Phase, st.Wrap) < dPhase)
                            useForward = true;
                        break;
                    }
                }
            }

            Span<ClipState> otherStates = stackalloc ClipState[prevCount];
            for (var i = 0; i < prevCount; i++)
            {
                var st = states[i];
                if (!st.Clip.IsNone && st.Clip.Index < clips.Length && clips[st.Clip.Index].Value.IsCreated)
                {
                    var dur = clips[st.Clip.Index].Value.Value.Duration;
                    if (dur > 1e-4f)
                    {
                        var rate = st.Synced ? Playback.SyncedRate(clips, states, st.Layer) : Playback.Rate(clips, st);
                        var dPhase = rate * dt;
                        if (useForward)
                        {
                            st.Phase = math.saturate(Sampling.Shape(st.Phase, st.Wrap) + dPhase);
                            st.Wrap = global::SA.Wrap.Clamp;
                        }
                        else
                        {
                            st.Phase = Sampling.Wrapped(st.Phase - dPhase, st.Wrap);
                        }
                    }
                }
                otherStates[i] = st;
            }

            var velSign = useForward ? -1f : 1f;
            var scaledInvDt = velSign / dt;
            if (bones.LeftFootBone >= 0)
            {
                var lOtherMat = SampleLiveObjectPose(ref rig, clips, masks, otherStates, bones.LeftFootBone);
                var lOtherPos = ToPlanarRootLocal(lOtherMat.c3, rootPos, rootYaw);
                leftFootVel = (leftFootPos - lOtherPos) * scaledInvDt;
            }
            if (bones.RightFootBone >= 0)
            {
                var rOtherMat = SampleLiveObjectPose(ref rig, clips, masks, otherStates, bones.RightFootBone);
                var rOtherPos = ToPlanarRootLocal(rOtherMat.c3, rootPos, rootYaw);
                rightFootVel = (rightFootPos - rOtherPos) * scaledInvDt;
            }
            if (bones.PelvisBone >= 0)
            {
                var pCurPos = ToPlanarRootLocal(pCurMat.c3, rootPos, rootYaw);
                var pOtherMat = SampleLiveObjectPose(ref rig, clips, masks, otherStates, bones.PelvisBone);
                var pOtherPos = ToPlanarRootLocal(pOtherMat.c3, rootPos, rootYaw);
                hipVel = (pCurPos - pOtherPos) * scaledInvDt;
            }
        }

        public static MotionRigBones ResolveFromRigHashes(ref RigBlob rig)
        {
            var bones = MotionRigBones.Invalid;
            if (rig.Bones.Length == 0)
                return bones;

            bones.RootBone = FirstMatch(ref rig, new FixedString64Bytes("Root"), new FixedString64Bytes("Hips"), new FixedString64Bytes("Pelvis"));
            bones.PelvisBone = FirstMatch(ref rig, new FixedString64Bytes("Hips"), new FixedString64Bytes("Pelvis"), default);
            bones.LeftFootBone = FirstMatch(ref rig, new FixedString64Bytes("LeftFoot"), new FixedString64Bytes("L_Foot"), new FixedString64Bytes("Foot_L"));
            bones.RightFootBone = FirstMatch(ref rig, new FixedString64Bytes("RightFoot"), new FixedString64Bytes("R_Foot"), new FixedString64Bytes("Foot_R"));
            bones.ChestBone = FirstMatch(ref rig, new FixedString64Bytes("Chest"), new FixedString64Bytes("UpperChest"), new FixedString64Bytes("Spine2"));
            if (bones.ChestBone < 0)
                bones.ChestBone = FirstMatch(ref rig, new FixedString64Bytes("Spine1"), new FixedString64Bytes("Spine"), default);
            return bones;
        }

        public static MotionRigBones ResolveFromNames(ref RigBlob rig, ReadOnlySpan<FixedString64Bytes> boneNames)
        {
            var bones = ResolveFromRigHashes(ref rig);
            var n = math.min(rig.Bones.Length, boneNames.Length);
            for (var i = 0; i < n; i++)
            {
                var name = boneNames[i].ToString();
                if (string.IsNullOrEmpty(name))
                    continue;
                if (bones.RootBone < 0 && ContainsIgnoreCase(name, "root") && rig.Bones[i].Parent < 0)
                    bones.RootBone = i;
                if (bones.PelvisBone < 0 && (ContainsIgnoreCase(name, "pelvis") || ContainsIgnoreCase(name, "hips")))
                    bones.PelvisBone = i;
                if (bones.LeftFootBone < 0 && IsFootName(name, true))
                    bones.LeftFootBone = i;
                if (bones.RightFootBone < 0 && IsFootName(name, false))
                    bones.RightFootBone = i;
                if (bones.ChestBone < 0 && (ContainsIgnoreCase(name, "upperchest") || ContainsIgnoreCase(name, "chest") || ContainsIgnoreCase(name, "spine2") || ContainsIgnoreCase(name, "spine3")))
                    bones.ChestBone = i;
            }
            if (bones.RootBone < 0 && rig.Bones.Length > 0)
                bones.RootBone = 0;
            return bones;
        }

        static int FirstMatch(ref RigBlob rig, in FixedString64Bytes a, in FixedString64Bytes b, in FixedString64Bytes c)
        {
            if (a.Length > 0)
            {
                var i = Names.Bone(ref rig, a);
                if (i >= 0) return i;
            }
            if (b.Length > 0)
            {
                var i = Names.Bone(ref rig, b);
                if (i >= 0) return i;
            }
            if (c.Length > 0)
            {
                var i = Names.Bone(ref rig, c);
                if (i >= 0) return i;
            }
            return -1;
        }

        static bool IsFootName(string name, bool left)
        {
            if (!ContainsIgnoreCase(name, "foot"))
                return false;
            if (ContainsIgnoreCase(name, "toe") || ContainsIgnoreCase(name, "ball") || ContainsIgnoreCase(name, "roll"))
                return false;
            return left
                ? ContainsIgnoreCase(name, "left") || ContainsIgnoreCase(name, "_l") || ContainsIgnoreCase(name, ".l")
                : ContainsIgnoreCase(name, "right") || ContainsIgnoreCase(name, "_r") || ContainsIgnoreCase(name, ".r");
        }

        static bool ContainsIgnoreCase(string haystack, string needle) =>
            haystack.IndexOf(needle, StringComparison.OrdinalIgnoreCase) >= 0;
    }
}
