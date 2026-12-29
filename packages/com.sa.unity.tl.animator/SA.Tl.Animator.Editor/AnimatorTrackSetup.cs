using Tl.Generated;
using Tl.Unity;
using UnityEditor;
using UnityEngine;
using UnityEngine.Playables;
using UnityEngine.Timeline;

namespace SA.Tl.Editor
{
    public static class AnimatorTrackSetup
    {
        [MenuItem("Tools/SA/Bind Tl Animator Clips")]
        static void BindSelected()
        {
            var selection = Selection.activeGameObject;
            if (selection == null || !selection.TryGetComponent<PlayableDirector>(out var player) || !(player.playableAsset is TimelineAsset timeline))
            {
                Debug.LogWarning("Select a scene Playable Director with a Timeline and bind each SA Tl track to its Animator GameObject.");
                return;
            }
            var count = Import(player, timeline);
            if (count == 0)
                Debug.LogWarning($"{player.name}: assign an AnimationClip on an SA Play Clip, Scrub Clip or Play Layer and bind its Tl track to a GameObject with an Animator.", player);
            else
                Debug.Log($"{player.name}: bound {count} animation clips. Scrub Timeline to preview and save the scene for playback.", player);
        }

        public static int Import(PlayableDirector player, TimelineAsset timeline)
        {
            var count = 0;
            foreach (var output in timeline.GetOutputTracks())
            {
                if (!(output is TlTrack track) || track.mutedInHierarchy)
                    continue;
                foreach (var item in track.GetClips())
                {
                    if (!(item.asset is TlClip clip))
                        continue;
                    if (clip.Data is SA_Tl_PlayClip_TlData play)
                        count += Bind<AnimatorPlayClip, PlayClip>(player, track, play.Clip);
                    if (clip.Data is SA_Tl_ScrubClip_TlData scrub)
                        count += Bind<AnimatorScrubClip, ScrubClip>(player, track, scrub.Clip);
#if SA_TL_MOTION
                    if (clip.Data is SA_Tl_LayeredClip_TlData layer)
                        count += Bind<AnimatorPlayLayer, LayeredClip>(player, track, layer.Clip);
#endif
                }
            }
            if (count > 0)
            {
                if (!player.TryGetComponent<TlDirector>(out _))
                    Undo.AddComponent<TlDirector>(player.gameObject);
                if (player.playableGraph.IsValid())
                    player.RebuildGraph();
            }
            return count;
        }

        static bool IncludeLocalReceiver(TlDirector host, TlBinding receiver)
        {
            var serialized = new SerializedObject(host);
            var targets = serialized.FindProperty("bindings");
            if (targets == null)
            {
                Debug.LogWarning($"{host.name}: add the local {receiver.ValueType.Name} receiver to Tl Director bindings in the Inspector.", host);
                return false;
            }
            for (var i = 0; i < targets.arraySize; i++)
            {
                var item = targets.GetArrayElementAtIndex(i).objectReferenceValue as TlBinding;
                if (item == receiver)
                    return true;
                if (item != null && item.ValueType == receiver.ValueType)
                {
                    Debug.LogWarning($"{host.name}: Tl Director already sends {item.ValueType.Name} to {item.name}. Use a separate actor or update Bindings.", host);
                    return false;
                }
            }
            var index = targets.arraySize;
            targets.arraySize++;
            targets.GetArrayElementAtIndex(index).objectReferenceValue = receiver;
            serialized.ApplyModifiedProperties();
            return true;
        }

        static int Bind<TReceiver, TValue>(PlayableDirector player, TlTrack track, AnimationClipRef key)
            where TReceiver : AnimatorClipBinding<TValue> where TValue : unmanaged
        {
            var actor = TlTrack.TargetOf(player, track);
            if (actor == null || !actor.TryGetComponent<Animator>(out _))
            {
#if SA_TL_ECS && SA_TL_MOTION
                if (actor != null && actor.TryGetComponent<RigAuthoring>(out _))
                    Debug.LogWarning($"{player.name}: {track.name} targets a baked rig. To preview it on a scene Animator, bind a separate GameObject with an Animator.", player);
                else
#endif
                    Debug.LogWarning($"{player.name}: drag a GameObject with an Animator onto {track.name}.", player);
                return 0;
            }
            var asset = AnimationClipRefs.ClipOf(key);
            if (asset == null || asset.legacy)
            {
                Debug.LogWarning($"{actor.name}: drag a non-legacy AnimationClip onto the Clip field on {track.name}.", actor);
                return 0;
            }
            if (!actor.TryGetComponent<TReceiver>(out var receiver))
                receiver = Undo.AddComponent<TReceiver>(actor);
            if (receiver == null)
                return 0;
            if (player.GetGenericBinding(track) == null)
            {
                if (!actor.TryGetComponent<TlDirector>(out var host))
                    host = Undo.AddComponent<TlDirector>(actor);
                if (!IncludeLocalReceiver(host, receiver))
                    return 0;
            }
            Undo.RecordObject(receiver, "Bind Tl AnimationClip");
            receiver.Register(key, asset);
            PrefabUtility.RecordPrefabInstancePropertyModifications(receiver);
            EditorUtility.SetDirty(receiver);
            return 1;
        }
    }
}
