using System;
using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using SA.Animation;
using SA.Tl.Editor;
using Tl;
using Tl.Gen.Tlb;
using Tl.Generated;
using Tl.Unity;
using Tl.Unity.Editor;
using TlUnityGenerated;
using Unity.Collections;
using Unity.Collections.LowLevel.Unsafe;
using Unity.Entities;
using UnityEditor;
using UnityEngine;
using UnityEngine.Playables;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;
using UnityEngine.Timeline;
using Hash128 = Unity.Entities.Hash128;

namespace SA.Tl.Tests
{
    public sealed class TimelineMenuTests
    {
        static TlClip Add(TimelineAsset timeline, string clip) => Add(timeline, clip, out _);

        static TlClip Add(TimelineAsset timeline, string clip, out TlTrack track)
        {
            var type = TypeCache.GetTypesDerivedFrom<TlMenuTrack>().Single(t => t.Name == "SA_Tl_" + clip + "_TlMenu");
            var stub = timeline.CreateTrack(type, null, clip);
            new TlMenuTrackEditor().OnCreate(stub, null);
            track = (TlTrack)timeline.GetRootTracks().Last();
            return (TlClip)track.CreateClip<TlClip>().asset;
        }

        static void Pick(TlClip asset, AnimationClip animation)
        {
            using var serialized = new SerializedObject(asset);
            var clip = serialized.FindProperty(nameof(TlClip.Data)).FindPropertyRelative(nameof(PlayClip.Clip));
            var reference = AnimationClipRefs.Of(animation);
            Assert.That(reference.IsSet, Is.True);
            clip.boxedValue = reference;
            serialized.ApplyModifiedProperties();
        }

        [TestCase("LayeredClip")]
        [TestCase("ScrubClip")]
        public void WeightSurvivesSavingReopeningAndChangingAnimation(string clip)
        {
            var folder = AssetDatabase.GUIDToAssetPath(AssetDatabase.CreateFolder("Assets", "SA.Tl.WeightTests"));
            Assert.That(folder, Is.Not.Empty);
            try
            {
                var timeline = ScriptableObject.CreateInstance<TimelineAsset>();
                AssetDatabase.CreateAsset(timeline, folder + "/Original.playable");
                var first = new AnimationClip();
                var second = new AnimationClip();
                AssetDatabase.CreateAsset(first, folder + "/First.anim");
                AssetDatabase.CreateAsset(second, folder + "/Second.anim");
                var expected = new[] { 1f, 0f, 0.375f };
                foreach (var weight in expected)
                {
                    var asset = Add(timeline, clip);
                    Pick(asset, first);
                    using var serialized = new SerializedObject(asset);
                    var field = serialized.FindProperty(nameof(TlClip.Data)).FindPropertyRelative(nameof(LayeredClip.Weight));
                    Assert.That(field.floatValue, Is.EqualTo(1f));
                    Assert.That(field.tooltip, Does.Contain("0 to 1"));
                    field.floatValue = weight;
                    serialized.ApplyModifiedProperties();
                    EditorUtility.SetDirty(asset);
                }
                AssetDatabase.SaveAssetIfDirty(timeline);
                Assert.That(AssetDatabase.CopyAsset(folder + "/Original.playable", folder + "/Reopened.playable"), Is.True);
                var reopened = AssetDatabase.LoadAssetAtPath<TimelineAsset>(folder + "/Reopened.playable");
                var tracks = reopened.GetRootTracks().ToArray();
                Assert.That(tracks.Length, Is.EqualTo(3));
                for (var i = 0; i < tracks.Length; i++)
                {
                    var asset = (TlClip)tracks[i].GetClips().Single().asset;
                    Pick(asset, second);
                    if (asset.Data is SA_Tl_LayeredClip_TlData layer)
                    {
                        Assert.That(layer.Clip.Is(AnimationClipRefs.Of(second)), Is.True);
                        Assert.That(layer.Weight, Is.EqualTo(expected[i]));
                        var actual = new byte[layer.ClipSize];
                        layer.WriteClip(actual, 0);
                        var original = new LayeredClip { Clip = AnimationClipRefs.Of(second), Weight = expected[i] };
                        CollectionAssert.AreEqual(TimelineClipTests.SerializeClip(original), actual);
                    }
                    else
                    {
                        var scrub = ((SA_Tl_ScrubClip_TlData)asset.Data).ToClip();
                        Assert.That(scrub.Clip.Is(AnimationClipRefs.Of(second)), Is.True);
                        Assert.That(ScrubClipTrack.SampleOf(scrub, 0.5f).Weight, Is.EqualTo(expected[i]));
                    }
                }
            }
            finally
            {
                AssetDatabase.DeleteAsset(folder);
            }
        }

        static bool ExplainsItself(SerializedProperty animation) =>
            new AnimationClipRefDrawer().GetPropertyHeight(animation, GUIContent.none) > EditorGUIUtility.singleLineHeight;

        [TestCase("LayeredClip")]
        [TestCase("ScrubClip")]
        public void AClipThatCannotShowExplainsItself(string clip)
        {
            var folder = AssetDatabase.GUIDToAssetPath(AssetDatabase.CreateFolder("Assets", "SA.Tl.HintTests"));
            Assert.That(folder, Is.Not.Empty);
            try
            {
                var timeline = ScriptableObject.CreateInstance<TimelineAsset>();
                AssetDatabase.CreateAsset(timeline, folder + "/Hints.playable");
                var wave = new AnimationClip();
                AssetDatabase.CreateAsset(wave, folder + "/Wave.anim");
                using var serialized = new SerializedObject(Add(timeline, clip));
                var data = serialized.FindProperty(nameof(TlClip.Data));
                var animation = data.FindPropertyRelative(nameof(ScrubClip.Clip));
                var weight = data.FindPropertyRelative(nameof(ScrubClip.Weight));
                var parameter = data.FindPropertyRelative(nameof(ScrubClip.Weight) + "_Param");
                var layer = data.FindPropertyRelative(nameof(ScrubClip.Layer));
                Assert.That(ExplainsItself(animation), Is.True, "no animation is picked");
                Assert.That(AnimationClipRefDrawer.Hint(animation, null), Is.EqualTo(AnimationClipRefDrawer.MissingRigClip));
                AnimationClipRefDrawer.Assign(animation, wave);
                Assert.That(ExplainsItself(animation), Is.False, "the animation shows");
                Assert.That(AnimationClipRefDrawer.Hint(animation, wave), Is.Null);
                weight.floatValue = 0f;
                Assert.That(ExplainsItself(animation), Is.True, "the weight is 0");
                Assert.That(AnimationClipRefDrawer.Hint(animation, wave), Is.EqualTo(AnimationClipRefDrawer.ZeroWeight));
                parameter.stringValue = "wave_weight";
                Assert.That(ExplainsItself(animation), Is.False, "the game sets the weight");
                Assert.That(AnimationClipRefDrawer.Hint(animation, wave), Is.Null);
                parameter.stringValue = string.Empty;
                weight.floatValue = 1f;
                layer.intValue = LayerArbitration.LayerCount;
                Assert.That(ExplainsItself(animation), Is.True, "the rig has no such layer");
                Assert.That(AnimationClipRefDrawer.Hint(animation, wave), Is.EqualTo(AnimationClipRefDrawer.InvalidRigLayer));
            }
            finally
            {
                AssetDatabase.DeleteAsset(folder);
            }
        }

        readonly List<GameObject> actors = new List<GameObject>();

        GameObject Actor(string label, params Type[] components)
        {
            var actor = new GameObject(label, components);
            actors.Add(actor);
            return actor;
        }

        void WithTimelineAssets(Action<string> body)
        {
            var previous = SceneManager.GetActiveScene();
            var dirty = previous.isDirty;
            var folder = AssetDatabase.GUIDToAssetPath(AssetDatabase.CreateFolder("Assets", "SA.Tl.HintTests" + Guid.NewGuid().ToString("N")));
            Assert.That(folder, Is.Not.Empty);
            try
            {
                body(folder);
            }
            finally
            {
                foreach (var actor in actors)
                    if (actor != null)
                        UnityEngine.Object.DestroyImmediate(actor);
                actors.Clear();
                Assert.That(AssetDatabase.DeleteAsset(folder), Is.True);
                Assert.That(SceneManager.GetActiveScene(), Is.EqualTo(previous));
                Assert.That(previous.isDirty, Is.EqualTo(dirty));
            }
        }

        [TestCase("LayeredClip")]
        [TestCase("PlayClip")]
        public void AnAnimationThatOneOfTwoCharactersLacksExplainsItself(string clip)
        {
            WithTimelineAssets(folder =>
            {
                var timeline = ScriptableObject.CreateInstance<TimelineAsset>();
                AssetDatabase.CreateAsset(timeline, folder + "/Shared.playable");
                var wave = new AnimationClip();
                AssetDatabase.CreateAsset(wave, folder + "/Wave.anim");
                var asset = Add(timeline, clip);
                var first = Character("First", timeline);
                var second = Character("Second", timeline);
                using var serialized = new SerializedObject(asset);
                var animation = serialized.FindProperty(nameof(TlClip.Data)).FindPropertyRelative(nameof(PlayClip.Clip));
                AnimationClipRefDrawer.Assign(animation, wave);
                first.Clips.Add(wave);
                Assert.That(ExplainsItself(animation), Is.True, "the second character lacks it");
                Assert.That(AnimationClipRefDrawer.Hint(animation, wave), Is.EqualTo(AnimationClipRefDrawer.MissingClip));
                first.Clips.Clear();
                second.Clips.Add(wave);
                Assert.That(ExplainsItself(animation), Is.True, "the first character lacks it");
                Assert.That(AnimationClipRefDrawer.Hint(animation, wave), Is.EqualTo(AnimationClipRefDrawer.MissingClip));
                first.Clips.Add(wave);
                Assert.That(ExplainsItself(animation), Is.False, "both characters have it");
                Assert.That(AnimationClipRefDrawer.Hint(animation, wave), Is.Null);
            });
        }

