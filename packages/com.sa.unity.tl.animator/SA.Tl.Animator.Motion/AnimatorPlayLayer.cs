using System;
using SA.Animation;
using Tl.Unity;
using UnityEngine;
using UnityEngine.Animations;
using UnityEngine.Playables;
#if SA_TL_ECS
using LayerBlend = SA.ClipMode;
#else
using LayerBlend = SA.Animation.ClipMode;
#endif
#if UNITY_EDITOR
using UnityEditor.SceneManagement;
using UnityEngine.SceneManagement;
#endif

namespace SA.Tl
{
    [ExecuteAlways, DisallowMultipleComponent, RequireComponent(typeof(Animator)), AddComponentMenu("Tl/SA/Play Layer")]
    public sealed class AnimatorPlayLayer : AnimatorClipBinding<LayeredClip>, ITlTickEnd
    {
        [Serializable]
        public struct MirrorPair
        {
            public AnimationClip source;
            public AnimationClip mirrored;
        }

        [SerializeField] AvatarMask upperBody;
        [SerializeField] AvatarMask armsOnly;
        [SerializeField] AvatarMask headFace;
        [SerializeField] AvatarMask spineAndUp;
        [SerializeField, Tooltip("Assign prepared left-to-right animation variants before enabling Mirror on a clip.")]
        MirrorPair[] mirrors = Array.Empty<MirrorPair>();

        struct Voice
        {
            public AnimationClipPlayable playable;
            public float duration;
            public double initialTime;
            public int start;
            public float speed;
            public float weight;
            public bool loop;

            public double TimeAt(int tick, uint rate)
            {
                var seconds = initialTime + (tick - start) * (double)speed / rate;
                if (!loop || duration <= 0)
                    return Math.Clamp(seconds, 0, duration);
                var wrapped = seconds % duration;
                return wrapped >= 0 ? wrapped : wrapped + duration;
            }
        }

        struct Slot
        {
            public AnimationMixerPlayable input;
            public Voice current;
            public Voice previous;
            public LayerMaskMode mask;
            public LayerBlend mode;
            public int stopTick;
            public int fadeTick;
            public float fadeSeconds;
            public float currentWeight;
            public float previousWeight;
            public bool stopping;
        }

        readonly Slot[] slots = new Slot[LayerArbitration.LayerCount];
        TlDirector owner;
        Animator actor;
        IAnimatorPoseModifier modifier;
        PlayableGraph mixGraph;
        AnimationLayerMixerPlayable mixer;
        AnimationPlayableOutput mixOutput;
        AvatarMask wholeBody;
        TimelineLayeredClip state;
        bool warned;

        public override ITlTickEnd TickEnd => this;

        public bool TryBeginTicks(TlDirector director, uint rate)
        {
            if (owner != null && owner != director)
                return false;
            ResetState();
            owner = director;
            actor = GetComponent<Animator>();
            return true;
        }

