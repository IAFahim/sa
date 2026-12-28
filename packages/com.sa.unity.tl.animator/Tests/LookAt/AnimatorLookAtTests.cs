using System;
using System.IO;
using System.Linq;
using NUnit.Framework;
using Tl.Generated;
using Tl.Unity;
using Tl.Unity.Editor;
using Unity.Mathematics;
using UnityEditor;
using UnityEditor.Animations;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Playables;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;
using UnityEngine.Timeline;
using Object = UnityEngine.Object;

namespace SA.Tl.Tests
{
    sealed class AimSceneSnapshot
    {
        readonly Scene active = SceneManager.GetActiveScene();
        readonly Scene[] scenes = Enumerable.Range(0, SceneManager.sceneCount).Select(SceneManager.GetSceneAt).ToArray();
        readonly int previews = EditorSceneManager.previewSceneCount;
        readonly bool[] dirty;
        readonly GameObject[][] roots;

        public AimSceneSnapshot()
        {
            dirty = scenes.Select(scene => scene.isDirty).ToArray();
            roots = scenes.Select(scene => scene.isLoaded ? scene.GetRootGameObjects() : null).ToArray();
        }

        public void AssertDirtiness(string operation)
        {
            for (var i = 0; i < scenes.Length; i++)
                Assert.That(scenes[i].isDirty, Is.EqualTo(dirty[i]), $"Scene {scenes[i].handle} ({scenes[i].path}) changed after {operation}.");
        }

        public void AssertUnchanged()
        {
            Assert.That(SceneManager.GetActiveScene(), Is.EqualTo(active));
            Assert.That(EditorSceneManager.previewSceneCount, Is.EqualTo(previews));
            Assert.That(SceneManager.sceneCount, Is.EqualTo(scenes.Length));
            for (var i = 0; i < scenes.Length; i++)
            {
                var scene = SceneManager.GetSceneAt(i);
                Assert.That(scene, Is.EqualTo(scenes[i]));
                Assert.That(scene.isLoaded, Is.EqualTo(roots[i] != null));
                if (scene.isLoaded)
                    Assert.That(scene.GetRootGameObjects(), Is.EqualTo(roots[i]), scene.path);
            }
            AssertDirtiness("fixture cleanup");
        }
    }

    public sealed class AnimatedAimTests
    {
        Scene stage;

        static AnimationClip Turn(string folder, string name, float yaw, float stride)
        {
            var clip = new AnimationClip { name = name };
            clip.SetCurve("Chest", typeof(Transform), "localPosition.x", AnimationCurve.Linear(0, 0, 1, stride));
            var turn = Quaternion.Euler(0, yaw, 0);
            for (var axis = 0; axis < 4; axis++)
                clip.SetCurve("Chest/Head", typeof(Transform), "localRotation." + "xyzw"[axis], AnimationCurve.Constant(0, 1, turn[axis]));
            AssetDatabase.CreateAsset(clip, folder + "/" + name + ".anim");
            return clip;
        }