        [TestCase("LayeredClip")]
        [TestCase("PlayClip")]
        [TestCase("ScrubClip")]
        public void UnrelatedWalkDirectorResolvesBoundRigAndOverLimitLayer(string clip)
        {
            WithTimelineAssets(folder =>
            {
                var timeline = ScriptableObject.CreateInstance<TimelineAsset>();
                AssetDatabase.CreateAsset(timeline, folder + "/WalkBound.playable");
                var otherTimeline = ScriptableObject.CreateInstance<TimelineAsset>();
                AssetDatabase.CreateAsset(otherTimeline, folder + "/Other.playable");
                var wave = new AnimationClip { name = "Wave" };
                AssetDatabase.CreateAsset(wave, folder + "/Wave.anim");
                var asset = Add(timeline, clip, out var track);
                var walk = Actor("Walk", typeof(PlayableDirector)).GetComponent<PlayableDirector>();
                walk.playableAsset = timeline;
                var otherWalk = Actor("OtherWalk", typeof(PlayableDirector)).GetComponent<PlayableDirector>();
                otherWalk.playableAsset = otherTimeline;
                var runner = Actor("Runner", typeof(RigAuthoring)).GetComponent<RigAuthoring>();
                walk.SetGenericBinding(track, runner.gameObject);
                using var serialized = new SerializedObject(asset);
                var data = serialized.FindProperty(nameof(TlClip.Data));
                var animation = data.FindPropertyRelative(nameof(PlayClip.Clip));
                var layer = data.FindPropertyRelative(nameof(ScrubClip.Layer));
                AnimationClipRefDrawer.Assign(animation, wave);
                serialized.ApplyModifiedProperties();
                Assert.That(AnimationClipRefDrawer.Hint(animation, wave), Is.EqualTo(AnimationClipRefDrawer.MissingClip));
                LogAssert.Expect(LogType.Warning, $"SA: '{runner.name}', '{asset.name}': {AnimationClipRefDrawer.MissingClip}");
                TimelineClipValidation.Validate(walk);
                runner.Clips.Add(wave);
                Assert.That(AnimationClipRefDrawer.Hint(animation, wave), Is.Null);
                TimelineClipValidation.Validate(walk);
                LogAssert.NoUnexpectedReceived();
                var supportsPresentation = clip == nameof(PlayClip) || clip == nameof(ScrubClip);
                Assert.That(asset.SupportsPresentation, Is.EqualTo(supportsPresentation));
                Assert.That(asset.Clock, Is.EqualTo(PresentationClock.Logical));
                foreach (var clock in new[] { PresentationClock.Interpolated, PresentationClock.UnityScaled, PresentationClock.UnityUnscaled })
                {
                    if (supportsPresentation)
                    {
                        asset.Clock = clock;
                        Assert.That(asset.Clock, Is.EqualTo(clock));
                        serialized.Update();
                        Assert.That(AnimationClipRefDrawer.Hint(animation, wave), Is.EqualTo(AnimationClipRefDrawer.RigClock));
                    }
                    else
                    {
                        Assert.Throws<ArgumentException>(() => asset.Clock = clock);
                        Assert.That(asset.Clock, Is.EqualTo(PresentationClock.Logical));
                        Assert.That(AnimationClipRefDrawer.Hint(animation, wave), Is.Null);
                    }
                }
                asset.Clock = PresentationClock.Logical;
                serialized.Update();
                Assert.That(AnimationClipRefDrawer.Hint(animation, wave), Is.Null);
                if (layer != null)
                {
                    layer.intValue = LayerArbitration.LayerCount - 1;
                    Assert.That(AnimationClipRefDrawer.Hint(animation, wave), Is.Null);
                    layer.intValue = LayerArbitration.LayerCount;
                    Assert.That(AnimationClipRefDrawer.Hint(animation, wave), Is.EqualTo(AnimationClipRefDrawer.InvalidRigLayer));
                }
            });
        }

        [TestCase("PlayClip")]
        [TestCase("ScrubClip")]
        public void UnrelatedWalkDirectorWithAnimatorFollowsOptionalAnimatorPackage(string clip)
        {
            WithTimelineAssets(folder =>
            {
                var timeline = ScriptableObject.CreateInstance<TimelineAsset>();
                AssetDatabase.CreateAsset(timeline, folder + "/WalkAnim.playable");
                var wave = new AnimationClip { name = "Wave" };
                AssetDatabase.CreateAsset(wave, folder + "/Wave.anim");
                var asset = Add(timeline, clip);
                var walk = Actor("Walk", typeof(PlayableDirector), typeof(Animator)).GetComponent<PlayableDirector>();
                walk.playableAsset = timeline;
                using var serialized = new SerializedObject(asset);
                var data = serialized.FindProperty(nameof(TlClip.Data));
                var animation = data.FindPropertyRelative(nameof(PlayClip.Clip));
                var blend = data.FindPropertyRelative(nameof(PlayClip.BlendSeconds));
                var layer = data.FindPropertyRelative(nameof(ScrubClip.Layer));
#if SA_TL_ANIMATOR
                Assert.That(AnimationClipRefDrawer.Hint(animation, null), Is.EqualTo(AnimationClipRefDrawer.MissingAnimatorClip));
                AnimationClipRefDrawer.Assign(animation, wave);
                if (blend != null)
                    Assert.That(blend.floatValue, Is.EqualTo(0f));
                if (layer != null)
                {
                    layer.intValue = 1;
                    Assert.That(AnimationClipRefDrawer.Hint(animation, wave), Is.EqualTo(AnimationClipRefDrawer.InvalidAnimatorScrub));
                }
#else
                var missingHint = AnimationClipRefDrawer.Hint(animation, null);
                Assert.That(missingHint, Is.EqualTo(AnimationClipRefDrawer.MissingRigClip));
                Assert.That(missingHint, Does.Not.Contain("Bind Tl Animator Clips"));
                AnimationClipRefDrawer.Assign(animation, wave);
                if (blend != null)
                    Assert.That(blend.floatValue, Is.EqualTo(AnimationClipRefs.FirstBlendSeconds));
                if (layer != null)
                {
                    layer.intValue = 1;
                    Assert.That(AnimationClipRefDrawer.Hint(animation, wave), Is.Null);
                    layer.intValue = LayerArbitration.LayerCount;
                    Assert.That(AnimationClipRefDrawer.Hint(animation, wave), Is.EqualTo(AnimationClipRefDrawer.InvalidRigLayer));
                }
#endif
            });
        }

        [TestCase("LayeredClip")]
        [TestCase("ScrubClip")]
        public void SiblingExplicitTargetControlsHintsAndOverLimitLayer(string clip)
        {
            WithTimelineAssets(folder =>
            {
                var timeline = ScriptableObject.CreateInstance<TimelineAsset>();
                AssetDatabase.CreateAsset(timeline, folder + "/Sibling.playable");
                var wave = new AnimationClip { name = "Wave" };
                AssetDatabase.CreateAsset(wave, folder + "/Wave.anim");
                var asset = Add(timeline, clip, out var track);
                var first = Character("First", timeline);
                var firstDirector = first.GetComponent<PlayableDirector>();
                var second = Actor("Second", typeof(RigAuthoring)).GetComponent<RigAuthoring>();
                firstDirector.SetGenericBinding(track, second.gameObject);
                using var serialized = new SerializedObject(asset);
                var data = serialized.FindProperty(nameof(TlClip.Data));
                var animation = data.FindPropertyRelative(nameof(ScrubClip.Clip));
                var layer = data.FindPropertyRelative(nameof(ScrubClip.Layer));
                AnimationClipRefDrawer.Assign(animation, wave);
                serialized.ApplyModifiedProperties();
                first.Clips.Add(wave);
                Assert.That(AnimationClipRefDrawer.Hint(animation, wave), Is.EqualTo(AnimationClipRefDrawer.MissingClip));
                LogAssert.Expect(LogType.Warning, $"SA: '{second.name}', '{asset.name}': {AnimationClipRefDrawer.MissingClip}");
                TimelineClipValidation.Validate(firstDirector);
                first.Clips.Clear();
                second.Clips.Add(wave);
                Assert.That(AnimationClipRefDrawer.Hint(animation, wave), Is.Null);
                TimelineClipValidation.Validate(firstDirector);
                LogAssert.NoUnexpectedReceived();
                second.Clips.Clear();
                second.gameObject.SetActive(false);
                Assert.That(AnimationClipRefDrawer.Hint(animation, wave), Is.Null);
                second.gameObject.SetActive(true);
                track.muted = true;
                TimelineClipValidation.Validate(firstDirector);
                LogAssert.NoUnexpectedReceived();
                track.muted = false;
                second.Clips.Add(wave);
                layer.intValue = LayerArbitration.LayerCount - 1;
                Assert.That(AnimationClipRefDrawer.Hint(animation, wave), Is.Null);
                layer.intValue = LayerArbitration.LayerCount;
                Assert.That(AnimationClipRefDrawer.Hint(animation, wave), Is.EqualTo(AnimationClipRefDrawer.InvalidRigLayer));
            });
        }

        [Test]
        public void AnimatorDirectorExplicitlyTargetingSiblingRigValidatesRigLayer()
        {
            WithTimelineAssets(folder =>
            {
                var timeline = ScriptableObject.CreateInstance<TimelineAsset>();
                AssetDatabase.CreateAsset(timeline, folder + "/AnimToRig.playable");
                var wave = new AnimationClip { name = "Wave" };
                AssetDatabase.CreateAsset(wave, folder + "/Wave.anim");
                var asset = Add(timeline, "ScrubClip", out var track);
                var walk = Actor("Walk", typeof(PlayableDirector), typeof(Animator)).GetComponent<PlayableDirector>();
                walk.playableAsset = timeline;
                var runner = Actor("Runner", typeof(RigAuthoring)).GetComponent<RigAuthoring>();
                runner.Clips.Add(wave);
                walk.SetGenericBinding(track, runner.gameObject);
                using var serialized = new SerializedObject(asset);
                var data = serialized.FindProperty(nameof(TlClip.Data));
                var animation = data.FindPropertyRelative(nameof(ScrubClip.Clip));
                var layer = data.FindPropertyRelative(nameof(ScrubClip.Layer));
                AnimationClipRefDrawer.Assign(animation, wave);
                layer.intValue = 1;
                Assert.That(AnimationClipRefDrawer.Hint(animation, wave), Is.Null);
                layer.intValue = LayerArbitration.LayerCount;
                Assert.That(AnimationClipRefDrawer.Hint(animation, wave), Is.EqualTo(AnimationClipRefDrawer.InvalidRigLayer));
            });
        }

