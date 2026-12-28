using System;
using System.IO;
using System.Linq;
using NUnit.Framework;
using SA.Reactions;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;

namespace SA.Reactions.Samples.Tests.Editor
{
    public class ReactionsDemoUalTestSetup : IPrebuildSetup, IPostBuildCleanup
    {
        internal const string ScratchKey = "SA.Reactions.Samples.GetUp.ScratchFolder";
        const string ScratchPrefix = "Assets/_SAReactionsDemoTest-";
        const string SceneName = "/ReactionsDemoUAL.unity";

        internal static string CreateScratch()
        {
            var guid = AssetDatabase.CreateFolder("Assets", "_SAReactionsDemoTest-" + Guid.NewGuid().ToString("N"));
            return string.IsNullOrEmpty(guid) ? throw new InvalidOperationException("Could not create the demo test folder.") : guid;
        }

        static string ScratchPath(string guid)
        {
            if (string.IsNullOrEmpty(guid))
                return "";
            var path = AssetDatabase.GUIDToAssetPath(guid);
            return !string.IsNullOrEmpty(path) && path.StartsWith(ScratchPrefix, StringComparison.Ordinal)
                && Guid.TryParseExact(path.Substring(ScratchPrefix.Length), "N", out _) ? path : "";
        }

        internal static void DeleteScratch(string guid)
        {
            var path = ScratchPath(guid);
            if (string.IsNullOrEmpty(path) || !AssetDatabase.IsValidFolder(path))
                return;
            for (var i = 0; i < SceneManager.sceneCount; i++)
            {
                var scene = SceneManager.GetSceneAt(i);
                if (scene.isLoaded && scene.path.StartsWith(path + "/", StringComparison.Ordinal))
                    return;
            }
            AssetDatabase.DeleteAsset(path);
        }

        public void Setup()
        {
            var cached = SessionState.GetString(ScratchKey, "");
            var previous = ScratchPath(cached);
            if (!string.IsNullOrEmpty(previous) && AssetDatabase.LoadAssetAtPath<SceneAsset>(previous + SceneName) != null)
                return;
            DeleteScratch(cached);
            var guid = CreateScratch();
            SessionState.SetString(ScratchKey, guid);
            try
            {
                var result = ReactionsDemoBuilder.BuildUal(AssetDatabase.GUIDToAssetPath(guid) + "/");
                if (!result.StartsWith("built ", StringComparison.Ordinal))
                    throw new InvalidOperationException("SA: PlayMode setup failed: " + result);
            }
            catch
            {
                Cleanup();
                throw;
            }
        }

        public void Cleanup()
        {
            var guid = SessionState.GetString(ScratchKey, "");
            SessionState.EraseString(ScratchKey);
            DeleteScratch(guid);
        }
    }

    public class ReactionsDemoBuilderEditModeTests : IPrebuildSetup, IPostBuildCleanup
    {
        const string RunnerKey = "SA.Reactions.Samples.DirtyScene.Untitled";
        const string ReplacementKey = RunnerKey + ".Replacement";

        public void Setup()
        {
            var active = SceneManager.GetActiveScene();
            Cleanup();
            if (SceneManager.sceneCount == 1 && active.isLoaded && !active.isDirty && string.IsNullOrEmpty(active.path))
            {
                SessionState.SetString(RunnerKey, active.handle.GetRawData().ToString());
                if (Application.isBatchMode)
                    EditorSceneManager.newSceneCreated += TrackBootstrap;
            }
        }

        static void TrackBootstrap(Scene scene, NewSceneSetup setup, NewSceneMode mode)
        {
            if (mode != NewSceneMode.Single)
                return;
            SessionState.EraseString(RunnerKey);
            SessionState.EraseBool(ReplacementKey);
            if (setup == NewSceneSetup.EmptyScene && scene.isLoaded && !scene.isDirty && scene.rootCount == 0 &&
                string.IsNullOrEmpty(scene.path) && SceneManager.sceneCount == 1 && scene == SceneManager.GetActiveScene())
            {
                SessionState.SetString(RunnerKey, scene.handle.GetRawData().ToString());
                SessionState.SetBool(ReplacementKey, true);
            }
        }

        public void Cleanup()
        {
            EditorSceneManager.newSceneCreated -= TrackBootstrap;
            SessionState.EraseString(RunnerKey);
            SessionState.EraseBool(ReplacementKey);
        }

