using System;
using System.IO;
using System.Linq;
using NUnit.Framework;
using SA.Animation;
using SA.Tl.Editor;
using Tl.Generated;
using Tl.Unity;
using Tl.Unity.Editor;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Playables;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;
using UnityEngine.Timeline;
#if SA_TL_ECS
using LayerBlend = SA.ClipMode;
#else
using LayerBlend = SA.Animation.ClipMode;
#endif

namespace SA.Tl.Tests
{
    public sealed class AnimatorPlayLayerTests
    {
        AimSceneSnapshot original;
        Scene stage;
        string folder;

        [Test]
        public void PlayLayerKeepsTheSharedPayloadAndHasAnOrdinaryReceiver()
        {
            var payload = TypeCache.GetTypesDerivedFrom<TlClipData>().Any(type => type.Name == "SA_Tl_LayeredClip_TlData");
            Assert.That(payload, Is.True, "Load the shared Play Layer payload on an ordinary Animator project with SA Motion.");
            var receivers = TypeCache.GetTypesDerivedFrom<TlBinding>().Where(type => type.Name == "AnimatorPlayLayer");
            Assert.That(receivers.Count(), Is.EqualTo(1), "Install one ordinary Play Layer binding for the existing payload.");
        }

        [SetUp]
        public void SetUp()
        {
            original = new AimSceneSnapshot();
            stage = EditorSceneManager.NewPreviewScene();
            folder = AssetDatabase.GUIDToAssetPath(AssetDatabase.CreateFolder("Assets", "SALayers" + Guid.NewGuid().ToString("N")));
            Assert.That(folder, Is.Not.Empty);
        }

        [TearDown]
        public void TearDown()
        {
            if (stage.IsValid())
                EditorSceneManager.ClosePreviewScene(stage);
            if (!string.IsNullOrEmpty(folder))
                Assert.That(AssetDatabase.DeleteAsset(folder), Is.True);
            original.AssertUnchanged();
        }

        GameObject Spawn(string name)
        {
            var item = new GameObject(name);
            SceneManager.MoveGameObjectToScene(item, stage);
            Assert.That(item.scene, Is.EqualTo(stage));
            return item;
        }

        AnimationClip Pose(string label, float arm, float chest)
        {
            var clip = new AnimationClip { name = label };
            clip.SetCurve("Arm", typeof(Transform), "localPosition.x", AnimationCurve.Constant(0, 1, arm));
            clip.SetCurve("Chest", typeof(Transform), "localPosition.x", AnimationCurve.Constant(0, 1, chest));
            AssetDatabase.CreateAsset(clip, folder + "/" + label + ".anim");
            return clip;
        }

        [TestCase(false)]
        [TestCase(true)]
        public void StopOnExitFadesTheVisibleMixWhenAWindowInterruptsItsOwnFade(bool crossfading)
        {
            var actor = Spawn("Runner");
            var arm = Spawn("Arm").transform;
            arm.SetParent(actor.transform, false);
            Spawn("Chest").transform.SetParent(actor.transform, false);
            actor.AddComponent<Animator>().applyRootMotion = false;
            var binding = actor.AddComponent<AnimatorPlayLayer>();
            var mask = new AvatarMask { transformCount = 2 };
            mask.SetTransformPath(0, "");
            mask.SetTransformActive(0, false);
            mask.SetTransformPath(1, "Arm");
            mask.SetTransformActive(1, true);
            AssetDatabase.CreateAsset(mask, folder + "/Arm.mask");
            using (var inspector = new SerializedObject(binding))
            {
                inspector.FindProperty("armsOnly").objectReferenceValue = mask;
                inspector.ApplyModifiedPropertiesWithoutUndo();
            }
            var player = Spawn("Director").AddComponent<PlayableDirector>();
            player.playOnAwake = false;
            player.timeUpdateMode = DirectorUpdateMode.Manual;
            var timeline = ScriptableObject.CreateInstance<TimelineAsset>();
            AssetDatabase.CreateAsset(timeline, folder + "/InterruptedFade.playable");
            player.playableAsset = timeline;
            void Add(AnimationClip asset, byte layer, double start, double duration, float weight, float fade, bool stop)
            {
                var key = AnimationClipRefs.Of(asset);
                binding.Register(key, asset);
                var track = timeline.CreateTrack<TlTrack>(null, asset.name);
                track.Template = new SA_Tl_LayeredClip_TlData();
                var item = track.CreateClip<TlClip>();
                item.start = start;
                item.duration = duration;
                ((TlClip)item.asset).Data = new SA_Tl_LayeredClip_TlData
                {
                    Clip = key, Layer = layer, Weight = weight, BlendSeconds = fade, StopOnExit = stop,
                    MaskMode = layer == 0 ? LayerMaskMode.FullBody : LayerMaskMode.ArmsOnly, BlendMode = LayerBlend.Override
                };
                EditorUtility.SetDirty(item.asset);
                EditorUtility.SetDirty(track);
                player.SetGenericBinding(track, actor);
            }
            Add(Pose("Base", 2, 0), 0, 0, 2, 1, 0, false);
            if (crossfading)
                Add(Pose("Reach", 6, 0), 1, 0, 0.5, 0.5f, 0, false);
            Add(Pose("Extend", 10, 0), 1, 0.5, 0.1, 0.5f, 0.4f, true);
            EditorUtility.SetDirty(timeline);
            AssetDatabase.SaveAssetIfDirty(timeline);

            var director = player.gameObject.AddComponent<TlDirector>();
            director.Seek(35d / 60);
            Assert.That(director.Tick, Is.EqualTo(35));
            Assert.That(director.BindingError, Is.Null);
            float visible = crossfading ? 4f + 2f * 5f / 24f : 2f + 4f * 5f / 24f;
            Assert.That(arm.localPosition.x, Is.EqualTo(visible).Within(0.01f));
            director.Seek(36d / 60);
            Assert.That(director.Tick, Is.EqualTo(36));
            Assert.That(arm.localPosition.x, Is.EqualTo(visible).Within(0.01f));
            director.Seek(48d / 60);
            Assert.That(arm.localPosition.x, Is.EqualTo(2f + (visible - 2f) * 0.5f).Within(0.01f));
            director.Seek(1.05);
            Assert.That(arm.localPosition.x, Is.EqualTo(2f).Within(0.01f));
            director.Stop();
        }

