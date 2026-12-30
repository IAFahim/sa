using System.Collections;
using System.IO;
using NUnit.Framework;
using SA.Inbetween.Clips.Editor;
using Unity.Entities;
using Unity.Scenes;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;
using Object = UnityEngine.Object;

namespace SA.Inbetween.Clips.Tests
{
    public sealed class DemoReadinessTests
    {
        const string JumpResult = "Assets/InbetweenDemo/MidAirJump.saclip";

        [UnityTest]
        public IEnumerator A_hung_step_is_stopped_at_the_step_limit_and_the_First_Bridge_window_says_so()
        {
            PlaytestTests.RequireFakeTools();
            PlaytestTests.Fresh();
            var pose = PlaytestTests.Pose();
            var limit = InbetweenSettings.StepLimitSeconds;
            var window = ScriptableObject.CreateInstance<DemoWindow>();
            using var tools = new PlaytestTests.FakeTools(60, 0);
            try
            {
                InbetweenSettings.StepLimitSeconds = 2f;
                var recipe = PlaytestTests.PoseRecipe("Hung", pose);
                window.Use(recipe);
                Assert.IsTrue(window.Generate(), window.Message);
                var begun = EditorApplication.timeSinceStartup;
                var pid = -1;
                yield return PlaytestTests.Until(() => (pid = tools.Pid("generate")) > 0 || !RecipeRunner.IsRunning(recipe), 10.0);
                Assert.Greater(pid, 0, "the hung generator never reported its PID");
                yield return PlaytestTests.Until(() => !RecipeRunner.IsRunning(recipe), 30.0);
                var waited = EditorApplication.timeSinceStartup - begun;
                Assert.IsFalse(RecipeRunner.IsRunning(recipe), "the hung step was never stopped");
                Assert.Less(waited, 20.0, "stopping took too long");
                StringAssert.Contains("took longer than 2 seconds", RecipeRunner.Get(recipe).Error);
                window.Refresh();
                Assert.AreEqual(MessageType.Error, window.Kind, window.Message);
                StringAssert.Contains("took longer than 2 seconds", window.Message);
                StringAssert.Contains("Nothing was written", window.Message);
                Assert.IsNull(recipe.Output);
                Assert.IsFalse(File.Exists(RecipeRunner.OutputPath(recipe)));
                yield return PlaytestTests.Until(() => !PlaytestTests.Alive(pid), 5.0);
                Assert.IsFalse(PlaytestTests.Alive(pid), "the generator process was left running");
                Assert.IsTrue(window.CanGenerate(), "Generate must be pressable again");
            }
            finally
            {
                InbetweenSettings.StepLimitSeconds = limit;
                Object.DestroyImmediate(window);
                Object.DestroyImmediate(pose);
                AssetDatabase.DeleteAsset(PlaytestTests.Folder);
            }
        }