        [Test]
        public void BuildUalWiresLayToIdleAndIdleLoopOnNewAndExistingPrefabs()
        {
            var model = AssetDatabase.LoadAssetAtPath<GameObject>("Packages/com.humanoid.clips/Models/UAL1_Standard.fbx");
            if (model == null)
                Assert.Fail("Import Humanoid Clips before running the UAL sample tests.");
            var guid = ReactionsDemoUalTestSetup.CreateScratch();
            var folder = AssetDatabase.GUIDToAssetPath(guid);
            try
            {
                var built = ReactionsDemoBuilder.BuildUal(folder + "/");
                Assert.AreEqual("built " + folder + "/ReactionsDemoUAL.unity", built);
                var prefabPath = folder + "/UAL Ragdoll.prefab";
                var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(prefabPath);
                Assert.IsNotNull(prefab);
                var ragdoll = prefab.GetComponent<RagdollAuthoring>();
                Assert.IsNotNull(ragdoll);
                Assert.IsNotNull(ragdoll.GetUpFromBack);
                Assert.AreEqual("LayToIdle", ragdoll.GetUpFromBack.name);
                Assert.IsFalse(ragdoll.GetUpFromBack.isLooping);
                Assert.IsNotNull(ragdoll.StandAfterGetUp);
                Assert.AreEqual("Idle_Loop", ragdoll.StandAfterGetUp.name);
                Assert.IsTrue(ragdoll.StandAfterGetUp.isLooping);

                var contents = PrefabUtility.LoadPrefabContents(prefabPath);
                try
                {
                    var edit = contents.GetComponent<RagdollAuthoring>();
                    edit.GetUpFromBack = null;
                    edit.StandAfterGetUp = null;
                    PrefabUtility.SaveAsPrefabAsset(contents, prefabPath);
                }
                finally
                {
                    PrefabUtility.UnloadPrefabContents(contents);
                }

                var rebuilt = ReactionsDemoBuilder.BuildUal(folder + "/");
                Assert.AreEqual("built " + folder + "/ReactionsDemoUAL.unity", rebuilt);
                var upgraded = AssetDatabase.LoadAssetAtPath<GameObject>(prefabPath).GetComponent<RagdollAuthoring>();
                Assert.IsNotNull(upgraded.GetUpFromBack);
                Assert.AreEqual("LayToIdle", upgraded.GetUpFromBack.name);
                Assert.IsNotNull(upgraded.StandAfterGetUp);
                Assert.AreEqual("Idle_Loop", upgraded.StandAfterGetUp.name);
            }
            finally
            {
                ReactionsDemoUalTestSetup.DeleteScratch(guid);
            }
        }

