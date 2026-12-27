using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using NUnit.Framework;
using SA.Animation;
using SA.Animation.Content;
using SA.Editor;
using SA.Inbetween.Clips.Editor;
using SA.Motion.Numerics;
using Unity.Collections;
using Unity.Entities;
using Unity.Transforms;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;
using Pose = SA.Motion.Numerics.Pose;
using Quaternion = SA.Motion.Numerics.Quaternion;

namespace SA.Inbetween.Clips.Tests
{
    [Serializable]
    public class RuntimeStartTests
    {
        const string SyntyCharacter = "Assets/Synty/AnimationBaseLocomotion/Meshes/PolygonSyntyCharacter.fbx";
        static readonly string[] Clips = { "Assets/InbetweenDemo/Walk.saclip", "Assets/InbetweenDemo/MidAirJump.saclip" };
        static readonly HumanBodyBones[] Checked =
        {
            HumanBodyBones.Head, HumanBodyBones.Neck, HumanBodyBones.LeftHand, HumanBodyBones.RightHand, HumanBodyBones.LeftFoot, HumanBodyBones.RightFoot,
            HumanBodyBones.LeftToes, HumanBodyBones.RightToes, HumanBodyBones.LeftIndexDistal, HumanBodyBones.RightIndexDistal, HumanBodyBones.LeftThumbDistal, HumanBodyBones.RightThumbDistal,
        };

        [SerializeField] string folder;

        void CreateTestFolder()
        {
            folder = AssetDatabase.GUIDToAssetPath(AssetDatabase.CreateFolder("Assets", "zz_runtime_start"));
            Assert.IsFalse(string.IsNullOrEmpty(folder), "Could not create the runtime test folder");
        }

        [UnityTearDown]
        public IEnumerator ReturnToEditMode()
        {
            if (EditorApplication.isPlaying)
                yield return new ExitPlayMode();
            if (string.IsNullOrEmpty(folder))
                yield break;

            var path = folder;
            folder = null;
            EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
            Assert.IsTrue(AssetDatabase.DeleteAsset(path), "Could not remove " + path);
        }

        [UnityTest]
        public IEnumerator ClipPlayersRestoreBackgroundRunningAfterLastDisableOrUnload()
        {
            yield return new EnterPlayMode();
            var original = Application.runInBackground;
            var scene = SceneManager.CreateScene("SA background playback");
            var first = new GameObject("First player");
            var second = new GameObject("Second player");
            try
            {
                SceneManager.MoveGameObjectToScene(second, scene);
                first.SetActive(false);
                second.SetActive(false);
                first.AddComponent<SaClipPlayer>();
                second.AddComponent<SaClipPlayer>();
                foreach (var initial in new[] { true, false })
                {
                    Application.runInBackground = initial;
                    foreach (var firstOff in new[] { first, second })
                    {
                        first.SetActive(true);
                        second.SetActive(true);
                        Assert.IsTrue(Application.runInBackground);
                        firstOff.SetActive(false);
                        Assert.IsTrue(Application.runInBackground);
                        (firstOff == first ? second : first).SetActive(false);
                        Assert.AreEqual(initial, Application.runInBackground);
                    }
                }
                first.SetActive(true);
                second.SetActive(true);
                yield return SceneManager.UnloadSceneAsync(scene);
                Assert.IsTrue(Application.runInBackground);
                first.SetActive(false);
                Assert.IsFalse(Application.runInBackground);
            }
            finally
            {
                UnityEngine.Object.Destroy(first);
                if (scene.isLoaded)
                {
                    second.SetActive(false);
                    SceneManager.UnloadSceneAsync(scene);
                }
                Application.runInBackground = original;
            }
            yield return new ExitPlayMode();
        }

        static uint Hash(string name)
        {
            var text = new FixedString64Bytes();
            text.CopyFromTruncated(name);
            return Names.Hash(text);
        }

        static RigidPose[] Model(int[] parents, Pose[] locals)
        {
            var model = new RigidPose[locals.Length];
            Assert.AreEqual(AnimationError.None, RigidMath.Model(parents, locals, model));
            return model;
        }

        static Float3 Relative(RigidPose hips, RigidPose bone)
        {
            RigidMath.TryInverse(hips, out var inverse);
            RigidMath.TryCompose(inverse, bone, out var relative);
            return relative.Position;
        }

        static int IndexOf(IReadOnlyList<Transform> bones, Transform bone)
        {
            for (var i = 0; i < bones.Count; i++)
                if (bones[i] == bone)
                    return i;
            return -1;
        }