        [UnityTest]
        public IEnumerator The_demo_backup_puts_the_finished_result_back_in_one_click()
        {
            PlaytestTests.RequireFakeTools();
            if (AssetDatabase.IsValidFolder(DemoScene.Folder) || AssetDatabase.IsValidFolder(DemoBackup.GenerationDemoFolder) || Directory.Exists(DemoBackup.Root))
                Assert.Ignore("this project already has a demo or a demo backup; this test would replace it");
            using var tools = new PlaytestTests.FakeTools(0, 0);
            var window = ScriptableObject.CreateInstance<DemoWindow>();
            try
            {
                AssetDatabase.CreateFolder("Assets", Path.GetFileName(DemoScene.Folder));
                var pose = PlaytestTests.Pose();
                AssetDatabase.CreateAsset(pose, DemoScene.Folder + "/Pose.asset");
                var recipe = ScriptableObject.CreateInstance<InbetweenRecipe>();
                recipe.Start = new ClipFrame { Kind = SourceKind.Pose, Pose = pose };
                recipe.Goals.Clear();
                recipe.Goals.Add(new ClipFrame { Kind = SourceKind.Pose, Pose = pose });
                AssetDatabase.CreateAsset(recipe, DemoScene.RecipePath);
                Assert.IsTrue(RecipeRunner.Start(recipe, out var error), error);
                yield return PlaytestTests.Until(() => !RecipeRunner.IsRunning(recipe), 30.0);
                Assert.AreEqual(RecipeState.UpToDate, RecipeRunner.StateOf(recipe), RecipeRunner.Get(recipe).Error);
                var result = File.ReadAllBytes(RecipeRunner.OutputPath(recipe));

                Assert.IsTrue(DemoBackup.TrySave(out var report), report);
                Assert.IsTrue(DemoBackup.Exists);
                StringAssert.StartsWith("Backup of the finished demo", DemoBackup.Describe());

                AssetDatabase.DeleteAsset(RecipeRunner.OutputPath(recipe));
                recipe.DurationSeconds = 1.5f;
                EditorUtility.SetDirty(recipe);
                AssetDatabase.CreateAsset(new AnimationClip(), DemoScene.Folder + "/Stray.anim");
                AssetDatabase.SaveAssets();
                Assert.AreNotEqual(RecipeState.UpToDate, RecipeRunner.StateOf(recipe));

                Assert.IsTrue(window.UseBackup(), window.Message);
                var restored = AssetDatabase.LoadAssetAtPath<InbetweenRecipe>(DemoScene.RecipePath);
                var outputLine = "";
                foreach (var line in File.ReadAllLines(DemoScene.RecipePath)) if (line.Contains("Output:")) outputLine = line.Trim();
                var outputPath = DemoScene.Folder + "/" + DemoScene.RecipeName + ".saclip";
                Assert.IsTrue(restored.Output != null, window.Message + "\nrecipe file: " + outputLine + "\nresult guid now: " + AssetDatabase.AssetPathToGUID(outputPath) + " loads: " + (AssetDatabase.LoadAssetAtPath<SaClipAsset>(outputPath) != null));
                Assert.AreEqual(RecipeState.UpToDate, RecipeRunner.StateOf(restored), window.Message);
                Assert.AreEqual(result, File.ReadAllBytes(RecipeRunner.OutputPath(restored)), "the result is not the one that was backed up");
                Assert.Less(restored.DurationSeconds, 1.5f, "the recipe settings were not put back");
                Assert.IsFalse(File.Exists(DemoScene.Folder + "/Stray.anim"), "a file made after the backup was left");
                Assert.AreSame(restored, window.Recipe);
                StringAssert.Contains("Up to date", window.Message);
            }
            finally
            {
                Object.DestroyImmediate(window);
                AssetDatabase.DeleteAsset(DemoScene.Folder);
                if (Directory.Exists(DemoBackup.Root)) Directory.Delete(DemoBackup.Root, true);
            }
        }

        const string InstalledModels = "Packages/com.humanoid.clips/Models";

        [Test, Category("RealAssets")]
        public void Default_discovery_uses_installed_Humanoids_only_when_project_inputs_are_incomplete()
        {
            var local = DemoScene.Find("Assets");
            var installed = AssetDatabase.IsValidFolder(InstalledModels);
            var picked = DemoScene.Find();
            TestContext.WriteLine($"Inbetween discovery: installed={installed}, projectReady={local.Ready}, ready={picked.Ready}");
            foreach (var path in picked.NotHumanoid)
                StringAssert.StartsWith("Assets/", path, "Only project importers are eligible for repair.");
            SamePicks(picked, DemoScene.Find());
            if (local.Ready || !installed)
            {
                SamePicks(local, picked);
                return;
            }

            Usable(picked);
            Assert.IsTrue(FromInstalledModels(picked.Character) || FromInstalledModels(picked.Start) ||
                FromInstalledModels(picked.Goal));
            TestContext.WriteLine($"Inbetween picks: {AssetDatabase.GetAssetPath(picked.Character)}, " +
                $"{AssetDatabase.GetAssetPath(picked.Start)}, {AssetDatabase.GetAssetPath(picked.Goal)}");
            foreach (var asset in new Object[] { picked.Character, picked.Start, picked.Goal, picked.StartModel, picked.GoalModel })
            {
                Assert.IsNotNull(asset);
                var path = AssetDatabase.GetAssetPath(asset);
                Assert.IsTrue(path.StartsWith("Assets/", System.StringComparison.Ordinal) || FromInstalledModels(asset), path);
            }

            var packageOnly = DemoScene.Find("Packages/com.humanoid.clips");
            Usable(packageOnly);
            Assert.IsTrue(FromInstalledModels(packageOnly.Character));
            Assert.IsTrue(FromInstalledModels(packageOnly.Start));
            Assert.IsTrue(FromInstalledModels(packageOnly.Goal));
            Assert.IsEmpty(packageOnly.NotHumanoid);
        }

