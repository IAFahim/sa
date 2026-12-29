using System;
using SA.Animation;
using SA.Motion.Numerics;
using Tl.Unity;
using UnityEngine;

namespace SA.Tl
{
    [DisallowMultipleComponent, RequireComponent(typeof(Animator)), AddComponentMenu("Tl/SA/Motion Control")]
    public sealed class AnimatorMotionControl : TlBinding<TimelineMotionControlClip>, ITlTickEnd
    {
        [Serializable]
        public struct Candidate
        {
            [Tooltip("Full path on the controller's base layer, for example Base Layer.Run.")]
            public string statePath;
            [Tooltip("Motion matching tag bits for this state.")]
            public uint tags;
            [Tooltip("Local sideways and forward speed of this motion in metres per second.")]
            public Vector2 velocity;
        }

        [SerializeField] Candidate[] candidates = Array.Empty<Candidate>();
        [SerializeField, Tooltip("Local sideways and forward speed to match in metres per second.")]
        Vector2 desiredVelocity;
        [SerializeField, Tooltip("Name of the full body override layer above the base layer.")]
        string actionLayer = "Action";

        TlDirector owner;
        Animator actor;
        RuntimeAnimatorController controller;
        MotionFeatureDescriptor[] database = Array.Empty<MotionFeatureDescriptor>();
        int[] hashes = Array.Empty<int>();
        TimelineMotionControlState state;
        MotionControlSample total;
        bool contributed;
        AnimatorStateInfo original;
        int layer;
        int selected;
        int pendingFrame;
        AnimatorStateInfo pendingSource;
        int revision;
        float baseline;
        float written;
        bool yieldedMotion;
        bool yieldedLayer;
        bool reported;

        public Vector2 DesiredVelocity
        {
            get => desiredVelocity;
            set => desiredVelocity = value;
        }

        public override ITlTickEnd TickEnd => this;

        public bool TryBeginTicks(TlDirector director, uint rate)
        {
            if (owner != null && owner != director)
                return false;
            ResetState();
            actor = GetComponent<Animator>();
            owner = director;
            return true;
        }

        protected override void Apply(in TimelineMotionControlClip value, int tick, int within, int length)
        {
            var sample = TimelineMotionControlTrack.SampleOf(value, length > 0 ? within / (float)length : 0);
            TimelineMotionControlKind.Combine(ref total, sample);
            contributed = true;
        }

        public void EndTick(TlDirector director, int tick, uint rate)
        {
            if (director != owner)
                return;
            var sample = total;
            total = default;
            if (!Application.IsPlaying(gameObject) || !contributed)
            {
                ResetState();
                return;
            }
            contributed = false;
            if (!Ready())
            {
                ResetState();
                return;
            }
            if (controller != actor.runtimeAnimatorController)
            {
                ResetState();
                if (!Acquire())
                    return;
            }
            TimelineMotionControlKind.Apply(sample, ref state);
            var current = actor.GetCurrentAnimatorStateInfo(0);
            if (actor.IsInTransition(0) || !OwnsMotion(current))
                yieldedMotion = true;
            if (!yieldedMotion && !state.PauseMotionMatching)
            {
                var query = new MotionFeatureDescriptor { PlanarVelocity = new Float2(desiredVelocity.x, desiredVelocity.y) };
                var choice = MotionMatch.Search(query, database, MotionFeatureWeights.Default, state.RequiredTags, state.ForbiddenTags);
                if (choice.Found != 0 && hashes[choice.ClipIndex] != selected)
                {
                    selected = hashes[choice.ClipIndex];
                    pendingFrame = Time.frameCount;
                    pendingSource = current;
                    actor.Play(selected, 0, choice.NormalizedPhase);
                }
            }
            if (yieldedLayer)
                return;
            if (actor.GetLayerWeight(layer) != written)
            {
                yieldedLayer = true;
                return;
            }
            Span<LayerRequest> request = stackalloc LayerRequest[1];
            request[0] = new LayerRequest { Active = 1, Slot = AnimationLayerSlot.Action, Weight = baseline };
            var weight = LayerArbitration.ResolveWeights(request, false, 0f, state.FullBodyActionWeight).Slot1;
            if (weight != written)
            {
                actor.SetLayerWeight(layer, weight);
                written = actor.GetLayerWeight(layer);
            }
        }