        static double Compare(FamilyRigPlan plan, int[] parents, SharedClip shared, List<(string Name, int Plan, uint Hash)> checkedBones, int hipsPlan, uint hipsHash, string when, List<string> report)
        {
            var worst = 0.0;
            string error;
            var world = World.DefaultGameObjectInjectionWorld;
            var manager = world.EntityManager;
            manager.CompleteAllTrackedJobs();
            using var query = manager.CreateEntityQuery(typeof(SharedContribution), typeof(Rig), typeof(BoneEntity));
            Assert.AreEqual(1, query.CalculateEntityCount());
            var entity = query.GetSingletonEntity();
            var rigReference = manager.GetComponentData<Rig>(entity).Value;
            ref var rig = ref rigReference.Value;
            var bones = manager.GetBuffer<BoneEntity>(entity);
            var contributions = manager.GetBuffer<SharedContribution>(entity);
            var sample = -1.0;
            for (var i = 0; i < contributions.Length; i++)
                if (contributions[i].Weight >= 1f) sample = contributions[i].Sample;
            Assert.GreaterOrEqual(sample, 0.0, "one clip plays at full weight");
            var count = rig.Bones.Length;
            var rigParents = new int[count];
            var locals = new Pose[count];
            var byHash = new Dictionary<uint, int>();
            for (var b = 0; b < count; b++)
            {
                rigParents[b] = rig.Bones[b].Parent;
                byHash[rig.Bones[b].NameHash] = b;
                var boneEntity = bones[b].Value;
                var local = b == 0 || !manager.HasComponent<LocalTransform>(boneEntity) ? LocalTransform.Identity : manager.GetComponentData<LocalTransform>(boneEntity);
                locals[b] = new Pose { Position = new Float3(local.Position.x, local.Position.y, local.Position.z), Rotation = new Quaternion(local.Rotation.value.x, local.Rotation.value.y, local.Rotation.value.z, local.Rotation.value.w), Scale = Float3.One };
            }

            var played = Model(rigParents, locals);
            var canonical = new Pose[SharedFamilyBake.CanonicalBones];
            Assert.AreEqual(AnimationError.None, shared.Sample(Math.Min(sample, shared.Duration), SharedFamilyBake.CanonicalReferencePoses(), canonical), when);
            Assert.IsTrue(FamilyClips.TryApply(plan, canonical, new[] { SaClipExport.RootAt(shared, Math.Min(sample, shared.Duration)) }, out var expectedLocals, out error), error);
            expectedLocals[0] = Pose.Identity;
            var expected = Model(parents, expectedLocals);
            Assert.IsTrue(byHash.TryGetValue(hipsHash, out var hipsRig), "hips in the rig");
            foreach (var bone in checkedBones)
            {
                Assert.IsTrue(byHash.TryGetValue(bone.Hash, out var rigIndex), bone.Name + " in the rig");
                var a = Relative(played[hipsRig], played[rigIndex]);
                var b = Relative(expected[hipsPlan], expected[bone.Plan]);
                var d = RealJumpTests.Length(a - b);
                worst = Math.Max(worst, d);
                if (d > 0.02) report.Add(when + ": " + bone.Name + " is " + (d * 100.0).ToString("0.0", CultureInfo.InvariantCulture) + " cm from where the clip puts it (sample " + sample.ToString("0.000", CultureInfo.InvariantCulture) + " s)");
            }

            return worst;
        }

