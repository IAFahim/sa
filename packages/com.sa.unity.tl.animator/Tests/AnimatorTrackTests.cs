using System.Linq;
using NUnit.Framework;
using SA.Tl.Editor;
using Tl;
using Tl.Generated;
using Tl.Unity;
using Tl.Unity.Editor;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEditor.Animations;
using UnityEngine;
using UnityEngine.Playables;
using UnityEngine.SceneManagement;
using UnityEngine.Timeline;
using UnityEngine.TestTools;
using Object = UnityEngine.Object;

namespace SA.Tl.Tests
{
    public sealed class AnimatorClipContractTests
    {
        [Test]
        public void PlayUsesTheSharedClip() => CheckMenu<PlayClip, AnimatorPlayClip>("PlayClip", "SA/Play Clip");

        [Test]
        public void ScrubUsesTheSharedClip()
        {
            CheckMenu<ScrubClip, AnimatorScrubClip>("ScrubClip", "SA/Scrub Clip");
#if SA_TL_ECS && SA_TL_MOTION
            Assert.That(default(ScrubClip).BlendMode, Is.EqualTo(SA.ClipMode.Override));
#else
            Assert.That(default(ScrubClip).BlendMode, Is.EqualTo(AnimatorBlendMode.Override));
#endif
        }

        static void CheckMenu<T, TReceiver>(string clip, string menu)
            where T : unmanaged
            where TReceiver : AnimatorClipBinding<T>
        {
            Assert.That(typeof(T).IsDefined(typeof(TlPresentationAttribute), false), Is.True);
            Assert.That(typeof(ITlPresentationSampler).IsAssignableFrom(typeof(TReceiver)), Is.True);
            var stub = "SA_Tl_" + clip + "_TlMenu";
            var mirror = "Tl.Generated.SA_Tl_" + clip + "_TlData, SA.Tl";
            var entries = TlMenuStubFiles.Wanted();
            Assert.That(entries.Values.Count(text => text.Contains("\"" + menu + "\"")), Is.EqualTo(1));
            Assert.That(entries[stub + ".cs"], Is.EqualTo(TlMenuStubFiles.Text(stub, menu, mirror)));
        }
    }

    public sealed class AnimatorClockTests
    {
        [UnityTest]
        public System.Collections.IEnumerator NativeDirectorSamplesLogicalAndFractionalPoses()
        {
            yield return new EnterPlayMode();
            new AnimatorTrackTests().CheckClocks();
        }

        [UnityTest]
        public System.Collections.IEnumerator PlayAndScrubOutlastTheIdleController()
        {
            yield return new EnterPlayMode();
            yield return new AnimatorTrackTests().CheckControllerPlayback();
        }

        [UnityTest]
        public System.Collections.IEnumerator ControllerWindowsKeepTimeAndReleaseToTheCurrentOwner()
        {
            yield return new EnterPlayMode();
            yield return new AnimatorTrackTests().CheckControllerLifetime();
        }

        [UnityTearDown]
        public System.Collections.IEnumerator LeaveClockTest()
        {
            if (Application.isPlaying)
                yield return new ExitPlayMode();
        }
    }

    public sealed class AnimatorTrackTests
    {
        string folder;
        Scene previous;
        bool dirty;
        GameObject actors;
        Scene saveScene;
        Scene[] originalScenes;
        bool[] originalDirtiness;
        GameObject[][] originalRoots;
        int previewCount;
        int sceneCount;

        [SetUp]
        public void SetUp()
        {
            previous = SceneManager.GetActiveScene();
            dirty = previous.isDirty;
            saveScene = default;
            originalScenes = null;
            previewCount = EditorSceneManager.previewSceneCount;
            sceneCount = SceneManager.sceneCount;
            var savesScene = TestContext.CurrentContext.Test.MethodName == nameof(SavingPreviewWritesRestAndPreservesControllerSkinAndMaterial);
            if (savesScene)
            {
                Assert.That(previous.IsValid(), Is.True, "The starting scene must be valid.");
                Assert.That(previous.isLoaded, Is.True, "The starting scene must be loaded.");
                originalScenes = Enumerable.Range(0, sceneCount).Select(SceneManager.GetSceneAt).ToArray();
                originalDirtiness = originalScenes.Select(scene => scene.isDirty).ToArray();
                originalRoots = originalScenes.Select(scene => scene.isLoaded ? scene.GetRootGameObjects() : null).ToArray();
            }
            folder = AssetDatabase.GUIDToAssetPath(AssetDatabase.CreateFolder("Assets", "AnimatorTrack" + System.Guid.NewGuid().ToString("N")));
            Assert.That(folder, Is.Not.Empty);
            if (!savesScene)
                actors = new GameObject("Actors");
        }