        [TestCase("PlayClip")]
        [TestCase("ScrubClip")]
        public void SharedTimelineReportsBothRigAndAnimatorConstraints(string clip)
        {
            WithTimelineAssets(folder =>
            {
                var timeline = ScriptableObject.CreateInstance<TimelineAsset>();
                AssetDatabase.CreateAsset(timeline, folder + "/Mixed.playable");
                var wave = new AnimationClip { name = "Wave" };
                var legacy = new AnimationClip { name = "Legacy", legacy = true };
                AssetDatabase.CreateAsset(wave, folder + "/Wave.anim");
                AssetDatabase.CreateAsset(legacy, folder + "/Legacy.anim");
                var asset = Add(timeline, clip);
                var rig = Character("Rig", timeline);
                rig.Clips.Add(wave);
                rig.Clips.Add(legacy);
                var animator = Actor("SceneAnim", typeof(PlayableDirector), typeof(Animator));
                animator.GetComponent<PlayableDirector>().playableAsset = timeline;
                using var serialized = new SerializedObject(asset);
                var data = serialized.FindProperty(nameof(TlClip.Data));
                var animation = data.FindPropertyRelative(nameof(PlayClip.Clip));
                var blend = data.FindPropertyRelative(nameof(PlayClip.BlendSeconds));
                var layer = data.FindPropertyRelative(nameof(ScrubClip.Layer));
                var mode = data.FindPropertyRelative(nameof(ScrubClip.BlendMode));
                var weight = data.FindPropertyRelative(nameof(ScrubClip.Weight));
#if SA_TL_ANIMATOR
                Assert.That(AnimationClipRefDrawer.Hint(animation, null), Is.EqualTo(AnimationClipRefDrawer.MissingMixedClip));
#else
                Assert.That(AnimationClipRefDrawer.Hint(animation, null), Is.EqualTo(AnimationClipRefDrawer.MissingRigClip));
#endif
                AnimationClipRefDrawer.Assign(animation, wave);
                if (blend != null)
                    Assert.That(blend.floatValue, Is.EqualTo(AnimationClipRefs.FirstBlendSeconds));
                rig.Clips.Clear();
                Assert.That(AnimationClipRefDrawer.Hint(animation, wave), Is.EqualTo(AnimationClipRefDrawer.MissingClip));
                rig.Clips.Add(wave);
                rig.Clips.Add(legacy);
                AnimationClipRefDrawer.Assign(animation, legacy);
#if SA_TL_ANIMATOR
                Assert.That(AnimationClipRefDrawer.Hint(animation, legacy), Is.EqualTo(AnimationClipRefDrawer.MissingAnimatorClip));
#else
                Assert.That(AnimationClipRefDrawer.Hint(animation, legacy), Is.Null);
#endif
                AnimationClipRefDrawer.Assign(animation, wave);
                if (layer != null)
                {
                    layer.intValue = 1;
#if SA_TL_ANIMATOR
                    Assert.That(AnimationClipRefDrawer.Hint(animation, wave), Is.EqualTo(AnimationClipRefDrawer.InvalidAnimatorScrub));
#else
                    Assert.That(AnimationClipRefDrawer.Hint(animation, wave), Is.Null);
#endif
                    layer.intValue = 0;
                    mode.enumValueIndex = 1;
#if SA_TL_ANIMATOR
                    Assert.That(AnimationClipRefDrawer.Hint(animation, wave), Is.EqualTo(AnimationClipRefDrawer.InvalidAnimatorScrub));
#else
                    Assert.That(AnimationClipRefDrawer.Hint(animation, wave), Is.Null);
#endif
                    mode.enumValueIndex = 0;
                    layer.intValue = LayerArbitration.LayerCount;
#if SA_TL_ANIMATOR
                    Assert.That(AnimationClipRefDrawer.Hint(animation, wave), Is.EqualTo(AnimationClipRefDrawer.InvalidAnimatorScrub));
#else
                    Assert.That(AnimationClipRefDrawer.Hint(animation, wave), Is.EqualTo(AnimationClipRefDrawer.InvalidRigLayer));
#endif
                    layer.intValue = 0;
                }
                if (weight != null)
                {
                    weight.floatValue = 0f;
                    Assert.That(AnimationClipRefDrawer.Hint(animation, wave), Is.EqualTo(AnimationClipRefDrawer.ZeroWeight));
                    AnimationClipRefDrawer.Assign(animation, legacy);
                    Assert.That(weight.floatValue, Is.EqualTo(0f));
                    AnimationClipRefDrawer.Assign(animation, wave);
                    weight.floatValue = 1f;
                }
                Assert.That(AnimationClipRefDrawer.Hint(animation, wave), Is.Null);
            });
        }

        [Test]
        public void SingleDirectorWithRigAndAnimatorTracksKeepsHintsSeparate()
        {
            WithTimelineAssets(folder =>
            {
                var timeline = ScriptableObject.CreateInstance<TimelineAsset>();
                AssetDatabase.CreateAsset(timeline, folder + "/TwoHosts.playable");
                var wave = new AnimationClip { name = "Wave" };
                AssetDatabase.CreateAsset(wave, folder + "/Wave.anim");
                var rigClip = Add(timeline, "PlayClip", out var rigTrack);
                var animClip = Add(timeline, "PlayClip", out var animTrack);
                var layeredClip = Add(timeline, "LayeredClip", out var layeredTrack);
                var walk = Actor("Walk", typeof(PlayableDirector)).GetComponent<PlayableDirector>();
                walk.playableAsset = timeline;
                var rig = Actor("Rig", typeof(RigAuthoring)).GetComponent<RigAuthoring>();
                var anim = Actor("Anim", typeof(Animator));
                walk.SetGenericBinding(rigTrack, rig.gameObject);
                walk.SetGenericBinding(animTrack, anim);
                walk.SetGenericBinding(layeredTrack, anim);
                using var rigSo = new SerializedObject(rigClip);
                var rigAnim = rigSo.FindProperty(nameof(TlClip.Data)).FindPropertyRelative(nameof(PlayClip.Clip));
                var rigBlend = rigSo.FindProperty(nameof(TlClip.Data)).FindPropertyRelative(nameof(PlayClip.BlendSeconds));
                AnimationClipRefDrawer.Assign(rigAnim, wave);
                rigSo.ApplyModifiedProperties();
                Assert.That(rigBlend.floatValue, Is.EqualTo(AnimationClipRefs.FirstBlendSeconds));
                Assert.That(AnimationClipRefDrawer.Hint(rigAnim, wave), Is.EqualTo(AnimationClipRefDrawer.MissingClip));
                using var animSo = new SerializedObject(animClip);
                var animRef = animSo.FindProperty(nameof(TlClip.Data)).FindPropertyRelative(nameof(PlayClip.Clip));
                var animBlend = animSo.FindProperty(nameof(TlClip.Data)).FindPropertyRelative(nameof(PlayClip.BlendSeconds));
                using var layeredSo = new SerializedObject(layeredClip);
                var layeredRef = layeredSo.FindProperty(nameof(TlClip.Data)).FindPropertyRelative(nameof(LayeredClip.Clip));
                AnimationClipRefDrawer.Assign(layeredRef, wave);
                layeredSo.ApplyModifiedProperties();
#if SA_TL_ANIMATOR
                Assert.That(AnimationClipRefDrawer.Hint(animRef, null), Is.EqualTo(AnimationClipRefDrawer.MissingAnimatorClip));
                AnimationClipRefDrawer.Assign(animRef, wave);
                Assert.That(animBlend.floatValue, Is.EqualTo(0f));
                Assert.That(AnimationClipRefDrawer.Hint(layeredRef, wave), Is.EqualTo(AnimationClipRefDrawer.UnsupportedAnimatorLayer));
#else
                Assert.That(AnimationClipRefDrawer.Hint(animRef, null), Is.EqualTo(AnimationClipRefDrawer.MissingRigClip));
                AnimationClipRefDrawer.Assign(animRef, wave);
                Assert.That(animBlend.floatValue, Is.EqualTo(AnimationClipRefs.FirstBlendSeconds));
                Assert.That(AnimationClipRefDrawer.Hint(layeredRef, wave), Is.Null);
#endif
                animSo.ApplyModifiedProperties();
                LogAssert.Expect(LogType.Warning, $"SA: '{rig.name}', '{rigClip.name}': {AnimationClipRefDrawer.MissingClip}");
                TimelineClipValidation.Validate(walk);
                LogAssert.NoUnexpectedReceived();
#if SA_TL_ANIMATOR
                anim.transform.SetParent(rig.transform, false);
                walk.gameObject.AddComponent<TlDirector>();
                Assert.That(AnimationClipRefDrawer.Hint(animRef, wave), Is.Null);
                Assert.That(AnimationClipRefDrawer.Hint(layeredRef, wave), Is.EqualTo(AnimationClipRefDrawer.UnsupportedAnimatorLayer));
#endif
            });
        }

        [Test]
        public void SharedTimelineLayeredClipChecksRigAndFlagsAnimator()
        {
            WithTimelineAssets(folder =>
            {
                var timeline = ScriptableObject.CreateInstance<TimelineAsset>();
                AssetDatabase.CreateAsset(timeline, folder + "/MixedLayered.playable");
                var wave = new AnimationClip { name = "Wave" };
                AssetDatabase.CreateAsset(wave, folder + "/Wave.anim");
                var asset = Add(timeline, "LayeredClip");
                var animator = Actor("SceneAnim", typeof(PlayableDirector), typeof(Animator));
                animator.GetComponent<PlayableDirector>().playableAsset = timeline;
                using var serialized = new SerializedObject(asset);
                var data = serialized.FindProperty(nameof(TlClip.Data));
                var animation = data.FindPropertyRelative(nameof(LayeredClip.Clip));
                var layer = data.FindPropertyRelative(nameof(LayeredClip.Layer));
#if SA_TL_ANIMATOR
                Assert.That(AnimationClipRefDrawer.Hint(animation, null), Is.EqualTo(AnimationClipRefDrawer.UnsupportedAnimatorLayer));
#endif
                var rig = Character("Rig", timeline);
                AnimationClipRefDrawer.Assign(animation, wave);
                Assert.That(AnimationClipRefDrawer.Hint(animation, wave), Is.EqualTo(AnimationClipRefDrawer.MissingClip));
                rig.Clips.Add(wave);
                layer.intValue = LayerArbitration.LayerCount;
                Assert.That(AnimationClipRefDrawer.Hint(animation, wave), Is.EqualTo(AnimationClipRefDrawer.InvalidRigLayer));
                layer.intValue = 0;
#if SA_TL_ANIMATOR
                Assert.That(AnimationClipRefDrawer.Hint(animation, wave), Is.EqualTo(AnimationClipRefDrawer.UnsupportedAnimatorLayer));
#else
                Assert.That(AnimationClipRefDrawer.Hint(animation, wave), Is.Null);
#endif
            });
        }

