using SA.Editor;
using SA.Humanoid;
using UnityEditor;
using UnityEngine;

namespace SA.Reactions.Editor
{
    [CustomEditor(typeof(RagdollAuthoring))]
    public class RagdollAuthoringEditor : UnityEditor.Editor
    {
        static readonly string[] RoleLabels =
        {
            "Pelvis", "Torso", "Head", "Left upper arm", "Right upper arm", "Left forearm", "Right forearm",
            "Left hand", "Right hand", "Left thigh", "Right thigh", "Left shin", "Right shin", "Left foot", "Right foot"
        };

        bool overrides;

        [MenuItem("Tools/SA/Set Up Ragdoll")]
        static void SetUpSelection() => CharacterSetup.SetUpSelection(ConfigureRagdoll);

        static void ConfigureRagdoll(GameObject root)
        {
            if (!root.TryGetComponent<RagdollAuthoring>(out _))
                Undo.AddComponent<RagdollAuthoring>(root);
            var rig = root.GetComponent<RigAuthoring>();
            Undo.RecordObject(rig, "Set Up SA Ragdoll");
            rig.Engine = Engine.Cpu;
            rig.Inertialize = true;
            EditorUtility.SetDirty(rig);
        }

        public override void OnInspectorGUI()
        {
            var authoring = (RagdollAuthoring)target;
            if (GUILayout.Button("Set Up Character"))
            {
                CharacterSetup.Configure(authoring.gameObject);
                ConfigureRagdoll(authoring.gameObject);
            }
            serializedObject.Update();
            DrawPropertiesExcluding(serializedObject, "m_Script", "Overrides");
            DrawGetUpHelp(authoring);
            overrides = EditorGUILayout.Foldout(overrides, "Bone overrides (optional)", true);
            if (overrides)
            {
                var bones = serializedObject.FindProperty("Overrides");
                for (var i = 0; i < Roles.Count; i++)
                {
                    var entry = i < bones.arraySize ? bones.GetArrayElementAtIndex(i) : null;
                    var existing = entry != null ? entry.objectReferenceValue : null;
                    var bone = EditorGUILayout.ObjectField(RoleLabels[i], existing, typeof(Transform), true);
                    if (bone == existing)
                        continue;
                    if (entry == null)
                    {
                        bones.arraySize = Roles.Count;
                        entry = bones.GetArrayElementAtIndex(i);
                    }
                    entry.objectReferenceValue = bone;
                }
                EditorGUILayout.HelpBox("Leave empty to use the Humanoid Avatar or bone-name matching.", MessageType.Info);
            }
            serializedObject.ApplyModifiedProperties();
        }

        static void DrawGetUpHelp(RagdollAuthoring authoring)
        {
            var rig = authoring.GetComponent<RigAuthoring>();
            if (authoring.GetUpFromBack != null)
            {
                if (authoring.StandAfterGetUp == null)
                    EditorGUILayout.HelpBox("Assign Stand After Get Up (usually the idle clip) so the character can blend into standing after getting up, or clear Get Up From Back.", MessageType.Error);
                else if (rig == null || !rig.Inertialize)
                {
                    EditorGUILayout.HelpBox("Tick Rig Authoring > Inertialize so the fallen pose can blend into the get-up clip.", MessageType.Error);
                    if (rig != null && GUILayout.Button("Enable Inertialize on Rig Authoring"))
                    {
                        Undo.RecordObject(rig, "Enable Inertialize");
                        rig.Inertialize = true;
                        EditorUtility.SetDirty(rig);
                    }
                }
                else if (authoring.transform.parent != null)
                    EditorGUILayout.HelpBox("Get-up moves the rig root in world space and will not run while this object has a parent.", MessageType.Warning);
                else
                    EditorGUILayout.HelpBox("Back-down get-up runs on a flat floor after Limp Seconds. Face-down and side poses stay limp; prone get-up and uneven terrain are not handled yet.", MessageType.Info);
            }
            else if (authoring.StandAfterGetUp != null)
                EditorGUILayout.HelpBox("Stand After Get Up is only used when Get Up From Back is assigned.", MessageType.Info);
        }
    }
}