        [TestCase(null)]
        [TestCase("")]
        [TestCase(" ")]
        [TestCase("Assets/SA Inbetween Nonexistent Discovery Probe")]
        public void Invalid_explicit_discovery_root_never_falls_back(string root)
        {
            if (!string.IsNullOrWhiteSpace(root)) root = AssetDatabase.GenerateUniqueAssetPath(root);
            Assert.IsTrue(string.IsNullOrWhiteSpace(root) || !AssetDatabase.IsValidFolder(root));
            var result = DemoScene.Find(root);
            Assert.IsFalse(result.Ready);
            Assert.IsNull(result.Character);
            Assert.IsNull(result.Start);
            Assert.IsNull(result.Goal);
            Assert.IsEmpty(result.NotHumanoid);
        }

        [Test]
        public void An_explicit_empty_folder_never_uses_package_fallback()
        {
            var folder = NewSearchFolder();
            try
            {
                var picks = DemoScene.Find(folder);
                Assert.IsFalse(picks.Ready);
                Assert.IsNull(picks.Character);
                Assert.IsNull(picks.Start);
                Assert.IsNull(picks.Goal);
                Assert.IsEmpty(picks.NotHumanoid);
            }
            finally
            {
                AssetDatabase.DeleteAsset(folder);
            }
        }

        [Test, Category("RealAssets")]
        public void A_local_character_can_use_installed_takes_until_local_takes_are_ready()
        {
            var local = DemoScene.Find("Assets");
            if (local.Ready || !AssetDatabase.IsValidFolder(InstalledModels))
            {
                SamePicks(local, DemoScene.Find());
                return;
            }

            var neededCharacter = local.Character == null;
            var package = DemoScene.Find(InstalledModels);
            Usable(package);
            var folder = NewSearchFolder();
            try
            {
                CopyForDiscovery(package.Character, folder);
                var rigPath = folder + "/" + Path.GetFileName(AssetDatabase.GetAssetPath(package.Character));
                var rig = (ModelImporter)AssetImporter.GetAtPath(rigPath);
                Assert.IsNotNull(rig);
                Assert.IsTrue(rig.assetPath.StartsWith(folder + "/", System.StringComparison.Ordinal));
                rig.importAnimation = false;
                rig.SaveAndReimport();
                var localRig = DemoScene.Find(folder);
                Assert.IsNotNull(localRig.Character, localRig.Problem);
                Assert.IsFalse(localRig.Ready);
                if (neededCharacter)
                {
                    Assert.AreSame(localRig.Character, DemoScene.Find("Assets").Character);
                    var mixed = DemoScene.Find();
                    Usable(mixed);
                    Assert.AreSame(localRig.Character, mixed.Character);
                    Assert.IsTrue(FromInstalledModels(mixed.Start));
                    Assert.IsTrue(FromInstalledModels(mixed.StartModel));
                    Assert.IsTrue(FromInstalledModels(mixed.GoalModel));
                    TestContext.WriteLine("Inbetween mixed inputs: project character and installed start take");
                }

                rig = (ModelImporter)AssetImporter.GetAtPath(rigPath);
                rig.importAnimation = true;
                rig.SaveAndReimport();
                CopyForDiscovery(package.Start, folder);
                CopyForDiscovery(package.Goal, folder);
                Usable(DemoScene.Find(folder));
                local = DemoScene.Find("Assets");
                Usable(local);
                SamePicks(local, DemoScene.Find());
                TestContext.WriteLine("Inbetween project-only ready choice preserved");
            }
            finally
            {
                AssetDatabase.DeleteAsset(folder);
            }
        }