        RigAuthoring Character(string label, TimelineAsset timeline)
        {
            var actor = Actor(label, typeof(PlayableDirector), typeof(RigAuthoring));
            actor.GetComponent<PlayableDirector>().playableAsset = timeline;
            return actor.GetComponent<RigAuthoring>();
        }

        [UnityTest]
        public System.Collections.IEnumerator PlayLayerWithOnlyAnAnimationReachesFullWeight()
        {
            yield return new EnterPlayMode();
            var timeline = ScriptableObject.CreateInstance<TimelineAsset>();
            using (var world = new World("SA Play Layer"))
            {
                var clip = TimelineClipTests.MakeClip(11u);
                try
                {
                    var data = (SA_Tl_LayeredClip_TlData)Add(timeline, nameof(LayeredClip)).Data;
                    data.Clip = new AnimationClipRef { AssetX = 1, LocalId = 101 };
                    var state = new TimelineLayeredClip();
                    LayeredPlayKind.Apply(LayeredClipTrack.PlayRequestOf(data.ToClip(), true), ref state);
                    var system = world.CreateSystem<TimelineClipSystem>();
                    var manager = world.EntityManager;
                    var entity = manager.CreateEntity();
                    manager.AddComponentData(entity, state);
                    manager.AddBuffer<ClipState>(entity);
                    manager.AddBuffer<ClipAsset>(entity).Add(new ClipAsset { Value = clip });
                    manager.AddBuffer<ClipSource>(entity).Add(new ClipSource { AssetX = 1, LocalId = 101 });
                    system.Update(world.Unmanaged);
                    manager.CompleteAllTrackedJobs();
                    var playing = manager.GetBuffer<ClipState>(entity);
                    Assert.That(playing.Length, Is.EqualTo(1));
                    Assert.That(playing[0].Weight, Is.EqualTo(1f));
                }
                finally
                {
                    world.EntityManager.CompleteAllTrackedJobs();
                    clip.Dispose();
                    UnityEngine.Object.DestroyImmediate(timeline);
                }
            }
            yield return new ExitPlayMode();
        }

        [TestCase("PlayClip", "SA/Play Clip")]
        [TestCase("ScrubClip", "SA/Scrub Clip")]
        [TestCase("LayeredClip", "SA/Play Layer")]
        [TestCase("TimelineLookAtClip", "SA/Look At Weight")]
        [TestCase("TimelineReactionClip", "SA/Reaction Drive")]
        [TestCase("TimelineActionMarkerClip", "SA/Event Marker")]
        [TestCase("TimelineMotionControlClip", "SA/Motion Control")]
        [TestCase("TimelineMotionWarpClip", "SA/Motion Warp")]
        public void TimelineMenuCreatesNamedTemplate(string clip, string menu)
        {
            var stub = "SA_Tl_" + clip + "_TlMenu";
            var mirror = "Tl.Generated.SA_Tl_" + clip + "_TlData, SA.Tl";
            var wanted = global::Tl.Unity.Editor.TlMenuStubFiles.Wanted();
            Assert.That(wanted[stub + ".cs"], Is.EqualTo(global::Tl.Unity.Editor.TlMenuStubFiles.Text(stub, menu, mirror)));
            Assert.That(global::Tl.Unity.Editor.TlMenuStubs.Template(mirror).MenuName, Is.EqualTo(menu));
            WithTimelineAssets(folder =>
            {
                var timeline = ScriptableObject.CreateInstance<TimelineAsset>();
                AssetDatabase.CreateAsset(timeline, folder + "/Template.playable");
                var asset = Add(timeline, clip);
                Assert.That(asset.Data.MenuName, Is.EqualTo(menu));
                Assert.That(asset.Clock, Is.EqualTo(PresentationClock.Logical));
                Assert.That(asset.SupportsPresentation, Is.EqualTo(clip == nameof(PlayClip) || clip == nameof(ScrubClip)));
                if (asset.Data is SA_Tl_TimelineMotionControlClip_TlData control)
                {
                    Assert.That(control.FullBodyActionWeight, Is.Zero);
                    control.PauseMotionMatching = true;
                    control.RequiredTags = 4;
                    var sample = TimelineMotionControlTrack.SampleOf(control.ToClip(), 0.5f);
                    var walk = new LayerRequest { Slot = AnimationLayerSlot.Locomotion, Weight = 1f, Active = 1 };
                    var resolved = LayerArbitration.ResolveWeights(new[] { walk }, false, 0f, sample.FullBodyActionWeight);
                    Assert.That(resolved.Get(AnimationLayerSlot.Locomotion), Is.EqualTo(1f));
                    Assert.That(resolved.Get(AnimationLayerSlot.Action), Is.Zero);
                    control.FullBodyActionWeight = 0.75f;
                    var authored = control.ToClip();
                    Assert.That(authored.PauseMotionMatching, Is.True);
                    Assert.That(authored.RequiredTags, Is.EqualTo(4u));
                    Assert.That(authored.FullBodyActionWeight, Is.EqualTo(0.75f));
                }
                using var serialized = new SerializedObject(asset);
                var data = serialized.FindProperty(nameof(TlClip.Data));
                var end = data.GetEndProperty();
                var field = data.Copy();
                var enter = true;
                while (field.NextVisible(enter) && !SerializedProperty.EqualContents(field, end))
                {
                    enter = false;
                    Assert.That(field.tooltip, Is.Not.Empty, menu + " / " + field.name);
#if !SA_TL_ANIMATOR
                    Assert.That(field.tooltip, Does.Not.Contain("Bind Tl Animator Clips"), menu + " / " + field.name);
#endif
                }
            });
        }
    }

    public sealed class TimelineClipTests
    {
        string folder;

        World world;
        BlobAssetReference<Clip> idle;
        BlobAssetReference<Clip> walk;

        internal static BlobAssetReference<Clip> MakeClip(uint nameHash)
        {
            var builder = new BlobBuilder(Allocator.Temp);
            ref var clip = ref builder.ConstructRoot<Clip>();
            clip.NameHash = nameHash;
            clip.Duration = 1f;
            clip.FrameCount = 2;
            var result = builder.CreateBlobAssetReference<Clip>(Allocator.Persistent);
            builder.Dispose();
            return result;
        }

        static AnimationClipRef Ref(long localId, bool loops = false) =>
            new AnimationClipRef { AssetX = 7, AssetY = 8, AssetZ = 9, AssetW = 10, LocalId = localId, Loops = loops };

        static ClipSource Source(long localId) =>
            new ClipSource { AssetX = 7, AssetY = 8, AssetZ = 9, AssetW = 10, LocalId = localId };

        Entity Character(bool inertialized, uint requests, AnimationClipRef clip)
        {
            var manager = world.EntityManager;
            var entity = manager.CreateEntity();
            manager.AddComponentData(entity, new TimelineClip { Clip = clip, BlendSeconds = 0.25f, Loop = true, Requests = requests });
            manager.AddBuffer<ClipState>(entity);
            if (inertialized)
                manager.AddBuffer<TransitionIntent>(entity);
            var clips = manager.AddBuffer<ClipAsset>(entity);
            clips.Add(new ClipAsset { Value = idle });
            clips.Add(new ClipAsset { Value = walk });
            var sources = manager.AddBuffer<ClipSource>(entity);
            sources.Add(Source(101));
            sources.Add(Source(102));
            return entity;
        }

        bool Plays(Entity entity, int index) =>
            Playback.IsPlaying(world.EntityManager.GetBuffer<ClipState>(entity), 0, Names.ClipAt(world.EntityManager.GetBuffer<ClipAsset>(entity).AsNativeArray().AsReadOnlySpan(), index));

        void Tick()
        {
            world.GetExistingSystem<TimelineClipSystem>().Update(world.Unmanaged);
            world.EntityManager.CompleteAllTrackedJobs();
        }

        [SetUp]
        public void SetUp()
        {
            world = new World("SA.Tl.Tests");
            world.CreateSystem<TimelineClipSystem>();
            idle = MakeClip(11u);
            walk = MakeClip(22u);
        }

        [TearDown]
        public void TearDown()
        {
            world.Dispose();
            idle.Dispose();
            walk.Dispose();
            if (!string.IsNullOrEmpty(folder) && AssetDatabase.IsValidFolder(folder))
                AssetDatabase.DeleteAsset(folder);
            folder = null;
        }

        [Test]
        public void AStartedClipSwitchesAnInertializedCharacterOnce()
        {
            var entity = Character(true, 1, Ref(102));
            Tick();
            var manager = world.EntityManager;
            Assert.That(Plays(entity, 1), Is.True);
            Assert.That(manager.GetBuffer<TransitionIntent>(entity).Length, Is.EqualTo(1));
            Assert.That(manager.GetBuffer<TransitionIntent>(entity)[0].Seconds, Is.EqualTo(0.25f));
            Assert.That(manager.GetComponentData<TimelineClip>(entity).Played, Is.EqualTo(1u));
            var states = manager.GetBuffer<ClipState>(entity).Length;
            Tick();
            Assert.That(manager.GetBuffer<ClipState>(entity).Length, Is.EqualTo(states));
        }

        [Test]
        public void AStartedClipCrossFadesACharacterWithoutInertialization()
        {
            var entity = Character(false, 1, Ref(102));
            Tick();
            Assert.That(Plays(entity, 1), Is.True);
        }

        [Test]
        public void TwoClipsWithOneNamePlayTheDraggedOne()
        {
            walk.Dispose();
            walk = MakeClip(11u);
            var entity = Character(true, 1, Ref(102));
            Tick();
            Assert.That(Plays(entity, 1), Is.True);
            Assert.That(Plays(entity, 0), Is.False);
        }

