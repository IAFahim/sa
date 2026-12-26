using System;
using SA.Animation;
using SA.Motion.Inertialization;
using Tl;
using Unity.Burst;
using Unity.Collections;
using Unity.Entities;
using Unity.Mathematics;

namespace SA.Tl
{
    [BurstCompile]
    [UpdateInGroup(typeof(TlSimulationGroup), OrderLast = true)]
    public partial struct TimelineClipSystem : ISystem
    {
        BufferLookup<MaskAsset> maskLookup;

        [BurstCompile]
        public void OnCreate(ref SystemState state)
        {
            maskLookup = state.GetBufferLookup<MaskAsset>(true);
        }

        [BurstCompile]
        public void OnUpdate(ref SystemState state)
        {
            maskLookup.Update(ref state);

            foreach (var (timeline, states, intents, sources, clips) in SystemAPI.Query<RefRW<TimelineClip>, DynamicBuffer<ClipState>, DynamicBuffer<TransitionIntent>, DynamicBuffer<ClipSource>, DynamicBuffer<ClipAsset>>())
            {
                if (!TakeRequest(ref timeline.ValueRW, sources, clips, out var clip))
                    continue;
                var playing = states;
                var pending = intents;
                var decision = TransitionPlayback.Play(ref playing, ref pending, timeline.ValueRO.Requests, clip, timeline.ValueRO.BlendSeconds, OptionsOf(timeline.ValueRO));
                if (decision != RequestDecision.Misuse)
                {
                    timeline.ValueRW.AppliedClipIndex = clip.Index;
                    timeline.ValueRW.AppliedRestarts++;
                }
            }
            foreach (var (timeline, states, sources, clips) in SystemAPI.Query<RefRW<TimelineClip>, DynamicBuffer<ClipState>, DynamicBuffer<ClipSource>, DynamicBuffer<ClipAsset>>().WithNone<TransitionIntent>())
            {
                if (!TakeRequest(ref timeline.ValueRW, sources, clips, out var clip))
                    continue;
                var playing = states;
                Playback.CrossFade(ref playing, clip, timeline.ValueRO.BlendSeconds, OptionsOf(timeline.ValueRO));
                timeline.ValueRW.AppliedClipIndex = clip.Index;
                timeline.ValueRW.AppliedRestarts++;
            }

            foreach (var (layered, states, intents, sources, clips, entity) in SystemAPI.Query<RefRW<TimelineLayeredClip>, DynamicBuffer<ClipState>, DynamicBuffer<TransitionIntent>, DynamicBuffer<ClipSource>, DynamicBuffer<ClipAsset>>().WithEntityAccess())
            {
                var playing = states;
                var pending = intents;
                maskLookup.TryGetBuffer(entity, out var masks);
                ProcessLayeredEntity(ref layered.ValueRW, ref playing, ref pending, true, sources, clips, masks);
            }
            foreach (var (layered, states, sources, clips, entity) in SystemAPI.Query<RefRW<TimelineLayeredClip>, DynamicBuffer<ClipState>, DynamicBuffer<ClipSource>, DynamicBuffer<ClipAsset>>().WithNone<TransitionIntent>().WithEntityAccess())
            {
                var playing = states;
                DynamicBuffer<TransitionIntent> empty = default;
                maskLookup.TryGetBuffer(entity, out var masks);
                ProcessLayeredEntity(ref layered.ValueRW, ref playing, ref empty, false, sources, clips, masks);
            }

            foreach (var (scrub, states, sources, clips) in SystemAPI.Query<RefRW<TimelineScrubState>, DynamicBuffer<ClipState>, DynamicBuffer<ClipSource>, DynamicBuffer<ClipAsset>>())
            {
                ref var s = ref scrub.ValueRW;
                var playing = states;
                if (s.Active && s.Version != s.AppliedVersion)
                {
                    s.AppliedVersion = s.Version;
                    if (s.Scrubbing && (!s.ScrubbedClip.Is(s.Clip) || s.ScrubbedLayer != s.Layer))
                        RestoreScrubbedClip(ref s, ref playing, sources, clips);

                    var clip = Find(sources, clips, s.Clip);
                    if (clip.IsNone)
                        continue;

                    var existing = Playback.Find(playing, s.Layer, clip);
                    if (!s.Scrubbing)
                    {
                        s.HadPriorState = existing >= 0;
                        if (existing >= 0)
                        {
                            s.SavedWrap = playing[existing].Wrap;
                            s.SavedSpeed = playing[existing].Speed;
                            s.SavedWeight = playing[existing].Weight;
                        }
                        else
                        {
                            s.SavedWrap = Wrap.Clamp;
                            s.SavedSpeed = 1f;
                            s.SavedWeight = math.saturate(s.Weight);
                        }
                        s.Scrubbing = true;
                        s.ScrubbedClip = s.Clip;
                        s.ScrubbedLayer = s.Layer;
                    }

                    if (existing < 0)
                    {
                        var options = PlayOptions.Default
                            .WithLayer(s.Layer)
                            .WithMode(s.BlendMode)
                            .WithWrap(Wrap.Clamp)
                            .WithSpeed(s.Freeze ? 0f : (s.HadPriorState ? s.SavedSpeed : 1f));
                        Playback.Play(ref playing, clip, options);
                    }

                    var idx = Playback.Find(playing, s.Layer, clip);
                    if (idx >= 0)
                    {
                        var clipState = playing[idx];
                        clipState.Wrap = Wrap.Clamp;
                        clipState.Phase = Sampling.Wrapped(s.NormalizedPhase, Wrap.Clamp);
                        clipState.Weight = math.saturate(s.Weight);
                        clipState.Fade = 1f;
                        clipState.FadeRate = 0f;
                        clipState.Speed = s.Freeze ? 0f : (s.HadPriorState ? s.SavedSpeed : 1f);
                        playing[idx] = clipState;
                        s.AppliedScrubLayer = s.Layer;
                        s.AppliedScrubClipIndex = clip.Index;
                        s.AppliedScrubs++;
                    }
                }
                else if (s.Scrubbing)
                {
                    RestoreScrubbedClip(ref s, ref playing, sources, clips);
                }
            }
        }