        static string NewSearchFolder()
        {
            var path = AssetDatabase.GenerateUniqueAssetPath("Assets/SA Inbetween Search Test");
            var guid = AssetDatabase.CreateFolder("Assets", Path.GetFileName(path));
            Assert.IsNotEmpty(guid);
            return AssetDatabase.GUIDToAssetPath(guid);
        }

        static void CopyForDiscovery(Object source, string folder)
        {
            var sourcePath = AssetDatabase.GetAssetPath(source);
            Assert.IsTrue(FromInstalledModels(source), sourcePath);
            var target = folder + "/" + Path.GetFileName(sourcePath);
            if (AssetDatabase.LoadMainAssetAtPath(target) != null) return;
            Assert.IsTrue(AssetDatabase.CopyAsset(sourcePath, target), sourcePath);
            AssetDatabase.ImportAsset(target, ImportAssetOptions.ForceSynchronousImport);
            var copiedGuid = AssetDatabase.AssetPathToGUID(target);
            Assert.IsNotEmpty(copiedGuid);
            Assert.AreNotEqual(AssetDatabase.AssetPathToGUID(sourcePath), copiedGuid);
        }

        static bool FromInstalledModels(Object asset) =>
            AssetDatabase.GetAssetPath(asset).StartsWith(InstalledModels + "/", System.StringComparison.Ordinal);

        static void Usable(DemoPicks picks)
        {
            Assert.IsTrue(picks.Ready, picks.Problem);
            Assert.IsTrue(InbetweenDiagnostics.IsHumanoid(picks.Character));
            Assert.IsNotNull(picks.Character.GetComponentInChildren<SkinnedMeshRenderer>(true));
            Assert.IsNotNull(picks.Start);
            Assert.IsNotNull(picks.Goal);
            Assert.IsTrue(picks.Start.isHumanMotion);
            Assert.IsTrue(picks.Goal.isHumanMotion);
            Assert.Greater(picks.Start.length, 0f);
            Assert.Greater(picks.Goal.length, 0f);
            foreach (var path in picks.NotHumanoid)
                StringAssert.StartsWith("Assets/", path);
        }

        static void SamePicks(DemoPicks expected, DemoPicks actual)
        {
            Assert.AreEqual(expected.Ready, actual.Ready);
            Assert.AreEqual(expected.Problem, actual.Problem);
            Assert.AreSame(expected.Character, actual.Character);
            Assert.AreSame(expected.Start, actual.Start);
            Assert.AreSame(expected.StartModel, actual.StartModel);
            Assert.AreSame(expected.Goal, actual.Goal);
            Assert.AreSame(expected.GoalModel, actual.GoalModel);
            Assert.AreEqual(expected.StartFrame, actual.StartFrame);
            Assert.AreEqual(expected.Height, actual.Height);
            Assert.AreEqual(expected.MidAir, actual.MidAir);
            Assert.AreEqual(expected.Jumps, actual.Jumps);
            CollectionAssert.AreEqual(expected.NotHumanoid, actual.NotHumanoid);
        }

        static (string Guid, long LocalId) AssetKey(Object asset)
        {
            Assert.IsTrue(asset != null);
            Assert.IsTrue(AssetDatabase.TryGetGUIDAndLocalFileIdentifier(asset, out string guid, out long localId));
            Assert.IsNotEmpty(guid);
            Assert.AreNotEqual(0L, localId);
            return (guid, localId);
        }

