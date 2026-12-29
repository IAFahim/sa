using Tl.Unity;
using UnityEditor;
using UnityEngine;
#if SA_TL_ECS && SA_TL_MOTION
using System.Collections.Generic;
using UnityEngine.Playables;
using UnityEngine.Timeline;
#endif

[assembly: System.Runtime.CompilerServices.InternalsVisibleTo("SA.Tl.Tests")]
[assembly: System.Runtime.CompilerServices.InternalsVisibleTo("SA.Tl.Animator.Tests")]

namespace SA.Tl.Editor
{
    [CustomPropertyDrawer(typeof(AnimationClipRef))]
    public sealed class AnimationClipRefDrawer : PropertyDrawer
    {
        internal const string RigClock = "Baked rigs sample on logical ticks. Set Presentation Clock to Logical or bind a separate scene Animator for fractional poses.";
        internal const string MissingClip = "This character cannot play this clip yet. Add it to Rig Authoring > Animation packs.";
        internal const string ZeroWeight = "Weight is 0, so this animation will not show. Set Weight above 0.";
        internal const string MissingRigClip = "Pick an animation from Rig Authoring > Animation packs to play this clip.";
        internal const string InvalidRigLayer = "Set Layer to a number from 0 to 7 so the character can play this animation.";
#if SA_TL_ANIMATOR
        internal const string MissingAnimatorClip = "Choose a non-legacy AnimationClip. Select the Playable Director and run Tools > SA > Bind Tl Animator Clips.";
        internal const string InvalidAnimatorScrub = "For a scene Animator, set Layer to 0 and Blend Mode to Override.";
#endif
#if SA_TL_ECS && SA_TL_MOTION && SA_TL_ANIMATOR
        internal const string MissingMixedClip = "Pick a non-legacy animation from Rig Authoring > Animation packs, then run Tools > SA > Bind Tl Animator Clips for the scene Animator.";
        internal const string MissingAnimatorLayer = "Select the Playable Director and run Tools > SA > Bind Tl Animator Clips to install Play Layer on the scene Animator.";
#endif
#if (!SA_TL_ECS || !SA_TL_MOTION) && !SA_TL_ANIMATOR
        internal const string MissingHost = "Install com.sa.unity for baked rigs or com.sa.unity.tl.animator for scene Animators to play this clip.";
#endif

        public override float GetPropertyHeight(SerializedProperty property, GUIContent label) =>
            EditorGUIUtility.singleLineHeight * (Hint(property, AnimationClipRefs.ClipOf(Read(property))) != null ? 4 : 1);

        public override void OnGUI(Rect position, SerializedProperty property, GUIContent label)
        {
            var current = AnimationClipRefs.ClipOf(Read(property));
            var field = new Rect(position.x, position.y, position.width, EditorGUIUtility.singleLineHeight);
            EditorGUI.BeginProperty(field, label, property);
            EditorGUI.BeginChangeCheck();
            var picked = (AnimationClip)EditorGUI.ObjectField(field, label, current, typeof(AnimationClip), false);
            if (EditorGUI.EndChangeCheck())
                Assign(property, picked);
            EditorGUI.EndProperty();
            if (position.height > field.height)
            {
                var hint = Hint(property, picked);
                if (hint != null)
                {
                    var help = new Rect(position.x, field.yMax + 2f, position.width, position.height - field.height - 2f);
                    EditorGUI.HelpBox(help, hint, MessageType.Warning);
                }
            }
        }

        public static void Assign(SerializedProperty property, AnimationClip clip)
        {
            var reference = AnimationClipRefs.Of(clip);
            if (reference.IsSet && !Read(property).IsSet)
            {
#if SA_TL_ECS && SA_TL_MOTION && SA_TL_ANIMATOR
                var hosts = InspectTargets(property, null);
                if (hosts.HasRig || !hosts.HasAnimator)
                    SetIfZero(Sibling(property, nameof(PlayClip.BlendSeconds)), AnimationClipRefs.FirstBlendSeconds);
#elif SA_TL_ECS && SA_TL_MOTION
                SetIfZero(Sibling(property, nameof(PlayClip.BlendSeconds)), AnimationClipRefs.FirstBlendSeconds);
#endif
                SetIfZero(Sibling(property, nameof(ScrubClip.Weight)), AnimationClipRefs.FirstWeight);
            }
            Write(property, reference);
        }