        [TearDown]
        public void TearDown()
        {
            if (actors != null)
                Object.DestroyImmediate(actors);
            if (saveScene.IsValid() && saveScene.isLoaded)
                CloseAdditiveScene();
            if (!string.IsNullOrEmpty(folder) && AssetDatabase.IsValidFolder(folder))
                Assert.That(AssetDatabase.DeleteAsset(folder), Is.True, $"Could not remove test folder {folder}.");
            Assert.That(SceneManager.sceneCount, Is.EqualTo(sceneCount), "Teardown must restore the original scene count.");
            Assert.That(SceneManager.GetActiveScene(), Is.EqualTo(previous), "Teardown must restore the active scene.");
            Assert.That(previous.isDirty, Is.EqualTo(dirty));
            Assert.That(EditorSceneManager.previewSceneCount, Is.EqualTo(previewCount), "Teardown must restore the original preview scene count.");
            if (originalScenes == null) return;
            for (var i = 0; i < sceneCount; i++)
            {
                var scene = SceneManager.GetSceneAt(i);
                Assert.That(scene, Is.EqualTo(originalScenes[i]));
                Assert.That(scene.isDirty, Is.EqualTo(originalDirtiness[i]));
                Assert.That(scene.isLoaded, Is.EqualTo(originalRoots[i] != null));
                if (scene.isLoaded)
                    Assert.That(scene.GetRootGameObjects(), Is.EqualTo(originalRoots[i]));
            }
        }

        static void EnsureActive(Scene target)
        {
            Assert.That(target.IsValid(), Is.True, "Cannot activate an invalid scene.");
            Assert.That(target.isLoaded, Is.True, $"Scene {target.handle} must be loaded before activation.");
            if (SceneManager.GetActiveScene() != target)
                Assert.That(SceneManager.SetActiveScene(target), Is.True,
                    $"Could not switch to scene {target.handle} ({target.path}). Active handle is {SceneManager.GetActiveScene().handle}.");
            Assert.That(SceneManager.GetActiveScene().handle, Is.EqualTo(target.handle), "Unexpected active scene after activation.");
        }

        void CloseAdditiveScene()
        {
            Assert.That(originalScenes, Has.No.Member(saveScene), "Refusing to close an original scene.");
            EnsureActive(previous);
            Assert.That(EditorSceneManager.CloseScene(saveScene, true), Is.True, $"Could not close test scene {saveScene.handle}.");
        }

        void ImportInPreview(System.Action body)
        {
            var preview = EditorSceneManager.NewPreviewScene();
            try
            {
                SceneManager.MoveGameObjectToScene(actors, preview);
                body();
            }
            finally
            {
                EditorSceneManager.ClosePreviewScene(preview);
            }
        }

        [TestCase(false, false)]
        [TestCase(true, false)]
        [TestCase(false, true)]
        [TestCase(true, true)]
        public void SameTypeTracksResolveDistinctSubclipsAfterReloadSeekPlayAndRelease(bool scrub, bool explicitLocal)
        {
            var first = Motion(4);
            var second = Motion(12);
            var path = folder + "/Moves.asset";
            AssetDatabase.CreateAsset(first, path);
            AssetDatabase.AddObjectToAsset(second, path);
            AssetDatabase.SaveAssetIfDirty(first);
            AssetDatabase.ImportAsset(path);
            var motions = AssetDatabase.LoadAllAssetsAtPath(path).OfType<AnimationClip>().ToArray();
            Assert.That(motions.Length, Is.EqualTo(2));
            first = (AnimationClip)AssetDatabase.LoadMainAssetAtPath(path);
            second = motions.Single(item => item != first);
            var leftKey = AnimationClipRefs.Of(first);
            var rightKey = AnimationClipRefs.Of(second);
            Assert.That(leftKey.LocalId, Is.Not.EqualTo(rightKey.LocalId));
            Assert.That(AnimationClipRefs.ClipOf(rightKey), Is.EqualTo(second));

            var timeline = ScriptableObject.CreateInstance<TimelineAsset>();
            AssetDatabase.CreateAsset(timeline, folder + "/Moves.playable");
            var player = Actor("Left", -2).AddComponent<PlayableDirector>();
            player.playOnAwake = false;
            player.playableAsset = timeline;
            AddTrack(player, timeline, player.gameObject, leftKey, scrub, explicitLocal);
            AddTrack(player, timeline, Actor("Right", -5), rightKey, scrub);
            var actorsPath = folder + "/Actors.prefab";
            ImportInPreview(() =>
            {
                Assert.That(AnimatorTrackSetup.Import(player, timeline), Is.EqualTo(2));
                Assert.That(AnimatorTrackSetup.Import(player, timeline), Is.EqualTo(2));
                EditorUtility.SetDirty(timeline);
                AssetDatabase.SaveAssetIfDirty(timeline);
                Assert.That(PrefabUtility.SaveAsPrefabAsset(actors, actorsPath), Is.Not.Null);
            });
            AssetDatabase.ImportAsset(actorsPath, ImportAssetOptions.ForceUpdate);
            var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(actorsPath);
            Assert.That(prefab, Is.Not.Null);
            actors = Object.Instantiate(prefab);
            var left = actors.transform.Find("Left").gameObject;
            var right = actors.transform.Find("Right").gameObject;
            var host = left.GetComponent<TlDirector>();
            Assert.That(left.GetComponents<TlBinding>().Length, Is.EqualTo(1));
            Assert.That(right.GetComponents<TlBinding>().Length, Is.EqualTo(1));
            using (var serialized = new SerializedObject(host))
                Assert.That(serialized.FindProperty("bindings").arraySize, Is.EqualTo(explicitLocal ? 0 : 1));

            host.Seek(0.75);
            Assert.That(host.BindingError, Is.Null);
            Expect(left, scrub ? 1 : 3);
            Expect(right, scrub ? 3 : 9);
            host.Seek(0.25);
            Expect(left, scrub ? 3 : 1);
            Expect(right, scrub ? 9 : 3);
            host.Stop();
            Expect(left, -2);
            Expect(right, -5);

            host.Play();
            host.Pause();
            host.Seek(0.5);
            Expect(left, 2);
            Expect(right, 6);
            left.GetComponent<TlBinding>().enabled = false;
            Expect(left, -2);
            host.Seek(0.75);
            Expect(left, -2);
            Expect(right, scrub ? 3 : 9);
            Object.DestroyImmediate(left.GetComponent<TlBinding>());
            host.Seek(0.9);
            Expect(right, scrub ? 1.2f : 10.8f);
            host.enabled = false;
            Expect(right, -5);
            Assert.That(right.GetComponent<Animator>().runtimeAnimatorController, Is.Null);
        }