        [Test, Category("RealAssets")]
        public void Making_the_demo_scene_again_keeps_the_recipe_name_so_saved_files_keep_theirs()
        {
            if (!Application.isBatchMode) Assert.Ignore("replaces the open scene twice; run it in batch mode");
            var picks = DemoScene.Find();
            if (!picks.Ready) Assert.Ignore("no Humanoid clip and character in this project: " + picks.Problem);
            if (AssetDatabase.IsValidFolder(DemoScene.Folder)) Assert.Ignore(DemoScene.Folder + " already exists; this test would overwrite it");
            try
            {
                Assert.IsNotNull(DemoScene.Create(picks, NewSceneMode.Single, out _));
                var next = DemoScene.Find();
                var character = AssetKey(next.Character);
                var motion = AssetKey(next.Start);
                var again = DemoScene.Create(next, NewSceneMode.Single, out _);
                Assert.AreEqual(character, AssetKey(again.Character));
                Assert.AreEqual(motion, AssetKey(again.Start.Motion));
                Assert.AreEqual(DemoScene.RecipePath, AssetDatabase.GetAssetPath(again), "the second demo scene must reuse the recipe");
                Assert.AreEqual(AssetDatabase.AssetPathToGUID(DemoScene.RecipePath), AssetDatabase.AssetPathToGUID(AssetDatabase.GetAssetPath(again)));
                Assert.AreEqual(DemoScene.RecipeName, again.name);
                Assert.AreEqual(DemoScene.Folder + "/" + DemoScene.RecipeName + ".saclip", RecipeRunner.OutputPath(again));
                Assert.AreEqual(DemoScene.Folder + "/" + DemoScene.RecipeName + ".anim", SaClipExport.ExportPath(again));
                Assert.AreEqual(DemoScene.Folder + "/" + DemoScene.RecipeName + "_Humanoid.anim", SaClipHumanoidExport.ExportPath(again));
                Assert.AreEqual(DemoScene.Folder + "/" + DemoScene.RecipeName + ".fbx", SaClipFbxExport.ExportPath(again));
                Assert.IsTrue(File.ReadAllText(DemoScene.RecipePath).Contains("m_Name: " + DemoScene.RecipeName), "the saved recipe lost its name");

                EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
                var reloaded = EditorSceneManager.OpenScene(DemoScene.ScenePath, OpenSceneMode.Single);
                var savedRecipe = AssetDatabase.LoadAssetAtPath<InbetweenRecipe>(DemoScene.RecipePath);
                Assert.IsNotNull(savedRecipe);
                Assert.AreEqual(character, AssetKey(savedRecipe.Character));
                Assert.AreEqual(motion, AssetKey(savedRecipe.Start.Motion));
                GameObject savedCharacter = null;
                foreach (var actor in reloaded.GetRootGameObjects())
                    if (actor.name == DemoScene.CharacterName) savedCharacter = actor;
                Assert.IsTrue(InbetweenDiagnostics.IsHumanoid(savedCharacter));
                Assert.IsNotNull(savedCharacter.GetComponentInChildren<SkinnedMeshRenderer>(true));
            }
            finally
            {
                EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
                AssetDatabase.DeleteAsset(DemoScene.Folder);
            }
        }