        [Test]
        public void AClipTheCharacterLacksChangesNothingAndIsNotRetried()
        {
            var entity = Character(true, 1, Ref(999));
            Tick();
            var manager = world.EntityManager;
            Assert.That(manager.GetBuffer<ClipState>(entity).Length, Is.EqualTo(0));
            Assert.That(manager.GetBuffer<TransitionIntent>(entity).Length, Is.EqualTo(0));
            Assert.That(manager.GetComponentData<TimelineClip>(entity).Played, Is.EqualTo(1u));
        }

        [Test]
        public void NoNewRequestPlaysNothing()
        {
            var entity = Character(true, 0, Ref(102));
            Tick();
            Assert.That(world.EntityManager.GetBuffer<ClipState>(entity).Length, Is.EqualTo(0));
        }

        [Test]
        public void AClipLoopsAsItsOwnSettingSaysUnlessTheEndOverridesIt()
        {
            Assert.That(PlayClipTrack.RequestOf(new PlayClip { Clip = Ref(1, true) }, true).Loop, Is.True);
            Assert.That(PlayClipTrack.RequestOf(new PlayClip { Clip = Ref(1, false) }, true).Loop, Is.False);
            Assert.That(PlayClipTrack.RequestOf(new PlayClip { Clip = Ref(1, true), End = ClipEnd.Hold }, true).Loop, Is.False);
            Assert.That(PlayClipTrack.RequestOf(new PlayClip { Clip = Ref(1, false), End = ClipEnd.Loop }, true).Loop, Is.True);
        }

        [Test]
        public void PlayingBackwardOverAClipStartRequestsNothing()
        {
            var timeline = new TimelineClip();
            PlayClipKind.Apply(PlayClipTrack.RequestOf(new PlayClip { Clip = Ref(1) }, false), ref timeline);
            Assert.That(timeline.Requests, Is.EqualTo(0u));
            PlayClipKind.Apply(PlayClipTrack.RequestOf(new PlayClip { Clip = Ref(1) }, true), ref timeline);
            Assert.That(timeline.Requests, Is.EqualTo(1u));
        }

        [Test]
        public void AClipFieldKeepsTheDraggedClipAndWhetherItLoops()
        {
            folder = AssetDatabase.GUIDToAssetPath(AssetDatabase.CreateFolder("Assets", "SA.Tl.Tests.Temp" + Guid.NewGuid().ToString("N")));
            Assert.That(folder, Is.Not.Empty);
            var clip = new AnimationClip { name = "Wave_Loop" };
            var settings = AnimationUtility.GetAnimationClipSettings(clip);
            settings.loopTime = true;
            AnimationUtility.SetAnimationClipSettings(clip, settings);
            AssetDatabase.CreateAsset(clip, folder + "/Wave_Loop.anim");
            var reference = AnimationClipRefs.Of(clip);
            Assert.That(reference.IsSet, Is.True);
            Assert.That(reference.Loops, Is.True);
            Assert.That(AnimationClipRefs.ClipOf(reference), Is.EqualTo(clip));
            Assert.That(AnimationClipRefs.SourceOf(clip).Is(reference), Is.True);
            Assert.That(AnimationClipRefs.Of(null).IsSet, Is.False);
            Assert.That(AnimationClipRefs.ClipOf(default), Is.Null);
        }

        [TestCase("LayeredClip")]
        [TestCase("ScrubClip")]
        public void PickingTheFirstAnimationMakesANewClipVisible(string clip)
        {
            folder = AssetDatabase.GUIDToAssetPath(AssetDatabase.CreateFolder("Assets", "SA.Tl.Tests.Temp" + Guid.NewGuid().ToString("N")));
            Assert.That(folder, Is.Not.Empty);
            var wave = new AnimationClip { name = "Wave" };
            var nod = new AnimationClip { name = "Nod" };
            AssetDatabase.CreateAsset(wave, folder + "/Wave.anim");
            AssetDatabase.CreateAsset(nod, folder + "/Nod.anim");
            var added = ScriptableObject.CreateInstance<TlClip>();
            added.Data = global::Tl.Unity.Editor.TlMenuStubs.Template("Tl.Generated.SA_Tl_" + clip + "_TlData, SA.Tl").CreateDefault();
            AssetDatabase.CreateAsset(added, folder + "/Added.asset");
            using var serialized = new SerializedObject(added);
            var animation = serialized.FindProperty("Data.Clip");
            var weight = serialized.FindProperty("Data.Weight");
            Assert.That(weight.floatValue, Is.EqualTo(AnimationClipRefs.FirstWeight));

            weight.floatValue = 0f;
            AnimationClipRefDrawer.Assign(animation, wave);
            Assert.That(weight.floatValue, Is.EqualTo(1f));

            weight.floatValue = 0f;
            AnimationClipRefDrawer.Assign(animation, nod);
            serialized.ApplyModifiedProperties();
            AssetDatabase.SaveAssetIfDirty(added);
            Resources.UnloadAsset(added);
            using var reopened = new SerializedObject(AssetDatabase.LoadAssetAtPath<TlClip>(folder + "/Added.asset"));
            Assert.That(reopened.FindProperty("Data.Weight").floatValue, Is.EqualTo(0f), "a weight of 0 set on purpose has to stay");
        }

        [Test]
        public void LayeredClipPlaysConcurrentlyOnIndependentLayersAndStopsOnExit()
        {
            var manager = world.EntityManager;
            var entity = manager.CreateEntity();
            var layered = new TimelineLayeredClip();
            LayeredPlayKind.Apply(LayeredClipTrack.PlayRequestOf(new LayeredClip { Clip = Ref(101), Layer = 0, Weight = 1f, BlendSeconds = 0.1f, End = ClipEnd.Loop }, true), ref layered);
            LayeredPlayKind.Apply(LayeredClipTrack.PlayRequestOf(new LayeredClip { Clip = Ref(102), Layer = 2, BlendMode = SA.ClipMode.Additive, Weight = 0.6f, BlendSeconds = 0.1f, End = ClipEnd.Loop, StopOnExit = true }, true), ref layered);
            manager.AddComponentData(entity, layered);
            manager.AddBuffer<ClipState>(entity);
            manager.AddBuffer<TransitionIntent>(entity);
            var clips = manager.AddBuffer<ClipAsset>(entity);
            clips.Add(new ClipAsset { Value = idle });
            clips.Add(new ClipAsset { Value = walk });
            var sources = manager.AddBuffer<ClipSource>(entity);
            sources.Add(Source(101));
            sources.Add(Source(102));

            Tick();

            var clipAssets = manager.GetBuffer<ClipAsset>(entity);
            var clip0 = Names.ClipAt(clipAssets.AsNativeArray().AsReadOnlySpan(), 0);
            var clip1 = Names.ClipAt(clipAssets.AsNativeArray().AsReadOnlySpan(), 1);
            var states = manager.GetBuffer<ClipState>(entity);
            Assert.That(Playback.IsPlaying(states, 0, clip0), Is.True);
            Assert.That(Playback.IsPlaying(states, 2, clip1), Is.True);
            var idx2 = Playback.Find(states, 2, clip1);
            Assert.That(states[idx2].Weight, Is.EqualTo(0.6f).Within(1e-4f));

            var updated = manager.GetComponentData<TimelineLayeredClip>(entity);
            LayeredPlayKind.Apply(LayeredClipTrack.StopRequestOf(new LayeredClip { Layer = 2, BlendSeconds = 0f, StopOnExit = true }, true), ref updated);
            manager.SetComponentData(entity, updated);

            Tick();

            states = manager.GetBuffer<ClipState>(entity);
            Assert.That(Playback.IsPlaying(states, 0, clip0), Is.True);
            Assert.That(Playback.IsPlaying(states, 2, clip1), Is.False);
        }

        [Test]
        public void ScrubClipSeeksExactPhaseForwardAndBackwardWithoutRebuildingClip()
        {
            var manager = world.EntityManager;
            var entity = manager.CreateEntity();
            var scrub = new TimelineScrubState();
            ScrubClipKind.Apply(ScrubClipTrack.SampleOf(new ScrubClip { Clip = Ref(102), Layer = 1, Weight = 0.85f, StartPhase = 0f, EndPhase = 1f, FreezeInEditAndScrub = true }, 0.75f), ref scrub);
            manager.AddComponentData(entity, scrub);
            manager.AddBuffer<ClipState>(entity);
            var clips = manager.AddBuffer<ClipAsset>(entity);
            clips.Add(new ClipAsset { Value = idle });
            clips.Add(new ClipAsset { Value = walk });
            var sources = manager.AddBuffer<ClipSource>(entity);
            sources.Add(Source(101));
            sources.Add(Source(102));

            Tick();

            var clip1 = Names.ClipAt(manager.GetBuffer<ClipAsset>(entity).AsNativeArray().AsReadOnlySpan(), 1);
            var states = manager.GetBuffer<ClipState>(entity);
            var idx = Playback.Find(states, 1, clip1);
            Assert.That(idx, Is.GreaterThanOrEqualTo(0));
            Assert.That(states[idx].Phase, Is.EqualTo(0.75f).Within(1e-4f));
            Assert.That(states[idx].Speed, Is.EqualTo(0f));

            var cur = manager.GetComponentData<TimelineScrubState>(entity);
            ScrubClipKind.Apply(ScrubClipTrack.SampleOf(new ScrubClip { Clip = Ref(102), Layer = 1, Weight = 0.85f, StartPhase = 0f, EndPhase = 1f, FreezeInEditAndScrub = true }, 0.15f), ref cur);
            manager.SetComponentData(entity, cur);

            Tick();

            states = manager.GetBuffer<ClipState>(entity);
            idx = Playback.Find(states, 1, clip1);
            Assert.That(states[idx].Phase, Is.EqualTo(0.15f).Within(1e-4f));
        }

