#if SA_TL_ECS
using Unity.Entities;
using UnityEditor;
using UnityEngine.Playables;
using UnityEngine;

namespace SA.Tl.Editor
{
    public sealed class ClipSourceBaker : Baker<RigAuthoring>
    {
        public override void Bake(RigAuthoring authoring)
        {
            var animator = GetComponentInChildren<Animator>();
            if (animator != null)
                DependsOn(animator.runtimeAnimatorController);
            foreach (var source in authoring.AnimationLibraries)
                if (source != null)
                    DependsOn(source);
            foreach (var motion in authoring.GetComponents<IMotionClips>())
                DependsOn((Object)motion);
            foreach (var source in authoring.GetComponents<IRigClipSource>())
                if (source is not IMotionClips)
                    DependsOn((Object)source);
            var sources = AddBuffer<ClipSource>(GetEntity(TransformUsageFlags.Dynamic));
            var clips = new System.Collections.Generic.List<AnimationClip>();
            foreach (var clip in SA.Editor.AnimationDiscovery.Clips(authoring))
                if (clip != null && !clips.Contains(clip))
                {
                    DependsOn(clip);
                    clips.Add(clip);
                    sources.Add(AnimationClipRefs.SourceOf(clip));
                }
            var director = GetComponent<PlayableDirector>();
            if (director != null && director.playableAsset != null)
            {
                DependsOn(director);
                DependsOn(director.playableAsset);
                ValidateTimeline(authoring, director.playableAsset, clips);
            }
        }

        void ValidateTimeline(RigAuthoring rig, PlayableAsset timeline, System.Collections.Generic.List<AnimationClip> clips)
        {
            var path = AssetDatabase.GetAssetPath(timeline);
            if (string.IsNullOrEmpty(path))
                return;
            foreach (var item in AssetDatabase.LoadAllAssetsAtPath(path))
            {
                if (!(item is PlayableAsset))
                    continue;
                DependsOn(item);
                var serialized = new SerializedObject(item);
                var property = serialized.GetIterator();
                while (property.Next(true))
                {
                    if ((property.name != nameof(PlayClip.Clip) && property.type != nameof(AnimationClipRef))
                        || property.FindPropertyRelative(nameof(AnimationClipRef.AssetX)) == null
                        || property.FindPropertyRelative(nameof(AnimationClipRef.Loops)) == null)
                        continue;
                    var reference = AnimationClipRefDrawer.Read(property);
                    var clip = AnimationClipRefs.ClipOf(reference);
                    if (reference.IsSet && !clips.Contains(clip))
                        Debug.LogWarning($"SA: '{rig.name}', '{item.name}': {AnimationClipRefDrawer.MissingClip}", rig);
                }
            }
        }
    }
}
#endif