        static void Present<T>(ITlPresentationSampler receiver, T data, float ticks) where T : unmanaged
        {
            System.Span<T> values = stackalloc T[1];
            values[0] = data;
            var sample = new PresentationSample(PresentationClock.Interpolated, ticks, 60, 0, 61, 0, 0, 1);
            receiver.SamplePresentation(sample, System.Runtime.InteropServices.MemoryMarshal.AsBytes(values));
        }

        static void Measure<T>(ITlPresentationSampler receiver, T data, float ticks, bool controlled) where T : unmanaged
        {
            System.Span<T> values = stackalloc T[1];
            values[0] = data;
            var payload = System.Runtime.InteropServices.MemoryMarshal.AsBytes(values);
            var sample = new PresentationSample(PresentationClock.Interpolated, ticks, 60, 0, 61, 0, 0, 1);
            for (var i = 0; i < 32; i++)
                receiver.SamplePresentation(sample, payload);
            const int count = 1024;
            var timer = System.Diagnostics.Stopwatch.StartNew();
            var begin = System.GC.GetAllocatedBytesForCurrentThread();
            for (var i = 0; i < count; i++)
                receiver.SamplePresentation(sample, payload);
            var allocated = System.GC.GetAllocatedBytesForCurrentThread() - begin;
            timer.Stop();
            var elapsed = timer.ElapsedTicks;
            Debug.Log($"SA34 {typeof(T).Name} controller={controlled} n={count} managedBytes={allocated} ns={elapsed * 1e9 / (System.Diagnostics.Stopwatch.Frequency * (double)count):F1}");
            Assert.That(allocated, Is.Zero);
        }

        internal System.Collections.IEnumerator CheckControllerPlayback()
        {
            folder = AssetDatabase.GUIDToAssetPath(AssetDatabase.CreateFolder("Assets", "Playback" + System.Guid.NewGuid().ToString("N")));
            Assert.That(folder, Is.Not.Empty);
            try
            {
                actors = new GameObject("Playback");
                var idle = new AnimationClip { name = "Idle" };
                idle.SetCurve("Joint", typeof(Transform), "localPosition.x", AnimationCurve.Constant(0, 5, -3));
                AssetDatabase.CreateAsset(idle, folder + "/Idle.anim");
                var controller = AnimatorController.CreateAnimatorControllerAtPathWithClip(folder + "/Actor.controller", idle);
                var move = Motion(4);
                AssetDatabase.CreateAsset(move, folder + "/Move.anim");
                var key = AnimationClipRefs.Of(move);
                var play = Actor("Play", -1);
                var scrub = Actor("Scrub", -2);
                foreach (var actor in new[] { play, scrub })
                {
                    var animator = actor.GetComponent<Animator>();
                    animator.cullingMode = AnimatorCullingMode.AlwaysAnimate;
                    animator.runtimeAnimatorController = controller;
                    animator.Rebind();
                }
                yield return null;
                yield return null;
                Expect(play, -3);
                Expect(scrub, -3);
                var player = actors.AddComponent<PlayableDirector>();
                player.playOnAwake = false;
                player.timeUpdateMode = DirectorUpdateMode.Manual;
                var timeline = ScriptableObject.CreateInstance<TimelineAsset>();
                AssetDatabase.CreateAsset(timeline, folder + "/Owned.playable");
                player.playableAsset = timeline;
                AddTrack(player, timeline, play, key, false);
                AddTrack(player, timeline, scrub, key, true);
                play.AddComponent<AnimatorPlayClip>().Register(key, move);
                scrub.AddComponent<AnimatorScrubClip>().Register(key, move);
                var host = actors.AddComponent<TlDirector>();
                host.Play();
                host.Seek(0);
                host.Seek(0.25);
                var playData = new PlayClip { Clip = key, End = ClipEnd.Hold };
                var scrubData = new ScrubClip { Clip = key, StartPhase = 1, EndPhase = 0, Weight = 1 };
                Measure(play.GetComponent<AnimatorPlayClip>(), playData, 15, true);
                Measure(scrub.GetComponent<AnimatorScrubClip>(), scrubData, 15, true);
                var bare = Actor("Bare", -5);
                var barePlay = bare.AddComponent<AnimatorPlayClip>();
                var bareScrub = bare.AddComponent<AnimatorScrubClip>();
                barePlay.Register(key, move);
                bareScrub.Register(key, move);
                Measure(barePlay, playData, 15, false);
                Expect(bare, 1);
                Measure(bareScrub, scrubData, 15, false);
                Expect(bare, 3);
                barePlay.ResetState();
                Expect(bare, 3);
                bareScrub.ResetState();
                Expect(bare, -5);
                var start = Time.frameCount;
                Debug.Log($"SA34 immediate {start} play={play.transform.GetChild(0).localPosition.x:R} scrub={scrub.transform.GetChild(0).localPosition.x:R}");
                yield return null;
                yield return null;
                Assert.That(Time.frameCount, Is.GreaterThan(start));
                Debug.Log($"SA34 advanced {Time.frameCount} play={play.transform.GetChild(0).localPosition.x:R} scrub={scrub.transform.GetChild(0).localPosition.x:R}");
                Expect(play, 1);
                Expect(scrub, 3);
                host.Pause();
                host.Seek(0.5);
                yield return null;
                yield return null;
                Expect(play, 2);
                Expect(scrub, 2);
                host.Stop();
                yield return null;
                yield return null;
                foreach (var actor in new[] { play, scrub })
                {
                    Assert.That(actor.GetComponent<Animator>().runtimeAnimatorController, Is.EqualTo(controller));
                    Expect(actor, -3);
                }
            }
            finally
            {
                if (actors != null)
                    Object.DestroyImmediate(actors);
                Assert.That(AssetDatabase.DeleteAsset(folder), Is.True);
            }
        }