        [Test]
        public void MotionTimelineTracksAccumulateLookAtReactionAndEventMarkers()
        {
            var lookAtState = new TimelineLookAtState();
            var s0 = TimelineLookAtTrack.SampleOf(new TimelineLookAtClip { TargetLocalOffset = new Unity.Mathematics.float3(0f, 1.5f, 3f), Weight = 0.8f, MaxRadians = 1.1f }, 0.5f);
            var s1 = TimelineLookAtTrack.SampleOf(new TimelineLookAtClip { TargetLocalOffset = new Unity.Mathematics.float3(1f, 1.5f, 3f), Weight = 0.4f, MaxRadians = 0.9f }, 0.5f);
            TimelineLookAtKind.Combine(ref s0, s1);
            TimelineLookAtKind.Apply(s0, ref lookAtState);
            Assert.That(lookAtState.Active, Is.True);
            Assert.That(lookAtState.Weight, Is.EqualTo(0.8f).Within(1e-4f));
            Assert.That(lookAtState.MaxRadians, Is.EqualTo(0.9f).Within(1e-4f));

            var reactState = new TimelineReactionState();
            var r0 = TimelineReactionTrack.SampleOf(new TimelineReactionClip { PhysicsWeight = 0.7f, HitImpulseWeight = 0.5f, TriggerRagdoll = true }, 0.5f);
            TimelineReactionKind.Apply(r0, ref reactState);
            Assert.That(reactState.Active, Is.True);
            Assert.That(reactState.TriggerRagdoll, Is.True);
            Assert.That(reactState.PhysicsWeight, Is.EqualTo(0.7f).Within(1e-4f));

            var markerState = new TimelineActionMarkerState();
            TimelineActionMarkerKind.Apply(new TimelineActionEvent { EventId = 99u, TagMask = 1u, ScalarValue = 0.5f, Valid = false }, ref markerState);
            Assert.That(markerState.FiredCount, Is.EqualTo(0u));
            TimelineActionMarkerKind.Apply(new TimelineActionEvent { EventId = 42u, TagMask = 7u, ScalarValue = 1.25f, Valid = true }, ref markerState);
            Assert.That(markerState.LastEventId, Is.EqualTo(42u));
            Assert.That(markerState.FiredCount, Is.EqualTo(1u));

            var equal0 = TimelineLookAtTrack.SampleOf(new TimelineLookAtClip { TargetLocalOffset = new Unity.Mathematics.float3(0f, 1.5f, 3f), Weight = 0.5f, MaxRadians = 1f }, 0.5f);
            var equal1 = TimelineLookAtTrack.SampleOf(new TimelineLookAtClip { TargetLocalOffset = new Unity.Mathematics.float3(0f, 1.5f, 3f), Weight = 0.5f, MaxRadians = 1f }, 0.5f);
            TimelineLookAtKind.Combine(ref equal0, equal1);
            var avgState = new TimelineLookAtState();
            TimelineLookAtKind.Apply(equal0, ref avgState);
            Assert.That(avgState.TargetOffset.x, Is.EqualTo(0f).Within(1e-4f));
            Assert.That(avgState.TargetOffset.y, Is.EqualTo(1.5f).Within(1e-4f));
            Assert.That(avgState.TargetOffset.z, Is.EqualTo(3f).Within(1e-4f));
            Assert.That(avgState.Weight, Is.EqualTo(0.5f).Within(1e-4f));
        }

        static BlobAssetReference<BoneMask> MakeNamedMask(string maskName)
        {
            using var builder = new BlobBuilder(Allocator.Temp);
            ref var mask = ref builder.ConstructRoot<BoneMask>();
            mask.NameHash = Names.Hash(new FixedString64Bytes(maskName));
            var weights = builder.Allocate(ref mask.Weights, 2);
            weights[0] = 1f;
            weights[1] = 1f;
            return builder.CreateBlobAssetReference<BoneMask>(Allocator.Persistent);
        }

        static unsafe byte[] SerializeStruct<T>(T value) where T : unmanaged
        {
            var bytes = new byte[UnsafeUtility.SizeOf<T>()];
            fixed (byte* ptr = bytes)
                UnsafeUtility.CopyStructureToPtr(ref value, ptr);
            return bytes;
        }

        internal static unsafe byte[] SerializeClip(LayeredClip clip) => SerializeStruct(clip);

        [Test]
        public void LayeredMaskResolvesByNameAndWarnsWhenMissing()
        {
            var otherMask = MakeNamedMask("CustomOther");
            var upperMask = MakeNamedMask("UpperBody");
            var headMask = MakeNamedMask("HeadFace");
            try
            {
                var manager = world.EntityManager;
                var entity = manager.CreateEntity();
                var layered = new TimelineLayeredClip();
                LayeredPlayKind.Apply(LayeredClipTrack.PlayRequestOf(new LayeredClip
                {
                    Clip = Ref(102),
                    Layer = 2,
                    MaskMode = LayerMaskMode.UpperBody,
                    Weight = 1f,
                    End = ClipEnd.Loop
                }, true), ref layered);
                manager.AddComponentData(entity, layered);
                manager.AddBuffer<ClipState>(entity);
                var clips = manager.AddBuffer<ClipAsset>(entity);
                clips.Add(new ClipAsset { Value = idle });
                clips.Add(new ClipAsset { Value = walk });
                var sources = manager.AddBuffer<ClipSource>(entity);
                sources.Add(Source(101));
                sources.Add(Source(102));
                var masks = manager.AddBuffer<MaskAsset>(entity);
                masks.Add(new MaskAsset { Value = otherMask });
                masks.Add(new MaskAsset { Value = headMask });
                masks.Add(new MaskAsset { Value = upperMask });

                Tick();

                var states = manager.GetBuffer<ClipState>(entity);
                Assert.That(states.Length, Is.EqualTo(1));
                Assert.That(states[0].Mask.Index, Is.EqualTo(2));

                var nextReq = manager.GetComponentData<TimelineLayeredClip>(entity);
                LayeredPlayKind.Apply(LayeredClipTrack.PlayRequestOf(new LayeredClip
                {
                    Clip = Ref(101),
                    Layer = 3,
                    MaskMode = LayerMaskMode.ArmsOnly,
                    Weight = 1f,
                    End = ClipEnd.Loop
                }, true), ref nextReq);
                manager.SetComponentData(entity, nextReq);

                LogAssert.Expect(LogType.Warning, "SA: Requested LayerMaskMode mask was not found on this character rig.");
                Tick();

                states = manager.GetBuffer<ClipState>(entity);
                Assert.That(states.Length, Is.EqualTo(1));
            }
            finally
            {
                if (otherMask.IsCreated) otherMask.Dispose();
                if (upperMask.IsCreated) upperMask.Dispose();
                if (headMask.IsCreated) headMask.Dispose();
            }
        }

        [Test]
        public void LayeredClipPreservesExplicitZeroWeightAndSyncedFlag()
        {
            var manager = world.EntityManager;
            var entity = manager.CreateEntity();
            var layered = new TimelineLayeredClip();
            LayeredPlayKind.Apply(LayeredClipTrack.PlayRequestOf(new LayeredClip
            {
                Clip = Ref(101),
                Layer = 2,
                Weight = 0f,
                End = ClipEnd.Loop,
                Synced = false
            }, true), ref layered);
            manager.AddComponentData(entity, layered);
            var initialStates = manager.AddBuffer<ClipState>(entity);
            initialStates.Add(new ClipState { Clip = default, Layer = 0, Wrap = SA.Wrap.Loop, Phase = 0.42f, Weight = 1f, Fade = 1f });
            initialStates.Add(new ClipState { Clip = default, Layer = 1, Wrap = SA.Wrap.Loop, Phase = 0.42f, Weight = 1f, Fade = 1f, Synced = true });
            manager.AddBuffer<TransitionIntent>(entity);
            var clips = manager.AddBuffer<ClipAsset>(entity);
            clips.Add(new ClipAsset { Value = idle });
            clips.Add(new ClipAsset { Value = walk });
            var sources = manager.AddBuffer<ClipSource>(entity);
            sources.Add(Source(101));
            sources.Add(Source(102));

            Tick();

            var clip0 = Names.ClipAt(manager.GetBuffer<ClipAsset>(entity).AsNativeArray().AsReadOnlySpan(), 0);
            var clip1 = Names.ClipAt(manager.GetBuffer<ClipAsset>(entity).AsNativeArray().AsReadOnlySpan(), 1);
            var states = manager.GetBuffer<ClipState>(entity);
            var idxZero = Playback.Find(states, 2, clip0);
            Assert.That(idxZero, Is.GreaterThanOrEqualTo(0));
            Assert.That(states[idxZero].Weight, Is.EqualTo(0f));

            var switchSynced = manager.GetComponentData<TimelineLayeredClip>(entity);
            LayeredPlayKind.Apply(LayeredClipTrack.PlayRequestOf(new LayeredClip
            {
                Clip = Ref(102),
                Layer = 0,
                Weight = 1f,
                BlendSeconds = 0.2f,
                End = ClipEnd.Loop,
                Synced = true
            }, true), ref switchSynced);
            LayeredPlayKind.Apply(LayeredClipTrack.PlayRequestOf(new LayeredClip
            {
                Clip = Ref(102),
                Layer = 1,
                MaskMode = LayerMaskMode.FullBody,
                Weight = 1f,
                BlendSeconds = 0.2f,
                End = ClipEnd.Loop,
                Synced = true
            }, true), ref switchSynced);
            manager.SetComponentData(entity, switchSynced);

            Tick();

            states = manager.GetBuffer<ClipState>(entity);
            var idxSyncedL0 = Playback.Find(states, 0, clip1);
            Assert.That(idxSyncedL0, Is.GreaterThanOrEqualTo(0));
            Assert.That(states[idxSyncedL0].Phase, Is.EqualTo(0.42f).Within(1e-4f));
            var idxSyncedL1 = Playback.Find(states, 1, clip1);
            Assert.That(idxSyncedL1, Is.GreaterThanOrEqualTo(0));
            Assert.That(states[idxSyncedL1].Synced, Is.True);
            Assert.That(states[idxSyncedL1].Phase, Is.EqualTo(0.42f).Within(1e-4f));

            var switchUnsynced = manager.GetComponentData<TimelineLayeredClip>(entity);
            LayeredPlayKind.Apply(LayeredClipTrack.PlayRequestOf(new LayeredClip
            {
                Clip = Ref(101),
                Layer = 0,
                Weight = 1f,
                BlendSeconds = 0f,
                End = ClipEnd.Loop,
                Synced = false
            }, true), ref switchUnsynced);
            LayeredPlayKind.Apply(LayeredClipTrack.PlayRequestOf(new LayeredClip
            {
                Clip = Ref(101),
                Layer = 1,
                MaskMode = LayerMaskMode.FullBody,
                Weight = 1f,
                BlendSeconds = 0f,
                End = ClipEnd.Loop,
                Synced = false
            }, true), ref switchUnsynced);
            manager.SetComponentData(entity, switchUnsynced);

            Tick();

            states = manager.GetBuffer<ClipState>(entity);
            var idxUnsyncedL0 = Playback.Find(states, 0, clip0);
            Assert.That(idxUnsyncedL0, Is.GreaterThanOrEqualTo(0));
            Assert.That(states[idxUnsyncedL0].Synced, Is.False);
            Assert.That(states[idxUnsyncedL0].Phase, Is.EqualTo(0f).Within(1e-4f));
            var idxUnsyncedL1 = Playback.Find(states, 1, clip0);
            Assert.That(idxUnsyncedL1, Is.GreaterThanOrEqualTo(0));
            Assert.That(states[idxUnsyncedL1].Synced, Is.False);
            Assert.That(states[idxUnsyncedL1].Phase, Is.EqualTo(0f).Within(1e-4f));
        }