        static void RestoreScrubbedClip(
            ref TimelineScrubState s,
            ref DynamicBuffer<ClipState> playing,
            in DynamicBuffer<ClipSource> sources,
            in DynamicBuffer<ClipAsset> clips)
        {
            var prevClip = Find(sources, clips, s.ScrubbedClip);
            if (!prevClip.IsNone)
            {
                var idx = Playback.Find(playing, s.ScrubbedLayer, prevClip);
                if (idx >= 0)
                {
                    var clipState = playing[idx];
                    if (s.HadPriorState)
                    {
                        clipState.Wrap = s.SavedWrap;
                        clipState.Speed = s.SavedSpeed;
                        clipState.Weight = s.SavedWeight;
                    }
                    else
                    {
                        clipState.Speed = 1f;
                    }
                    playing[idx] = clipState;
                }
            }
            s.Scrubbing = false;
            s.Active = false;
            s.HadPriorState = false;
            s.ScrubbedClip = default;
        }

        static void ProcessLayeredEntity(
            ref TimelineLayeredClip layered,
            ref DynamicBuffer<ClipState> playing,
            ref DynamicBuffer<TransitionIntent> pending,
            bool inertialized,
            in DynamicBuffer<ClipSource> sources,
            in DynamicBuffer<ClipAsset> clips,
            in DynamicBuffer<MaskAsset> masks)
        {
            for (var layer = 0; layer < LayerArbitration.LayerCount; layer++)
            {
                var slot = layered.Get(layer);
                if (slot.Played == slot.Requests)
                    continue;
                slot.Played = slot.Requests;

                if (slot.StopRequested)
                {
                    layered.Set(layer, slot);
                    Playback.Stop(ref playing, (byte)layer, slot.BlendSeconds);
                    continue;
                }

                var clip = Find(sources, clips, slot.Clip);
                if (clip.IsNone)
                {
                    layered.Set(layer, slot);
                    if (slot.Clip.IsSet)
                        UnityEngine.Debug.LogWarning("This character cannot play this clip yet. Add it to Rig Authoring > Animation packs.");
                    continue;
                }

                if (slot.UseSourceLoop && sources[clip.Index].HasLoopMetadata)
                    slot.Loop = sources[clip.Index].Loop;
                layered.Set(layer, slot);

                var mask = ResolveMask(masks, slot.MaskMode);
                if (mask.IsNone)
                    continue;

                var options = PlayOptions.Default
                    .WithLayer((byte)layer)
                    .WithMode(slot.BlendMode)
                    .WithMask(mask)
                    .WithWrap(slot.Loop ? Wrap.Loop : Wrap.Clamp)
                    .WithSpeed(slot.Speed != 0f ? slot.Speed : 1f)
                    .WithMirror(slot.Mirror)
                    .WithRestart(!slot.Synced);

                var applied = true;
                var restarted = false;
                if (inertialized && (byte)layer == 0)
                {
                    if (slot.Synced)
                    {
                        var decision = TransitionPlayback.PlaySynced(ref playing, ref pending, slot.Requests, clip, slot.BlendSeconds, options);
                        applied = decision != RequestDecision.Misuse;
                        restarted = decision == RequestDecision.Start && !slot.Loop;
                    }
                    else
                    {
                        var decision = TransitionPlayback.Play(ref playing, ref pending, slot.Requests, clip, slot.BlendSeconds, options);
                        applied = decision != RequestDecision.Misuse;
                        restarted = applied;
                    }
                }
                else if (slot.Synced)
                {
                    Span<ClipId> singleClip = stackalloc ClipId[1];
                    Span<float> singleWeight = stackalloc float[1];
                    singleClip[0] = clip;
                    singleWeight[0] = math.saturate(slot.Weight);
                    Playback.Blend(ref playing, singleClip, singleWeight, slot.BlendSeconds, options);
                }
                else
                {
                    Playback.CrossFade(ref playing, clip, slot.BlendSeconds, options);
                    restarted = true;
                }

                if (!applied)
                    continue;

                var idx = Playback.Find(playing, (byte)layer, clip);
                if (idx >= 0)
                {
                    var st = playing[idx];
                    st.Weight = math.saturate(slot.Weight);
                    if (!slot.Loop)
                        st.Wrap = Wrap.Clamp;
                    playing[idx] = st;
                }

                if (restarted)
                {
                    slot.AppliedClipIndex = clip.Index;
                    slot.AppliedRestarts++;
                    layered.Set(layer, slot);
                }
            }
        }

