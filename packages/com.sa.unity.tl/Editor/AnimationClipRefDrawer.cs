using UnityEditor;
using UnityEngine;
#if SA_TL_ECS
using Tl.Unity;
using UnityEngine.Playables;
using UnityEngine.Timeline;
#endif

namespace SA.Tl.Editor
{
    [CustomPropertyDrawer(typeof(AnimationClipRef))]
    public sealed class AnimationClipRefDrawer : PropertyDrawer
    {
        internal const string MissingClip = "This character cannot play this clip yet. Add it to Rig Authoring > Animation packs.";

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
            {
#if SA_TL_ECS
                var blend = Sibling(property, nameof(PlayClip.BlendSeconds));
                if (current == null && picked != null && blend != null && blend.floatValue == 0f && !TargetsAnimator(property, out _))
                    blend.floatValue = AnimationClipRefs.FirstBlendSeconds;
#endif
                Write(property, AnimationClipRefs.Of(picked));
            }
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

        static string Hint(SerializedProperty property, AnimationClip clip)
        {
            var layer = Sibling(property, nameof(ScrubClip.Layer));
#if SA_TL_ECS
            if (!TargetsAnimator(property, out var rig))
            {
                if (clip == null)
                    return "Pick an animation from Rig Authoring > Animation packs to play this clip.";
                if (rig != null && !SA.Editor.AnimationDiscovery.Clips(rig).Contains(clip))
                    return MissingClip;
                if (layer != null && layer.intValue >= SA.Animation.LayerArbitration.LayerCount)
                    return "Set Layer to a number from 0 to 7 so the character can play this animation.";
            }
            else
#endif
            {
                if (clip == null || clip.legacy)
                    return "Choose a non-legacy AnimationClip. Select the Playable Director and run Tools > SA > Bind Tl Animator Clips.";
                var mode = Sibling(property, nameof(ScrubClip.BlendMode));
                if ((layer != null && layer.intValue != 0) || (mode != null && mode.enumValueIndex != 0))
                    return "For a scene Animator, set Layer to 0 and Blend Mode to Override.";
            }
            var weight = Sibling(property, nameof(ScrubClip.Weight));
            var parameter = Sibling(property, "Weight_Param");
            if (weight != null && weight.floatValue <= 0f && (parameter == null || string.IsNullOrEmpty(parameter.stringValue)))
                return "Weight hides this animation. Set Weight to 1 to see it at full strength.";
            return null;
        }

#if SA_TL_ECS
        static bool TargetsAnimator(SerializedProperty property, out RigAuthoring rig)
        {
            rig = null;
            if (!(property.serializedObject.targetObject is TlClip clip) || clip.Data == null)
                return false;
            var path = AssetDatabase.GetAssetPath(clip);
            if (string.IsNullOrEmpty(path))
                return false;
            foreach (var director in Object.FindObjectsByType<PlayableDirector>(FindObjectsInactive.Include))
            {
                if (!(director.playableAsset is TimelineAsset timeline) || AssetDatabase.GetAssetPath(timeline) != path)
                    continue;
                if (clip.Data.ClipType == typeof(LayeredClip))
                {
                    rig = director.GetComponentInParent<RigAuthoring>();
                    if (rig != null)
                        return false;
                    continue;
                }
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
                        rig = actor.GetComponentInParent<RigAuthoring>();
                        return rig == null && actor.TryGetComponent<Animator>(out _);
                    }
                }
            }
            return false;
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