        [Test]
        public void OverlappingClipEndWithStopOnExitDoesNotStopSuccessor()
        {
            var manager = world.EntityManager;
            var library = new TlLibrary(LibrarySettings.Default);
            var blobs = new List<BlobAssetReference<TlTimelineBlob>>();
            try
            {
                var catalog = LibraryBake.Kinds(new[] { typeof(LayeredPlayKind).Assembly });
                var manifest = LibraryBake.Manifest(Array.Empty<string>(), Array.Empty<string>(), 60);
                var tl = new TypedTimeline { Name = "overlap", Duration = 12, Loops = false };

                var trackA = new TypedTrack { Type = typeof(TlNoSettings<LayeredClip>) };
                trackA.Clips.Add(new TypedClip
                {
                    Type = typeof(LayeredClip),
                    Start = 0,
                    End = 6,
                    Data = SerializeClip(new LayeredClip { Clip = Ref(101), Layer = 2, Weight = 1f, BlendSeconds = 0f, End = ClipEnd.Loop, StopOnExit = true })
                });
                var trackB = new TypedTrack { Type = typeof(TlNoSettings<LayeredClip>) };
                trackB.Clips.Add(new TypedClip
                {
                    Type = typeof(LayeredClip),
                    Start = 2,
                    End = 10,
                    Data = SerializeClip(new LayeredClip { Clip = Ref(102), Layer = 2, Weight = 1f, BlendSeconds = 0f, End = ClipEnd.Loop, StopOnExit = true })
                });
                tl.Tracks.Add(trackA);
                tl.Tracks.Add(trackB);

                var tlb = LibraryBake.BakeTyped(tl, manifest);
                var blob = TlTimelineBlobs.Create(new Hash128(1, 0, 0, 1), 60, tl.Name, tlb,
                    LibraryBake.KindPayload(tl.Name, tlb, catalog), null, null, null);
                blobs.Add(blob);
                var errors = new List<string>();
                Assert.That(library.Add(blobs, errors), Is.True, string.Join("\n", errors));

                var published = library.Publish(manager);
                var reach = world.CreateSystem<TlKindReachSystem>();
                var tlTick = world.CreateSystem<TimelineKindTickSystem>();
                var apply = world.CreateSystem<TlKindSystem<TlAuto_SA_Tl_Jobs>>();

                var types = new List<ComponentType>
                {
                    typeof(global::Tl.Unity.Playback),
                    typeof(TimelineRequest),
                    typeof(TimelinePlaying),
                    typeof(TimelineLayeredClip)
                };
                types.AddRange(LayeredPlayKindKind.Types);
                var entity = manager.CreateEntity(types.ToArray());
                manager.SetComponentEnabled<TimelinePlaying>(entity, false);
                LayeredPlayKindKind.Init(manager, entity);
                manager.AddBuffer<ClipState>(entity);
                var clips = manager.AddBuffer<ClipAsset>(entity);
                clips.Add(new ClipAsset { Value = idle });
                clips.Add(new ClipAsset { Value = walk });
                var sources = manager.AddBuffer<ClipSource>(entity);
                sources.Add(Source(101));
                sources.Add(Source(102));

                manager.GetBuffer<TimelineRequest>(entity).Add(TimelineRequest.Start(0, 1, 0));

                void StepAll()
                {
                    manager.SetComponentData(published, new TimelineStep { Forward = true });
                    reach.Update(world.Unmanaged);
                    tlTick.Update(world.Unmanaged);
                    apply.Update(world.Unmanaged);
                    world.GetExistingSystem<TimelineClipSystem>().Update(world.Unmanaged);
                    manager.CompleteAllTrackedJobs();
                }

                StepAll();
                var clipA = Names.ClipAt(manager.GetBuffer<ClipAsset>(entity).AsNativeArray().AsReadOnlySpan(), 0);
                var clipB = Names.ClipAt(manager.GetBuffer<ClipAsset>(entity).AsNativeArray().AsReadOnlySpan(), 1);
                Assert.That(Playback.IsPlaying(manager.GetBuffer<ClipState>(entity), 2, clipA), Is.True);

                StepAll();
                StepAll();
                Assert.That(Playback.IsPlaying(manager.GetBuffer<ClipState>(entity), 2, clipB), Is.True);

                for (var t = 3; t <= 7; t++)
                    StepAll();
                Assert.That(Playback.IsPlaying(manager.GetBuffer<ClipState>(entity), 2, clipB), Is.True);

                for (var t = 8; t <= 11; t++)
                    StepAll();
                Assert.That(Playback.IsPlaying(manager.GetBuffer<ClipState>(entity), 2, clipB), Is.False);
            }
            finally
            {
                world.EntityManager.CompleteAllTrackedJobs();
                foreach (var b in blobs)
                    if (b.IsCreated)
                        b.Dispose();
                library.Dispose();
            }
        }

        [TestCase(false)]
        [TestCase(true)]
        public void ScrubClipHitsFinalFrameAndRestoresPriorLoopPlaybackOnExit(bool fadingOut)
        {
            var manager = world.EntityManager;
            var entity = manager.CreateEntity();
            manager.AddComponentData(entity, new TimelineScrubState());
            var initial = manager.AddBuffer<ClipState>(entity);
            var clips = manager.AddBuffer<ClipAsset>(entity);
            clips.Add(new ClipAsset { Value = idle });
            clips.Add(new ClipAsset { Value = walk });
            var sources = manager.AddBuffer<ClipSource>(entity);
            sources.Add(Source(101));
            sources.Add(Source(102));

            var clip1 = Names.ClipAt(manager.GetBuffer<ClipAsset>(entity).AsNativeArray().AsReadOnlySpan(), 1);
            var playBuf = manager.GetBuffer<ClipState>(entity);
            Playback.Play(ref playBuf, clip1, PlayOptions.Default.WithLayer(1).WithWrap(SA.Wrap.Loop).WithSpeed(1.5f));
            var initIdx = Playback.Find(playBuf, 1, clip1);
            var initState = playBuf[initIdx];
            initState.Weight = 0.9f;
            if (!fadingOut)
            {
                initState.Fade = 0f;
                initState.FadeRate = 1f;
            }
            playBuf[initIdx] = initState;
            if (fadingOut)
                Playback.Stop(ref playBuf, 1, 1f);
            var assets = manager.GetBuffer<ClipAsset>(entity).AsNativeArray().AsReadOnlySpan();
            Playback.Step(ref playBuf, assets, 0.25f);

            var s0 = manager.GetComponentData<TimelineScrubState>(entity);
            ScrubClipKind.Apply(ScrubClipTrack.SampleOf(new ScrubClip
            {
                Clip = Ref(102),
                Layer = 1,
                Weight = 0.4f,
                StartPhase = 0f,
                EndPhase = 1f,
                FreezeInEditAndScrub = true
            }, 1f), ref s0);
            manager.SetComponentData(entity, s0);

            Tick();

            var st = manager.GetBuffer<ClipState>(entity)[0];
            Assert.That(st.Wrap, Is.EqualTo(SA.Wrap.Clamp));
            Assert.That(st.Phase, Is.EqualTo(1f).Within(1e-4f));
            Assert.That(st.Speed, Is.EqualTo(0f));
            Assert.That(st.Weight, Is.EqualTo(0.4f).Within(1e-4f));

            var s1 = manager.GetComponentData<TimelineScrubState>(entity);
            ScrubClipKind.Apply(ScrubClipTrack.SampleOf(new ScrubClip
            {
                Clip = Ref(102),
                Layer = 1,
                Weight = 0.6f,
                StartPhase = 0f,
                EndPhase = 1f,
                FreezeInEditAndScrub = false
            }, 0.5f), ref s1);
            manager.SetComponentData(entity, s1);

            Tick();

            st = manager.GetBuffer<ClipState>(entity)[0];
            Assert.That(st.Phase, Is.EqualTo(0.5f).Within(1e-4f));
            Assert.That(st.Speed, Is.EqualTo(1.5f).Within(1e-4f));

            Tick();

            st = manager.GetBuffer<ClipState>(entity)[0];
            Assert.That(st.Wrap, Is.EqualTo(SA.Wrap.Loop));
            Assert.That(st.Speed, Is.EqualTo(1.5f).Within(1e-4f));
            Assert.That(st.Weight, Is.EqualTo(0.9f).Within(1e-4f));
            Assert.That(st.Fade, Is.EqualTo(fadingOut ? 0.75f : 0.25f));
            Assert.That(st.FadeRate, Is.EqualTo(fadingOut ? -1f : 1f));
            playBuf = manager.GetBuffer<ClipState>(entity);
            Playback.Step(ref playBuf, manager.GetBuffer<ClipAsset>(entity).AsNativeArray().AsReadOnlySpan(), 0.75f);
            if (fadingOut)
                Assert.That(playBuf.Length, Is.Zero);
            else
                Assert.That(playBuf[0].Fade, Is.EqualTo(1f));
        }

