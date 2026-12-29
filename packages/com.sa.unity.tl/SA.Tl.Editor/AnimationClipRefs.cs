using System.Linq;
using UnityEditor;
using UnityEngine;

namespace SA.Tl.Editor
{
    public static class AnimationClipRefs
    {
        public const float FirstBlendSeconds = 0.25f;
        public const float FirstWeight = 1f;

        public static AnimationClipRef Of(AnimationClip clip)
        {
            if (clip == null || !AssetDatabase.TryGetGUIDAndLocalFileIdentifier(clip, out string guid, out long localId))
                return default;
#if SA_TL_ECS && SA_TL_MOTION
            var asset = new Unity.Entities.Hash128(guid).Value;
#else
            var asset = new Unity.Mathematics.uint4(Word(0), Word(8), Word(16), Word(24));

            uint Word(int start)
            {
                uint word = 0;
                for (var i = 7; i >= 0; i--)
                    word = (word << 4) | (uint)"0123456789abcdef".IndexOf(guid[start + i]);
                return word;
            }
#endif
            return new AnimationClipRef { AssetX = asset.x, AssetY = asset.y, AssetZ = asset.z, AssetW = asset.w, LocalId = localId, Loops = clip.isLooping };
        }

#if SA_TL_ECS && SA_TL_MOTION
        public static ClipSource SourceOf(AnimationClip clip)
        {
            var reference = Of(clip);
            return new ClipSource { AssetX = reference.AssetX, AssetY = reference.AssetY, AssetZ = reference.AssetZ, AssetW = reference.AssetW, LocalId = reference.LocalId, Loop = reference.Loops, HasLoopMetadata = reference.IsSet };
        }

#endif
        public static AnimationClip ClipOf(in AnimationClipRef reference)
        {
            if (!reference.IsSet)
                return null;
#if SA_TL_ECS && SA_TL_MOTION
            var guid = new Unity.Entities.Hash128(reference.AssetX, reference.AssetY, reference.AssetZ, reference.AssetW).ToString();
#else
            var digits = new char[32];
            Write(reference.AssetX, 0);
            Write(reference.AssetY, 8);
            Write(reference.AssetZ, 16);
            Write(reference.AssetW, 24);
            var guid = new string(digits);

            void Write(uint word, int start)
            {
                for (var i = 0; i < 8; i++)
                {
                    digits[start + i] = "0123456789abcdef"[(int)(word & 15)];
                    word >>= 4;
                }
            }
#endif
            var path = AssetDatabase.GUIDToAssetPath(guid);
            if (string.IsNullOrEmpty(path))
                return null;
            var localId = reference.LocalId;
            return AssetDatabase.LoadAllAssetsAtPath(path).OfType<AnimationClip>()
                .FirstOrDefault(clip => AssetDatabase.TryGetGUIDAndLocalFileIdentifier(clip, out string _, out long id) && id == localId);
        }
    }
}