        [UnityTest, Category("RealAssets")]
        public IEnumerator A_baked_clip_starts_with_head_hands_and_feet_where_the_clip_puts_them()
        {
            if (!Application.isBatchMode) Assert.Ignore("replaces the open scene and enters Play mode; run it in batch mode");
            var model = AssetDatabase.LoadAssetAtPath<GameObject>(SyntyCharacter);
            var clip = Clips.Select(AssetDatabase.LoadAssetAtPath<SaClipAsset>).FirstOrDefault(c => c != null);
            if (model == null || clip == null) Assert.Ignore("Synty character or a test .saclip missing");
            CreateTestFolder();
            var copyPath = folder + "/" + clip.name + ".saclip";
            System.IO.File.WriteAllBytes(copyPath, clip.Bytes);
            AssetDatabase.ImportAsset(copyPath, ImportAssetOptions.ForceSynchronousImport);
            clip = AssetDatabase.LoadAssetAtPath<SaClipAsset>(copyPath);
            Assert.IsNotNull(clip, "the copied clip imports");
            var scene = EditorSceneManager.NewScene(NewSceneSetup.DefaultGameObjects, NewSceneMode.Single);
            Assert.IsTrue(EditorSceneManager.SaveScene(scene, folder + "/Runtime Start.unity"));
            model = AssetDatabase.LoadAssetAtPath<GameObject>(SyntyCharacter);
            clip = AssetDatabase.LoadAssetAtPath<SaClipAsset>(copyPath);
            Assert.IsTrue(SaCharacterSetup.TryCreate(model, clip, scene, Vector3.zero, out _, out var error), error);

            yield return new EnterPlayMode();
            SaClipPlayer player = null;
            var begun = Time.realtimeSinceStartup;
            while (Time.realtimeSinceStartup - begun < 90f)
            {
                player = UnityEngine.Object.FindAnyObjectByType<SaClipPlayer>();
                if (player != null && player.IsPlaying) break;
                yield return null;
            }

            Assert.IsNotNull(player);
            Assert.IsTrue(player.IsPlaying, player.Status);
            Assert.IsNotNull(player.Clip, "the scene player retained its baked clip after entering Play mode");
            var source = Clips.Select(AssetDatabase.LoadAssetAtPath<SaClipAsset>).First(c => c != null);
            Assert.AreEqual(folder + "/" + source.name + ".saclip", AssetDatabase.GetAssetPath(player.Clip));
            Assert.IsTrue(SaClipPose.TryLoad(player.Clip.Bytes, out _, out error), error);
            var shared = RealJumpTests.Load(player.Clip.Bytes);
            var report = new List<string>();
            model = AssetDatabase.LoadAssetAtPath<GameObject>(SyntyCharacter);
            Assert.IsNotNull(model, SyntyCharacter);
            var instance = UnityEngine.Object.Instantiate(model);
            try
            {
                instance.hideFlags = HideFlags.HideAndDontSave;
                instance.name = model.name;
                Assert.IsTrue(FamilyClips.TryPlan(instance, out var createdPlan, out error), error);
                using var plan = createdPlan;
                var animator = instance.GetComponentInChildren<Animator>(true);
                var parents = new int[plan.BoneCount];
                for (var b = 0; b < plan.BoneCount; b++) parents[b] = plan.Parents[b];
                var checkedBones = new List<(string Name, int Plan, uint Hash)>();
                foreach (var human in Checked)
                {
                    var t = animator.GetBoneTransform(human);
                    if (t == null) continue;
                    var index = IndexOf(plan.Bones, t);
                    if (index > 0) checkedBones.Add((human.ToString(), index, Hash(t.name)));
                }

                var hipsPlan = IndexOf(plan.Bones, animator.GetBoneTransform(HumanBodyBones.Hips));
                var hipsHash = Hash(plan.Bones[hipsPlan].name);
                Assert.Greater(checkedBones.Count, 8, "the Synty character maps head, hands, feet and fingers");

                var trace = new List<string>();
                var traced = 0.0;
                for (var frame = 0; frame < 12; frame++)
                {
                    var lines = new List<string>();
                    var e = Compare(plan, parents, shared, checkedBones, hipsPlan, hipsHash, "frame " + frame, lines);
                    traced = Math.Max(traced, e);
                    report.AddRange(lines);
                    trace.Add("frame " + frame + " dt " + Time.deltaTime.ToString("0.000", CultureInfo.InvariantCulture) + " s: " + (e * 100).ToString("0.000", CultureInfo.InvariantCulture) + " cm (" + SharedFamilySystem.LastAction + ")");
                    yield return null;
                }

                TestContext.WriteLine(string.Join("\n", trace));
                var worst = new double[2];
                for (var look = 0; look < 2; look++)
                {
                    yield return null;
                    if (look == 1)
                    {
                        var wait = Time.realtimeSinceStartup;
                        while (Time.realtimeSinceStartup - wait < 0.5f) yield return null;
                    }

                    worst[look] = Compare(plan, parents, shared, checkedBones, hipsPlan, hipsHash, look == 0 ? "first frame" : "0.5 s later", report);
                }

                TestContext.WriteLine("head, neck, hands, feet, toes and finger tips vs the clip, relative to the hips: first 12 frames " + (traced * 100.0).ToString("0.000", CultureInfo.InvariantCulture) + " cm, then " + (worst[0] * 100.0).ToString("0.000", CultureInfo.InvariantCulture) + " cm, 0.5 s later " + (worst[1] * 100.0).ToString("0.000", CultureInfo.InvariantCulture) + " cm");
                Assert.That(report, Is.Empty, string.Join("\n", report));
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(instance);
            }
            yield return new ExitPlayMode();
        }

