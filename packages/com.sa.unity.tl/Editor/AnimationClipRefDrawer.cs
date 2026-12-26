using UnityEditor;
using UnityEngine;
using UnityEngine.Playables;

namespace SA.Tl.Editor
{
    [CustomPropertyDrawer(typeof(AnimationClipRef))]
    public sealed class AnimationClipRefDrawer : PropertyDrawer
    {
        internal const string MissingClip = "This character cannot play this clip yet. Add it to Rig Authoring > Animation packs.";
        internal const string ZeroWeight = "Weight is 0, so this animation will not show. Set Weight above 0.";

        public override float GetPropertyHeight(SerializedProperty property, GUIContent label) =>
            EditorGUIUtility.singleLineHeight * (Warning(property, AnimationClipRefs.ClipOf(Read(property))) != null ? 4 : 1);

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
            var warning = Warning(property, picked);
            if (position.height > field.height && warning != null)
            {
                var help = new Rect(position.x, field.yMax + 2f, position.width, position.height - field.height - 2f);
                EditorGUI.HelpBox(help, warning, MessageType.Warning);
            }
        }

        public static void Assign(SerializedProperty property, AnimationClip clip)
        {
            if (clip != null && !Read(property).IsSet)
            {
                SetIfZero(Sibling(property, nameof(PlayClip.BlendSeconds)), AnimationClipRefs.FirstBlendSeconds);
                SetIfZero(Sibling(property, nameof(LayeredClip.Weight)), AnimationClipRefs.FirstWeight);
            }
            Write(property, AnimationClipRefs.Of(clip));
        }

        static void SetIfZero(SerializedProperty value, float first)
        {
            if (value != null && value.floatValue == 0f)
                value.floatValue = first;
        }

        static string Warning(SerializedProperty property, AnimationClip clip)
        {
            if (Unavailable(property, clip))
                return MissingClip;
            var weight = Sibling(property, nameof(LayeredClip.Weight));
            var param = Sibling(property, nameof(LayeredClip.Weight) + "_Param");
            var fixedWeight = param == null || string.IsNullOrEmpty(param.stringValue);
            return Read(property).IsSet && weight != null && fixedWeight && weight.floatValue <= 0f ? ZeroWeight : null;
        }

        static bool Unavailable(SerializedProperty property, AnimationClip clip)
        {
            if (clip == null || !Read(property).IsSet)
                return false;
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