        internal System.Collections.IEnumerator CheckControllerLifetime()
        {
            folder = AssetDatabase.GUIDToAssetPath(AssetDatabase.CreateFolder("Assets", "Ownership" + System.Guid.NewGuid().ToString("N")));
            Assert.That(folder, Is.Not.Empty);
            try
            {
                actors = new GameObject("Playback");
                var actor = Actor("Controlled", -1);
                var animator = actor.GetComponent<Animator>();
                var idle = new AnimationClip { name = "Idle" };
                idle.SetCurve("Joint", typeof(Transform), "localPosition.x", AnimationCurve.Constant(0, 5, -3));
                AssetDatabase.CreateAsset(idle, folder + "/Idle.anim");
                var controller = AnimatorController.CreateAnimatorControllerAtPathWithClip(folder + "/Actor.controller", idle);
                controller.AddParameter("Mood", AnimatorControllerParameterType.Float);
                animator.runtimeAnimatorController = controller;
                animator.cullingMode = AnimatorCullingMode.AlwaysAnimate;
                animator.speed = 0.75f;
                animator.Rebind();
                yield return null;
                yield return null;
                Expect(actor, -3);
                animator.SetFloat("Mood", 0.625f);
                var idleTime = animator.GetCurrentAnimatorStateInfo(0).normalizedTime;
                var move = Motion(4);
                AssetDatabase.CreateAsset(move, folder + "/Move.anim");
                var key = AnimationClipRefs.Of(move);
                var player = actors.AddComponent<PlayableDirector>();
                player.playOnAwake = false;
                var timeline = ScriptableObject.CreateInstance<TimelineAsset>();
                AssetDatabase.CreateAsset(timeline, folder + "/Window.playable");
                player.playableAsset = timeline;
                AddTrack(player, timeline, actor, key, false);
                var track = timeline.GetOutputTracks().OfType<TlTrack>().Single();
                SetRate(track, 60);
                var tail = track.CreateClip<TlClip>();
                tail.start = 2;
                tail.duration = 2;
                ((TlClip)tail.asset).Data = new SA_Tl_PlayClip_TlData { Clip = key, End = ClipEnd.Hold };
                Assert.That(AnimatorTrackSetup.Import(player, timeline), Is.Positive);
                var receiver = actor.GetComponent<AnimatorPlayClip>();
                var host = actors.GetComponent<TlDirector>();
                Assert.That(host != null, Is.True);
                host.Play();
                host.Seek(0.125);
                var first = host.Tick;
                yield return null;
                yield return null;
                Assert.That(host.Tick, Is.GreaterThan(first));
                Expect(actor, 4f * host.Tick / 60);
                host.Pause();
                host.Seek(0.5);
                yield return null;
                Expect(actor, 2);
                Assert.That(animator.runtimeAnimatorController, Is.EqualTo(controller));
                Assert.That(animator.speed, Is.EqualTo(0.75f));
                Assert.That(animator.GetFloat("Mood"), Is.EqualTo(0.625f));
                Assert.That(animator.GetCurrentAnimatorStateInfo(0).normalizedTime, Is.GreaterThan(idleTime));
                var late = Actor("Late", -3);
                var added = late.GetComponent<Animator>();
                var heldPlay = late.AddComponent<AnimatorPlayClip>();
                heldPlay.Register(key, move);
                Present(heldPlay, new PlayClip { Clip = key, End = ClipEnd.Hold }, 15);
                yield return null;
                Expect(late, 1);
                var queued = new PlayClip { Clip = key, End = ClipEnd.Hold };
                heldPlay.enabled = false;
                Present(heldPlay, queued, 30);
                Expect(late, -3);
                heldPlay.enabled = true;
                Present(heldPlay, queued, 30);
                Expect(late, 2);
                late.SetActive(false);
                Present(heldPlay, queued, 15);
                late.SetActive(true);
                Expect(late, -3);
                Present(heldPlay, queued, 15);
                Expect(late, 1);
                added.runtimeAnimatorController = controller;
                yield return null;
                yield return null;
                Expect(late, 1);
                heldPlay.ResetState();
                yield return null;
                yield return null;
                Expect(late, -3);
                var weighted = late.AddComponent<AnimatorScrubClip>();
                weighted.Register(key, move);
                var half = new ScrubClip { Clip = key, StartPhase = 1, EndPhase = 0, Weight = 0.5f };
                Present(weighted, half, 30);
                yield return null;
                yield return null;
                Expect(late, -0.5f);
                half.Weight = 1;
                Present(weighted, half, 30);
                Expect(late, 2);
                yield return null;
                Expect(late, 2);
                half.Weight = 0.25f;
                Present(weighted, half, 30);
                yield return null;
                Expect(late, -1.75f);
                half.Weight = 0;
                Present(weighted, half, 30);
                yield return null;
                yield return null;
                Expect(late, -3);
                Expect(actor, 2);
                host.Seek(1.5);
                var held = actor.transform.GetChild(0).localPosition.x;
                Assert.That(held, Is.GreaterThan(3.9f));
                yield return null;
                yield return null;
                Expect(actor, held);
                host.Seek(2.25);
                yield return null;
                Expect(actor, 1);
                receiver.enabled = false;
                yield return null;
                yield return null;
                Expect(actor, -3);
                receiver.enabled = true;
                host.Seek(2.5);
                yield return null;
                Expect(actor, 2);
                host.enabled = false;
                yield return null;
                yield return null;
                Expect(actor, -3);
                Assert.That(animator.GetFloat("Mood"), Is.EqualTo(0.625f));
                Assert.That(animator.speed, Is.EqualTo(0.75f));
                host.enabled = true;
                host.Seek(0);
                host.Seek(0.25);
                yield return null;
                Expect(actor, 1);
                var replacement = new AnimationClip { name = "Replacement" };
                replacement.SetCurve("Joint", typeof(Transform), "localPosition.x", AnimationCurve.Constant(0, 5, -7));
                AssetDatabase.CreateAsset(replacement, folder + "/Replacement.anim");
                var other = AnimatorController.CreateAnimatorControllerAtPathWithClip(folder + "/Replacement.controller", replacement);
                animator.runtimeAnimatorController = other;
                host.Stop();
                yield return null;
                yield return null;
                Assert.That(animator.runtimeAnimatorController, Is.EqualTo(other));
                Expect(actor, -7);
                host.Seek(0);
                host.Seek(0.5);
                yield return null;
                Expect(actor, 2);
                Object.Destroy(receiver);
                yield return null;
                yield return null;
                Expect(actor, -7);
                Assert.That(animator.runtimeAnimatorController, Is.EqualTo(other));
            }
            finally
            {
                if (actors != null)
                    Object.DestroyImmediate(actors);
                Assert.That(AssetDatabase.DeleteAsset(folder), Is.True);
            }
        }

