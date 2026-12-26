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
            var asset = new Unity.Entities.Hash128(guid).Value;
            return new AnimationClipRef { AssetX = asset.x, AssetY = asset.y, AssetZ = asset.z, AssetW = asset.w, LocalId = localId, Loops = clip.isLooping };
        }

        public static ClipSource SourceOf(AnimationClip clip)
        {
            var reference = Of(clip);
            return new ClipSource { AssetX = reference.AssetX, AssetY = reference.AssetY, AssetZ = reference.AssetZ, AssetW = reference.AssetW, LocalId = reference.LocalId, Loop = reference.Loops, HasLoopMetadata = reference.IsSet };
        }

        public static AnimationClip ClipOf(in AnimationClipRef reference)
        {
            if (!reference.IsSet)
                return null;
            var guid = new Unity.Entities.Hash128(reference.AssetX, reference.AssetY, reference.AssetZ, reference.AssetW).ToString();
            var path = AssetDatabase.GUIDToAssetPath(guid);
            if (string.IsNullOrEmpty(path))
                return null;
            var localId = reference.LocalId;
            return AssetDatabase.LoadAllAssetsAtPath(path).OfType<AnimationClip>()
                .FirstOrDefault(clip => AssetDatabase.TryGetGUIDAndLocalFileIdentifier(clip, out string _, out long id) && id == localId);
        }
    }
}