        static void SetIfZero(SerializedProperty value, float first)
        {
            if (value != null && value.floatValue == 0f)
                value.floatValue = first;
        }

        internal static string Hint(SerializedProperty property, AnimationClip clip)
        {
#if (!SA_TL_ECS || !SA_TL_MOTION) && !SA_TL_ANIMATOR
            return MissingHost;
#else
            var layer = Sibling(property, nameof(ScrubClip.Layer));
#if SA_TL_MOTION && SA_TL_ANIMATOR
            var layered = property.serializedObject.targetObject is TlClip item && item.Data?.ClipType == typeof(LayeredClip);
            if (layered && layer != null && layer.intValue >= SA.Animation.LayerArbitration.LayerCount)
                return InvalidRigLayer;
#elif SA_TL_ANIMATOR
            const bool layered = false;
#endif
#if SA_TL_ECS && SA_TL_MOTION
            var rigs = new List<RigAuthoring>();
            var hosts = InspectTargets(property, rigs);
#if SA_TL_ANIMATOR
            if (hosts.NeedsLayerBinding && !hosts.HasRig)
                return MissingAnimatorLayer;
            var checkRig = hosts.HasRig || !hosts.HasAnimator;
#endif
            if (clip == null)
            {
#if SA_TL_ANIMATOR
                if (hosts.HasRig && hosts.HasAnimator)
                    return MissingMixedClip;
                if (hosts.HasAnimator)
                    return MissingAnimatorClip;
#endif
                return MissingRigClip;
            }
            if (hosts.HasRig && property.serializedObject.targetObject is TlClip window && window.Clock != global::Tl.PresentationClock.Logical)
                return RigClock;
            if (hosts.HasRig)
                foreach (var rig in rigs)
                    if (!SA.Editor.AnimationDiscovery.Clips(rig).Contains(clip))
                        return MissingClip;
#if SA_TL_ANIMATOR
            if (hosts.HasAnimator)
            {
                if (clip.legacy)
                    return MissingAnimatorClip;
                var mode = Sibling(property, nameof(ScrubClip.BlendMode));
                if (!layered && ((layer != null && layer.intValue != 0) || (mode != null && mode.enumValueIndex != 0)))
                    return InvalidAnimatorScrub;
            }
            if (checkRig && layer != null && layer.intValue >= SA.Animation.LayerArbitration.LayerCount)
                return InvalidRigLayer;
            if (hosts.NeedsLayerBinding)
                return MissingAnimatorLayer;
#else
            if (layer != null && layer.intValue >= SA.Animation.LayerArbitration.LayerCount)
                return InvalidRigLayer;
#endif
#else
            if (clip == null || clip.legacy)
                return MissingAnimatorClip;
            var mode = Sibling(property, nameof(ScrubClip.BlendMode));
            if (!layered && ((layer != null && layer.intValue != 0) || (mode != null && mode.enumValueIndex != 0)))
                return InvalidAnimatorScrub;
#endif
            var weight = Sibling(property, nameof(ScrubClip.Weight));
            var parameter = Sibling(property, nameof(ScrubClip.Weight) + "_Param");
            if (weight != null && weight.floatValue <= 0f && (parameter == null || string.IsNullOrEmpty(parameter.stringValue)))
                return ZeroWeight;
            return null;
#endif
        }

#if SA_TL_ECS && SA_TL_MOTION
        struct TargetHosts
        {
            public bool HasRig;
#if SA_TL_ANIMATOR
            public bool HasAnimator;
            public bool NeedsLayerBinding;
#endif
        }