        internal void CheckClocks()
        {
            folder = AssetDatabase.GUIDToAssetPath(AssetDatabase.CreateFolder("Assets", "Clock" + System.Guid.NewGuid().ToString("N")));
            Assert.That(folder, Is.Not.Empty);
            try
            {
                foreach (var rate in new[] { 50, 60, 120 })
                    CheckClock(rate);
            }
            finally
            {
                if (actors != null)
                    Object.DestroyImmediate(actors);
                Assert.That(AssetDatabase.DeleteAsset(folder), Is.True);
            }
        }

        static void SetRate(TlTrack track, int rate)
        {
            using var serialized = new SerializedObject(track);
            serialized.FindProperty("bakedRate").intValue = rate;
            serialized.ApplyModifiedPropertiesWithoutUndo();
        }

        void CheckClock(int rate)
        {
            actors = new GameObject("Actors");
            var motion = Motion(4);
            AssetDatabase.CreateAsset(motion, folder + "/Move" + rate + ".anim");
            var key = AnimationClipRefs.Of(motion);
            var fixedActor = Actor("Logical", -1);
            var visual = Actor("Visual", -2);
            var reverse = Actor("Reverse", -3);
            var player = actors.AddComponent<PlayableDirector>();
            player.playOnAwake = false;
            var timeline = ScriptableObject.CreateInstance<TimelineAsset>();
            AssetDatabase.CreateAsset(timeline, folder + "/Clock" + rate + ".playable");
            player.playableAsset = timeline;
            AddTrack(player, timeline, fixedActor, key, false);
            AddTrack(player, timeline, visual, key, false);
            AddTrack(player, timeline, reverse, key, true);
            var tracks = timeline.GetOutputTracks().OfType<TlTrack>().ToArray();
            foreach (var track in tracks)
            {
                SetRate(track, rate);
                var window = track.GetClips().Single();
                window.duration = track == tracks[2] ? (rate + 1d) / rate : 2;
                var clip = (TlClip)window.asset;
                if (track != tracks[0])
                    clip.Clock = PresentationClock.Interpolated;
                if (track == tracks[1])
                    clip.Data = new SA_Tl_PlayClip_TlData { Clip = key, End = ClipEnd.Loop };
            }
            fixedActor.AddComponent<AnimatorPlayClip>().Register(key, motion);
            visual.AddComponent<AnimatorPlayClip>().Register(key, motion);
            reverse.AddComponent<AnimatorScrubClip>().Register(key, motion);
            var host = actors.AddComponent<TlDirector>();
            foreach (var fps in new[] { 30, 60, 144 })
            {
                for (var frame = 0; frame <= fps; frame++)
                {
                    host.Seek(frame / (double)fps);
                    Assert.That(host.BindingError, Is.Null);
                    Expect(fixedActor, (float)(4d * System.Math.Round(frame / (double)fps * rate) / rate));
                    Expect(visual, 4f * (frame % fps) / fps);
                    Expect(reverse, 4f * (fps - frame) / fps);
                }
            }
            host.Seek(1.25);
            Expect(fixedActor, 4);
            Expect(visual, 1);
            host.Seek(0.255);
            Expect(visual, 1.02f);
            Expect(reverse, 2.98f);
            var alternate = new GameObject("Alternate");
            alternate.transform.SetParent(actors.transform, false);
            var second = alternate.AddComponent<PlayableDirector>();
            second.playOnAwake = false;
            var other = ScriptableObject.CreateInstance<TimelineAsset>();
            AssetDatabase.CreateAsset(other, folder + "/Alternate" + rate + ".playable");
            second.playableAsset = other;
            AddTrack(second, other, fixedActor, key, false);
            var otherRate = rate == 50 ? 120 : 50;
            SetRate(other.GetOutputTracks().OfType<TlTrack>().Single(), otherRate);
            var otherHost = alternate.AddComponent<TlDirector>();
            for (var pass = 0; pass < 3; pass++)
            {
                otherHost.Seek(0);
                otherHost.Seek(0.5);
                Expect(fixedActor, 2);
                host.Seek(0);
                host.Seek(0.5);
                Expect(fixedActor, 2);
                Expect(visual, 2);
                Expect(reverse, 2);
            }
            otherHost.Stop();
            Object.DestroyImmediate(visual);
            host.Seek(0.375);
            Expect(reverse, 2.5f);
            host.Stop();
            Expect(fixedActor, -1);
            Expect(reverse, -3);
            Object.DestroyImmediate(actors);
        }