        [Test]
        public void ScratchBuildAndPrebuildPreserveDirtyOpenScenesAndLiveActiveHandle()
        {
            if (AssetDatabase.LoadAssetAtPath<GameObject>("Packages/com.humanoid.clips/Models/UAL1_Standard.fbx") == null)
                Assert.Fail("Import Humanoid Clips before running the UAL sample tests.");
            var original = SceneManager.GetActiveScene();
            var originalSelection = Selection.objects;
            var saved = default(Scene);
            var initial = OpenScenes();
            var untitled = initial.FirstOrDefault(scene => scene.isLoaded && string.IsNullOrEmpty(scene.path));
            var hadUntitled = untitled.IsValid();
            var useRunner = hadUntitled && untitled.handle.GetRawData().ToString() == SessionState.GetString(RunnerKey, "") && untitled == original && !untitled.isDirty && initial.Length == 1;
            var batchRunner = useRunner && Application.isBatchMode;
            var bootstrap = batchRunner ? Snapshot(untitled) : null;
            var sceneSetup = NewSceneSetup.EmptyScene;
            if (batchRunner)
            {
                if (SessionState.GetBool(ReplacementKey, false))
                    Assert.AreEqual(0, untitled.rootCount, "The batch runner bootstrap must still be empty.");
                sceneSetup = BootstrapSetup(untitled);
            }
            var ownsUntitled = !hadUntitled;
            var marker = default(GameObject);
            if (hadUntitled && !useRunner)
                Assert.That(untitled.isDirty && untitled.rootCount > 0, Is.True, "The runner must supply its bootstrap scene or a populated dirty untitled scene.");
            var guid = ReactionsDemoUalTestSetup.CreateScratch();
            var folder = AssetDatabase.GUIDToAssetPath(guid);
            var key = ReactionsDemoUalTestSetup.ScratchKey;
            var previousFixture = SessionState.GetString(key, "");
            var setup = new ReactionsDemoUalTestSetup();
            var setupStarted = false;
            try
            {
                if (ownsUntitled)
                    untitled = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Additive);
                if (ownsUntitled || useRunner)
                {
                    marker = ObjectFactory.CreateGameObject(untitled, HideFlags.None, "Untitled sentinel");
                    marker.transform.position = new Vector3(3f, 4f, 5f);
                    var branch = ObjectFactory.CreateGameObject(untitled, HideFlags.None, "Branch");
                    branch.transform.SetParent(marker.transform, false);
                    var leaf = ObjectFactory.CreateGameObject(untitled, HideFlags.None, "Leaf");
                    leaf.transform.SetParent(branch.transform, false);
                    leaf.transform.localPosition = new Vector3(-1f, 2f, 0f);
                    leaf.SetActive(false);
                    var sibling = ObjectFactory.CreateGameObject(untitled, HideFlags.None, "Sibling");
                    sibling.transform.SetParent(marker.transform, false);
                    Assert.IsTrue(EditorSceneManager.MarkSceneDirty(untitled));
                    Assert.IsTrue(untitled.isDirty);
                }
                Assert.IsTrue(untitled.IsValid() && untitled.isLoaded);
                Assert.IsEmpty(untitled.path);
                Assert.IsTrue(untitled.isDirty, "The untitled scene must be dirty before the builder runs.");
                Assert.Greater(untitled.rootCount, 0, "The untitled scene must contain an object before the builder runs.");

                var path = folder + "/SavedSentinel.unity";
                ReactionsDemoBuilder.CopySceneTemplate(path);
                saved = EditorSceneManager.OpenScene(path, OpenSceneMode.Additive);
                Assert.IsTrue(saved.IsValid() && saved.isLoaded);
                var savedObject = ObjectFactory.CreateGameObject(saved, HideFlags.None, "Saved sentinel");
                Assert.AreEqual(saved, savedObject.scene);
                Assert.IsTrue(EditorSceneManager.SaveScene(saved));
                var diskPath = Path.Combine(Path.GetDirectoryName(Application.dataPath), path);
                var bytes = File.ReadAllBytes(diskPath);
                var savedPosition = new Vector3(7f, 8f, 9f);
                savedObject.transform.position = savedPosition;
                Assert.IsTrue(EditorSceneManager.MarkSceneDirty(saved));
                Assert.IsTrue(saved.isDirty);

                if (SceneManager.GetActiveScene() != untitled)
                    Assert.IsTrue(SceneManager.SetActiveScene(untitled), $"Cannot activate {untitled.handle} from {SceneManager.GetActiveScene().handle}.");
                Assert.AreEqual(untitled.handle, SceneManager.GetActiveScene().handle);

                var untitledRoots = untitled.GetRootGameObjects();
                var originalPoses = untitledRoots.Select(root => (root.transform.position, root.transform.rotation, root.transform.localScale)).ToArray();
                var hierarchy = Snapshot(untitled);
                var savedHierarchy = Snapshot(saved);
                var selected = marker != null ? marker : untitledRoots[0];
                Selection.activeGameObject = selected;
                var before = OpenScenes();

                var direct = folder + "/Direct/";
                Assert.That(ReactionsDemoBuilder.BuildUal(direct), Is.EqualTo("built " + direct + "ReactionsDemoUAL.unity"));
                VerifyPreserved();
                VerifyOutput(direct);

                SessionState.EraseString(key);
                setupStarted = true;
                setup.Setup();
                VerifyPreserved();
                VerifyOutput(AssetDatabase.GUIDToAssetPath(SessionState.GetString(key, "")) + "/");

                void VerifyPreserved()
                {
                    CollectionAssert.AreEqual(before, OpenScenes());
                    Assert.AreEqual(untitled, SceneManager.GetActiveScene());
                    Assert.AreEqual(selected, Selection.activeGameObject);
                    Assert.IsTrue(saved.isLoaded && saved.isDirty);
                    Assert.IsTrue(untitled.isLoaded && untitled.isDirty);
                    Assert.AreEqual(path, saved.path);
                    Assert.IsEmpty(untitled.path);
                    CollectionAssert.AreEqual(untitledRoots, untitled.GetRootGameObjects());
                    CollectionAssert.AreEqual(originalPoses, untitled.GetRootGameObjects().Select(root =>
                        (root.transform.position, root.transform.rotation, root.transform.localScale)).ToArray());
                    CollectionAssert.AreEqual(hierarchy, Snapshot(untitled));
                    CollectionAssert.AreEqual(savedHierarchy, Snapshot(saved));
                    Assert.AreEqual(savedPosition, savedObject.transform.position);
                    CollectionAssert.AreEqual(bytes, File.ReadAllBytes(diskPath), "The open dirty saved scene was written.");
                }
            }
            finally
            {
                try
                {
                    if (setupStarted)
                    {
                        try
                        {
                            setup.Cleanup();
                        }
                        finally
                        {
                            SessionState.SetString(key, previousFixture);
                        }
                    }
                }
                finally
                {
                    try
                    {
                        if (original.IsValid() && original.isLoaded && SceneManager.GetActiveScene() != original)
                            Assert.IsTrue(SceneManager.SetActiveScene(original));
                        if (ownsUntitled && untitled.IsValid() && untitled.isLoaded)
                            Assert.IsTrue(EditorSceneManager.CloseScene(untitled, true));
                        if (saved.IsValid() && saved.isLoaded)
                            Assert.IsTrue(EditorSceneManager.CloseScene(saved, true));
                        if (useRunner && marker != null)
                        {
                            if (batchRunner)
                                Assert.AreEqual(untitled, marker.scene);
                            UnityEngine.Object.DestroyImmediate(marker);
                            if (batchRunner)
                            {
                                CollectionAssert.AreEqual(initial, OpenScenes());
                                Assert.AreEqual(original, SceneManager.GetActiveScene());
                                Assert.IsTrue(untitled.isLoaded && string.IsNullOrEmpty(untitled.path));
                                Assert.AreEqual(SessionState.GetString(RunnerKey, ""), untitled.handle.GetRawData().ToString());
                                CollectionAssert.AreEqual(bootstrap, Snapshot(untitled));
                                Assert.AreEqual(sceneSetup, BootstrapSetup(untitled));
                                var clean = EditorSceneManager.NewScene(sceneSetup, NewSceneMode.Single);
                                Assert.IsTrue(clean.isLoaded && !clean.isDirty);
                                Assert.AreEqual(sceneSetup, BootstrapSetup(clean));
                            }
                        }
                    }
                    finally
                    {
                        Selection.objects = originalSelection.Where(obj => obj != null).ToArray();
                        ReactionsDemoUalTestSetup.DeleteScratch(guid);
                    }
                }
            }
        }