        [UnityTest]
        public System.Collections.IEnumerator AimFollowsAnimatedBonesAndReleasesToTheController()
        {
            yield return new EnterPlayMode();
            var original = new AimSceneSnapshot();
            stage = SceneManager.CreateScene("Aim" + Guid.NewGuid().ToString("N"));
            var folder = AssetDatabase.GUIDToAssetPath(AssetDatabase.CreateFolder("Assets", "Aiming" + Guid.NewGuid().ToString("N")));
            Assert.That(folder, Is.Not.Empty);
            var root = ObjectFactory.CreateGameObject(stage, HideFlags.None, "Stage");
            try
            {
                var idle = Turn(folder, "Idle", -30, 0);
                var controller = AnimatorController.CreateAnimatorControllerAtPathWithClip(folder + "/Idle.controller", idle);
                var move = Turn(folder, "Turn", 45, 4);
                var key = new AnimationClipRef { AssetX = 1, LocalId = 1 };
                var timeline = ScriptableObject.CreateInstance<TimelineAsset>();
                AssetDatabase.CreateAsset(timeline, folder + "/Actors.playable");
                var player = root.AddComponent<PlayableDirector>();
                player.playOnAwake = false;
                player.timeUpdateMode = DirectorUpdateMode.Manual;
                player.playableAsset = timeline;

                void Add(GameObject actor, TlClipData data, double duration)
                {
                    var track = timeline.CreateTrack<TlTrack>(null, actor.name + " " + data.MenuName);
                    track.Template = data.CreateDefault();
                    var item = track.CreateClip<TlClip>();
                    item.duration = duration;
                    ((TlClip)item.asset).Data = data;
                    player.SetGenericBinding(track, actor);
                }

                Transform Character(string name, bool scrub)
                {
                    var actor = ObjectFactory.CreateGameObject(stage, HideFlags.None, name, typeof(Animator));
                    actor.transform.SetParent(root.transform, false);
                    var chest = ObjectFactory.CreateGameObject(stage, HideFlags.None, "Chest").transform;
                    chest.SetParent(actor.transform, false);
                    var head = ObjectFactory.CreateGameObject(stage, HideFlags.None, "Head").transform;
                    head.SetParent(chest, false);
                    head.localPosition = Vector3.up * 1.6f;
                    var animator = actor.GetComponent<Animator>();
                    animator.cullingMode = AnimatorCullingMode.AlwaysAnimate;
                    animator.runtimeAnimatorController = controller;
                    animator.Rebind();
                    if (scrub)
                    {
                        actor.AddComponent<AnimatorScrubClip>().Register(key, move);
                        Add(actor, new SA_Tl_ScrubClip_TlData { Clip = key, Weight = 1, StartPhase = 1, EndPhase = 0 }, 61d / 60);
                    }
                    else
                    {
                        actor.AddComponent<AnimatorPlayClip>().Register(key, move);
                        Add(actor, new SA_Tl_PlayClip_TlData { Clip = key, End = ClipEnd.Hold }, 1);
                    }
                    return head;
                }

                var play = Character("Play", false);
                var scrub = Character("Scrub", true);
                var playerAnimator = play.GetComponentInParent<Animator>();
                var receiver = playerAnimator.gameObject.AddComponent<AnimatorLookAt>();
                AnimatorLookAtTests.AimBone(receiver, play);
                Add(playerAnimator.gameObject, new SA_Tl_TimelineLookAtClip_TlData
                {
                    TargetLocalOffset = new float3(4, 1.6f, 4), Weight = 0.5f, MaxRadians = Mathf.PI
                }, 0.625);
                var other = scrub.GetComponentInParent<Animator>();
                yield return null;
                yield return null;

                void Expect(Transform head, float x, float yaw)
                {
                    Assert.That(head.parent.localPosition.x, Is.EqualTo(x).Within(0.001f), head.name);
                    Assert.That(Quaternion.Angle(head.localRotation, Quaternion.Euler(0, yaw, 0)), Is.LessThan(0.05f), head.parent.parent.name);
                }
                Expect(play, 0, -30);
                Expect(scrub, 0, -30);
                var director = root.AddComponent<TlDirector>();
                director.Play();
                director.Seek(0.25);
                yield return null;
                yield return null;
                Assert.That(director.BindingError, Is.Null);
                var expected = (45 + Mathf.Atan2(3, 4) * Mathf.Rad2Deg) * 0.5f;
                Expect(play, 1, expected);
                Expect(scrub, 3, 45);
                director.Seek(0.75);
                yield return null;
                yield return null;
                Expect(play, 3, 45);
                Expect(scrub, 1, 45);
                director.Seek(0.25);
                yield return null;
                yield return null;
                Expect(play, 1, expected);
                AnimatorLookAtTests.AimBone(receiver, scrub);
                yield return null;
                yield return null;
                Expect(play, 1, 45);
                Expect(scrub, 3, 45);
                AnimatorLookAtTests.AimBone(receiver, play);
                director.Seek(0.5);
                yield return null;
                yield return null;
                Expect(play, 2, (45 + Mathf.Atan2(2, 4) * Mathf.Rad2Deg) * 0.5f);
                Expect(scrub, 2, 45);
                director.Stop();
                yield return null;
                yield return null;
                Expect(play, 0, -30);
                Expect(scrub, 0, -30);
                Assert.That(playerAnimator.runtimeAnimatorController, Is.EqualTo(controller));
                Assert.That(other.runtimeAnimatorController, Is.EqualTo(controller));
            }
            finally
            {
                Object.DestroyImmediate(root);
                Assert.That(AssetDatabase.DeleteAsset(folder), Is.True);
            }
            yield return SceneManager.UnloadSceneAsync(stage);
            original.AssertUnchanged();
        }