        [TestCase(false)]
        [TestCase(true)]
        public void NestedAnimatorKeepsItsOwnRestAcrossBackwardSeekAndStop(bool scrub)
        {
            var motion = Motion(8);
            AssetDatabase.CreateAsset(motion, folder + "/Motion.anim");
            var key = AnimationClipRefs.Of(motion);
            var timeline = ScriptableObject.CreateInstance<TimelineAsset>();
            AssetDatabase.CreateAsset(timeline, folder + "/Nested.playable");
            var parent = Actor("Car", -2);
            var child = Actor("Driver", -5);
            child.transform.SetParent(parent.transform, false);
            var player = actors.AddComponent<PlayableDirector>();
            player.playOnAwake = false;
            player.playableAsset = timeline;
            AddTrack(player, timeline, child, key, scrub);
            AddTrack(player, timeline, parent, key, false);
            timeline.GetRootTracks().Last().GetClips().Single().start = 0.5;
            ImportInPreview(() =>
            {
                Assert.That(AnimatorTrackSetup.Import(player, timeline), Is.EqualTo(2));
                EditorUtility.SetDirty(timeline);
                AssetDatabase.SaveAssetIfDirty(timeline);
                Assert.That(PrefabUtility.SaveAsPrefabAsset(actors, folder + "/Nested.prefab"), Is.Not.Null);
            });

            actors = Object.Instantiate(AssetDatabase.LoadAssetAtPath<GameObject>(folder + "/Nested.prefab"));
            parent = actors.transform.Find("Car").gameObject;
            child = parent.transform.Find("Driver").gameObject;
            var host = actors.GetComponent<TlDirector>();
            host.Seek(0.75);
            Expect(parent, 2);
            Expect(child, scrub ? 2 : 6);
            host.Seek(0.25);
            Expect(parent, -2);
            Expect(child, scrub ? 6 : 2);
            host.Stop();
            Expect(parent, -2);
            Expect(child, -5);
            host.Seek(0.75);
            Expect(parent, 2);
            Expect(child, scrub ? 2 : 6);
            host.enabled = false;
            Expect(parent, -2);
            Expect(child, -5);
        }

