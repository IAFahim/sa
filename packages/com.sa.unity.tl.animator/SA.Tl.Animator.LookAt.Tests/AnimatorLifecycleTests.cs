using System;
using NUnit.Framework;
using SA.Animation;
using SA.Tl.Editor;
using Tl.Generated;
using Tl.Unity;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Playables;
using UnityEngine.SceneManagement;
using UnityEngine.Timeline;
using Unity.Mathematics;
#if SA_TL_ECS
using LayerBlend = SA.ClipMode;
#else
using LayerBlend = SA.Animation.ClipMode;
#endif

namespace SA.Tl.Tests
{
    public sealed class AnimatorLifecycleTests
    {
        public enum Receiver { PlayClip, ScrubClip, PlayLayer }

        const float Rest = 7;
        const float Driven = 3;

        Scene stage;
        string folder;

        [SetUp]
        public void SetUp()
        {
            stage = EditorSceneManager.NewPreviewScene();
            folder = AssetDatabase.GUIDToAssetPath(AssetDatabase.CreateFolder("Assets", "SALifecycle" + Guid.NewGuid().ToString("N")));
            Assert.That(folder, Is.Not.Empty);
        }

        [TearDown]
        public void TearDown()
        {
            if (stage.IsValid())
                EditorSceneManager.ClosePreviewScene(stage);
            if (!string.IsNullOrEmpty(folder))
                Assert.That(AssetDatabase.DeleteAsset(folder), Is.True);
        }

        GameObject Spawn(string name, GameObject parent = null)
        {
            var item = new GameObject(name);
            SceneManager.MoveGameObjectToScene(item, stage);
            if (parent != null)
                item.transform.SetParent(parent.transform, false);
            return item;
        }

        (GameObject actor, Transform arm) Runner(string name, GameObject host)
        {
            var actor = Spawn(name, host);
            var arm = Spawn("Arm", actor).transform;
            arm.localPosition = new Vector3(Rest, 0, 0);
            actor.AddComponent<Animator>().applyRootMotion = false;
            return (actor, arm);
        }

        static void AddReceiver(GameObject actor, Receiver kind, AnimationClipRef key, AnimationClip clip)
        {
            switch (kind)
            {
                case Receiver.PlayClip: actor.AddComponent<AnimatorPlayClip>().Register(key, clip); break;
                case Receiver.ScrubClip: actor.AddComponent<AnimatorScrubClip>().Register(key, clip); break;
                default: actor.AddComponent<AnimatorPlayLayer>().Register(key, clip); break;
            }
        }

        [Test]
        public void ATrackMovedToAnotherActorOrItsActorDestroyedLeavesTheRestAlone(
            [Values] Receiver kind)
        {
            var host = Spawn("Director");
            var (first, firstArm) = Runner("First", host);
            var (second, secondArm) = Runner("Second", host);
            var (bystander, bystanderArm) = Runner("Bystander", host);

            var clip = new AnimationClip { name = "Reach" };
            clip.SetCurve("Arm", typeof(Transform), "localPosition.x", AnimationCurve.Constant(0, 1, Driven));
            AssetDatabase.CreateAsset(clip, folder + "/Reach.anim");
            var key = AnimationClipRefs.Of(clip);

            var timeline = ScriptableObject.CreateInstance<TimelineAsset>();
            AssetDatabase.CreateAsset(timeline, folder + "/Lifecycle.playable");
            var track = timeline.CreateTrack<TlTrack>(null, "Actor");
            TlClipData data;
            switch (kind)
            {
                case Receiver.PlayClip:
                    track.Template = new SA_Tl_PlayClip_TlData();
                    data = new SA_Tl_PlayClip_TlData { Clip = key, End = ClipEnd.Hold };
                    break;
                case Receiver.ScrubClip:
                    track.Template = new SA_Tl_ScrubClip_TlData();
                    data = new SA_Tl_ScrubClip_TlData { Clip = key, StartPhase = 0, EndPhase = 1 };
                    break;
                default:
                    track.Template = new SA_Tl_LayeredClip_TlData();
                    data = new SA_Tl_LayeredClip_TlData
                    {
                        Clip = key, Layer = 0, Weight = 1, BlendSeconds = 0, MaskMode = LayerMaskMode.FullBody,
                        BlendMode = LayerBlend.Override, End = ClipEnd.Hold, StopOnExit = false
                    };
                    break;
            }
            var item = track.CreateClip<TlClip>();
            item.start = 0;
            item.duration = 2;
            ((TlClip)item.asset).Data = data;
            EditorUtility.SetDirty(item.asset);
            EditorUtility.SetDirty(track);
            AssetDatabase.SaveAssetIfDirty(timeline);

            var player = host.AddComponent<PlayableDirector>();
            player.playOnAwake = false;
            player.timeUpdateMode = DirectorUpdateMode.Manual;
            player.playableAsset = timeline;
            player.SetGenericBinding(track, first);
            Assert.That(AnimatorTrackSetup.Import(player, timeline), Is.EqualTo(1));
            AddReceiver(second, kind, key, clip);
            AddReceiver(bystander, kind, key, clip);
            var director = host.GetComponent<TlDirector>();

            void Expect(float firstX, float? secondX, float bystanderX, string step)
            {
                Assert.That(director.BindingError, Is.Null, step);
                Assert.That(firstArm.localPosition.x, Is.EqualTo(firstX).Within(0.01f), step + ": first");
                if (secondX.HasValue)
                    Assert.That(secondArm.localPosition.x, Is.EqualTo(secondX.Value).Within(0.01f), step + ": second");
                Assert.That(bystanderArm.localPosition.x, Is.EqualTo(bystanderX).Within(0.01f), step + ": bystander");
            }

            director.Seek(0.25);
            Expect(Driven, Rest, Rest, "bound to first");

            player.SetGenericBinding(track, second);
            player.RebuildGraph();
            director.Seek(0.5);
            Expect(Rest, Driven, Rest, "moved to second");

            UnityEngine.Object.DestroyImmediate(second);
            director.Seek(0.75);
            Expect(Rest, null, Rest, "second destroyed");

            player.SetGenericBinding(track, first);
            player.RebuildGraph();
            director.Seek(1);
            Expect(Driven, null, Rest, "bound to first again");

            director.Stop();
            Expect(Rest, null, Rest, "stopped");
        }

