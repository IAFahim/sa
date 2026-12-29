using System;
using SA.Animation;
using Unity.Collections;
using Unity.Entities;

namespace SA
{
    public static class Names
    {
        public static unsafe uint Hash(in FixedString64Bytes name)
        {
            var copy = name;
            return xxHash3.Hash64(copy.GetUnsafePtr(), copy.Length).x;
        }

        public static ClipId Clip(ReadOnlySpan<ClipAsset> clips, uint nameHash)
        {
            for (var i = 0; i < clips.Length && i < ushort.MaxValue; i++)
                if (clips[i].Value.IsCreated && (clips[i].NameHash != 0 ? clips[i].NameHash : clips[i].Value.Value.NameHash) == nameHash)
                    return new ClipId((ushort)i);
            return ClipId.None;
        }

        public static ClipId Clip(ReadOnlySpan<ClipAsset> clips, in FixedString64Bytes name) => Clip(clips, Hash(name));

        public static ClipId Clip(in DynamicBuffer<ClipAsset> clips, in FixedString64Bytes name) => Clip(clips.AsNativeArray().AsReadOnlySpan(), name);

        public static unsafe MaskId ResolveMask(in DynamicBuffer<MaskAsset> masks, LayerMaskMode mode)
        {
            if (mode == LayerMaskMode.FullBody)
                return MaskId.Full;
            if (!masks.IsCreated || masks.Length == 0)
            {
                UnityEngine.Debug.LogWarning("SA: Requested LayerMaskMode mask is missing because the character has no MaskAsset buffer.");
                return MaskId.None;
            }

            var buf = stackalloc byte[10];
            int len;
            switch (mode)
            {
                case LayerMaskMode.UpperBody:
                    len = 9;
                    buf[0] = (byte)'U'; buf[1] = (byte)'p'; buf[2] = (byte)'p'; buf[3] = (byte)'e'; buf[4] = (byte)'r';
                    buf[5] = (byte)'B'; buf[6] = (byte)'o'; buf[7] = (byte)'d'; buf[8] = (byte)'y';
                    break;
                case LayerMaskMode.ArmsOnly:
                    len = 8;
                    buf[0] = (byte)'A'; buf[1] = (byte)'r'; buf[2] = (byte)'m'; buf[3] = (byte)'s';
                    buf[4] = (byte)'O'; buf[5] = (byte)'n'; buf[6] = (byte)'l'; buf[7] = (byte)'y';
                    break;
                case LayerMaskMode.HeadFace:
                    len = 8;
                    buf[0] = (byte)'H'; buf[1] = (byte)'e'; buf[2] = (byte)'a'; buf[3] = (byte)'d';
                    buf[4] = (byte)'F'; buf[5] = (byte)'a'; buf[6] = (byte)'c'; buf[7] = (byte)'e';
                    break;
                case LayerMaskMode.SpineAndUp:
                    len = 10;
                    buf[0] = (byte)'S'; buf[1] = (byte)'p'; buf[2] = (byte)'i'; buf[3] = (byte)'n'; buf[4] = (byte)'e';
                    buf[5] = (byte)'A'; buf[6] = (byte)'n'; buf[7] = (byte)'d'; buf[8] = (byte)'U'; buf[9] = (byte)'p';
                    break;
                default:
                    UnityEngine.Debug.LogWarning("SA: Requested LayerMaskMode mask is unsupported.");
                    return MaskId.None;
            }

            var hash = xxHash3.Hash64(buf, len).x;
            var found = Mask(masks.AsNativeArray().AsReadOnlySpan(), hash);
            if (found.IsNone)
                UnityEngine.Debug.LogWarning("SA: Requested LayerMaskMode mask was not found on this character rig.");
            return found;
        }

        public static MaskId Mask(ReadOnlySpan<MaskAsset> masks, uint nameHash)
        {
            for (var i = 0; i < masks.Length && i < ushort.MaxValue; i++)
                if (masks[i].Value.IsCreated && masks[i].Value.Value.NameHash == nameHash)
                    return new MaskId((ushort)i);
            return MaskId.None;
        }

        public static MaskId Mask(ReadOnlySpan<MaskAsset> masks, in FixedString64Bytes name) => Mask(masks, Hash(name));

        public static MaskId Mask(in DynamicBuffer<MaskAsset> masks, in FixedString64Bytes name) => Mask(masks.AsNativeArray().AsReadOnlySpan(), name);

        public static int Bone(ref RigBlob rig, in FixedString64Bytes name)
        {
            var hash = Hash(name);
            for (var i = 0; i < rig.Bones.Length; i++)
                if (rig.Bones[i].NameHash == hash)
                    return i;
            return -1;
        }

        public static ClipId ClipAt(ReadOnlySpan<ClipAsset> clips, int index) =>
            index >= 0 && index < clips.Length && index < ushort.MaxValue ? new ClipId((ushort)index) : ClipId.None;

        public static MaskId MaskAt(ReadOnlySpan<MaskAsset> masks, int index) =>
            index >= 0 && index < masks.Length && index < ushort.MaxValue ? new MaskId((ushort)index) : MaskId.None;
    }
}