        [TestCase(false)]
        [TestCase(true)]
        public void MaskedLayersBlendOnPausedSeekAndReloadWithTheSameActorRoute(bool upperFirst)
        {
            var host = Spawn("Director");
            var actor = Spawn("Runner");
            actor.transform.SetParent(host.transform, false);
            var arm = Spawn("Arm").transform;
            arm.SetParent(actor.transform, false);
            var chest = Spawn("Chest").transform;
            chest.SetParent(actor.transform, false);
            actor.AddComponent<Animator>().applyRootMotion = false;
            var first = Pose("Base", 2, 1);
            var second = Pose("Reach", 6, 10);
            var third = Pose("Extend", 10, 20);
            var timeline = ScriptableObject.CreateInstance<TimelineAsset>();
            var path = folder + "/Movement.playable";
            AssetDatabase.CreateAsset(timeline, path);
            var player = host.AddComponent<PlayableDirector>();
            player.playOnAwake = false;
            player.timeUpdateMode = DirectorUpdateMode.Manual;
            player.playableAsset = timeline;
            void Add(AnimationClip clip, byte layer, double start, double duration, float weight, float fade, bool stop)
            {
                var track = timeline.CreateTrack<TlTrack>(null, clip.name);
                track.Template = new SA_Tl_LayeredClip_TlData();
                var item = track.CreateClip<TlClip>();
                item.start = start;
                item.duration = duration;
                ((TlClip)item.asset).Data = new SA_Tl_LayeredClip_TlData
                {
                    Clip = AnimationClipRefs.Of(clip), Layer = layer, Weight = weight, BlendSeconds = fade,
                    MaskMode = layer == 0 ? LayerMaskMode.FullBody : LayerMaskMode.ArmsOnly,
                    BlendMode = LayerBlend.Override, End = ClipEnd.Hold, StopOnExit = stop
                };
                EditorUtility.SetDirty(item.asset);
                EditorUtility.SetDirty(track);
                player.SetGenericBinding(track, actor);
            }
            if (upperFirst)
                Add(second, 1, 0, 0.5, 0.5f, 0, false);
            Add(first, 0, 0, 2, 1f, 0, false);
            if (!upperFirst)
                Add(second, 1, 0, 0.5, 0.5f, 0, false);
            Add(third, 1, 0.5, 0.5, 0.5f, 0.25f, true);
            EditorUtility.SetDirty(timeline);
            AssetDatabase.SaveAssetIfDirty(timeline);
            Assert.That(AnimatorTrackSetup.Import(player, timeline), Is.EqualTo(3));

            var mask = new AvatarMask { transformCount = 3 };
            mask.SetTransformPath(0, "");
            mask.SetTransformActive(0, false);
            mask.SetTransformPath(1, "Arm");
            mask.SetTransformActive(1, true);
            mask.SetTransformPath(2, "Chest");
            mask.SetTransformActive(2, false);
            AssetDatabase.CreateAsset(mask, folder + "/Arm.mask");
            using (var inspector = new SerializedObject(actor.GetComponent<AnimatorPlayLayer>()))
            {
                inspector.FindProperty("armsOnly").objectReferenceValue = mask;
                inspector.ApplyModifiedPropertiesWithoutUndo();
            }
            var prefabPath = folder + "/Actor.prefab";
            Assert.That(PrefabUtility.SaveAsPrefabAsset(host, prefabPath), Is.Not.Null);
            UnityEngine.Object.DestroyImmediate(host);
            AssetDatabase.ImportAsset(path, ImportAssetOptions.ForceUpdate);
            host = (GameObject)PrefabUtility.InstantiatePrefab(AssetDatabase.LoadAssetAtPath<GameObject>(prefabPath), stage);
            actor = host.transform.Find("Runner").gameObject;
            arm = actor.transform.Find("Arm");
            chest = actor.transform.Find("Chest");
            player = host.GetComponent<PlayableDirector>();
            var director = host.GetComponent<TlDirector>();
            Assert.That(((TimelineAsset)player.playableAsset).GetOutputTracks().All(track => TlTrack.TargetOf(player, (TlTrack)track) == actor), Is.True);

            void Expect(float x)
            {
                Assert.That(director.BindingError, Is.Null);
                Assert.That(arm.localPosition.x, Is.EqualTo(x).Within(0.01f));
                Assert.That(chest.localPosition.x, Is.EqualTo(1).Within(0.01f));
            }
            director.Seek(0.25);
            Expect(4);
            director.Seek(0.625);
            Assert.That(director.Tick, Is.EqualTo(38));
            Expect(4f + 2f * (8f / 15f));
            director.Seek(0.75);
            Expect(6);
            director.Seek(1.375);
            Expect(2);
            director.Seek(0.25);
            Expect(4);
            var receiver = actor.GetComponent<AnimatorPlayLayer>();
            receiver.enabled = false;
            Assert.That(arm.localPosition.x, Is.Zero.Within(0.001f));
            receiver.enabled = true;
            director.Seek(0.125);
            Expect(4);
            director.Stop();
            Assert.That(arm.localPosition.x, Is.Zero.Within(0.001f));
            Assert.That(chest.localPosition.x, Is.Zero.Within(0.001f));

            var directory = Path.Combine(Path.GetTempPath(), "SALayers" + Guid.NewGuid().ToString("N"));
            try
            {
                var name = TlExport.ExportJson(new[] { player }, directory).Single(file => file.Contains("__tl_actor"));
                var json = File.ReadAllText(Path.Combine(directory, name + ".json"));
                foreach (var field in new[] { "LayeredClip", "ArmsOnly", "BlendSeconds", "StopOnExit", "0.25", "0.5" })
                    StringAssert.Contains(field, json);
            }
            finally
            {
                if (Directory.Exists(directory))
                    Directory.Delete(directory, true);
            }
        }