        [UnityTearDown]
        public System.Collections.IEnumerator LeavePlayMode()
        {
            if (stage.IsValid() && stage.isLoaded)
                yield return SceneManager.UnloadSceneAsync(stage);
            if (Application.isPlaying)
                yield return new ExitPlayMode();
        }
    }

    public sealed class AnimatorLookAtTests
    {
        AimSceneSnapshot original;
        Scene stage;

        [SetUp]
        public void OpenStage()
        {
            original = new AimSceneSnapshot();
            stage = EditorSceneManager.NewPreviewScene();
        }

        [TearDown]
        public void CloseStage()
        {
            if (stage.IsValid())
                EditorSceneManager.ClosePreviewScene(stage);
            original.AssertUnchanged();
        }

        GameObject CreateActorObject(string name, params Type[] components)
        {
            var item = new GameObject(name);
            SceneManager.MoveGameObjectToScene(item, stage);
            Assert.That(item.scene, Is.EqualTo(stage), name);
            foreach (var component in components)
                item.AddComponent(component);
            return item;
        }

        internal static void AimBone(AnimatorLookAt receiver, Transform bone)
        {
            using var inspector = new SerializedObject(receiver);
            inspector.FindProperty("bone").objectReferenceValue = bone;
            inspector.ApplyModifiedPropertiesWithoutUndo();
        }

        [Test]
        public void CombinedTargetsReleaseInGapsAndRebuildOnBackwardSeek()
        {
            var path = "Assets/Aim" + Guid.NewGuid().ToString("N") + ".playable";
            var timeline = ScriptableObject.CreateInstance<TimelineAsset>();
            try
            {
                AssetDatabase.CreateAsset(timeline, path);
                original.AssertDirtiness("creating the Timeline asset");
                var host = CreateActorObject("Director");
                var actor = CreateActorObject("Actor", typeof(Animator), typeof(AnimatorLookAt));
                var bone = CreateActorObject("Head").transform;
                bone.SetParent(actor.transform, false);
                original.AssertDirtiness("parenting the head");
                var receiver = actor.GetComponent<AnimatorLookAt>();
                AimBone(receiver, bone);
                original.AssertDirtiness("assigning the head");
                var player = host.AddComponent<PlayableDirector>();
                player.playOnAwake = false;
                player.playableAsset = timeline;
                var director = host.AddComponent<TlDirector>();
                original.AssertDirtiness("assigning the director");
                void Add(double start, double duration, float3 target, float weight)
                {
                    var track = timeline.CreateTrack<TlTrack>(null, "Aim");
                    track.Template = new SA_Tl_TimelineLookAtClip_TlData();
                    var item = track.CreateClip<TlClip>();
                    item.start = start;
                    item.duration = duration;
                    ((TlClip)item.asset).Data = new SA_Tl_TimelineLookAtClip_TlData
                    {
                        TargetLocalOffset = target, Weight = weight, MaxRadians = 1.25f
                    };
                    EditorUtility.SetDirty(item.asset);
                    EditorUtility.SetDirty(track);
                    player.SetGenericBinding(track, actor);
                    original.AssertDirtiness($"binding the aim track at {start}");
                }
                Add(0, 1, new float3(1, 0, 0), 0.5f);
                Add(0.5, 0.5, new float3(0, 0, 1), 0.5f);
                Add(1.25, 0.5, new float3(1, 0, 0), 0);
                EditorUtility.SetDirty(timeline);
                AssetDatabase.SaveAssetIfDirty(timeline);
                original.AssertDirtiness("saving the Timeline asset");
                void Seek(double time)
                {
                    director.Seek(time);
                    original.AssertDirtiness($"seeking to {time}");
                }
                Seek(0.125);
                Assert.That(director.BindingError, Is.Null);
                void Expect(float radians) =>
                    Assert.That(Quaternion.Angle(Quaternion.identity, bone.localRotation), Is.EqualTo(radians * Mathf.Rad2Deg).Within(0.01f));
                Expect(0.625f);
                Seek(0.375);
                Expect(0.625f);
                var begin = GC.GetAllocatedBytesForCurrentThread();
                for (var i = 0; i < 256; i++)
                    receiver.ApplyPose();
                var allocated = GC.GetAllocatedBytesForCurrentThread() - begin;
                Assert.That(allocated, Is.Zero, "The active aim pass must be allocation-free after warmup.");
                Expect(0.625f);
                Seek(0.75);
                Expect(Mathf.PI / 8);
                Seek(1.125);
                Expect(0);
                Seek(1.5);
                Expect(0);
                Seek(0.25);
                Expect(0.625f);
                receiver.enabled = false;
                original.AssertDirtiness("disabling the receiver");
                Expect(0);
                receiver.enabled = true;
                original.AssertDirtiness("enabling the receiver");
                Seek(0.375);
                Expect(0.625f);
                AimBone(receiver, null);
                original.AssertDirtiness("clearing the head");
                Seek(0.4);
                Expect(0);
                var other = CreateActorObject("Other", typeof(Animator)).transform;
                other.SetParent(actor.transform, false);
                original.AssertDirtiness("parenting the nested Animator");
                AimBone(receiver, other);
                original.AssertDirtiness("assigning the nested Animator");
                Seek(0.45);
                Expect(0);
                Assert.That(other.localRotation, Is.EqualTo(Quaternion.identity));
                AimBone(receiver, bone);
                original.AssertDirtiness("restoring the head");
                Seek(0.75);
                Expect(Mathf.PI / 8);
                director.Stop();
                original.AssertDirtiness("stopping the director");
                Expect(0);
            }
            finally
            {
                Assert.That(AssetDatabase.DeleteAsset(path), Is.True);
            }
        }