        protected override void Apply(in LayeredClip value, int tick, int within, int length)
        {
            if (within != 0 || actor == null || !actor.isActiveAndEnabled)
                return;
            var request = LayeredClipTrack.PlayRequestOf(value, true);
            if (!request.Valid)
                return;
            if (request.Layer >= slots.Length || !float.IsFinite(request.Weight) || !float.IsFinite(request.Speed) ||
                !float.IsFinite(request.BlendSeconds))
            {
                Report("set a layer from 0 to 7 and finite playback settings.");
                return;
            }
            if (TryGetComponent<AnimatorPlayClip>(out var play) && play.enabled ||
                TryGetComponent<AnimatorScrubClip>(out var scrub) && scrub.enabled)
            {
                Report("use Play Layer on this Animator with Play Clip and Scrub Clip disabled.");
                return;
            }
            var asset = Resolve(request.Clip);
            if (asset == null)
                return;
            if (request.Mirror)
            {
                var prepared = Mirrored(asset);
                if (prepared == null || prepared.legacy)
                {
                    Report("assign a non-legacy mirrored variant in Mirrors for " + asset.name + ".");
                    return;
                }
                asset = prepared;
            }
            var mask = Mask(request.MaskMode);
            if (request.MaskMode != LayerMaskMode.FullBody && mask == null)
            {
                Report("assign the required AvatarMask for " + request.MaskMode + ".");
                return;
            }
            if (!mixGraph.IsValid())
                BeginGraph();
            ref var slot = ref slots[request.Layer];
            var mode = request.BlendMode;
            var fade = Math.Max(0f, request.BlendSeconds);
            if (fade > 0 && slot.current.playable.IsValid() &&
                (slot.mask != request.MaskMode || slot.mode != mode || slot.previous.playable.IsValid()))
            {
                Report("use a cut or the same mask and blend mode for each fade, and let the current fade finish before starting another.");
                return;
            }

            LayeredPlayKind.Apply(request, ref state);
            var resolved = state.Get(request.Layer);
            var previous = slot.current;
            var assetDuration = asset.length;
            var startAt = resolved.Speed < 0 ? assetDuration : 0d;
            if (resolved.Synced && resolved.Loop && previous.loop && previous.duration > 0)
                startAt = previous.TimeAt(tick, TickRate) / previous.duration * assetDuration;

            Drop(ref slot, 1, ref slot.previous);
            slot.input.DisconnectInput(0);
            if (previous.playable.IsValid())
            {
                if (fade > 0f)
                {
                    slot.previous = previous;
                    slot.previous.weight = slot.currentWeight;
                    mixGraph.Connect(previous.playable, 0, slot.input, 1);
                }
                else
                    mixGraph.DestroyPlayable(previous.playable);
            }

            var node = AnimationClipPlayable.Create(mixGraph, asset);
            node.SetSpeed(0d);
            node.SetApplyFootIK(false);
            mixGraph.Connect(node, 0, slot.input, 0);
            slot.current = new Voice
            {
                playable = node,
                duration = assetDuration,
                start = tick,
                initialTime = startAt,
                speed = resolved.Speed,
                weight = resolved.Weight,
                loop = resolved.Loop
            };
            slot.stopTick = value.StopOnExit ? tick + length : int.MaxValue;
            slot.fadeTick = tick;
            slot.fadeSeconds = fade;
            slot.stopping = false;
            if (mask == null && slot.mask != LayerMaskMode.FullBody)
                mask = FullBodyMask();
            if (mask != null)
                mixer.SetLayerMaskFromAvatarMask(request.Layer, mask);
            mixer.SetLayerAdditive(request.Layer, mode == LayerBlend.Additive);
            slot.mask = request.MaskMode;
            slot.mode = mode;
        }

        void BeginGraph()
        {
            modifier = actor.GetComponent<IAnimatorPoseModifier>();
            modifier?.RestorePose();
            CaptureOwnedPose(actor);
            mixGraph = PlayableGraph.Create(name);
            var live = Application.IsPlaying(gameObject);
            mixGraph.SetTimeUpdateMode(live && actor.runtimeAnimatorController != null ? DirectorUpdateMode.GameTime : DirectorUpdateMode.Manual);
            mixer = AnimationLayerMixerPlayable.Create(mixGraph, slots.Length, false);
            for (var i = 0; i < slots.Length; i++)
            {
                slots[i].input = AnimationMixerPlayable.Create(mixGraph, 2);
                mixGraph.Connect(slots[i].input, 0, mixer, i);
                mixer.SetInputWeight(i, 0f);
            }
            mixOutput = AnimationPlayableOutput.Create(mixGraph, name, actor);
            mixOutput.SetSourcePlayable(mixer);
            if (live)
                mixOutput.SetSortingOrder(1);
            mixGraph.Play();
        }