        [TestCase(false)]
        [TestCase(true)]
        public void StopRestoresOnlyTheHierarchyStillOwnedByTheLayer(bool transferArm) => CheckStopRestoration(transferArm, false);

        [TestCase(false)]
        [TestCase(true)]
        public void StopLeavesLookAtWithTheCurrentBoneOwner(bool transferArm) => CheckStopRestoration(transferArm, true);

        void CheckStopRestoration(bool transferArm, bool lookAt)
        {
            var actor = Spawn("Runner");
            actor.AddComponent<Animator>().applyRootMotion = false;
            var arm = Spawn("Arm").transform;
            arm.SetParent(actor.transform, false);
            var chest = Spawn("Chest").transform;
            chest.SetParent(actor.transform, false);
            var neighbor = Spawn("Receiver");
            neighbor.AddComponent<Animator>().applyRootMotion = false;
            var unrelated = Spawn("Unrelated").transform;
            unrelated.SetParent(neighbor.transform, false);
            arm.localPosition = new Vector3(1, 2, 3);
            chest.localPosition = new Vector3(2, 3, 4);
            unrelated.localPosition = new Vector3(3, 4, 5);
            var armBefore = arm.localPosition;
            var rotationBefore = arm.localRotation;
            var chestBefore = chest.localPosition;
            var unrelatedBefore = unrelated.localPosition;
            var binding = actor.AddComponent<AnimatorPlayLayer>();
            var clip = Pose("Trade", 6, 10);
            var key = AnimationClipRefs.Of(clip);
            binding.Register(key, clip);
            var player = Spawn("Director").AddComponent<PlayableDirector>();
            player.playOnAwake = false;
            player.timeUpdateMode = DirectorUpdateMode.Manual;
            var timeline = ScriptableObject.CreateInstance<TimelineAsset>();
            AssetDatabase.CreateAsset(timeline, folder + "/Reparent.playable");
            player.playableAsset = timeline;
            var track = timeline.CreateTrack<TlTrack>(null, "Layer");
            track.Template = new SA_Tl_LayeredClip_TlData();
            var item = track.CreateClip<TlClip>();
            item.duration = 1;
            ((TlClip)item.asset).Data = new SA_Tl_LayeredClip_TlData
            {
                Clip = key, Weight = 1, MaskMode = LayerMaskMode.FullBody, BlendMode = LayerBlend.Override
            };
            player.SetGenericBinding(track, actor);
            EditorUtility.SetDirty(item.asset);
            EditorUtility.SetDirty(track);
            if (lookAt)
            {
                var aim = actor.AddComponent<AnimatorLookAt>();
                AnimatorLookAtTests.AimBone(aim, arm);
                var aimTrack = timeline.CreateTrack<TlTrack>(null, "Look At");
                aimTrack.Template = new SA_Tl_TimelineLookAtClip_TlData();
                var aimClip = aimTrack.CreateClip<TlClip>();
                aimClip.duration = 1;
                ((TlClip)aimClip.asset).Data = new SA_Tl_TimelineLookAtClip_TlData
                {
                    TargetLocalOffset = new Unity.Mathematics.float3(10, 2, 0), Weight = 1, MaxRadians = 1
                };
                player.SetGenericBinding(aimTrack, actor);
                EditorUtility.SetDirty(aimClip.asset);
                EditorUtility.SetDirty(aimTrack);
            }
            EditorUtility.SetDirty(timeline);
            AssetDatabase.SaveAssetIfDirty(timeline);
            var director = player.gameObject.AddComponent<TlDirector>();

            director.Seek(0.25);
            Assert.That(director.BindingError, Is.Null);
            Assert.That(arm.localPosition.x, Is.EqualTo(6).Within(0.01f));
            Assert.That(chest.localPosition.x, Is.EqualTo(10).Within(0.01f));
            Assert.That(unrelated.localPosition, Is.EqualTo(unrelatedBefore));

            if (lookAt)
                Assert.That(Quaternion.Angle(rotationBefore, arm.localRotation), Is.GreaterThan(30));
            var transferred = new Vector3(-4, 3, 2);
            if (transferArm)
            {
                arm.SetParent(neighbor.transform, false);
                arm.localPosition = transferred;
                if (!lookAt)
                    arm.localRotation = Quaternion.Euler(25, 30, 40);
                arm.localScale = new Vector3(2, 3, 4);
                Assert.That(arm.parent, Is.EqualTo(neighbor.transform));
                Assert.That(arm.localPosition, Is.EqualTo(transferred));
            }
            var armRotation = arm.localRotation;
            var armScale = arm.localScale;

            director.Stop();

            Assert.That(chest.localPosition, Is.EqualTo(chestBefore));
            Assert.That(arm.parent, Is.EqualTo(transferArm ? neighbor.transform : actor.transform));
            Assert.That(arm.localPosition, Is.EqualTo(transferArm ? transferred : armBefore));
            Assert.That(Quaternion.Angle(arm.localRotation, transferArm ? armRotation : rotationBefore),
                Is.LessThan(0.01f));
            Assert.That(arm.localScale, Is.EqualTo(armScale));
            Assert.That(unrelated.localPosition, Is.EqualTo(unrelatedBefore));
        }

