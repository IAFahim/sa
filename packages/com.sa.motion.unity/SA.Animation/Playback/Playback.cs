using System;
using System.Runtime.CompilerServices;
using SA.Motion.Numerics;

namespace SA.Animation
{
    public static class Playback
    {
        public const int MaxStates = 1024;

        public static void Play(Span<ClipState> states, ref int count, ClipIndex clip, in PlayOptions options) =>
            CrossFade(states, ref count, clip, 0f, options);

        public static void CrossFade(Span<ClipState> states, ref int count, ClipIndex clip, float seconds, in PlayOptions options)
        {
            Span<ClipIndex> clips = stackalloc ClipIndex[1];
            Span<float> weights = stackalloc float[1];
            clips[0] = clip;
            weights[0] = 1f;
            Converge(states, ref count, options.Layer, clips, weights, seconds, false, options);
        }

        public static void Blend(Span<ClipState> states, ref int count, ReadOnlySpan<ClipIndex> clips, ReadOnlySpan<float> weights, float seconds, in PlayOptions options) =>
            Converge(states, ref count, options.Layer, clips, weights, seconds, true, options);

        public static void Stop(Span<ClipState> states, ref int count, byte layer, float seconds) =>
            Converge(states, ref count, layer, default, default, seconds, false, PlayOptions.Default.WithLayer(layer));

        public static int Find(ReadOnlySpan<ClipState> states, int count, byte layer, ClipIndex clip) =>
            Find<ClipState, ClipStateAccess>(states.Slice(0, Live(count, states.Length)), layer, clip);

        public static int Find<T, TAccess>(ReadOnlySpan<T> states, byte layer, ClipIndex clip)
            where T : unmanaged where TAccess : unmanaged, IPlaybackState<T>
        {
            var access = default(TAccess);
            var ending = -1;
            for (var i = 0; i < states.Length; i++)
            {
                var state = access.Read(states[i]);
                if (state.Layer != layer || !state.Clip.Is(clip))
                    continue;
                if (state.FadeRate >= 0f)
                    return i;
                ending = ending < 0 ? i : ending;
            }
            return ending;
        }

        public static bool IsPlaying(ReadOnlySpan<ClipState> states, int count, byte layer, ClipIndex clip)
        {
            var index = Find(states, count, layer, clip);
            return index >= 0 && states[index].FadeRate >= 0f;
        }

        public static float NormalizedTime(ReadOnlySpan<ClipState> states, int count, byte layer, ClipIndex clip)
        {
            var index = Find(states, count, layer, clip);
            return index < 0 ? 0f : Phase.Shape(states[index].Phase, states[index].Wrap);
        }

        public static bool HasFinished(ReadOnlySpan<ClipState> states, int count, byte layer, ClipIndex clip)
        {
            var index = Find(states, count, layer, clip);
            if (index < 0)
                return true;
            var state = states[index];
            return state.Wrap == Wrap.Clamp && (state.Speed >= 0f ? state.Phase >= 1f : state.Phase <= 0f);
        }