        bool Ready() => actor != null && actor.isActiveAndEnabled && actor.runtimeAnimatorController != null && actor.isInitialized;

        bool Acquire()
        {
            layer = string.IsNullOrEmpty(actionLayer) ? -1 : actor.GetLayerIndex(actionLayer);
            if (layer <= 0 || candidates == null || candidates.Length == 0)
                return Report("assign a full body override layer above the base layer and add matching states in Candidates.");
            if (database.Length != candidates.Length)
            {
                database = new MotionFeatureDescriptor[candidates.Length];
                hashes = new int[candidates.Length];
            }
            for (var i = 0; i < candidates.Length; i++)
            {
                var input = candidates[i];
                var hash = string.IsNullOrEmpty(input.statePath) ? 0 : Animator.StringToHash(input.statePath);
                if (hash == 0 || !actor.HasState(0, hash))
                    return Report("set each Candidate State Path to an existing base layer state including its layer name.");
                hashes[i] = hash;
                database[i] = new MotionFeatureDescriptor
                {
                    ClipIndex = i, Tags = input.tags, PlanarVelocity = new Float2(input.velocity.x, input.velocity.y)
                };
            }
            original = actor.GetCurrentAnimatorStateInfo(0);
            baseline = written = actor.GetLayerWeight(layer);
            controller = actor.runtimeAnimatorController;
            return true;
        }

        bool Report(string action)
        {
            if (!reported)
                Debug.LogWarning($"{name}: {action}", this);
            reported = true;
            return false;
        }

        bool OwnsMotion(AnimatorStateInfo current) =>
            selected == 0 || current.fullPathHash == selected ||
            (pendingFrame == Time.frameCount && current.fullPathHash == pendingSource.fullPathHash &&
                current.normalizedTime == pendingSource.normalizedTime);

        public override void ResetState()
        {
            int release = ++revision;
            var releasedActor = actor;
            var releasedController = controller;
            var originalState = original;
            int selectedState = selected;
            bool available = releasedController != null && Ready() && actor.runtimeAnimatorController == releasedController;
            bool restoreMotion = available && selectedState != 0 && !yieldedMotion &&
                !actor.applyRootMotion && !actor.hasRootMotion && !actor.IsInTransition(0) &&
                originalState.fullPathHash != 0 && actor.HasState(0, originalState.fullPathHash);
            var before = restoreMotion ? actor.GetCurrentAnimatorStateInfo(0) : default;
            restoreMotion = restoreMotion && OwnsMotion(before);
            bool restoreLayer = available && !yieldedLayer && layer < actor.layerCount && actor.GetLayerWeight(layer) == written;
            controller = null;
            selected = 0;
            yieldedMotion = false;
            yieldedLayer = false;
            total = default;
            TimelineMotionControlKind.Idle(ref state);
            contributed = false;

            if (restoreLayer)
                releasedActor.SetLayerWeight(layer, baseline);
            if (!restoreMotion)
                return;
            releasedActor.Update(0f);
            if (revision != release || actor != releasedActor || !Ready() ||
                actor.runtimeAnimatorController != releasedController || actor.IsInTransition(0))
                return;
            var after = actor.GetCurrentAnimatorStateInfo(0);
            if (after.fullPathHash == selectedState &&
                (before.fullPathHash != selectedState || after.normalizedTime == before.normalizedTime))
                actor.Play(originalState.fullPathHash, 0, originalState.normalizedTime);
        }

        public void ResetTicks(TlDirector director)
        {
            if (owner == director)
                ResetState();
        }

        public void ReleaseTicks(TlDirector director)
        {
            if (owner != director)
                return;
            owner = null;
            reported = false;
            ResetState();
        }

        void OnDisable() => ResetState();
    }
}
