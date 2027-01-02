using System;
using System.Collections;
using System.Linq;
using NUnit.Framework;
using Tl.Generated;
using Tl.Unity;
using UnityEditor;
using UnityEditor.Animations;
using UnityEngine;
using UnityEngine.Playables;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;
using UnityEngine.Timeline;
using Object = UnityEngine.Object;

namespace SA.Tl.Tests
{
    public sealed class AnimatorMotionControlTests
    {
        enum StopMode { Continue, Evaluated, Queued, RootMotion, Disabled, Inactive, ActionOnly, Reentrant, Rebind, RebindControl, Removed }

        Scene stage;
        AsyncOperation stageUnload;

        static AnimationClip Pose(string folder, string label, float offset)
        {
            var asset = new AnimationClip { name = label };
            asset.SetCurve("Head", typeof(Transform), "localPosition.x", AnimationCurve.Constant(0, 1, offset));
            AssetDatabase.CreateAsset(asset, folder + "/" + label + ".anim");
            return asset;
        }

        [UnityTest]
        public IEnumerator MatchingSelectsTaggedStatesPausesAndRestoresOnlyOwnedLayers()
        {
            yield return new EnterPlayMode();
            yield return RunMatching(StopMode.Continue);
        }

        [UnityTest]
        public IEnumerator SameFrameStopLeavesAnExternallyEvaluatedAnimatorStateInPlace()
        {
            yield return new EnterPlayMode();
            yield return RunMatching(StopMode.Evaluated);
        }

        [UnityTest]
        public IEnumerator SameFrameStopLeavesAQueuedAnimatorStateInPlace()
        {
            yield return new EnterPlayMode();
            yield return RunMatching(StopMode.Queued);
        }

        [UnityTest]
        public IEnumerator StopDoesNotEvaluateARootMotionAnimator()
        {
            yield return new EnterPlayMode();
            yield return RunMatching(StopMode.RootMotion);
        }

        [UnityTest]
        public IEnumerator StopDoesNotEvaluateADisabledAnimator()
        {
            yield return new EnterPlayMode();
            yield return RunMatching(StopMode.Disabled);
        }

        [UnityTest]
        public IEnumerator StopDoesNotEvaluateAnInactiveActor()
        {
            yield return new EnterPlayMode();
            yield return RunMatching(StopMode.Inactive);
        }

        [UnityTest]
        public IEnumerator WeightOnlyStopLeavesTheActionLayersQueuedStatePending()
        {
            yield return new EnterPlayMode();
            yield return RunMatching(StopMode.ActionOnly);
        }

        [UnityTest]
        public IEnumerator StopCanReenterFromAnExternallyQueuedState()
        {
            yield return new EnterPlayMode();
            yield return RunMatching(StopMode.Reentrant);
        }

        [UnityTest]
        public IEnumerator BindingAgainDuringAnimatorReleaseKeepsTheNewSession()
        {
            yield return new EnterPlayMode();
            yield return RunMatching(StopMode.Rebind);
        }

        [UnityTest]
        public IEnumerator DestroyingTheDrivenActorLeavesItsNeighborAlone()
        {
            yield return new EnterPlayMode();
            yield return RunMatching(StopMode.Removed);
        }

        [UnityTest]
        public IEnumerator BindingAgainOutsideTheAnimatorCallbackKeepsTheNewSession()
        {
            yield return new EnterPlayMode();
            yield return RunMatching(StopMode.RebindControl);
        }