        public static bool Seek(Span<ClipState> states, int count, byte layer, ClipIndex clip, float phase)
        {
            var index = Find(states, count, layer, clip);
            if (index < 0)
                return false;
            states[index].Phase = Phase.Wrapped(phase, states[index].Wrap);
            return true;
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static float Rate(ReadOnlySpan<float> durations, in ClipState state)
        {
            var index = state.Clip.Value;
            if ((uint)index >= (uint)durations.Length)
                return 0f;
            return Scalar.Finite(PhaseRate(durations[index], state.Speed));
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static float PhaseRate(float duration, float speed) => duration > 0f ? Scalar.Finite(speed) / duration : 0f;

        public static float SyncedRate(ReadOnlySpan<float> durations, ReadOnlySpan<ClipState> states, int count, byte layer)
        {
            var synced = new SynchronizedRate(cycleWeighted: true);
            var live = Live(count, states.Length);
            for (var i = 0; i < live; i++)
            {
                var state = states[i];
                if (state.Synced == 0 || state.Layer != layer)
                    continue;
                synced.Add(Rate(durations, state), NonNegative(state.Weight * state.Fade));
            }
            return synced.Value();
        }

        public static void Step(Span<ClipState> states, ref int count, ReadOnlySpan<float> durations, float deltaTime)
        {
            var live = Live(count, states.Length);
            var dt = Scalar.Finite(deltaTime);
            if (live == 1)
            {
                ref var s = ref states[0];
                var rate = s.Synced != 0 ? SyncedRate(durations, states, 1, s.Layer) : Rate(durations, s);
                s.Phase = Phase.Wrapped(s.Phase + rate * dt, s.Wrap);
                var fade = Unit(s.Fade + s.FadeRate * dt);
                if (FadedOut(fade, s.FadeRate))
                {
                    s = default;
                    count = 0;
                    return;
                }
                s.Fade = fade;
                count = 1;
                return;
            }
            if (live >= 8)
                AdvanceLarge(states.Slice(0, live), durations, dt);
            else
                for (var i = 0; i < live; i++)
                {
                    var rate = states[i].Synced != 0 ? SyncedRate(durations, states, live, states[i].Layer) : Rate(durations, states[i]);
                    states[i].Phase = Phase.Wrapped(states[i].Phase + rate * dt, states[i].Wrap);
                }
            var kept = 0;
            for (var i = 0; i < live; i++)
            {
                ref var state = ref states[i];
                var fade = Unit(state.Fade + state.FadeRate * dt);
                if (FadedOut(fade, state.FadeRate))
                    continue;
                if (kept != i) states[kept] = state;
                states[kept++].Fade = fade;
            }
            if (kept < live)
                states.Slice(kept, live - kept).Clear();
            count = kept;
        }

        static void AdvanceLarge(Span<ClipState> states, ReadOnlySpan<float> durations, float dt)
        {
            var synced = 0;
            for (var i = 0; i < states.Length; i++)
            {
                ref var state = ref states[i];
                float rate;
                if (state.Synced != 0)
                {
                    if (++synced == 3 && !Overlaps(states, durations))
                    {
                        AdvanceSynced(states, durations, dt, i);
                        return;
                    }
                    rate = SyncedRate(durations, states, states.Length, state.Layer);
                }
                else rate = Rate(durations, state);
                state.Phase = Phase.Wrapped(state.Phase + rate * dt, state.Wrap);
            }
        }

        static void AdvanceSynced(Span<ClipState> states, ReadOnlySpan<float> durations, float dt, int first)
        {
            Span<ushort> layers = stackalloc ushort[256];
            Span<SynchronizedRate> groups = stackalloc SynchronizedRate[Math.Min(states.Length, layers.Length)];
            layers.Clear();
            var used = 0;
            for (var i = 0; i < states.Length; i++)
            {
                ref readonly var state = ref states[i];
                if (state.Synced == 0) continue;
                ref var index = ref layers[state.Layer];
                if (index == 0)
                {
                    index = (ushort)++used;
                    groups[index - 1] = new SynchronizedRate(cycleWeighted: true);
                }
                groups[index - 1].Add(Rate(durations, state), NonNegative(state.Weight * state.Fade));
            }
            Span<float> rates = stackalloc float[used];
            for (var i = 0; i < used; i++) rates[i] = groups[i].Value();
            for (var i = first; i < states.Length; i++)
            {
                ref var state = ref states[i];
                var rate = state.Synced == 0 ? Rate(durations, state) : rates[layers[state.Layer] - 1];
                state.Phase = Phase.Wrapped(state.Phase + rate * dt, state.Wrap);
            }
        }

        static unsafe bool Overlaps(Span<ClipState> states, ReadOnlySpan<float> durations)
        {
            if (durations.IsEmpty) return false;
            fixed (ClipState* a = states)
            fixed (float* b = durations)
                return (byte*)a < (byte*)(b + durations.Length) && (byte*)b < (byte*)(a + states.Length);
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        internal static int Live(int count, int length)
        {
            var capacity = Capacity(length);
            return count < 0 ? 0 : count < capacity ? count : capacity;
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        static int Capacity(int length) => length < MaxStates ? length : MaxStates;

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static bool FadedOut(float fade, float rate) => rate < 0f && fade <= 0f;

        static void Converge(Span<ClipState> states, ref int count, byte layer, ReadOnlySpan<ClipIndex> clips, ReadOnlySpan<float> weights, float seconds, bool synced, in PlayOptions options)
        {
            var capacity = Capacity(states.Length);
            var live = Live(count, states.Length);
            var requested = Math.Min(clips.Length, weights.Length);
            Span<bool> keep = stackalloc bool[capacity];
            keep.Clear();
            var groupPhase = LayerConvergence.GroupPhase<ClipState, ClipStateAccess>(states.Slice(0, live), layer);
            var convergence = new LayerConvergence(options, groupPhase, seconds, synced, mirrored: false, grows: false);
            for (var i = 0; i < requested; i++)
                if (convergence.Select<ClipState, ClipStateAccess>(states.Slice(0, live), keep, clips[i], weights[i], live < capacity, out var appended))
                    states[live++] = appended;
            var kept = convergence.Finish<ClipState, ClipStateAccess>(states.Slice(0, live), keep);
            states.Slice(kept, live - kept).Clear();
            count = kept;
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        internal static float NonNegative(float value) => value > 0f && Scalar.IsFinite(value) ? value : 0f;

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        static float Unit(float value) => value > 0f ? (value < 1f ? value : 1f) : 0f;
    }
}