        [TestCase(false, "assign the required AvatarMask for ArmsOnly.")]
        [TestCase(true, "assign a non-legacy mirrored variant in Mirrors for Reach.")]
        public void MissingAuthoredLayerAssetsReportTheirRequiredSetup(bool mirror, string missing)
        {
            var actor = Spawn("Runner");
            var clip = Pose("Reach", 6, 10);
            actor.AddComponent<Animator>().applyRootMotion = false;
            var binding = actor.AddComponent<AnimatorPlayLayer>();
            var key = AnimationClipRefs.Of(clip);
            binding.Register(key, clip);
            var player = Spawn("Director").AddComponent<PlayableDirector>();
            player.playOnAwake = false;
            var timeline = ScriptableObject.CreateInstance<TimelineAsset>();
            AssetDatabase.CreateAsset(timeline, folder + "/Missing.playable");
            player.playableAsset = timeline;
            var track = timeline.CreateTrack<TlTrack>(null, "Aim");
            track.Template = new SA_Tl_LayeredClip_TlData();
            ((TlClip)track.CreateClip<TlClip>().asset).Data = new SA_Tl_LayeredClip_TlData
            {
                Layer = 1, Weight = 1, Clip = key, MaskMode = LayerMaskMode.ArmsOnly, Mirror = mirror
            };
            player.SetGenericBinding(track, actor);
            var director = player.gameObject.AddComponent<TlDirector>();
            LogAssert.Expect(LogType.Warning, "Runner: " + missing);
            director.Seek(0.25);
            LogAssert.NoUnexpectedReceived();
            director.Stop();
        }
    }
}
