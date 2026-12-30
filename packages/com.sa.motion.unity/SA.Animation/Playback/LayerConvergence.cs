using System;
using System.Runtime.InteropServices;
using SA.Motion.Numerics;

namespace SA.Animation
{
    public interface IPlaybackState<T> where T : unmanaged
    {
        ClipState Read(in T entry);
        bool Mirrored(in T entry);
        void Write(ref T entry, in ClipState state, bool mirrored);
    }

    readonly struct ClipStateAccess : IPlaybackState<ClipState>
    {
        public ClipState Read(in ClipState entry) => entry;
        public bool Mirrored(in ClipState entry) => entry.MirrorFlag != 0;
        public void Write(ref ClipState entry, in ClipState state, bool mirrored)
        {
            entry = state;
            entry.MirrorFlag = mirrored ? 1u : 0u;
        }
    }

    [StructLayout(LayoutKind.Sequential)]
    public readonly struct LayerConvergence
    {
        readonly PlayOptions options;
        readonly float groupPhase;
        readonly float fadeRate;
        readonly bool timed;
        readonly bool synced;
        readonly bool mirrored;
        readonly bool grows;

        public LayerConvergence(in PlayOptions options, float groupPhase, float seconds, bool synced, bool mirrored, bool grows)
        {
            this.options = options;
            this.groupPhase = groupPhase;
            this.synced = synced;
            this.mirrored = mirrored;
            this.grows = grows;
            timed = seconds > 0f && Scalar.IsFinite(seconds);
            var rate = timed ? 1f / seconds : 0f;
            fadeRate = grows ? rate : Scalar.Min(rate, float.MaxValue);
        }

        public static float GroupPhase<T, TAccess>(ReadOnlySpan<T> states, byte layer)
            where T : unmanaged where TAccess : unmanaged, IPlaybackState<T>
        {
            var access = default(TAccess);
            var phase = 0f;
            for (var i = 0; i < states.Length; i++)
            {
                var state = access.Read(states[i]);
                if (state.Layer == layer && state.Synced != 0)
                    phase = state.Phase;
            }
            return phase;
        }

        public bool Select<T, TAccess>(Span<T> states, Span<bool> keep, ClipIndex clip, float weight, bool canAppend, out T appended)
            where T : unmanaged where TAccess : unmanaged, IPlaybackState<T>
        {
            appended = default;
            if (clip.IsNone || keep.Length < states.Length)
                return false;
            var access = default(TAccess);
            var pick = Pick<T, TAccess>(states, keep, clip);
            if (!grows)
                weight = Playback.NonNegative(weight);
            if (pick >= 0 && keep[pick])
            {
                var state = access.Read(states[pick]);
                var sum = state.Weight + weight;
                state.Weight = grows ? sum : Scalar.Min(sum, float.MaxValue);
                access.Write(ref states[pick], state, mirrored);
                return false;
            }

            var selected = pick >= 0 ? access.Read(states[pick]) : Fresh(clip);
            selected.Weight = weight;
            selected.Speed = Scalar.Finite(options.Speed);
            selected.Wrap = synced ? Wrap.Loop : options.Wrap;
            selected.FadeRate = fadeRate;
            selected.Fade = timed ? selected.Fade : 1f;
            if (pick < 0)
            {
                if (canAppend && keep.Length > states.Length)
                {
                    access.Write(ref appended, selected, mirrored);
                    keep[states.Length] = true;
                    return true;
                }
                if (grows)
                    return false;
                pick = Weakest<T, TAccess>(states, keep);
                if (pick < 0)
                    return false;
            }
            access.Write(ref states[pick], selected, mirrored);
            keep[pick] = true;
            return false;
        }

        public int Finish<T, TAccess>(Span<T> states, ReadOnlySpan<bool> keep)
            where T : unmanaged where TAccess : unmanaged, IPlaybackState<T>
        {
            if (keep.Length < states.Length)
                return states.Length;
            var access = default(TAccess);
            var kept = 0;
            for (var i = 0; i < states.Length; i++)
            {
                var entry = states[i];
                var state = access.Read(entry);
                if (state.Layer == options.Layer && !keep[i])
                {
                    if (!timed)
                        continue;
                    state.FadeRate = -fadeRate;
                    access.Write(ref entry, state, access.Mirrored(entry));
                }
                states[kept++] = entry;
            }
            return kept;
        }

        int Pick<T, TAccess>(ReadOnlySpan<T> states, ReadOnlySpan<bool> keep, ClipIndex clip)
            where T : unmanaged where TAccess : unmanaged, IPlaybackState<T>
        {
            var access = default(TAccess);
            var ending = -1;
            for (var i = 0; i < states.Length; i++)
            {
                ref readonly var entry = ref states[i];
                var state = access.Read(entry);
                var match = state.Layer == options.Layer && state.Clip.Is(clip) && state.Mode == options.Mode &&
                    state.Mask.Is(options.Mask) && (state.Synced != 0) == synced && access.Mirrored(entry) == mirrored;
                if (!match || (options.Restart && !keep[i]))
                    continue;
                if (keep[i] || state.FadeRate >= 0f)
                    return i;
                ending = ending < 0 ? i : ending;
            }
            return ending;
        }

        static int Weakest<T, TAccess>(ReadOnlySpan<T> states, ReadOnlySpan<bool> keep)
            where T : unmanaged where TAccess : unmanaged, IPlaybackState<T>
        {
            var access = default(TAccess);
            var weakest = -1;
            var lowest = 0f;
            for (var i = 0; i < states.Length; i++)
            {
                if (keep[i])
                    continue;
                var state = access.Read(states[i]);
                var strength = Scalar.Finite(state.Weight * state.Fade);
                if (weakest < 0 || strength < lowest)
                {
                    weakest = i;
                    lowest = strength;
                }
            }
            return weakest;
        }

        ClipState Fresh(ClipIndex clip) =>
            new ClipState { Clip = clip, Layer = options.Layer, Mode = options.Mode, Mask = options.Mask, Synced = synced ? (byte)1 : (byte)0,
                Phase = synced ? groupPhase : options.Wrap == Wrap.Clamp && options.Speed < 0f ? 1f : 0f };
    }
}