        [Test]
        public void BoundActorExportsSavedLookAndMarkerFields()
        {
            var name = "Aim" + Guid.NewGuid().ToString("N");
            var path = "Assets/" + name + ".playable";
            var directory = Path.Combine(Path.GetTempPath(), name);
            try
            {
                var timeline = ScriptableObject.CreateInstance<TimelineAsset>();
                AssetDatabase.CreateAsset(timeline, path);
                var host = CreateActorObject("Owner");
                var actor = CreateActorObject("Character", typeof(Animator), typeof(AnimatorLookAt), typeof(ActorEventMarker));
                var player = host.AddComponent<PlayableDirector>();
                player.playOnAwake = false;
                player.playableAsset = timeline;
                void Add(string label, TlClipData payload)
                {
                    var track = timeline.CreateTrack<TlTrack>(null, label);
                    track.Template = payload.CreateDefault();
                    var item = track.CreateClip<TlClip>();
                    item.duration = 1;
                    ((TlClip)item.asset).Data = payload;
                    EditorUtility.SetDirty(item.asset);
                    EditorUtility.SetDirty(track);
                    player.SetGenericBinding(track, actor);
                }
                Add("Aim", new SA_Tl_TimelineLookAtClip_TlData
                {
                    TargetLocalOffset = new float3(4.125f, 0, 1), MaxRadians = 1.125f, Weight = 0.625f,
                    BlendCurve = AnimationCurve.Linear(0, 0, 1, 1), UseBlendCurve = true
                });
                Add("Cue", new SA_Tl_TimelineActionMarkerClip_TlData { EventId = 7321, TagMask = 947, ScalarValue = -3.75f });
                EditorUtility.SetDirty(timeline);
                AssetDatabase.SaveAssetIfDirty(timeline);
                AssetDatabase.ImportAsset(path, ImportAssetOptions.ForceUpdate);
                player.playableAsset = AssetDatabase.LoadAssetAtPath<TimelineAsset>(path);
                var tracks = ((TimelineAsset)player.playableAsset).GetOutputTracks().Cast<TlTrack>().ToArray();
                Assert.That(tracks.Length, Is.EqualTo(2));
                foreach (var track in tracks)
                    Assert.That(TlTrack.TargetOf(player, track), Is.SameAs(actor));
                var files = TlExport.ExportJson(new[] { player }, directory);
                var target = files.Single(file => file.Contains("__tl_actor"));
                var json = File.ReadAllText(Path.Combine(directory, target + ".json"));
                foreach (var field in new[] { nameof(TimelineLookAtClip), "TargetLocalOffset", "4.125", "1.125", "0.625",
                    "BlendCurve", "UseBlendCurve", nameof(TimelineActionMarkerClip), "EventId", "7321", "TagMask", "947", "ScalarValue", "-3.75" })
                    StringAssert.Contains(field, json);
            }
            finally
            {
                AssetDatabase.DeleteAsset(path);
                if (Directory.Exists(directory))
                    Directory.Delete(directory, true);
            }
        }
    }
}