        public void EndTick(TlDirector director, int tick, uint rate)
        {
            if (owner != director || !mixGraph.IsValid())
                return;
            if (actor == null || !actor.isActiveAndEnabled)
            {
                ResetState();
                return;
            }
            var any = false;
            for (var i = 0; i < slots.Length; i++)
            {
                ref var slot = ref slots[i];
                if (!slot.current.playable.IsValid())
                    continue;
                if (!slot.stopping && tick >= slot.stopTick)
                {
                    slot.stopping = true;
                    slot.fadeTick = tick;
                    slot.current.weight = slot.currentWeight;
                    slot.previous.weight = slot.previousWeight;
                }
                var fraction = slot.fadeSeconds > 0 ? Mathf.Clamp01((tick - slot.fadeTick) / (rate * slot.fadeSeconds)) : 1f;
                if (slot.stopping && fraction >= 1f)
                {
                    Drop(ref slot, 0, ref slot.current);
                    Drop(ref slot, 1, ref slot.previous);
                    mixer.SetInputWeight(i, 0);
                    continue;
                }

                slot.current.playable.SetTime(slot.current.TimeAt(tick, rate));
                var nextWeight = slot.current.weight * (slot.stopping ? 1 - fraction : fraction);
                var oldWeight = slot.previous.playable.IsValid() ? slot.previous.weight * (1 - fraction) : 0f;
                var weight = nextWeight + oldWeight;
                if (oldWeight > 0)
                    slot.previous.playable.SetTime(slot.previous.TimeAt(tick, rate));
                else
                    Drop(ref slot, 1, ref slot.previous);
                slot.input.SetInputWeight(0, weight > 0 ? nextWeight / weight : 0);
                slot.input.SetInputWeight(1, weight > 0 ? oldWeight / weight : 0);
                mixer.SetInputWeight(i, weight);
                slot.currentWeight = nextWeight;
                slot.previousWeight = oldWeight;
                any = true;
            }
            if (!any)
            {
                ResetState();
                return;
            }
            modifier?.RestorePose();
            mixGraph.Evaluate(0f);
            modifier?.ApplyPose();
        }

        void Drop(ref Slot slot, int input, ref Voice voice)
        {
            if (!voice.playable.IsValid())
                return;
            slot.input.DisconnectInput(input);
            mixGraph.DestroyPlayable(voice.playable);
            voice = default;
        }

        AnimationClip Mirrored(AnimationClip source)
        {
            foreach (var pair in mirrors)
                if (pair.source == source)
                    return pair.mirrored;
            return null;
        }

        AvatarMask Mask(LayerMaskMode mode) => mode switch
        {
            LayerMaskMode.UpperBody => upperBody,
            LayerMaskMode.ArmsOnly => armsOnly,
            LayerMaskMode.HeadFace => headFace,
            LayerMaskMode.SpineAndUp => spineAndUp,
            _ => null
        };

        AvatarMask FullBodyMask()
        {
            if (wholeBody != null)
                return wholeBody;
            wholeBody = new AvatarMask();
            wholeBody.AddTransformPath(transform, true);
            for (var i = 0; i < (int)AvatarMaskBodyPart.LastBodyPart; i++)
                wholeBody.SetHumanoidBodyPartActive((AvatarMaskBodyPart)i, true);
            return wholeBody;
        }

        void Report(string fix)
        {
            if (!warned)
                Debug.LogWarning($"{name}: {fix}", this);
            warned = true;
        }

        protected override void ReleaseOtherBinding() { }

        public override void ResetState()
        {
            modifier?.RestorePose();
            modifier = null;
            if (mixGraph.IsValid())
            {
                mixOutput.SetTarget(null);
                mixGraph.Destroy();
            }
            if (wholeBody != null)
            {
                if (Application.IsPlaying(gameObject))
                    Destroy(wholeBody);
                else
                    DestroyImmediate(wholeBody);
            }
            wholeBody = null;
            Array.Clear(slots, 0, slots.Length);
            state = default;
            base.ResetState();
        }

        public void ResetTicks(TlDirector director)
        {
            if (director == owner)
                ResetState();
        }

        public void ReleaseTicks(TlDirector director)
        {
            if (director != owner)
                return;
            owner = null;
            warned = false;
            ResetState();
        }

#if UNITY_EDITOR
        void OnEnable() => EditorSceneManager.sceneSaving += BeforeSave;

        void BeforeSave(Scene scene, string path)
        {
            if (gameObject.scene == scene)
                ResetState();
        }

        new void OnDisable()
        {
            EditorSceneManager.sceneSaving -= BeforeSave;
            base.OnDisable();
        }
#endif
    }
}