        [UnityTest, Explicit("Requires a fresh batch project with the installed Humanoid Clips package")]
        public IEnumerator Installed_source_take_reloads_and_plays_in_the_Animator_and_SA_runtime()
        {
            Assert.IsTrue(Application.isBatchMode);
            var tools = InbetweenSettings.Tools();
            Assert.IsFalse(tools.Complete, "Use a consumer project without the generator.");
            Assert.IsEmpty(tools.Model, "Use a consumer project without the model.");
            Assert.IsFalse(AssetDatabase.IsValidFolder(DemoScene.Folder), "The demo already exists.");
            Assert.IsFalse(DemoScene.Find("Assets").Ready, "Use a fresh project without a local character and take pair.");
            var picks = DemoScene.Find();
            Usable(picks);
            Assert.IsTrue(FromInstalledModels(picks.Character));
            Assert.IsTrue(FromInstalledModels(picks.Start));
            Assert.IsTrue(FromInstalledModels(picks.Goal));
            Assert.IsTrue(picks.MidAir, DemoScene.Describe(picks));
            var originalTake = AssetKey(picks.Start);
            StringAssert.StartsWith("Assets/", SaClipConvert.OutputPath(picks.Start));
            Assert.AreEqual(1, SceneManager.sceneCount, "Use a single clean scene.");
            var active = SceneManager.GetActiveScene();
            Assert.IsFalse(active.isDirty);
            var previousScene = active.path;
            var saFolderExisted = AssetDatabase.IsValidFolder("Assets/SA");
            var materialsExisted = AssetDatabase.IsValidFolder(DemoBackup.SaMaterialsFolder);
            var shadersExisted = AssetDatabase.IsValidFolder("Assets/SA/Shaders");
            var rigAssets = ExistingRigAssets();
            var clipPath = DemoScene.Folder + "/InstalledSourceTake.saclip";
            var humanPath = "";
            var playedBoth = false;
            var report = "";
            try
            {
                var recipe = DemoScene.Create(picks, NewSceneMode.Single, out _);
                Assert.IsNotNull(recipe);
                Assert.AreEqual("", RecipeRunner.Problem(recipe));
                Assert.IsTrue(SaClipConvert.TryConvert(recipe.Start.Character, recipe.Start.Motion, out var bytes, out var error), error);
                File.WriteAllBytes(clipPath, bytes);
                AssetDatabase.ImportAsset(clipPath, ImportAssetOptions.ForceSynchronousImport);
                recipe.Output = AssetDatabase.LoadAssetAtPath<SaClipAsset>(clipPath);
                Assert.IsNotNull(recipe.Output);
                Assert.IsTrue(DemoScene.TrySave(recipe, out _, out error), error);
                humanPath = SaClipHumanoidExport.ExportPath(recipe);
                var humanClip = AssetDatabase.LoadAssetAtPath<AnimationClip>(humanPath);
                Assert.IsNotNull(humanClip);
                Assert.AreEqual(Path.ChangeExtension(humanPath, ".saclip"), SaClipConvert.OutputPath(humanClip));
                Assert.IsTrue(DemoRuntime.TryPrepare(recipe, out error), error);

                EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
                var reloaded = EditorSceneManager.OpenScene(DemoScene.ScenePath, OpenSceneMode.Single);
                recipe = AssetDatabase.LoadAssetAtPath<InbetweenRecipe>(DemoScene.RecipePath);
                Assert.IsNotNull(recipe);
                Assert.AreEqual(originalTake, AssetKey(recipe.Start.Motion));
                Assert.AreEqual(clipPath, AssetDatabase.GetAssetPath(recipe.Output));
                Assert.IsEmpty(recipe.BuiltFrom, "The converted fixture retains its source provenance.");
                var holder = DemoRuntime.Find(reloaded);
                Assert.IsNotNull(holder);
                var subscene = AssetDatabase.GetAssetPath(holder.SceneAsset);
                Assert.AreEqual(DemoRuntime.SubScenePath, subscene);
                Assert.IsTrue(holder.AutoLoadScene);
                Assert.IsTrue(DemoRuntime.TryPrepare(recipe, out error), error);
                Assert.AreEqual(subscene, AssetDatabase.GetAssetPath(DemoRuntime.Find(reloaded).SceneAsset));

                RecipePreview.Request(recipe.Output);
                yield return new EnterPlayMode();
                var started = Time.realtimeSinceStartup;
                while (!playedBoth && Time.realtimeSinceStartup - started < 60f)
                {
                    playedBoth = InstalledTakeIsPlaying(clipPath, humanPath, out report);
                    if (!playedBoth) yield return null;
                }
                yield return new ExitPlayMode();

                Assert.IsTrue(playedBoth, report);
                TestContext.WriteLine("Installed take played through the Animator and SA ECS: " + report);
            }
            finally
            {
                SessionState.EraseString(RecipePreview.PendingKey);
                if (!EditorApplication.isPlaying)
                {
                    if (string.IsNullOrEmpty(previousScene))
                        EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
                    else
                        EditorSceneManager.OpenScene(previousScene, OpenSceneMode.Single);
                    if (AssetDatabase.IsValidFolder(DemoScene.Folder)) AssetDatabase.DeleteAsset(DemoScene.Folder);
                    foreach (var path in ExistingRigAssets())
                        if (!rigAssets.Contains(path)) AssetDatabase.DeleteAsset(path);
                    if (!materialsExisted && AssetDatabase.IsValidFolder(DemoBackup.SaMaterialsFolder)) AssetDatabase.DeleteAsset(DemoBackup.SaMaterialsFolder);
                    if (!shadersExisted && AssetDatabase.IsValidFolder("Assets/SA/Shaders")) AssetDatabase.DeleteAsset("Assets/SA/Shaders");
                    if (!saFolderExisted && AssetDatabase.IsValidFolder("Assets/SA")) AssetDatabase.DeleteAsset("Assets/SA");
                }
            }
        }