        [Test]
        public void SyncedUpperLayerClipSetToHoldClampsAtFinalPose()
        {
            var manager = world.EntityManager;
            var rigId = new Hash128(77u, 88u, 99u, 111u);
            BlobAssetReference<RigBlob> rig = default;
            BlobAssetReference<Clip> holdClip = default;
            BlobAssetReference<BoneMask> mask = default;
            try
            {
                using (var rb = new BlobBuilder(Allocator.Temp))
                {
                    ref var r = ref rb.ConstructRoot<RigBlob>();
                    r.Id = rigId;
                    var bones = rb.Allocate(ref r.Bones, 1);
                    bones[0] = new Bone { Parent = -1, NameHash = 1u, Rest = BonePose.Identity };
                    rig = rb.CreateBlobAssetReference<RigBlob>(Allocator.Persistent);
                }

                using (var cb = new BlobBuilder(Allocator.Temp))
                {
                    ref var c = ref cb.ConstructRoot<Clip>();
                    c.Id = new Hash128(12u, 34u, 56u, 78u);
                    c.RigId = rigId;
                    c.NameHash = 200u;
                    c.Duration = 1f;
                    c.FrameCount = 2;
                    var samples = cb.Allocate(ref c.Samples, 2);
                    samples[0] = new BonePose { Position = Unity.Mathematics.float3.zero, Rotation = Unity.Mathematics.quaternion.identity, Scale = new Unity.Mathematics.float3(1f) };
                    samples[1] = new BonePose { Position = new Unity.Mathematics.float3(3f, 0f, 0f), Rotation = Unity.Mathematics.quaternion.identity, Scale = new Unity.Mathematics.float3(1f) };
                    var refPoses = cb.Allocate(ref c.Reference, 1);
                    refPoses[0] = BonePose.Identity;
                    holdClip = cb.CreateBlobAssetReference<Clip>(Allocator.Persistent);
                }

                using (var mb = new BlobBuilder(Allocator.Temp))
                {
                    ref var m = ref mb.ConstructRoot<BoneMask>();
                    m.Id = new Hash128(21u, 43u, 65u, 87u);
                    m.RigId = rigId;
                    m.NameHash = Names.Hash(new FixedString64Bytes("UpperBody"));
                    var weights = mb.Allocate(ref m.Weights, 1);
                    weights[0] = 1f;
                    mask = mb.CreateBlobAssetReference<BoneMask>(Allocator.Persistent);
                }

                var entity = manager.CreateEntity();
                var initialStates = manager.AddBuffer<ClipState>(entity);
                initialStates.Add(new ClipState { Clip = default, Layer = 1, Wrap = SA.Wrap.Loop, Phase = 0.42f, Weight = 1f, Fade = 1f, Synced = true });
                var clips = manager.AddBuffer<ClipAsset>(entity);
                clips.Add(new ClipAsset { Value = holdClip });
                var masks = manager.AddBuffer<MaskAsset>(entity);
                masks.Add(new MaskAsset { Value = mask });
                var sources = manager.AddBuffer<ClipSource>(entity);
                sources.Add(Source(101));

                var layered = new TimelineLayeredClip();
                LayeredPlayKind.Apply(LayeredClipTrack.PlayRequestOf(new LayeredClip
                {
                    Clip = Ref(101),
                    Layer = 1,
                    MaskMode = LayerMaskMode.UpperBody,
                    Weight = 1f,
                    BlendSeconds = 0.2f,
                    End = ClipEnd.Hold,
                    Synced = true
                }, true), ref layered);
                manager.AddComponentData(entity, layered);

                Tick();

                var states = manager.GetBuffer<ClipState>(entity);
                var clipId = Names.ClipAt(manager.GetBuffer<ClipAsset>(entity).AsNativeArray().AsReadOnlySpan(), 0);
                var idx = Playback.Find(states, 1, clipId);
                Assert.That(idx, Is.GreaterThanOrEqualTo(0));
                Assert.That(states[idx].Synced, Is.True);
                Assert.That(states[idx].Wrap, Is.EqualTo(SA.Wrap.Clamp));

                var clipSpan = manager.GetBuffer<ClipAsset>(entity).AsNativeArray().AsReadOnlySpan();
                var maskSpan = manager.GetBuffer<MaskAsset>(entity).AsNativeArray().AsReadOnlySpan();
                Playback.Step(ref states, clipSpan, 2.5f);

                idx = Playback.Find(states, 1, clipId);
                Assert.That(idx, Is.GreaterThanOrEqualTo(0));
                Assert.That(states[idx].Phase, Is.EqualTo(1f).Within(1e-4f));
                var sampled = Evaluation.Bone(ref rig.Value, clipSpan, maskSpan, states.AsNativeArray().AsReadOnlySpan(), 0);
                Assert.That(sampled.Position.x, Is.EqualTo(3f).Within(1e-4f));
            }
            finally
            {
                if (rig.IsCreated) rig.Dispose();
                if (holdClip.IsCreated) holdClip.Dispose();
                if (mask.IsCreated) mask.Dispose();
            }
        }

        [Test]
        public void BakedTimelineReactionAndLookAtClearOnIdleAndKeepOverlappingClips()
        {
            var manager = world.EntityManager;
            var library = new TlLibrary(LibrarySettings.Default);
            var blobs = new List<BlobAssetReference<TlTimelineBlob>>();
            try
            {
                var catalog = LibraryBake.Kinds(new[] { typeof(TimelineReactionKind).Assembly });
                var manifest = LibraryBake.Manifest(Array.Empty<string>(), Array.Empty<string>(), 60);
                var tl = new TypedTimeline { Name = "reaction_idle", Duration = 14, Loops = false };

                var reactTrackA = new TypedTrack { Type = typeof(TlNoSettings<TimelineReactionClip>) };
                reactTrackA.Clips.Add(new TypedClip
                {
                    Type = typeof(TimelineReactionClip),
                    Start = 0,
                    End = 6,
                    Data = SerializeStruct(new TimelineReactionClip { PhysicsWeight = 0.7f, HitImpulseWeight = 0.6f, TriggerRagdoll = false })
                });

                var reactTrackB = new TypedTrack { Type = typeof(TlNoSettings<TimelineReactionClip>) };
                reactTrackB.Clips.Add(new TypedClip
                {
                    Type = typeof(TimelineReactionClip),
                    Start = 3,
                    End = 10,
                    Data = SerializeStruct(new TimelineReactionClip { PhysicsWeight = 0f, HitImpulseWeight = 0.4f, TriggerRagdoll = false })
                });

                var lookTrack = new TypedTrack { Type = typeof(TlNoSettings<TimelineLookAtClip>) };
                lookTrack.Clips.Add(new TypedClip
                {
                    Type = typeof(TimelineLookAtClip),
                    Start = 0,
                    End = 6,
                    Data = SerializeStruct(new TimelineLookAtClip { TargetLocalOffset = new Unity.Mathematics.float3(0f, 1.5f, 3f), Weight = 0.8f, MaxRadians = 1.1f })
                });

                tl.Tracks.Add(reactTrackA);
                tl.Tracks.Add(reactTrackB);
                tl.Tracks.Add(lookTrack);

                var tlb = LibraryBake.BakeTyped(tl, manifest);
                var blob = TlTimelineBlobs.Create(new Hash128(2, 0, 0, 1), 60, tl.Name, tlb,
                    LibraryBake.KindPayload(tl.Name, tlb, catalog), null, null, null);
                blobs.Add(blob);
                var errors = new List<string>();
                Assert.That(library.Add(blobs, errors), Is.True, string.Join("\n", errors));

                var published = library.Publish(manager);
                var reach = world.CreateSystem<TlKindReachSystem>();
                var tlTick = world.CreateSystem<TimelineKindTickSystem>();
                var apply = world.CreateSystem<TlKindSystem<TlAuto_SA_Tl_Jobs>>();

                var types = new List<ComponentType>
                {
                    typeof(global::Tl.Unity.Playback),
                    typeof(TimelineRequest),
                    typeof(TimelinePlaying),
                    typeof(TimelineReactionState),
                    typeof(TimelineLookAtState)
                };
                foreach (var t in TimelineReactionKindKind.Types)
                    if (!types.Contains(t))
                        types.Add(t);
                foreach (var t in TimelineLookAtKindKind.Types)
                    if (!types.Contains(t))
                        types.Add(t);

                var entity = manager.CreateEntity(types.ToArray());
                manager.SetComponentEnabled<TimelinePlaying>(entity, false);
                TimelineReactionKindKind.Init(manager, entity);
                TimelineLookAtKindKind.Init(manager, entity);

                manager.GetBuffer<TimelineRequest>(entity).Add(TimelineRequest.Start(0, 1, 0));

                void StepAll()
                {
                    manager.SetComponentData(published, new TimelineStep { Forward = true });
                    reach.Update(world.Unmanaged);
                    tlTick.Update(world.Unmanaged);
                    apply.Update(world.Unmanaged);
                    manager.CompleteAllTrackedJobs();
                }

                for (var tick = 0; tick <= 2; tick++)
                    StepAll();
                var rs = manager.GetComponentData<TimelineReactionState>(entity);
                var ls = manager.GetComponentData<TimelineLookAtState>(entity);
                Assert.That(rs.Active, Is.True);
                Assert.That(rs.PhysicsWeight, Is.EqualTo(0.7f).Within(1e-4f));
                Assert.That(rs.HitImpulseWeight, Is.EqualTo(0.6f).Within(1e-4f));
                Assert.That(ls.Active, Is.True);
                Assert.That(ls.Weight, Is.EqualTo(0.8f).Within(1e-4f));

                for (var tick = 3; tick <= 7; tick++)
                    StepAll();
                rs = manager.GetComponentData<TimelineReactionState>(entity);
                ls = manager.GetComponentData<TimelineLookAtState>(entity);
                Assert.That(ls.Active, Is.False);
                Assert.That(ls.Weight, Is.EqualTo(0f));
                Assert.That(rs.Active, Is.True);
                Assert.That(rs.PhysicsWeight, Is.EqualTo(0f));
                Assert.That(rs.HitImpulseWeight, Is.EqualTo(0.4f).Within(1e-4f));

                for (var tick = 8; tick <= 11; tick++)
                    StepAll();
                rs = manager.GetComponentData<TimelineReactionState>(entity);
                Assert.That(rs.Active, Is.False);
                Assert.That(rs.PhysicsWeight, Is.EqualTo(0f));
                Assert.That(rs.HitImpulseWeight, Is.EqualTo(0f));
                Assert.That(rs.TriggerRagdoll, Is.False);
                var idleReactVer = rs.Version;
                var idleLookVer = ls.Version;

                StepAll();
                Assert.That(manager.GetComponentData<TimelineReactionState>(entity).Version, Is.EqualTo(idleReactVer));
                Assert.That(manager.GetComponentData<TimelineLookAtState>(entity).Version, Is.EqualTo(idleLookVer));
            }
            finally
            {
                world.EntityManager.CompleteAllTrackedJobs();
                foreach (var b in blobs)
                    if (b.IsCreated)
                        b.Dispose();
                library.Dispose();
            }
        }
    }
}
