#if SA_TL_ECS && SA_TL_MOTION
using System;
using System.Collections.Generic;
using Tl.Unity;
using Unity.Entities;
using UnityEditor;
using UnityEngine;
using UnityEngine.Playables;
using UnityEngine.Timeline;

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
                DependsOn((UnityEngine.Object)motion);
            foreach (var source in authoring.GetComponents<IRigClipSource>())
                if (source is not IMotionClips)
                    DependsOn((UnityEngine.Object)source);
            var sources = AddBuffer<ClipSource>(GetEntity(TransformUsageFlags.Dynamic));
            var clips = new List<AnimationClip>();
            foreach (var clip in SA.Editor.AnimationDiscovery.Clips(authoring))
                if (clip != null && !clips.Contains(clip))
                {
                    DependsOn(clip);
                    clips.Add(clip);
                    sources.Add(AnimationClipRefs.SourceOf(clip));
                }
        }
    }

    internal sealed class TimelineClipSourceBaker : Baker<PlayableDirector>
    {
        public override void Bake(PlayableDirector director)
        {
            if (GetComponent<TlDirector>() != null)
                return;
            TimelineClipValidation.Validate(director, value => DependsOn(value));
        }
    }

    internal static class TimelineClipValidation
    {
        internal static void Validate(PlayableDirector director, Action<UnityEngine.Object> dependsOn = null)
        {
            if (director == null || director.TryGetComponent<TlDirector>(out _))
                return;
            var roots = new List<PlayableAsset>();
            if (director.playableAsset != null)
                roots.Add(director.playableAsset);
            if (director.TryGetComponent<TlAlsoPlays>(out var also))
            {
                foreach (var timeline in also.Timelines)
                    if (timeline != null && !roots.Contains(timeline))
                        roots.Add(timeline);
                foreach (var timeline in also.PlayOnAwake)
                    if (timeline != null && !roots.Contains(timeline))
                        roots.Add(timeline);
            }
            var visited = new HashSet<PlayableAsset>();
            var discovered = new Dictionary<RigAuthoring, List<AnimationClip>>();
            foreach (var playable in roots)
            {
                if (!visited.Add(playable))
                    continue;
                dependsOn?.Invoke(playable);
                if (playable is TimelineAsset timeline)
                {
                    foreach (var output in timeline.GetOutputTracks())
                    {
                        if (!(output is TlTrack track))
                            continue;
                        dependsOn?.Invoke(track);
                        for (var parent = track.parent as TrackAsset; parent != null; parent = parent.parent as TrackAsset)
                            dependsOn?.Invoke(parent);
                        if (track.mutedInHierarchy)
                            continue;
                        var actor = TargetOf(director, track);
                        if (actor == null)
                            continue;
                        dependsOn?.Invoke(actor);
                        var rig = actor.GetComponentInParent<RigAuthoring>();
                        if (rig == null)
                            continue;
                        var clips = ClipsOf(rig, discovered, dependsOn);
                        foreach (var window in track.GetClips())
                        {
                            if (!(window.asset is PlayableAsset item))
                                continue;
                            dependsOn?.Invoke(item);
                            ValidateAsset(rig, item, clips);
                        }
                    }
                    continue;
                }
                var fallbackRig = director.GetComponentInParent<RigAuthoring>();
                if (fallbackRig == null)
                    continue;
                var path = AssetDatabase.GetAssetPath(playable);
                if (string.IsNullOrEmpty(path))
                    continue;
                var fallbackClips = ClipsOf(fallbackRig, discovered, dependsOn);
                foreach (var asset in AssetDatabase.LoadAllAssetsAtPath(path))
                {
                    if (!(asset is PlayableAsset item))
                        continue;
                    dependsOn?.Invoke(item);
                    ValidateAsset(fallbackRig, item, fallbackClips);
                }
            }
        }

        internal static GameObject TargetOf(PlayableDirector director, TlTrack track)
        {
            if (director == null || track == null)
                return null;
            if (!PrefabUtility.IsPartOfPrefabAsset(director))
                return TlTrack.TargetOf(director, track);
            var binding = director.GetGenericBinding(track);
            if (binding == null)
                return TlTrack.TargetOf(director, track);
            if (binding is Behaviour behaviour && !behaviour.enabled)
                return null;
            var actor = binding is Component component ? component.gameObject : binding as GameObject;
            if (actor == null || !PrefabUtility.IsPartOfPrefabAsset(actor))
                return null;
            for (var parent = actor.transform; parent != null; parent = parent.parent)
                if (!parent.gameObject.activeSelf)
                    return null;
            return actor;
        }

        static List<AnimationClip> ClipsOf(RigAuthoring rig, Dictionary<RigAuthoring, List<AnimationClip>> discovered, Action<UnityEngine.Object> dependsOn)
        {
            if (discovered.TryGetValue(rig, out var cached))
                return cached;
            dependsOn?.Invoke(rig);
            var animator = rig.GetComponentInChildren<Animator>();
            if (animator != null)
                dependsOn?.Invoke(animator.runtimeAnimatorController);
            foreach (var source in rig.AnimationLibraries)
                if (source != null)
                    dependsOn?.Invoke(source);
            foreach (var motion in rig.GetComponents<IMotionClips>())
                dependsOn?.Invoke((UnityEngine.Object)motion);
            foreach (var source in rig.GetComponents<IRigClipSource>())
                if (source is not IMotionClips)
                    dependsOn?.Invoke((UnityEngine.Object)source);
            var clips = new List<AnimationClip>();
            foreach (var clip in SA.Editor.AnimationDiscovery.Clips(rig))
                if (clip != null && !clips.Contains(clip))
                {
                    dependsOn?.Invoke(clip);
                    clips.Add(clip);
                }
            discovered[rig] = clips;
            return clips;
        }

        static void ValidateAsset(RigAuthoring rig, PlayableAsset item, List<AnimationClip> clips)
        {
            using var serialized = new SerializedObject(item);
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
#endif
