using System.Linq;
using NUnit.Framework;
using UnityEditor;
using UnityEditor.Animations;
using UnityEditor.SceneManagement;
using UnityEditor.Timeline;
using UnityEngine;
using UnityEngine.Playables;
using UnityEngine.SceneManagement;
using UnityEngine.Timeline;

namespace SA.AnimatorTimeline.Tests
{
    public sealed class AnimatorTimelineTests
    {
        string folder;
        string sequencePath;
        Scene scene;
        Scene previous;
        bool single;
        Animator actor;

        [SetUp]
        public void CreateScene()
        {
            previous = SceneManager.GetActiveScene();
            single = string.IsNullOrEmpty(previous.path);
            if (single)
                Assert.That(Application.isBatchMode && SceneManager.sceneCount == 1 && !previous.isDirty,
                    "Run in a disposable batch project or open a saved scene before running Animator Timeline tests.");
            folder = AssetDatabase.GUIDToAssetPath(AssetDatabase.CreateFolder("Assets", "AnimatorTest" + System.Guid.NewGuid().ToString("N")));
            scene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, single ? NewSceneMode.Single : NewSceneMode.Additive);
            SceneManager.SetActiveScene(scene);
            actor = Character("Actor");
            actor.runtimeAnimatorController = AnimatorController.CreateAnimatorControllerAtPath(folder + "/Idle.controller");
        }

        static Animator Character(string name)
        {
            var root = new GameObject(name);
            new GameObject("Hand").transform.SetParent(root.transform, false);
            return root.AddComponent<Animator>();
        }

        [TearDown]
        public void Cleanup()
        {
            if (scene.IsValid() && scene.isLoaded)
            {
                if (single)
                    EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
                else
                {
                    SceneManager.SetActiveScene(previous);
                    EditorSceneManager.CloseScene(scene, true);
                }
            }
            if (!string.IsNullOrEmpty(sequencePath))
                AssetDatabase.DeleteAsset(sequencePath);
            if (!string.IsNullOrEmpty(folder))
                AssetDatabase.DeleteAsset(folder);
        }

        PlayableDirector CreateSequence()
        {
            var director = AnimatorTimelineSetup.Setup(actor, out _);
            Assert.That(director.gameObject.scene, Is.EqualTo(scene));
            Assert.That(director.playOnAwake, Is.False);
            var timeline = (TimelineAsset)director.playableAsset;
            sequencePath = AssetDatabase.GetAssetPath(timeline);
            return director;
        }

        void AddAppearance()
        {
            var material = new Material(Shader.Find("Sprites/Default")) { color = Color.cyan };
            AssetDatabase.CreateAsset(material, folder + "/Costume.mat");
            var renderer = actor.gameObject.AddComponent<MeshRenderer>();
            renderer.sharedMaterial = material;
            renderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            renderer.receiveShadows = false;
        }

        void AssertCharacter()
        {
            Assert.That(actor.runtimeAnimatorController, Is.EqualTo(AssetDatabase.LoadAssetAtPath<AnimatorController>(folder + "/Idle.controller")));
            var renderer = actor.GetComponent<MeshRenderer>();
            Assert.That(renderer.enabled, Is.True);
            Assert.That(renderer.sharedMaterial, Is.EqualTo(AssetDatabase.LoadAssetAtPath<Material>(folder + "/Costume.mat")));
            Assert.That(renderer.sharedMaterial.color, Is.EqualTo(Color.cyan));
            Assert.That(renderer.shadowCastingMode, Is.EqualTo(UnityEngine.Rendering.ShadowCastingMode.Off));
            Assert.That(renderer.receiveShadows, Is.False);
        }