        [UnityTest, Category("RealAssets")]
        public IEnumerator A_chain_plays_piece_by_piece_and_hands_over_to_the_next_piece()
        {
            if (!Application.isBatchMode) Assert.Ignore("replaces the open scene and enters Play mode; run it in batch mode");
            var model = AssetDatabase.LoadAssetAtPath<GameObject>(SyntyCharacter);
            var sources = Clips.Select(AssetDatabase.LoadAssetAtPath<SaClipAsset>).ToList();
            if (model == null || sources.Any(c => c == null)) Assert.Ignore("Synty character or the test .saclips missing");
            CreateTestFolder();
            var paths = new List<string>();
            foreach (var source in sources)
            {
                var path = folder + "/" + source.name + ".saclip";
                System.IO.File.WriteAllBytes(path, source.Bytes);
                AssetDatabase.ImportAsset(path, ImportAssetOptions.ForceSynchronousImport);
                paths.Add(path);
            }

            var scene = EditorSceneManager.NewScene(NewSceneSetup.DefaultGameObjects, NewSceneMode.Single);
            Assert.IsTrue(EditorSceneManager.SaveScene(scene, folder + "/Chain Start.unity"));
            model = AssetDatabase.LoadAssetAtPath<GameObject>(SyntyCharacter);
            var clips = paths.Select(AssetDatabase.LoadAssetAtPath<SaClipAsset>).ToList();
            Assert.IsTrue(SaCharacterSetup.TryCreate(model, clips[0], scene, Vector3.zero, out var single, out var error), error);
            var holder = single.gameObject;
            UnityEngine.Object.DestroyImmediate(single);
            var chain = ScriptableObject.CreateInstance<SaChainAsset>();
            var start = 0f;
            foreach (var clip in clips)
            {
                Assert.IsTrue(SaClipPose.TryLoad(clip.Bytes, out var pose, out error), error);
                chain.Pieces.Add(new ChainPiece { Name = clip.name, Kind = ChainPieceKind.Block, Start = start, Duration = pose.Duration, Speed = 1f, Clip = clip, Digest = "" });
                start += pose.Duration;
            }

            chain.Whole = clips[0];
            AssetDatabase.CreateAsset(chain, folder + "/Chain.asset");
            var player = holder.AddComponent<SaChainPlayer>();
            player.Chain = chain;
            player.Playback = ChainPlayback.PieceByPiece;
            player.Loop = false;
            EditorSceneManager.MarkSceneDirty(scene);
            Assert.IsTrue(EditorSceneManager.SaveScene(scene));
            yield return new EnterPlayMode();
            player = UnityEngine.Object.FindAnyObjectByType<SaChainPlayer>();
            Assert.IsNotNull(player);
            chain = player.Chain;
            Assert.IsNotNull(chain, "the scene player retained the authored chain after entering Play mode");
            var firstDuration = chain.Pieces[0].Duration;
            var begun = Time.realtimeSinceStartup;
            while (Time.realtimeSinceStartup - begun < 90f && !player.IsPlaying) yield return null;
            Assert.IsTrue(player.IsPlaying, player.Status);
            Assert.AreEqual(0, player.Piece);
            var gameStart = Time.time;
            begun = Time.realtimeSinceStartup;
            while (Time.realtimeSinceStartup - begun < firstDuration + 30f && player.Piece == 0) yield return null;
            var handedAt = Time.time - gameStart;
            Assert.AreEqual(1, player.Piece, "the second piece takes over: " + player.Status);
            Assert.IsTrue(player.IsPlaying, player.Status);
            Assert.That(player.Status, Does.Contain(chain.Pieces[1].Name));
            begun = Time.realtimeSinceStartup;
            while (Time.realtimeSinceStartup - begun < chain.Pieces[1].Duration + 30f && player.Piece == 1) yield return null;
            Assert.AreEqual(-1, player.Piece, "nothing follows the last piece without Loop");
            Assert.That(player.Status, Does.StartWith("Finished"));
            player.Play();
            player.Tick(0f);
            Assert.IsTrue(player.IsPlaying, player.Status);
            player.Tick(player.Chain.Pieces[0].Duration + 0.04f);
            Assert.AreEqual(1, player.Piece, player.Status);
            var manager = World.DefaultGameObjectInjectionWorld.EntityManager;
            Assert.IsTrue(SaCharacterPick.TryFind(manager, player.Character, out var character, out var waiting), waiting);
            var contributions = manager.GetBuffer<SharedContribution>(character, true);
            Assert.That(contributions[contributions.Length - 1].Sample, Is.EqualTo(0.04).Within(1e-5));
            player.Stop();
            Assert.IsFalse(player.IsPlaying);
            TestContext.WriteLine("first piece " + firstDuration.ToString("0.000", CultureInfo.InvariantCulture) + " s handed over after " + handedAt.ToString("0.000", CultureInfo.InvariantCulture) + " s of game time");
            yield return new ExitPlayMode();
        }
    }
}