        static System.Collections.Generic.List<string> ExistingRigAssets()
        {
            var paths = new System.Collections.Generic.List<string>();
            foreach (var folder in new[] { DemoBackup.SaMaterialsFolder, "Assets/SA/Shaders" })
                if (AssetDatabase.IsValidFolder(folder))
                    foreach (var guid in AssetDatabase.FindAssets("", new[] { folder }))
                        paths.Add(AssetDatabase.GUIDToAssetPath(guid));
            paths.Sort((left, right) =>
            {
                var length = right.Length.CompareTo(left.Length);
                return length != 0 ? length : string.CompareOrdinal(left, right);
            });
            return paths;
        }

        static bool InstalledTakeIsPlaying(string clipPath, string humanPath, out string report)
        {
            var player = Object.FindAnyObjectByType<SaClipPlayer>();
            report = player == null ? "No preview player" : player.Status;
            if (player == null || !player.IsPlaying || AssetDatabase.GetAssetPath(player.Clip) != clipPath) return false;
            var world = World.DefaultGameObjectInjectionWorld;
            if (world == null || !world.IsCreated) return false;
            var manager = world.EntityManager;
            manager.CompleteAllTrackedJobs();
            using var characters = manager.CreateEntityQuery(typeof(SharedContribution), typeof(SharedClipAsset));
            var count = characters.CalculateEntityCount();
            report += "; SA characters=" + count;
            if (count != 1) return false;
            var entity = characters.GetSingletonEntity();
            var contributions = manager.GetBuffer<SharedContribution>(entity, true);
            var clips = manager.GetBuffer<SharedClipAsset>(entity, true);
            var artifact = SA.Animation.Content.ContentIdentity.Hash(player.Clip.Bytes);
            var advanced = false;
            foreach (var contribution in contributions)
            {
                if (contribution.Clip <= 0 || contribution.Clip >= clips.Length || contribution.Weight != 1f || contribution.Sample <= 0.04)
                    continue;
                var blob = clips[contribution.Clip].Value;
                if (!blob.IsCreated || !blob.Value.Artifact.Equals(artifact)) continue;
                report += "; SA sample=" + contribution.Sample.ToString("F3", System.Globalization.CultureInfo.InvariantCulture);
                advanced = true;
                break;
            }
            if (!advanced) return false;
            foreach (var root in SceneManager.GetActiveScene().GetRootGameObjects())
            {
                if (root.name != DemoScene.CharacterName) continue;
                var animator = root.GetComponentInChildren<Animator>(true);
                if (animator == null || animator.runtimeAnimatorController == null || animator.GetCurrentAnimatorStateInfo(0).normalizedTime <= 0.04f)
                    return false;
                foreach (var info in animator.GetCurrentAnimatorClipInfo(0))
                    if (info.weight > 0f && info.clip.length > 0f && AssetDatabase.GetAssetPath(info.clip) == humanPath)
                    {
                        report += "; Animator=" + info.clip.name;
                        return true;
                    }
            }
            return false;
        }

