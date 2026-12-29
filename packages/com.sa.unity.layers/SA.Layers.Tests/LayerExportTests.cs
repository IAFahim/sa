using System;
using System.IO;
using NUnit.Framework;
using SA.Editor;
using SA.Reactions;
using UnityEditor;
using UnityEngine;
using Object = UnityEngine.Object;

namespace SA.Layers.Tests
{
    public class LayerExportTests
    {
        [Test]
        public void LayerAndReactionClipsUseTheSameRigKeys()
        {
            var actor = new GameObject("Runner");
            var database = ScriptableObject.CreateInstance<MotionDatabaseAsset>();
            var clip = new AnimationClip { name = "Catch" };
            var path = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N") + ".json");
            try
            {
                var rig = actor.AddComponent<RigAuthoring>();
                rig.DiscoverClips = false;
                var root = new GameObject("Root").transform;
                root.SetParent(actor.transform, false);
                AnimationUtility.SetEditorCurve(clip, EditorCurveBinding.FloatCurve("Root", typeof(Transform), "m_LocalPosition.x"),
                    AnimationCurve.Linear(0, 0, 1, 1));
                database.name = "CatchSet";
                database.Clips.Add(new MotionDatabaseAsset.ClipEntry
                {
                    Clip = clip, Tags = 257, AllowMirror = true, FallbackPlanarVelocity = new Vector2(1, 2)
                });
                var layers = actor.AddComponent<LayeredCharacterAuthoring>();
                layers.MotionDatabase = database;
                layers.RootBone = root;
                layers.QueryIntervalSeconds = .125f;
                var reaction = actor.AddComponent<RagdollAuthoring>();
                reaction.Flinch = clip;
                reaction.RecoverSeconds = 1.75f;

                RigJsonExport.Save(rig, path);
                var json = File.ReadAllText(path);
                StringAssert.Contains("\"rigClipCount\": 1", json);
                StringAssert.Contains("\"QueryIntervalSeconds\": 0.125", json);
                StringAssert.Contains("\"RootBone\": \"Root\"", json);
                StringAssert.Contains("\"Clip\": \"Catch\"", json);
                StringAssert.Contains("\"Tags\": 257", json);
                StringAssert.Contains("\"AllowMirror\": true", json);
                StringAssert.Contains("\"Flinch\": \"Catch\"", json);
                StringAssert.Contains("\"RecoverSeconds\": 1.75", json);
            }
            finally
            {
                Object.DestroyImmediate(actor);
                Object.DestroyImmediate(clip);
                Object.DestroyImmediate(database);
                File.Delete(path);
            }
        }
    }
}