        public static unsafe MaskId ResolveMask(in DynamicBuffer<MaskAsset> masks, LayerMaskMode mode)
        {
            if (mode == LayerMaskMode.FullBody)
                return MaskId.Full;
            if (!masks.IsCreated || masks.Length == 0)
            {
                UnityEngine.Debug.LogWarning("SA: Requested LayerMaskMode mask is missing because the character has no MaskAsset buffer.");
                return MaskId.None;
            }

            var buf = stackalloc byte[10];
            int len;
            switch (mode)
            {
                case LayerMaskMode.UpperBody:
                    len = 9;
                    buf[0] = (byte)'U'; buf[1] = (byte)'p'; buf[2] = (byte)'p'; buf[3] = (byte)'e'; buf[4] = (byte)'r';
                    buf[5] = (byte)'B'; buf[6] = (byte)'o'; buf[7] = (byte)'d'; buf[8] = (byte)'y';
                    break;
                case LayerMaskMode.ArmsOnly:
                    len = 8;
                    buf[0] = (byte)'A'; buf[1] = (byte)'r'; buf[2] = (byte)'m'; buf[3] = (byte)'s';
                    buf[4] = (byte)'O'; buf[5] = (byte)'n'; buf[6] = (byte)'l'; buf[7] = (byte)'y';
                    break;
                case LayerMaskMode.HeadFace:
                    len = 8;
                    buf[0] = (byte)'H'; buf[1] = (byte)'e'; buf[2] = (byte)'a'; buf[3] = (byte)'d';
                    buf[4] = (byte)'F'; buf[5] = (byte)'a'; buf[6] = (byte)'c'; buf[7] = (byte)'e';
                    break;
                case LayerMaskMode.SpineAndUp:
                    len = 10;
                    buf[0] = (byte)'S'; buf[1] = (byte)'p'; buf[2] = (byte)'i'; buf[3] = (byte)'n'; buf[4] = (byte)'e';
                    buf[5] = (byte)'A'; buf[6] = (byte)'n'; buf[7] = (byte)'d'; buf[8] = (byte)'U'; buf[9] = (byte)'p';
                    break;
                default:
                    UnityEngine.Debug.LogWarning("SA: Requested LayerMaskMode mask is unsupported.");
                    return MaskId.None;
            }

            var hash = xxHash3.Hash64(buf, len).x;
            var found = Names.Mask(masks.AsNativeArray().AsReadOnlySpan(), hash);
            if (found.IsNone)
                UnityEngine.Debug.LogWarning("SA: Requested LayerMaskMode mask was not found on this character rig.");
            return found;
        }

        public static PlayOptions OptionsOf(in TimelineClip timeline) => PlayOptions.Default
            .WithWrap(timeline.Loop ? Wrap.Loop : Wrap.Clamp)
            .WithRestart(true);

        public static ClipId Find(in DynamicBuffer<ClipSource> sources, in DynamicBuffer<ClipAsset> clips, in AnimationClipRef clip)
        {
            if (!clip.IsSet)
                return ClipId.None;
            for (var i = 0; i < sources.Length; i++)
                if (sources[i].Is(clip))
                    return i < clips.Length && clips[i].Value.IsCreated ? Names.ClipAt(clips.AsNativeArray().AsReadOnlySpan(), i) : ClipId.None;
            return ClipId.None;
        }

        public static bool TakeRequest(ref TimelineClip timeline, in DynamicBuffer<ClipSource> sources, in DynamicBuffer<ClipAsset> clips, out ClipId clip)
        {
            clip = ClipId.None;
            if (timeline.Played == timeline.Requests)
                return false;
            timeline.Played = timeline.Requests;
            clip = Find(sources, clips, timeline.Clip);
            if (clip.IsNone)
            {
                if (timeline.Clip.IsSet)
                    UnityEngine.Debug.LogWarning("This character cannot play this clip yet. Add it to Rig Authoring > Animation packs.");
                return false;
            }
            if (timeline.UseSourceLoop && sources[clip.Index].HasLoopMetadata)
                timeline.Loop = sources[clip.Index].Loop;
            return true;
        }
    }
}