        [Test]
        public void ALookAtTrackMovedToAnotherActorOrItsActorDestroyedLeavesTheRestAlone()
        {
            var host = Spawn("Director");
            (GameObject actor, Transform head) Looker(string name)
            {
                var actor = Spawn(name, host);
                var head = Spawn("Head", actor).transform;
                actor.AddComponent<Animator>();
                AnimatorLookAtTests.AimBone(actor.AddComponent<AnimatorLookAt>(), head);
                return (actor, head);
            }
            var (first, firstHead) = Looker("First");
            var (second, secondHead) = Looker("Second");
            var (bystander, bystanderHead) = Looker("Bystander");
            var rest = Quaternion.Euler(0, 0, 10);
            bystanderHead.localRotation = rest;

            var timeline = ScriptableObject.CreateInstance<TimelineAsset>();
            AssetDatabase.CreateAsset(timeline, folder + "/LookAt.playable");
            var track = timeline.CreateTrack<TlTrack>(null, "Aim");
            track.Template = new SA_Tl_TimelineLookAtClip_TlData();
            var item = track.CreateClip<TlClip>();
            item.start = 0;
            item.duration = 2;
            ((TlClip)item.asset).Data = new SA_Tl_TimelineLookAtClip_TlData
            {
                TargetLocalOffset = new float3(1, 0, 0), Weight = 0.5f, MaxRadians = 1.25f
            };
            EditorUtility.SetDirty(item.asset);
            EditorUtility.SetDirty(track);
            AssetDatabase.SaveAssetIfDirty(timeline);

            var player = host.AddComponent<PlayableDirector>();
            player.playOnAwake = false;
            player.playableAsset = timeline;
            player.SetGenericBinding(track, first);
            var director = host.AddComponent<TlDirector>();

            void Turned(Transform head, bool turned, string step) =>
                Assert.That(Quaternion.Angle(Quaternion.identity, head.localRotation),
                    Is.EqualTo(turned ? 0.625f * Mathf.Rad2Deg : 0f).Within(0.01f), step + ": " + head.parent.name);
            void Untouched(string step)
            {
                Assert.That(director.BindingError, Is.Null, step);
                Assert.That(Quaternion.Angle(rest, bystanderHead.localRotation), Is.LessThan(0.01f), step + ": bystander");
            }

            director.Seek(0.25);
            Turned(firstHead, true, "bound to first");
            Turned(secondHead, false, "bound to first");
            Untouched("bound to first");

            player.SetGenericBinding(track, second);
            player.RebuildGraph();
            director.Seek(0.5);
            Turned(firstHead, false, "moved to second");
            Turned(secondHead, true, "moved to second");
            Untouched("moved to second");

            UnityEngine.Object.DestroyImmediate(second);
            director.Seek(0.75);
            Turned(firstHead, false, "second destroyed");
            Untouched("second destroyed");

            player.SetGenericBinding(track, first);
            player.RebuildGraph();
            director.Seek(1);
            Turned(firstHead, true, "bound to first again");

            director.Stop();
            Turned(firstHead, false, "stopped");
            Untouched("stopped");
        }
    }
}