        [Test]
        public void HierarchyMenuOpensTheBoundTimelineTwice()
        {
            Assert.That(TimelineEditor.GetWindow() == null, Is.True,
                "Close Timeline before running this disposable window test.");
            var graphics = SystemInfo.graphicsDeviceType != UnityEngine.Rendering.GraphicsDeviceType.Null;
            AddAppearance();
            var host = new GameObject("Sequence");
            actor.transform.SetParent(host.transform, false);
            var director = host.AddComponent<PlayableDirector>();
            var timeline = ScriptableObject.CreateInstance<TimelineAsset>();
            AssetDatabase.CreateAsset(timeline, folder + "/Menu.playable");
            director.playableAsset = timeline;
            var selection = Selection.objects;
            try
            {
                Selection.activeGameObject = actor.gameObject;
                Assert.That(EditorApplication.ExecuteMenuItem("Tools/SA/Set Up Animator Timeline"), Is.True);
                AssertTimelineWindow(director);
                Assert.That(director.playableAsset, Is.EqualTo(timeline));
                var track = timeline.GetOutputTracks().OfType<AnimationTrack>().Single();
                Assert.That(director.GetGenericBinding(track), Is.EqualTo(actor));
                AssertCharacter();
                Selection.activeGameObject = actor.transform.Find("Hand").gameObject;
                Assert.That(EditorApplication.ExecuteMenuItem("Tools/SA/Set Up Animator Timeline"), Is.True);
                AssertTimelineWindow(director);
                Assert.That(director.playableAsset, Is.EqualTo(timeline));
                Assert.That(timeline.GetOutputTracks().Single(), Is.EqualTo(track));
                Assert.That(director.GetGenericBinding(track), Is.EqualTo(actor));
                AssertCharacter();
            }
            finally
            {
                if (graphics)
                    TimelineEditor.GetWindow()?.Close();
                Selection.objects = selection;
            }
        }

        static void AssertTimelineWindow(PlayableDirector director)
        {
            if (SystemInfo.graphicsDeviceType == UnityEngine.Rendering.GraphicsDeviceType.Null)
                Assert.That(TimelineEditor.GetWindow() == null, Is.True);
            else
                Assert.That(TimelineEditor.inspectedDirector, Is.EqualTo(director));
        }

        [Test]
        public void RepeatedSetupPreservesTheAssignedGenericAvatar()
        {
            var avatar = AvatarBuilder.BuildGenericAvatar(actor.gameObject, "");
            Assert.That(avatar, Is.Not.Null);
            AssetDatabase.CreateAsset(avatar, folder + "/Actor.asset");
            Assert.That(avatar.isValid, Is.True);
            actor.avatar = avatar;
            var director = CreateSequence();
            Assert.That(actor.avatar, Is.EqualTo(avatar));
            Assert.That(AnimatorTimelineSetup.Setup(actor, out var track), Is.EqualTo(director));
            Assert.That(director.GetGenericBinding(track), Is.EqualTo(actor));
            Assert.That(actor.avatar, Is.EqualTo(avatar));
            Assert.That(actor.avatar.isValid, Is.True);
        }

        [Test]
        public void UndoNewDirectorWithoutEditingPrefabOrController()
        {
            AddAppearance();
            var prefab = PrefabUtility.SaveAsPrefabAsset(actor.gameObject, folder + "/Actor.prefab");
            actor = ((GameObject)PrefabUtility.InstantiatePrefab(prefab, scene)).GetComponent<Animator>();
            var controller = actor.runtimeAnimatorController;
            var director = CreateSequence();
            Assert.That(AnimatorTimelineSetup.Setup(actor, out _), Is.EqualTo(director));
            Assert.That(PrefabUtility.HasPrefabInstanceAnyOverrides(actor.gameObject, false), Is.False);
            Undo.PerformUndo();
            Assert.That(director == null, Is.True);
            Assert.That(actor.runtimeAnimatorController, Is.EqualTo(controller));
            AssertCharacter();
            Assert.That(prefab.GetComponent<PlayableDirector>(), Is.Null);
            Assert.That(PrefabUtility.HasPrefabInstanceAnyOverrides(actor.gameObject, false), Is.False);
        }

        [Test]
        public void ReuseParentDirectorAndUndoOnlyTheAddedBindingAndTrack()
        {
            var host = new GameObject("Parent");
            actor.transform.SetParent(host.transform);
            var director = host.AddComponent<PlayableDirector>();
            var timeline = ScriptableObject.CreateInstance<TimelineAsset>();
            AssetDatabase.CreateAsset(timeline, folder + "/Parent.playable");
            director.playableAsset = timeline;
            var neighbor = Character("Neighbor");
            var other = timeline.CreateTrack<AnimationTrack>("Other");
            director.SetGenericBinding(other, neighbor);
            Assert.That(AnimatorTimelineSetup.Setup(neighbor, out var reused), Is.EqualTo(director));
            Assert.That(reused, Is.EqualTo(other));
            Undo.IncrementCurrentGroup();
            Assert.That(AnimatorTimelineSetup.Setup(actor, out _), Is.EqualTo(director));
            Assert.That(AnimatorTimelineSetup.Setup(actor, out _), Is.EqualTo(director));
            var added = timeline.GetOutputTracks().Single(track => track != other);
            Assert.That(director.GetGenericBinding(added), Is.EqualTo(actor));
            Assert.That(director.GetGenericBinding(other), Is.EqualTo(neighbor));
            Undo.PerformUndo();
            Assert.That(timeline.GetOutputTracks().Single(), Is.EqualTo(other));
            Assert.That(director.GetGenericBinding(other), Is.EqualTo(neighbor));
            Undo.PerformRedo();
            Assert.That(director.GetGenericBinding(timeline.GetOutputTracks().Single(track => track != other)), Is.EqualTo(actor));
        }