        static NewSceneSetup BootstrapSetup(Scene scene)
        {
            var roots = scene.GetRootGameObjects();
            if (roots.Length == 0)
                return NewSceneSetup.EmptyScene;
            Assert.AreEqual(2, roots.Length);
            Assert.IsTrue(roots.All(root => root.transform.childCount == 0));
            Assert.IsTrue(roots.Any(root => root.name == "Main Camera" && root.GetComponent<Camera>() != null));
            Assert.IsTrue(roots.Any(root => root.name == "Directional Light" && root.GetComponent<Light>() != null));
            return NewSceneSetup.DefaultGameObjects;
        }

        static (Transform node, Transform parent, int sibling, bool enabled, Vector3 position, Quaternion rotation, Vector3 scale)[] Snapshot(Scene scene) =>
            scene.GetRootGameObjects().SelectMany(root => root.GetComponentsInChildren<Transform>(true))
                .Select(node => (node, node.parent, node.GetSiblingIndex(), node.gameObject.activeSelf,
                    node.localPosition, node.localRotation, node.localScale)).ToArray();

        static void VerifyOutput(string dir)
        {
            var main = dir + "ReactionsDemoUAL.unity";
            var sub = dir + "ReactionsDemoUALSub.unity";
            Assert.IsNotNull(AssetDatabase.LoadAssetAtPath<SceneAsset>(main));
            Assert.IsNotNull(AssetDatabase.LoadAssetAtPath<SceneAsset>(sub));
            CollectionAssert.Contains(AssetDatabase.GetDependencies(main, false), sub);
            var dependencies = AssetDatabase.GetDependencies(sub, false);
            CollectionAssert.Contains(dependencies, dir + "UAL Ragdoll.prefab");
            CollectionAssert.Contains(dependencies, dir + "UAL Inertial.prefab");
            Assert.IsEmpty(AssetDatabase.FindAssets("ReactionsBuildScratch t:Scene", new[] { dir.TrimEnd('/') }));
        }

        static Scene[] OpenScenes()
        {
            var scenes = new Scene[SceneManager.sceneCount];
            for (var i = 0; i < scenes.Length; i++)
                scenes[i] = SceneManager.GetSceneAt(i);
            return scenes;
        }

    }
}