        [Test]
        public void SavingPreviewWritesRestAndPreservesControllerSkinAndMaterial()
        {
            var package = UnityEditor.PackageManager.PackageInfo.FindForAssembly(typeof(AnimatorTrackTests).Assembly);
            Assert.That(package, Is.Not.Null);
            var path = folder + "/SaveTest.unity";
            Assert.That(AssetDatabase.CopyAsset(package.assetPath + "/Tests/SceneGuardTemplate.unity", path), Is.True);
            saveScene = EditorSceneManager.OpenScene(path, OpenSceneMode.Additive);
            Assert.That(saveScene.IsValid() && saveScene.isLoaded, Is.True);
            Assert.That(originalScenes, Has.No.Member(saveScene), "The save test must own a separate scene.");
            Assert.That(EditorSceneManager.IsPreviewScene(saveScene), Is.False);
            Assert.That(saveScene.path, Is.EqualTo(path));
            Assert.That(saveScene.rootCount, Is.Zero);
            EnsureActive(saveScene);
            actors = new GameObject("Actors");
            Assert.That(actors.scene, Is.EqualTo(saveScene));
            var motion = Motion(8);
            AssetDatabase.CreateAsset(motion, folder + "/Preview.anim");
            var timeline = ScriptableObject.CreateInstance<TimelineAsset>();
            AssetDatabase.CreateAsset(timeline, folder + "/Preview.playable");
            var actor = Actor("Robot", -3);
            var controller = AnimatorController.CreateAnimatorControllerAtPath(folder + "/Robot.controller");
            var material = new Material(Shader.Find("Hidden/InternalErrorShader"));
            AssetDatabase.CreateAsset(material, folder + "/Skin.mat");
            Assert.That(controller, Is.Not.Null, "Failed to create Robot.controller.");
            actor.GetComponent<Animator>().runtimeAnimatorController = controller;
            var skin = actor.AddComponent<SkinnedMeshRenderer>();
            skin.bones = new[] { actor.transform.GetChild(0) };
            skin.sharedMaterial = material;
            var player = actors.AddComponent<PlayableDirector>();
            player.playOnAwake = false;
            player.playableAsset = timeline;
            AddTrack(player, timeline, actor, AnimationClipRefs.Of(motion), false);
            Assert.That(AnimatorTrackSetup.Import(player, timeline), Is.EqualTo(1));
            var host = actors.GetComponent<TlDirector>();
            host.Seek(0.75);
            Expect(actor, 6);
            actor.GetComponent<AnimatorPlayClip>().Register(AnimationClipRefs.Of(motion), motion);
            Expect(actor, -3);
            actor.transform.GetChild(0).localPosition = Vector3.left * 4;
            host.Seek(0.5);
            Expect(actor, 4);
            Assert.That(EditorSceneManager.SaveScene(saveScene, path), Is.True, $"Could not save {path} during sampling.");
            Assert.That(saveScene.path, Is.EqualTo(path));
            Assert.That(saveScene.isDirty, Is.False, $"Scene {path} is still dirty immediately after saving.");
            Expect(actor, -4);
            host.Seek(0.25);
            Expect(actor, 2);
            host.Stop();
            Expect(actor, -4);
            CloseAdditiveScene();
            saveScene = EditorSceneManager.OpenScene(path, OpenSceneMode.Additive);
            EnsureActive(saveScene);
            Assert.That(saveScene.path, Is.EqualTo(path));
            Assert.That(actors == null, Is.True, "Reopening must unload the original Actors hierarchy.");
            actors = saveScene.GetRootGameObjects().Single();
            actor = actors.transform.Find("Robot").gameObject;
            Expect(actor, -4);
            Assert.That(controller != null, Is.True, "Robot.controller must survive scene reload.");
            Assert.That(material != null, Is.True, "Skin.mat must survive scene reload.");
            Assert.That(actor.GetComponent<Animator>().runtimeAnimatorController, Is.EqualTo(controller));
            skin = actor.GetComponent<SkinnedMeshRenderer>();
            Assert.That(skin.bones.Single(), Is.EqualTo(actor.transform.GetChild(0)));
            Assert.That(skin.sharedMaterial, Is.EqualTo(material));
        }

        [Test]
        public void ExplicitLocalTargetImportsWhenBindingsAlreadyRouteToAnotherActor()
        {
            var clip = Motion(4);
            AssetDatabase.CreateAsset(clip, folder + "/Move.anim");
            var key = AnimationClipRefs.Of(clip);
            var timeline = ScriptableObject.CreateInstance<TimelineAsset>();
            AssetDatabase.CreateAsset(timeline, folder + "/Explicit.playable");
            var left = Actor("Left", -2);
            var player = left.AddComponent<PlayableDirector>();
            player.playOnAwake = false;
            var host = left.AddComponent<TlDirector>();
            var right = Actor("Right", -5);
            var otherReceiver = right.AddComponent<AnimatorPlayClip>();
            host.Bind(otherReceiver);
            player.playableAsset = timeline;
            AddTrack(player, timeline, left, key, false, true);
            ImportInPreview(() =>
            {
                Assert.That(AnimatorTrackSetup.Import(player, timeline), Is.EqualTo(1));
                using (var serialized = new SerializedObject(host))
                {
                    var bindings = serialized.FindProperty("bindings");
                    Assert.That(bindings.arraySize, Is.EqualTo(1));
                    Assert.That(bindings.GetArrayElementAtIndex(0).objectReferenceValue, Is.EqualTo(otherReceiver));
                }
            });
        }