        [UnityTest, Category("RealAssets")]
        public IEnumerator Play_in_SA_runtime_sets_up_one_SA_character_in_a_SubScene_and_plays_the_bridge()
        {
            if (!Application.isBatchMode) Assert.Ignore("replaces the open scene and enters Play mode; run it in batch mode");
            var picks = DemoScene.Find();
            if (!picks.Ready) Assert.Ignore("no Humanoid clip and character in this project: " + picks.Problem);
            if (AssetDatabase.LoadAssetAtPath<SaClipAsset>(JumpResult) == null) Assert.Ignore(JumpResult + " missing");
            if (AssetDatabase.IsValidFolder(DemoScene.Folder)) Assert.Ignore(DemoScene.Folder + " already exists; this test would overwrite it");
            var saFolderExisted = AssetDatabase.IsValidFolder("Assets/SA");
            var materialsExisted = AssetDatabase.IsValidFolder(DemoBackup.SaMaterialsFolder);
            var problems = "";
            try
            {
                var recipe = DemoScene.Create(picks, NewSceneMode.Single, out _);
                var bridge = AssetDatabase.LoadAssetAtPath<SaClipAsset>(JumpResult);
                recipe.Output = bridge;
                Assert.IsTrue(DemoRuntime.TryPrepare(recipe, out var error), error);
                Assert.IsTrue(DemoRuntime.TryPrepare(recipe, out error), "pressing it again must reuse the SA character: " + error);
                var main = SceneManager.GetActiveScene();
                Assert.IsNotNull(DemoRuntime.Find(main));
                var subScenes = 0;
                foreach (var root in main.GetRootGameObjects()) subScenes += root.GetComponentsInChildren<SubScene>(true).Length;
                Assert.AreEqual(1, subScenes, "exactly one SubScene");
                Assert.IsFalse(main.isDirty, "the demo scene was left unsaved");

                var sub = EditorSceneManager.OpenScene(DemoRuntime.SubScenePath, OpenSceneMode.Additive);
                try
                {
                    GameObject character = null;
                    foreach (var root in sub.GetRootGameObjects())
                        if (root.name == DemoRuntime.CharacterName) character = root;
                    Assert.IsNotNull(character, "the SA character is not in the SubScene");
                    var rig = character.GetComponent<RigAuthoring>();
                    Assert.IsNotNull(rig);
                    Assert.AreEqual(Engine.Cpu, rig.Engine);
                    var shared = character.GetComponent<SharedFamilyAuthoring>();
                    Assert.IsNotNull(shared);
                    Assert.AreSame(rig, shared.Rig);
                    Assert.AreEqual(1, shared.Clips.Count);
                    Assert.IsTrue(shared.Clips[0].humanMotion);
                    Assert.Greater(character.GetComponentsInChildren<SkinAuthoring>(true).Length, 0, "no skinned mesh was converted, so the SA character would be invisible");
                    Assert.AreEqual(DemoRuntime.SaCharacterPlace, character.transform.position);
                }
                finally
                {
                    EditorSceneManager.CloseScene(sub, true);
                }

                RecipePreview.Request(bridge);
                yield return new EnterPlayMode();
                SaClipPlayer player = null;
                var begun = Time.realtimeSinceStartup;
                while (Time.realtimeSinceStartup - begun < 60f)
                {
                    player = Object.FindAnyObjectByType<SaClipPlayer>();
                    if (player != null && player.IsPlaying) break;
                    yield return null;
                }

                if (player == null) problems += "no SaClipPlayer was created in Play mode. ";
                else if (!player.IsPlaying) problems += "the player did not start: " + player.Status + ". ";
                var world = World.DefaultGameObjectInjectionWorld;
                if (world != null && world.IsCreated)
                {
                    using var query = world.EntityManager.CreateEntityQuery(typeof(SharedContribution));
                    var characters = query.CalculateEntityCount();
                    if (characters != 1) problems += characters + " shared-family characters in the world, expected 1. ";
                }
                else problems += "no default world in Play mode. ";

                yield return new ExitPlayMode();
                Assert.AreEqual("", problems);
            }
            finally
            {
                EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
                AssetDatabase.DeleteAsset(DemoScene.Folder);
                if (!materialsExisted) AssetDatabase.DeleteAsset(DemoBackup.SaMaterialsFolder);
                if (!saFolderExisted) AssetDatabase.DeleteAsset("Assets/SA");
            }
        }
    }
}