        static bool TryTimeline(PlayableDirector director, string path, out TimelineAsset timeline)
        {
            if (director.playableAsset is TimelineAsset primary && AssetDatabase.GetAssetPath(primary) == path)
            {
                timeline = primary;
                return true;
            }
            if (director.TryGetComponent<TlAlsoPlays>(out var also))
            {
                foreach (var other in also.Timelines)
                    if (other != null && AssetDatabase.GetAssetPath(other) == path)
                    {
                        timeline = other;
                        return true;
                    }
                foreach (var other in also.PlayOnAwake)
                    if (other != null && AssetDatabase.GetAssetPath(other) == path)
                    {
                        timeline = other;
                        return true;
                    }
            }
            timeline = null;
            return false;
        }

        static TargetHosts InspectTargets(SerializedProperty property, List<RigAuthoring> rigs)
        {
            var hosts = default(TargetHosts);
            if (!(property.serializedObject.targetObject is TlClip clip) || clip.Data == null)
                return hosts;
            var path = AssetDatabase.GetAssetPath(clip);
            if (string.IsNullOrEmpty(path))
                return hosts;
#if SA_TL_ANIMATOR
            var layered = clip.Data.ClipType == typeof(LayeredClip);
#endif
            foreach (var director in Object.FindObjectsByType<PlayableDirector>(FindObjectsInactive.Include))
            {
                if (!TryTimeline(director, path, out var timeline))
                    continue;
                foreach (var output in timeline.GetOutputTracks())
                {
                    if (!(output is TlTrack track))
                        continue;
                    foreach (var window in track.GetClips())
                    {
                        if (window.asset != clip)
                            continue;
                        var actor = TlTrack.TargetOf(director, track);
                        if (actor == null)
                            continue;
                        var rig = actor.GetComponentInParent<RigAuthoring>();
#if SA_TL_ANIMATOR
                        if (actor.TryGetComponent<Animator>(out _) &&
                            (rig == null || (rig.gameObject != actor && director.TryGetComponent<TlDirector>(out _))))
                        {
                            if (layered && !actor.TryGetComponent<TlBinding<LayeredClip>>(out _))
                                hosts.NeedsLayerBinding = true;
                            else
                                hosts.HasAnimator = true;
                            continue;
                        }
#endif
                        if (rig != null)
                        {
                            hosts.HasRig = true;
                            if (rigs != null && !rigs.Contains(rig))
                                rigs.Add(rig);
                        }
                    }
                }
            }
            return hosts;
        }
#endif

        static SerializedProperty Sibling(SerializedProperty property, string name)
        {
            var path = property.propertyPath;
            var dot = path.LastIndexOf('.');
            return property.serializedObject.FindProperty(dot < 0 ? name : path.Substring(0, dot + 1) + name);
        }

        internal static AnimationClipRef Read(SerializedProperty property) => new AnimationClipRef
        {
            AssetX = property.FindPropertyRelative(nameof(AnimationClipRef.AssetX)).uintValue,
            AssetY = property.FindPropertyRelative(nameof(AnimationClipRef.AssetY)).uintValue,
            AssetZ = property.FindPropertyRelative(nameof(AnimationClipRef.AssetZ)).uintValue,
            AssetW = property.FindPropertyRelative(nameof(AnimationClipRef.AssetW)).uintValue,
            LocalId = property.FindPropertyRelative(nameof(AnimationClipRef.LocalId)).longValue,
            Loops = property.FindPropertyRelative(nameof(AnimationClipRef.Loops)).boolValue,
        };

        static void Write(SerializedProperty property, in AnimationClipRef value)
        {
            property.FindPropertyRelative(nameof(AnimationClipRef.AssetX)).uintValue = value.AssetX;
            property.FindPropertyRelative(nameof(AnimationClipRef.AssetY)).uintValue = value.AssetY;
            property.FindPropertyRelative(nameof(AnimationClipRef.AssetZ)).uintValue = value.AssetZ;
            property.FindPropertyRelative(nameof(AnimationClipRef.AssetW)).uintValue = value.AssetW;
            property.FindPropertyRelative(nameof(AnimationClipRef.LocalId)).longValue = value.LocalId;
            property.FindPropertyRelative(nameof(AnimationClipRef.Loops)).boolValue = value.Loops;
        }
    }
}
