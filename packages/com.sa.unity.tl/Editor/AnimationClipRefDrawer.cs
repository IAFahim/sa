using UnityEditor;
using UnityEngine;
using UnityEngine.Playables;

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
                var blend = Sibling(property, nameof(PlayClip.BlendSeconds));
                if (current == null && picked != null && blend != null && blend.floatValue == 0f)
                    blend.floatValue = AnimationClipRefs.FirstBlendSeconds;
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
            if (clip == null)
                return "Pick an animation from Rig Authoring > Animation packs to play this clip.";
            if (Unavailable(property, clip))
                return MissingClip;
            var layer = Sibling(property, nameof(LayeredClip.Layer));
            if (layer != null && layer.intValue >= SA.Animation.LayerArbitration.LayerCount)
                return "Set Layer to a number from 0 to 7 so the character can play this animation.";
            var weight = Sibling(property, nameof(LayeredClip.Weight));
            var parameter = Sibling(property, "Weight_Param");
            if (weight != null && weight.floatValue <= 0f && (parameter == null || string.IsNullOrEmpty(parameter.stringValue)))
                return "Weight hides this animation. Set Weight to 1 to see it at full strength.";
            return null;
        }

        static bool Unavailable(SerializedProperty property, AnimationClip clip)
        {
            if (clip == null || !Read(property).IsSet)
                return false;
#if SA_TL_ECS
            var path = AssetDatabase.GetAssetPath(property.serializedObject.targetObject);
            if (string.IsNullOrEmpty(path))
                return false;
            foreach (var director in Object.FindObjectsByType<PlayableDirector>(FindObjectsInactive.Include))
            {
                if (director.playableAsset == null || AssetDatabase.GetAssetPath(director.playableAsset) != path)
                    continue;
                var rig = director.GetComponentInParent<RigAuthoring>();
                if (rig != null && !SA.Editor.AnimationDiscovery.Clips(rig).Contains(clip))
                    return true;
            }
#endif
            return false;
        }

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
