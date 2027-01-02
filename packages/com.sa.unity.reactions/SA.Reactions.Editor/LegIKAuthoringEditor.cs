using System.Collections.Generic;
using SA.Motion.Legs;
using SA.Motion.Tuning;
using SA.Motion.Unity;
using UnityEditor;
using UnityEngine;

namespace SA.Reactions.Editor
{
    [CustomEditor(typeof(LegIKAuthoring))]
    class LegIKAuthoringEditor : UnityEditor.Editor
    {
        readonly Dictionary<string, bool> open = new Dictionary<string, bool>();

        public override void OnInspectorGUI()
        {
            var ik = (LegIKAuthoring)target;
            serializedObject.Update();
            EditorGUILayout.PropertyField(serializedObject.FindProperty(nameof(LegIKAuthoring.StartEnabled)));
            EditorGUILayout.PropertyField(serializedObject.FindProperty(nameof(LegIKAuthoring.Weight)));
            EditorGUILayout.PropertyField(serializedObject.FindProperty(nameof(LegIKAuthoring.Ground)));
            EditorGUILayout.PropertyField(serializedObject.FindProperty(nameof(LegIKAuthoring.Preset)));
            var customize = serializedObject.FindProperty(nameof(LegIKAuthoring.Customize));
            EditorGUILayout.PropertyField(customize, new GUIContent("Customize", "Edit every setting instead of using the preset."));
            if (customize.boolValue)
            {
                if (GUILayout.Button("Copy " + ik.Preset + " preset into the custom settings"))
                {
                    serializedObject.ApplyModifiedProperties();
                    Undo.RecordObject(ik, "Copy Leg IK Preset");
                    ik.Custom = LegParams.Preset(ik.Preset);
                    EditorUtility.SetDirty(ik);
                    serializedObject.Update();
                }
                Fields(serializedObject.FindProperty(nameof(LegIKAuthoring.Custom)), true);
                var clamped = Clamped(ik.Custom);
                if (clamped.Length > 0)
                    EditorGUILayout.HelpBox("These settings are out of range or contradict each other and will be corrected when baked: " + clamped, MessageType.Warning);
            }
            else
                Fields(null, false);
            EditorGUILayout.Space();
            EditorGUILayout.PropertyField(serializedObject.FindProperty(nameof(LegIKAuthoring.LeftFoot)), true);
            EditorGUILayout.PropertyField(serializedObject.FindProperty(nameof(LegIKAuthoring.RightFoot)), true);
            if (GUILayout.Button(new GUIContent("Find heel and ball from the skeleton", "Fill both foot overrides from the rest pose so you can adjust them. The orange gizmos show the result.")))
                FillFeet(ik);
            EditorGUILayout.HelpBox("For jumps, flips and other airborne clips, untick Plant in Rig Authoring > Resolved animations.", MessageType.Info);
            serializedObject.ApplyModifiedProperties();
        }

        void Fields(SerializedProperty custom, bool editable)
        {
            var preset = LegParams.Preset(((LegIKAuthoring)target).Preset);
            string group = null;
            var visible = true;
            for (var i = 0; i < LegParamsSpec.Count; i++)
            {
                var field = (LegParam)i;
                var text = LegParamsSpec.Text(field);
                var bounds = LegParamsSpec.Bounds(field);
                if (text.Group != group)
                {
                    group = text.Group;
                    open.TryGetValue(group, out visible);
                    visible = EditorGUILayout.Foldout(visible, group, true);
                    open[group] = visible;
                }
                if (!visible)
                    continue;
                var degrees = bounds.Unit == ParamUnit.Radians;
                var factor = degrees ? Mathf.Rad2Deg : 1f;
                var label = new GUIContent(ObjectNames.NicifyVariableName(text.Name) + Suffix(bounds.Unit), text.Description);
                using (new EditorGUI.IndentLevelScope())
                {
                    if (!editable)
                    {
                        using (new EditorGUI.DisabledScope(true))
                            EditorGUILayout.FloatField(label, LegParamsSpec.Get(preset, field) * factor);
                        continue;
                    }
                    var property = custom.FindPropertyRelative(text.Name);
                    EditorGUI.BeginChangeCheck();
                    var value = EditorGUILayout.Slider(label, property.floatValue * factor, bounds.Minimum * factor, bounds.Maximum * factor);
                    ApplySlider(property, value, factor, EditorGUI.EndChangeCheck());
                }
            }
        }

        internal static void ApplySlider(SerializedProperty property, float value, float factor, bool changed)
        {
            if (changed)
                property.floatValue = value / factor;
        }

        static string Suffix(ParamUnit unit) => unit switch
        {
            ParamUnit.Meters => " (m)",
            ParamUnit.MetersPerSecond => " (m/s)",
            ParamUnit.Radians => " (°)",
            ParamUnit.Seconds => " (s)",
            _ => ""
        };

        static string Clamped(LegParams settings)
        {
            var sanitized = LegParamsSpec.Sanitize(settings);
            var names = new List<string>();
            for (var i = 0; i < LegParamsSpec.Count; i++)
                if (!LegParamsSpec.Get(sanitized, (LegParam)i).Equals(LegParamsSpec.Get(settings, (LegParam)i)))
                    names.Add(ObjectNames.NicifyVariableName(LegParamsSpec.Text((LegParam)i).Name));
            return string.Join(", ", names);
        }

        static void FillFeet(LegIKAuthoring ik)
        {
            var animator = LegIKAuthoring.RigAnimator(ik.transform);
            if (animator == null || !animator.isHuman)
            {
                Debug.LogWarning("SA: finding the heel and ball needs a humanoid Avatar. Enter them by hand instead.", ik);
                return;
            }
            if (!TryFill(ik.transform, animator, true, out var left) || !TryFill(ik.transform, animator, false, out var right))
            {
                Debug.LogWarning($"SA: {ik.name}: both legs must belong to this rig. Kept the current heel and ball settings. Check the Avatar mapping.", ik);
                return;
            }
            Undo.RecordObject(ik, "Find Heel And Ball");
            ik.LeftFoot = left;
            ik.RightFoot = right;
            EditorUtility.SetDirty(ik);
            Debug.Log($"SA: {ik.name}: set the heel and ball for both feet from {animator.name}. Check the orange gizmos in the Scene view.", ik);
        }

        static bool TryFill(Transform root, Animator animator, bool left, out FootShapeOverride value)
        {
            var foot = animator.GetBoneTransform(left ? HumanBodyBones.LeftFoot : HumanBodyBones.RightFoot);
            var knee = animator.GetBoneTransform(left ? HumanBodyBones.LeftLowerLeg : HumanBodyBones.RightLowerLeg);
            var hip = animator.GetBoneTransform(left ? HumanBodyBones.LeftUpperLeg : HumanBodyBones.RightUpperLeg);
            if (!LegIKAuthoring.Owns(root, hip) || !LegIKAuthoring.Owns(root, knee) || !LegIKAuthoring.Owns(root, foot))
            {
                value = default;
                return false;
            }
            var shape = FootShapes.Auto(root, foot, FootShapes.Toe(animator, foot, left), Vector3.Distance(hip.position, knee.position) + Vector3.Distance(knee.position, foot.position));
            value = new FootShapeOverride { Override = true, Heel = (Vector3)Conversions.ToUnity(shape.Heel), Ball = (Vector3)Conversions.ToUnity(shape.Ball) };
            return true;
        }
    }
}
