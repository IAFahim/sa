using System.Collections.Generic;
using UnityEditor;
using UnityEngine;
using SA;

namespace SA.Shape.Unity.Editor
{
    [CustomEditor(typeof(ShapeAuthoring))]
    public class ShapeAuthoringInspector : UnityEditor.Editor
    {
        TextAsset cachedSource;
        RigAuthoring cachedRig;
        int cachedScaffold;
        string[] cachedNames = System.Array.Empty<string>();
        string[] cachedMorphs = System.Array.Empty<string>();

        SA.Animation.AssetId cachedTarget;
        SA.Motion.Numerics.Float3[] cachedRest = System.Array.Empty<SA.Motion.Numerics.Float3>();

        public override void OnInspectorGUI()
        {
            var authoring = (ShapeAuthoring)target;
            serializedObject.Update();
            EditorGUILayout.PropertyField(serializedObject.FindProperty("Family"));
            EditorGUILayout.PropertyField(serializedObject.FindProperty("Definition"));
            EditorGUILayout.PropertyField(serializedObject.FindProperty("ApplyRootMotion"));
            EditorGUILayout.PropertyField(serializedObject.FindProperty("LivePhysical"));
            EditorGUILayout.PropertyField(serializedObject.FindProperty("MassPolicy"));
            EditorGUILayout.PropertyField(serializedObject.FindProperty("Wardrobe"), true);
            serializedObject.ApplyModifiedProperties();
            if (authoring.LivePhysical)
                EditorGUILayout.HelpBox("Live-physical start: runtime shape requests are refused while live-physical. Clear LivePhysical to customize, then request one fixed-step rebuild.", MessageType.Info);
            if (authoring.Definition == null || authoring.Definition.Source == null)
            {
                EditorGUILayout.HelpBox("Create an SA Shape Definition, assign the .sashape file to its Source, then drop the definition here.", MessageType.Error);
                return;
            }
            var family = authoring.Family != null ? authoring.Family : authoring.GetComponent<SharedFamilyAuthoring>();
            if (authoring.ApplyRootMotion && family != null && !family.ExtractRootMotion)
                EditorGUILayout.HelpBox("Enable Extract Root Motion on Shared Family to move this rig from its clips.", MessageType.Info);
            var rig = family != null && family.Rig != null ? family.Rig : authoring.GetComponent<RigAuthoring>();
            if (family == null || rig == null)
            {
                EditorGUILayout.HelpBox("Assign the family and its rig to preview named channels. Saved requests stay editable below.", MessageType.Info);
                serializedObject.Update();
                EditorGUILayout.PropertyField(serializedObject.FindProperty("Requests"), true);
                serializedObject.ApplyModifiedProperties();
                return;
            }
            var scaffold = rig.transform.hierarchyCount;
            if (cachedSource != authoring.Definition.Source || cachedRig != rig || cachedScaffold != scaffold)
            {
                cachedSource = authoring.Definition.Source;
                cachedRig = rig;
                cachedScaffold = scaffold;
                cachedMorphs = ShapeBaker.MeshMorphNames(rig);
                string rigError;
                string[] rigNames;
                if (!SA.Editor.ShapeRigContext.Describe(rig, family, out rigNames, out var pose, out cachedTarget, out rigError))
                {
                    EditorGUILayout.HelpBox(rigError, MessageType.Error);
                    cachedSource = null;
                    return;
                }
                cachedNames = rigNames;
                cachedRest = System.Array.ConvertAll(pose, bone => bone.Position);
            }
            var saved = authoring.Requests != null ? authoring.Requests.ToArray() : System.Array.Empty<ShapeRequest>();
            ShapeInspectorRow[] rows;
            string warning;
            string error;
            if (!ShapeInspectorModel.Describe(authoring.Definition.Source, cachedNames, cachedMorphs,
                cachedTarget, cachedRest, saved,
                out var asset, out rows, out warning, out error))
            {
                if (!EditorApplication.isPlayingOrWillChangePlaymode &&
                    ShapeProfileMigration.Review(authoring, out _, out var details))
                {
                    EditorGUILayout.HelpBox("This shape matches the rig before shared Humanoid calibration. Save a new copy and review it before rebaking.", MessageType.Warning);
                    if (GUILayout.Button("Review calibrated copy..."))
                        CreateCopy(authoring, details);
                }
                else
                    EditorGUILayout.HelpBox(error, MessageType.Error);
                return;
            }
            if (!string.IsNullOrEmpty(warning))
                EditorGUILayout.HelpBox(warning, MessageType.Warning);
            EditorGUILayout.LabelField("Channels (" + rows.Length + ")", EditorStyles.boldLabel);
            foreach (var row in rows)
            {
                var value = EditorGUILayout.Slider(new GUIContent(row.Name, "Channel " + row.Id + ", default " + row.Default), row.Requested, row.Minimum, row.Maximum);
                if (value != row.Requested)
                    StoreRequest(authoring, row, value);
            }
            if (asset != null && asset.MorphNames.Length > 0)
                EditorGUILayout.HelpBox("Corrective morphs (" + asset.MorphNames.Length + "): " + string.Join(", ", asset.MorphNames) + ". Corrective morphs are unavailable because SA skinning does not apply their vertex deltas.", MessageType.Warning);
        }

        static void CreateCopy(ShapeAuthoring actor, string details)
        {
            if (!EditorUtility.DisplayDialog("Review shared calibration", details, "Choose destination", "Cancel"))
                return;
            var path = EditorUtility.SaveFilePanelInProject("Save calibrated shape", actor.Definition.Source.name + " Shared",
                "sashape", "Save a new .sashape under Assets. Existing files are protected.");
            if (string.IsNullOrEmpty(path))
                return;
            if (!ShapeProfileMigration.SaveCopy(actor, path, out var copy, out var error))
            {
                EditorUtility.DisplayDialog("Shape copy not ready", error, "Close");
                return;
            }
            EditorGUIUtility.PingObject(copy);
            if (EditorUtility.DisplayDialog("Calibrated copy imported", path + "\n\nCreate a new Shape Definition beside the copy and assign it to " +
                actor.name + "? Undo restores the previous assignment. The saved assets remain available.", "Assign copy", "Keep original"))
            {
                if (!ShapeProfileMigration.BindCopy(actor, copy, out error))
                    EditorUtility.DisplayDialog("Keep the original binding", error, "Close");
            }
        }

        static void StoreRequest(ShapeAuthoring authoring, ShapeInspectorRow row, float value)
        {
            Undo.RecordObject(authoring, "Edit shape request");
            if (authoring.Requests == null)
                authoring.Requests = new List<ShapeRequest>();
            for (var i = 0; i < authoring.Requests.Count; i++)
                if (authoring.Requests[i].Id == row.Id)
                {
                    authoring.Requests[i] = new ShapeRequest { Id = row.Id, Name = row.Name, Value = value };
                    EditorUtility.SetDirty(authoring);
                    return;
                }
            authoring.Requests.Add(new ShapeRequest { Id = row.Id, Name = row.Name, Value = value });
            EditorUtility.SetDirty(authoring);
        }
    }
}
