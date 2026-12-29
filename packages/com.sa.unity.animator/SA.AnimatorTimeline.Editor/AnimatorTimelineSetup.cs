using System.Runtime.CompilerServices;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEditor.Timeline;
using UnityEngine;
using UnityEngine.Playables;
using UnityEngine.SceneManagement;
using UnityEngine.Timeline;

[assembly: InternalsVisibleTo("SA.AnimatorTimeline.Tests")]

namespace SA.AnimatorTimeline
{
    internal static class AnimatorTimelineSetup
    {
        const string Action = "Set Up Animator Timeline";

        [MenuItem("Tools/SA/" + Action)]
        static void Open()
        {
            var selected = Selection.activeGameObject;
            var animator = selected ? selected.GetComponentInParent<Animator>(true) : null;
            if (!animator || !animator.gameObject.scene.isLoaded || EditorSceneManager.IsPreviewScene(animator.gameObject.scene))
            {
                Debug.LogWarning("Select a character with an Animator in the scene Hierarchy or one of its bones.", selected);
                return;
            }
            if (EditorApplication.isPlayingOrWillChangePlaymode)
            {
                Debug.LogWarning("Exit Play mode before setting up " + animator.name + " in Timeline.", animator);
                return;
            }

            var director = Setup(animator, out var track);
            if (!director)
                return;
            if (!director.isActiveAndEnabled || !animator.isActiveAndEnabled || track.mutedInHierarchy)
                Debug.LogWarning($"Enable {director.name} and {animator.name} and unmute {track.name} before previewing.", director);
            if (SystemInfo.graphicsDeviceType == UnityEngine.Rendering.GraphicsDeviceType.Null)
            {
                Debug.Log($"Bound {track.name} to {animator.name} on {director.name}. Open Timeline with graphics enabled to preview the sequence.", director);
                return;
            }
            TimelineEditor.GetOrCreateWindow().SetTimeline(director);
            TimelineEditor.Refresh(RefreshReason.ContentsAddedOrRemoved);
            Debug.Log($"Opened {director.playableAsset.name} for {animator.name}. Drag an AnimationClip onto the {track.name} Animation Track and scrub the playhead.", director);
        }

        internal static PlayableDirector Setup(Animator animator, out AnimationTrack animation)
        {
            animation = null;
            var scene = animator.gameObject.scene;
            foreach (var root in scene.GetRootGameObjects())
            {
                foreach (var candidate in root.GetComponentsInChildren<PlayableDirector>(true))
                {
                    if (!(candidate.playableAsset is TimelineAsset existing))
                        continue;
                    foreach (var track in existing.GetOutputTracks())
                    {
                        if (!(track is AnimationTrack bound))
                            continue;
                        var target = candidate.GetGenericBinding(track);
                        if (target == animator || target == animator.gameObject)
                        {
                            animation = bound;
                            return candidate;
                        }
                    }
                }
            }

            var director = animator.GetComponentInParent<PlayableDirector>(true);
            if (director && director.playableAsset && !(director.playableAsset is TimelineAsset))
                director = null;
            var timeline = director ? director.playableAsset as TimelineAsset : null;
            if (timeline && (!AssetDatabase.GetAssetPath(timeline).StartsWith("Assets/", System.StringComparison.Ordinal) || !AssetDatabase.IsOpenForEdit(timeline)))
            {
                Debug.LogWarning($"Make {timeline.name} editable under Assets before adding a track for {animator.name}.", director);
                return null;
            }

            Undo.IncrementCurrentGroup();
            var group = Undo.GetCurrentGroup();
            if (!timeline)
            {
                timeline = ScriptableObject.CreateInstance<TimelineAsset>();
                var path = AssetDatabase.GenerateUniqueAssetPath("Assets/Animator Timeline.playable");
                AssetDatabase.CreateAsset(timeline, path);
            }
            if (!director)
            {
                var host = new GameObject(animator.name + " Timeline");
                SceneManager.MoveGameObjectToScene(host, scene);
                Undo.RegisterCreatedObjectUndo(host, Action);
                director = Undo.AddComponent<PlayableDirector>(host);
                director.playOnAwake = false;
            }

            animation = timeline.CreateTrack<AnimationTrack>(null, animator.name);
            Undo.RegisterCompleteObjectUndo(director, Action);
            if (!director.playableAsset)
                director.playableAsset = timeline;
            director.SetGenericBinding(animation, animator);
            PrefabUtility.RecordPrefabInstancePropertyModifications(director);
            EditorUtility.SetDirty(timeline);
            AssetDatabase.SaveAssetIfDirty(timeline);
            Undo.SetCurrentGroupName(Action);
            Undo.CollapseUndoOperations(group);
            Debug.Log($"Added {animation.name} to {AssetDatabase.GetAssetPath(timeline)} and bound it to {animator.name}.", director);
            return director;
        }
    }
}
