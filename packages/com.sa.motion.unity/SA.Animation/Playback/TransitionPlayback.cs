using System;
using SA.Motion.Inertialization;
using SA.Motion.Numerics;

namespace SA.Animation
{
    public static class TransitionPlayback
    {
        public static RequestDecision PlaySynced(Span<ClipState> states, ref int count, ref TransitionIntent intent, uint key, ClipIndex clip, float seconds, in PlayOptions options)
        {
            var live = Playback.Live(count, states.Length);
            var phase = Scalar.Finite(DominantLoopPhase<ClipState, ClipStateAccess>(states.Slice(0, live), options.Layer));
            var decision = Play(states, ref count, ref intent, key, clip, seconds, options);
            if (CarriesPhase(decision, options))
            {
                var index = Playback.Find(states, count, options.Layer, clip);
                if (index >= 0)
                    states[index].Phase = phase;
            }
            return decision;
        }

        public static float DominantLoopPhase<T, TAccess>(ReadOnlySpan<T> states, byte layer)
            where T : unmanaged where TAccess : unmanaged, IPlaybackState<T>
        {
            var access = default(TAccess);
            var phase = 0f;
            var weight = -1f;
            for (var i = 0; i < states.Length; i++)
            {
                var state = access.Read(states[i]);
                var strength = state.Weight * state.Fade;
                if (state.Layer == layer && state.Wrap == Wrap.Loop && strength > weight)
                {
                    phase = state.Phase;
                    weight = strength;
                }
            }
            return phase;
        }

        public static bool CarriesPhase(RequestDecision decision, in PlayOptions options) =>
            decision == RequestDecision.Start && !options.Restart && options.Wrap == Wrap.Loop;

        public static RequestDecision Play(Span<ClipState> states, ref int count, ref TransitionIntent intent, uint key, ClipIndex clip, float seconds, in PlayOptions options)
        {
            Span<ClipIndex> clips = stackalloc ClipIndex[1];
            clips[0] = clip;
            var decision = Decide(ref intent, key, clips, seconds, options, false);
            if (decision != RequestDecision.Misuse)
                Playback.Play(states, ref count, clip, Started(decision, options));
            return decision;
        }

        public static RequestDecision Blend(Span<ClipState> states, ref int count, ref TransitionIntent intent, uint key, ReadOnlySpan<ClipIndex> clips, ReadOnlySpan<float> weights, float seconds, in PlayOptions options)
        {
            if (clips.Length != weights.Length)
                return RequestDecision.Misuse;
            var decision = Decide(ref intent, key, clips, seconds, options, true);
            if (decision != RequestDecision.Misuse)
                Playback.Blend(states, ref count, clips, weights, 0f, Started(decision, options));
            return decision;
        }

        public static uint Membership(ReadOnlySpan<ClipIndex> clips, in PlayOptions options)
        {
            var hash = BeginMembership(options, includeMirror: false, mirrored: false);
            for (var i = 0; i < clips.Length; i++)
                hash = AddClip(hash, clips[i]);
            return hash;
        }

        public static uint BeginMembership(in PlayOptions options, bool includeMirror, bool mirrored)
        {
            var hash = Fold(2166136261u, options.Layer);
            hash = Fold(hash, (uint)options.Mode);
            hash = Fold(hash, options.Mask.Value);
            return includeMirror ? Fold(hash, mirrored ? 1u : 0u) : hash;
        }

        public static uint CommandMembership(uint membership, bool blend, Wrap wrap) =>
            blend ? Fold(membership, 0x100u) : wrap != Wrap.Loop ? Fold(membership, 0x100u + (uint)wrap) : membership;

        public static uint AddClip(uint membership, ClipIndex clip) => Fold(membership, clip.Value);

        static uint Fold(uint hash, uint value) => unchecked((hash ^ value) * 16777619u);

        public static bool Restarts(RequestDecision decision, bool restart) => restart || decision == RequestDecision.Start;

        static PlayOptions Started(RequestDecision decision, in PlayOptions options) =>
            options.WithRestart(Restarts(decision, options.Restart));

        static RequestDecision Decide(ref TransitionIntent intent, uint key, ReadOnlySpan<ClipIndex> clips, float seconds, in PlayOptions options, bool blend) =>
            Request(ref intent, key, CommandMembership(Membership(clips, options), blend, options.Wrap), Scalar.Max(0f, Scalar.Finite(seconds)), options.Restart);

        public static RequestDecision Request(ref TransitionIntent intent, uint key, uint membership, float nonNegativeSeconds, bool restart)
        {
            var decision = TransitionRequests.Decide(intent.Request, key, membership, restart, out var next);
            if (decision != RequestDecision.Start)
                return decision;
            intent.Request = next;
            intent.Seconds = nonNegativeSeconds >= 0f && Scalar.IsFinite(nonNegativeSeconds) ? nonNegativeSeconds : 0f;
            intent.Pending = 1;
            return decision;
        }
    }
}