        IEnumerator RunMatching(StopMode stop)
        {
            var original = new AimSceneSnapshot();
            stageUnload = null;
            stage = SceneManager.CreateScene("Matching" + Guid.NewGuid().ToString("N"));
            var folder = AssetDatabase.GUIDToAssetPath(AssetDatabase.CreateFolder("Assets", "SAController" + Guid.NewGuid().ToString("N")));
            Assert.That(folder, Is.Not.Empty);
            var host = ObjectFactory.CreateGameObject(stage, HideFlags.None, "Director");
            try
            {
                var actor = ObjectFactory.CreateGameObject(stage, HideFlags.None, "Runner", typeof(Animator));
                actor.transform.SetParent(host.transform, false);
                var head = ObjectFactory.CreateGameObject(stage, HideFlags.None, "Head").transform;
                head.SetParent(actor.transform, false);
                var controller = AnimatorController.CreateAnimatorControllerAtPathWithClip(folder + "/Hero.controller", Pose(folder, "Idle", 0));
                var baseLayer = controller.layers[0];
                baseLayer.stateMachine.AddState("Walk").motion = Pose(folder, "Walk", 2);
                baseLayer.stateMachine.AddState("Sprint").motion = Pose(folder, "Sprint", 4);
                var external = baseLayer.stateMachine.AddState("External");
                external.motion = Pose(folder, "External", 8);
                bool unavailable = stop == StopMode.Disabled || stop == StopMode.Inactive;
                bool callback = stop is StopMode.Reentrant or StopMode.Rebind;
                bool rebinding = stop is StopMode.Rebind or StopMode.RebindControl;
                if (callback || unavailable)
                    external.AddStateMachineBehaviour<AnimatorHandoffProbe>();
                controller.AddLayer("Action");
                controller.layers[1].stateMachine.AddState("Turn").motion = Pose(folder, "Turn", 10);
                if (stop == StopMode.ActionOnly)
                    controller.layers[1].stateMachine.AddState("External Action").motion = Pose(folder, "External Action", 12);
                var animator = actor.GetComponent<Animator>();
                animator.applyRootMotion = stop == StopMode.RootMotion;
                animator.keepAnimatorStateOnDisable = unavailable;
                animator.cullingMode = AnimatorCullingMode.AlwaysAnimate;
                animator.runtimeAnimatorController = controller;
                animator.Rebind();
                yield return null;
                yield return null;
                animator.SetLayerWeight(1, 0.125f);
                var receiver = TypeCache.GetTypesDerivedFrom<TlBinding>().SingleOrDefault(type =>
                    typeof(TlBinding<TimelineMotionControlClip>).IsAssignableFrom(type) && !type.IsAbstract);
                Assert.That(receiver, Is.Not.Null, "Install an ordinary Animator Motion Control binding.");
                var binding = (Behaviour)actor.AddComponent(receiver);
                using (var inspector = new SerializedObject(binding))
                {
                    var candidates = inspector.FindProperty("candidates");
                    candidates.arraySize = 2;
                    void State(int slot, string name, uint tags, float speed)
                    {
                        var item = candidates.GetArrayElementAtIndex(slot);
                        item.FindPropertyRelative("statePath").stringValue = baseLayer.name + "." + name;
                        item.FindPropertyRelative("tags").uintValue = tags;
                        item.FindPropertyRelative("velocity").vector2Value = new Vector2(0, speed);
                    }
                    State(0, "Walk", 1, 1);
                    State(1, "Sprint", 3, 4);
                    inspector.FindProperty("actionLayer").stringValue = "Action";
                    inspector.FindProperty("desiredVelocity").vector2Value = new Vector2(0, 4);
                    inspector.ApplyModifiedPropertiesWithoutUndo();
                }
                var timeline = ScriptableObject.CreateInstance<TimelineAsset>();
                AssetDatabase.CreateAsset(timeline, folder + "/Control.playable");
                var player = host.AddComponent<PlayableDirector>();
                player.playOnAwake = false;
                player.timeUpdateMode = DirectorUpdateMode.Manual;
                player.playableAsset = timeline;
                void Add(double from, double duration, uint required, uint forbidden, bool pause, float weight)
                {
                    var track = timeline.CreateTrack<TlTrack>(null, "Control");
                    track.Template = new SA_Tl_TimelineMotionControlClip_TlData();
                    var item = track.CreateClip<TlClip>();
                    item.start = from;
                    item.duration = duration;
                    ((TlClip)item.asset).Data = new SA_Tl_TimelineMotionControlClip_TlData
                    {
                        RequiredTags = required,
                        ForbiddenTags = forbidden,
                        PauseMotionMatching = pause,
                        FullBodyActionWeight = weight
                    };
                    player.SetGenericBinding(track, actor);
                }
                Add(0, 1, 1, 0, stop == StopMode.ActionOnly, 0.25f);
                Add(0.25, 0.5, 0, 2, false, 0.5f);
                Add(0.625, 0.25, 0, 0, true, 0);
                Add(1.25, 0.5, 1, 2, false, 0.25f);
                var director = host.AddComponent<TlDirector>();
                director.Play();

                void Expect(string state, float weight)
                {
                    Assert.That(director.BindingError, Is.Null);
                    Assert.That(animator.GetCurrentAnimatorStateInfo(0).IsName(baseLayer.name + "." + state), Is.True, state);
                    Assert.That(animator.GetLayerWeight(1), Is.EqualTo(weight).Within(0.001f));
                }

                if (stop == StopMode.ActionOnly)
                {
                    director.Seek(0.125);
                    animator.Update(0);
                    Expect("Idle", 0.25f);
                    animator.Play("Action.External Action", 1, 0.5f);
                    director.Stop();
                    Expect("Idle", 0.125f);
                    Assert.That(animator.GetCurrentAnimatorStateInfo(1).IsName("Action.Turn"), Is.True);
                    animator.Update(0);
                    Assert.That(animator.GetCurrentAnimatorStateInfo(1).IsName("Action.External Action"), Is.True);
                }
                else if (stop == StopMode.Removed)
                {
                    var neighbor = Object.Instantiate(actor, host.transform).GetComponent<Animator>();
                    neighbor.Rebind();
                    neighbor.Update(0);
                    neighbor.Play(baseLayer.name + ".External", 0, 0.5f);
                    neighbor.SetLayerWeight(1, 0.75f);
                    neighbor.Update(0);
                    director.Seek(0.125);
                    animator.Update(0);
                    Expect("Sprint", 0.25f);
                    Object.DestroyImmediate(actor);
                    director.Seek(0.5);
                    yield return null;
                    yield return null;
                    Assert.That(director.BindingError, Is.Null);
                    director.Stop();
                    yield return null;
                    Assert.That(neighbor.GetCurrentAnimatorStateInfo(0).IsName(baseLayer.name + ".External"), Is.True);
                    Assert.That(neighbor.GetLayerWeight(1), Is.EqualTo(0.75f).Within(0.001f));
                }
                else if (stop != StopMode.Continue)
                {
                    int frame = Time.frameCount;
                    director.Seek(0.125);
                    animator.Update(0);
                    Expect("Sprint", 0.25f);
                    int entries = 0;
                    if (callback || unavailable)
                    {
                        var probe = animator.GetBehaviour<AnimatorHandoffProbe>();
                        Assert.That(probe, Is.Not.Null);
                        probe.Enter = () =>
                        {
                            entries++;
                            if (stop == StopMode.Reentrant) director.Stop();
                            if (stop == StopMode.Rebind)
                            {
                                director.Bind((TlBinding)binding);
                                Assert.That(director.Tick, Is.GreaterThanOrEqualTo(0));
                                Assert.That(animator.GetLayerWeight(1), Is.EqualTo(0.25f).Within(0.001f));
                            }
                        };
                    }
                    if (stop != StopMode.RebindControl)
                        animator.Play(baseLayer.name + ".External", 0, 0.5f);
                    if (stop == StopMode.Evaluated)
                    {
                        animator.Update(0);
                        Expect("External", 0.25f);
                    }
                    else
                        Expect("Sprint", 0.25f);
                    if (stop == StopMode.Disabled)
                        animator.enabled = false;
                    if (stop == StopMode.Inactive)
                        actor.SetActive(false);
                    if (rebinding)
                    {
                        director.Bind((TlBinding)binding);
                        Assert.That(entries, Is.EqualTo(stop == StopMode.Rebind ? 1 : 0));
                        Assert.That(director.BindingError, Is.Null);
                        Assert.That(animator.GetLayerWeight(1), Is.EqualTo(0.25f).Within(0.001f));
                        director.Seek(0.5);
                        Assert.That(animator.GetLayerWeight(1), Is.EqualTo(0.5f).Within(0.001f));
                        director.Stop();
                        Assert.That(animator.GetLayerWeight(1), Is.EqualTo(0.125f).Within(0.001f));
                    }
                    else
                        director.Stop();
                    if (unavailable)
                    {
                        Assert.That(entries, Is.Zero);
                        Assert.That(director.Tick, Is.EqualTo(-1));
                    }
                    else if (!rebinding)
                    {
                        if (stop == StopMode.RootMotion)
                            Expect("Sprint", 0.125f);
                        if (stop == StopMode.Reentrant)
                            Assert.That(entries, Is.EqualTo(1));
                        animator.Update(0);
                        Assert.That(Time.frameCount, Is.EqualTo(frame));
                        Expect("External", 0.125f);
                        Assert.That(animator.GetCurrentAnimatorStateInfo(0).normalizedTime, Is.EqualTo(0.5f).Within(0.001f));
                        Assert.That(head.localPosition.x, Is.EqualTo(8.25f).Within(0.01f));
                    }
                }
                else
                {
                    director.Seek(0.125);
                    yield return null;
                    yield return null;
                    Expect("Sprint", 0.25f);
                    Assert.That(head.localPosition.x, Is.EqualTo(5.5f).Within(0.01f));
                    director.Seek(0.5);
                    yield return null;
                    yield return null;
                    Expect("Walk", 0.5f);
                    Assert.That(head.localPosition.x, Is.EqualTo(6f).Within(0.01f));
                    director.Seek(0.8);
                    yield return null;
                    Expect("Walk", 0.25f);
                    director.Seek(0.95);
                    yield return null;
                    Expect("Sprint", 0.25f);
                    director.Seek(1.125);
                    yield return null;
                    Expect("Idle", 0.125f);
                    director.Seek(0.5);
                    yield return null;
                    Expect("Walk", 0.5f);
                    binding.enabled = false;
                    yield return null;
                    Expect("Idle", 0.125f);
                    binding.enabled = true;
                    director.Seek(1.375);
                    yield return null;
                    Expect("Walk", 0.25f);
                    animator.Play(baseLayer.name + ".Sprint", 0, 0);
                    animator.SetLayerWeight(1, 0.75f);
                    yield return null;
                    director.Stop();
                    yield return null;
                    Expect("Sprint", 0.75f);
                }
            }
            finally
            {
                Object.DestroyImmediate(host);
                Assert.That(AssetDatabase.DeleteAsset(folder), Is.True);
            }
            yield return CloseFixtureScene();
            Assert.That(FixtureSceneRemoved(), Is.True, "The fixture scene did not finish unloading.");
            original.AssertUnchanged();
        }

        bool FixtureSceneRemoved()
        {
            if (stageUnload != null && !stageUnload.isDone)
                return false;
            for (int i = 0; i < SceneManager.sceneCount; i++)
                if (SceneManager.GetSceneAt(i) == stage)
                    return false;
            return true;
        }

        IEnumerator CloseFixtureScene()
        {
            if (stageUnload == null && stage.IsValid() && stage.isLoaded)
                stageUnload = SceneManager.UnloadSceneAsync(stage);
            double deadline = Time.realtimeSinceStartupAsDouble + 10d;
            while (!FixtureSceneRemoved() && Time.realtimeSinceStartupAsDouble < deadline)
                yield return null;
        }

        [UnityTearDown]
        public IEnumerator LeavePlayMode()
        {
            yield return CloseFixtureScene();
            bool removed = FixtureSceneRemoved();
            if (Application.isPlaying)
                yield return new ExitPlayMode();
            Assert.That(removed, Is.True, "The fixture scene did not finish unloading before leaving Play Mode.");
        }
    }
}