        [Test]
        public void ReopenSceneAndScrubARealClipInBothDirections()
        {
            AddAppearance();
            var director = CreateSequence();
            AssertCharacter();
            var timeline = (TimelineAsset)director.playableAsset;
            var track = (AnimationTrack)timeline.GetOutputTracks().Single();
            var clip = new AnimationClip();
            clip.SetCurve("Hand", typeof(Transform), "localPosition.x", AnimationCurve.Linear(0, 0, 1, 4));
            AssetDatabase.CreateAsset(clip, folder + "/Reach.anim");
            track.CreateClip(clip).start = 0;
            EditorUtility.SetDirty(track);
            EditorUtility.SetDirty(timeline);
            AssetDatabase.SaveAssetIfDirty(timeline);
            var path = folder + "/Actor.unity";
            Assert.That(EditorSceneManager.SaveScene(scene, path), Is.True);
            if (!single)
                EditorSceneManager.CloseScene(scene, true);
            scene = EditorSceneManager.OpenScene(path, single ? OpenSceneMode.Single : OpenSceneMode.Additive);
            actor = scene.GetRootGameObjects().Single(root => root.name == "Actor").GetComponent<Animator>();
            AssertCharacter();
            director = AnimatorTimelineSetup.Setup(actor, out _);
            Assert.That(AssetDatabase.GetAssetPath(director.playableAsset), Is.EqualTo(sequencePath));
            Assert.That(scene.rootCount, Is.EqualTo(2));
            Assert.That(director.GetGenericBinding(((TimelineAsset)director.playableAsset).GetOutputTracks().Single()), Is.EqualTo(actor));
            director.Play();
            Assert.That(director.state, Is.EqualTo(PlayState.Playing));
            Sample(director, actor, 0.75);
            director.Pause();
            Assert.That(director.state, Is.EqualTo(PlayState.Paused));
            Sample(director, actor, 0.25);
            director.Resume();
            Assert.That(director.state, Is.EqualTo(PlayState.Playing));
            director.Stop();
            AssertCharacter();
        }

        static void Sample(PlayableDirector director, Animator animator, double time)
        {
            director.time = time;
            director.Evaluate();
            Assert.That(animator.transform.Find("Hand").localPosition.x, Is.EqualTo(time * 4).Within(0.001));
        }

        [Test]
        public void RebindDisableAndDestroyLeaveIndependentCharacterPlaying()
        {
            AddAppearance();
            var director = CreateSequence();
            var timeline = (TimelineAsset)director.playableAsset;
            var track = (AnimationTrack)timeline.GetOutputTracks().Single();
            var clip = new AnimationClip();
            clip.SetCurve("Hand", typeof(Transform), "localPosition.x", AnimationCurve.Linear(0, 0, 1, 4));
            track.CreateClip(clip);
            var neighbor = Character("Neighbor");
            var independent = neighbor.gameObject.AddComponent<PlayableDirector>();
            independent.playableAsset = timeline;
            independent.SetGenericBinding(track, neighbor);
            independent.Play();
            Sample(independent, neighbor, 0.25);
            var replacement = Character("Replacement");
            director.Play();
            Sample(director, actor, 0.5);
            director.Stop();
            director.SetGenericBinding(track, replacement);
            Assert.That(AnimatorTimelineSetup.Setup(replacement, out _), Is.EqualTo(director));
            director.Play();
            Sample(director, replacement, 0.75);
            director.enabled = false;
            Sample(independent, neighbor, 0.5);
            Object.DestroyImmediate(director.gameObject);
            Sample(independent, neighbor, 0.75);
            independent.Stop();
            AssertCharacter();
            Assert.That(actor.GetComponent<PlayableDirector>(), Is.Null);
        }
    }
}