        [TestCase(false)]
        [TestCase(true)]
        public void AnimatorDrawerHintsPreserveZeroWeightAndSkipBlendSeconds(bool scrub)
        {
            var wave = Motion(4);
            var legacy = new AnimationClip { name = "Legacy", legacy = true };
            AssetDatabase.CreateAsset(wave, folder + "/Wave.anim");
            AssetDatabase.CreateAsset(legacy, folder + "/Legacy.anim");
            var timeline = ScriptableObject.CreateInstance<TimelineAsset>();
            AssetDatabase.CreateAsset(timeline, folder + "/Drawer.playable");
            var track = timeline.CreateTrack<TlTrack>(null, "Actor");
            if (scrub)
                track.Template = new SA_Tl_ScrubClip_TlData();
            else
                track.Template = new SA_Tl_PlayClip_TlData();
            var asset = (TlClip)track.CreateClip<TlClip>().asset;
            Assert.That(asset.SupportsPresentation, Is.True);
            Assert.That(asset.Clock, Is.EqualTo(PresentationClock.Logical));
            foreach (var clock in new[] { PresentationClock.Interpolated, PresentationClock.UnityScaled, PresentationClock.UnityUnscaled, PresentationClock.Logical })
            {
                asset.Clock = clock;
                Assert.That(asset.Clock, Is.EqualTo(clock));
            }
            var player = Actor("Actor", 0).AddComponent<PlayableDirector>();
            player.playOnAwake = false;
            player.playableAsset = timeline;
            using var serialized = new SerializedObject(asset);
            var data = serialized.FindProperty(nameof(TlClip.Data));
            var animation = data.FindPropertyRelative(nameof(ScrubClip.Clip));
            var blend = data.FindPropertyRelative(nameof(PlayClip.BlendSeconds));
            var weight = data.FindPropertyRelative(nameof(ScrubClip.Weight));
            var parameter = data.FindPropertyRelative(nameof(ScrubClip.Weight) + "_Param");
            var layer = data.FindPropertyRelative(nameof(ScrubClip.Layer));
            var mode = data.FindPropertyRelative(nameof(ScrubClip.BlendMode));
            Assert.That(AnimationClipRefDrawer.Hint(animation, null), Is.EqualTo(AnimationClipRefDrawer.MissingAnimatorClip));
            if (weight != null)
                weight.floatValue = 0f;
            AnimationClipRefDrawer.Assign(animation, wave);
            if (blend != null)
                Assert.That(blend.floatValue, Is.EqualTo(0f));
            if (weight != null)
            {
                Assert.That(weight.floatValue, Is.EqualTo(1f));
                weight.floatValue = 0f;
            }
            AnimationClipRefDrawer.Assign(animation, legacy);
            if (weight != null)
                Assert.That(weight.floatValue, Is.EqualTo(0f));
            Assert.That(AnimationClipRefDrawer.Hint(animation, legacy), Is.EqualTo(AnimationClipRefDrawer.MissingAnimatorClip));
            AnimationClipRefDrawer.Assign(animation, wave);
            if (weight != null)
            {
                Assert.That(AnimationClipRefDrawer.Hint(animation, wave), Is.EqualTo(AnimationClipRefDrawer.ZeroWeight));
                parameter.stringValue = "wave_weight";
                Assert.That(AnimationClipRefDrawer.Hint(animation, wave), Is.Null);
                parameter.stringValue = string.Empty;
                weight.floatValue = 1f;
            }
            if (layer != null)
            {
                layer.intValue = 1;
                Assert.That(AnimationClipRefDrawer.Hint(animation, wave), Is.EqualTo(AnimationClipRefDrawer.InvalidAnimatorScrub));
                layer.intValue = 0;
                mode.enumValueIndex = 1;
                Assert.That(AnimationClipRefDrawer.Hint(animation, wave), Is.EqualTo(AnimationClipRefDrawer.InvalidAnimatorScrub));
                mode.enumValueIndex = 0;
            }
            Assert.That(AnimationClipRefDrawer.Hint(animation, wave), Is.Null);
        }

        GameObject Actor(string label, float home)
        {
            var actor = new GameObject(label, typeof(Animator));
            actor.transform.SetParent(actors.transform, false);
            var bone = new GameObject("Joint").transform;
            bone.SetParent(actor.transform, false);
            bone.localPosition = Vector3.right * home;
            return actor;
        }

        static AnimationClip Motion(float distance)
        {
            var asset = new AnimationClip { name = "Move" };
            asset.SetCurve("Joint", typeof(Transform), "localPosition.x", AnimationCurve.Linear(0, 0, 1, distance));
            return asset;
        }

        static void AddTrack(PlayableDirector player, TimelineAsset timeline, GameObject actor, AnimationClipRef key, bool scrub, bool explicitLocal = false)
        {
            var track = timeline.CreateTrack<TlTrack>(null, actor.name);
            if (scrub)
                track.Template = new SA_Tl_ScrubClip_TlData();
            else
                track.Template = new SA_Tl_PlayClip_TlData();
            var window = track.CreateClip<TlClip>();
            window.start = 0;
            window.duration = scrub ? 61d / 60 : 1;
            var clip = (TlClip)window.asset;
            if (scrub)
                clip.Data = new SA_Tl_ScrubClip_TlData { Clip = key, Weight = 1, StartPhase = 1, EndPhase = 0 };
            else
                clip.Data = new SA_Tl_PlayClip_TlData { Clip = key, End = ClipEnd.Hold };
            EditorUtility.SetDirty(clip);
            EditorUtility.SetDirty(track);
            if (explicitLocal || actor != player.gameObject)
                player.SetGenericBinding(track, actor);
        }

        static void Expect(GameObject actor, float position)
        {
            Assert.That(actor.transform.GetChild(0).localPosition.x, Is.EqualTo(position).Within(0.001f), actor.name);
        }
    }
}
