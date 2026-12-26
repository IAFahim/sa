using System;
using SA.Animation;
using SA.Reactions;
using Unity.Burst;
using Unity.Collections;
using Unity.Entities;
using Unity.Mathematics;

namespace SA.Layers
{
    [BurstCompile]
    [UpdateInGroup(typeof(LayersSystemGroup))]
    [UpdateAfter(typeof(MotionMatchingSystem))]
    public partial struct LayeredDirectorSystem : ISystem
    {
        ComponentLookup<Ragdoll> ragdollLookup;
        BufferLookup<MaskAsset> maskLookup;
        ComponentLookup<MotionWarpTarget> warpLookup;

        [BurstCompile]
        public void OnCreate(ref SystemState state)
        {
            ragdollLookup = state.GetComponentLookup<Ragdoll>(true);
            maskLookup = state.GetBufferLookup<MaskAsset>(true);
            warpLookup = state.GetComponentLookup<MotionWarpTarget>(false);
        }

        [BurstCompile]
        public void OnUpdate(ref SystemState state)
        {
            ragdollLookup.Update(ref state);
            maskLookup.Update(ref state);
            warpLookup.Update(ref state);

            var handle = new InertializedLayerJob
            {
                RagdollLookup = ragdollLookup,
                MaskLookup = maskLookup,
                WarpLookup = warpLookup
            }.ScheduleParallel(state.Dependency);

            state.Dependency = new CrossFadeLayerJob
            {
                RagdollLookup = ragdollLookup,
                MaskLookup = maskLookup,
                WarpLookup = warpLookup
            }.ScheduleParallel(handle);
        }

        [BurstCompile]
        [WithNone(typeof(RigCulled))]
        partial struct InertializedLayerJob : IJobEntity
        {
            [ReadOnly] public ComponentLookup<Ragdoll> RagdollLookup;
            [ReadOnly] public BufferLookup<MaskAsset> MaskLookup;
            [NativeDisableParallelForRestriction] public ComponentLookup<MotionWarpTarget> WarpLookup;

            void Execute(
                Entity entity,
                in Rig rig,
                ref MotionBlackboard board,
                in DynamicBuffer<ClipAsset> clips,
                ref DynamicBuffer<LayerCommand> commands,
                ref DynamicBuffer<ClipState> states,
                ref DynamicBuffer<TransitionIntent> intents)
            {
                if (!rig.Value.IsCreated)
                    return;
                var ragdollActive = IsRagdollActive(entity, board, RagdollLookup);
                MaskLookup.TryGetBuffer(entity, out var masks);
                ApplyCommands(entity, ref board, clips, ref commands, masks, ragdollActive, ref states, ref intents, true, ref WarpLookup);
            }
        }

        [BurstCompile]
        [WithNone(typeof(RigCulled), typeof(TransitionIntent))]
        partial struct CrossFadeLayerJob : IJobEntity
        {
            [ReadOnly] public ComponentLookup<Ragdoll> RagdollLookup;
            [ReadOnly] public BufferLookup<MaskAsset> MaskLookup;
            [NativeDisableParallelForRestriction] public ComponentLookup<MotionWarpTarget> WarpLookup;

            void Execute(
                Entity entity,
                in Rig rig,
                ref MotionBlackboard board,
                in DynamicBuffer<ClipAsset> clips,
                ref DynamicBuffer<LayerCommand> commands,
                ref DynamicBuffer<ClipState> states)
            {
                if (!rig.Value.IsCreated)
                    return;
                var ragdollActive = IsRagdollActive(entity, board, RagdollLookup);
                MaskLookup.TryGetBuffer(entity, out var masks);
                DynamicBuffer<TransitionIntent> empty = default;
                ApplyCommands(entity, ref board, clips, ref commands, masks, ragdollActive, ref states, ref empty, false, ref WarpLookup);
            }
        }

        static bool IsRagdollActive(Entity entity, in MotionBlackboard board, in ComponentLookup<Ragdoll> ragdolls)
        {
            if (board.RagdollOverride != 0)
                return true;
            if (!ragdolls.HasComponent(entity))
                return false;
            var r = ragdolls[entity];
            return r.Spawned != 0 && r.Mode == RagdollMode.Limp;
        }

        static void ApplyCommands(
            Entity entity,
            ref MotionBlackboard board,
            in DynamicBuffer<ClipAsset> clips,
            ref DynamicBuffer<LayerCommand> commands,
            in DynamicBuffer<MaskAsset> masks,
            bool ragdollActive,
            ref DynamicBuffer<ClipState> states,
            ref DynamicBuffer<TransitionIntent> intents,
            bool hasInertial,
            ref ComponentLookup<MotionWarpTarget> warpLookup)
        {
            if (commands.Length == 0)
                return;

            var count = math.min(commands.Length, 32);
            Span<LayerRequest> requests = stackalloc LayerRequest[count];
            for (var i = 0; i < count; i++)
            {
                var cmd = commands[i];
                requests[i] = new LayerRequest
                {
                    Slot = cmd.Slot,
                    Clip = new ClipIndex(cmd.Clip.Index),
                    MaskMode = cmd.MaskMode,
                    Wrap = (SA.Animation.Wrap)cmd.Wrap,
                    BlendMode = (SA.Animation.ClipMode)cmd.Mode,
                    Weight = cmd.Weight,
                    FadeSeconds = cmd.BlendSeconds,
                    Speed = cmd.Speed,
                    Synced = cmd.Synced,
                    Mirror = cmd.Mirror,
                    Active = (byte)(cmd.Active != 0 && cmd.Clear == 0 && !cmd.Clip.IsNone ? 1 : 0)
                };
            }

            var hitWeight = math.max(board.HitReactionWeight, board.TimelineHitReactionWeight);
            var fullBodyWeight = math.max(board.FullBodyActionWeight, board.TimelineFullBodyActionWeight);
            var resolved = LayerArbitration.ResolveWeights(requests, ragdollActive, hitWeight, fullBodyWeight);

            for (var i = 0; i < count; i++)
            {
                var cmd = commands[i];
                var layer = (byte)cmd.Slot;
                if (layer >= LayerArbitration.LayerCount)
                    continue;

                var resolvedWeight = resolved.Get(cmd.Slot);
                if (cmd.Clear != 0 || cmd.Active == 0 || cmd.Clip.IsNone || resolvedWeight <= 1e-4f)
                {
                    var stopFade = cmd.BlendSeconds >= 0f ? cmd.BlendSeconds : 0.12f;
                    Playback.Stop(ref states, layer, stopFade);
                    continue;
                }

                if (cmd.Clip.Index >= clips.Length || !clips[cmd.Clip.Index].Value.IsCreated)
                    continue;

                var blend = cmd.BlendSeconds >= 0f ? cmd.BlendSeconds : 0.15f;
                var speed = cmd.Speed != 0f ? cmd.Speed : 1f;
                var needsSeek = cmd.SeekPhase != 0 && cmd.CommandToken != cmd.AppliedToken;

                var existingIdx = Playback.Find(states, layer, cmd.Clip);
                if (existingIdx >= 0 && Playback.IsPlaying(states, layer, cmd.Clip))
                {
                    var wantMirror = cmd.Mirror != 0;
                    var mirrorChanged = states[existingIdx].Mirror != wantMirror;
                    if (needsSeek || mirrorChanged)
                    {
                        if (hasInertial && layer == 0)
                            TransitionPlayback.Inertialize(ref intents, blend);
                        var seeking = states[existingIdx];
                        if (needsSeek)
                            seeking.Phase = Sampling.Wrapped(cmd.TargetPhase, cmd.Wrap);
                        seeking.Wrap = cmd.Wrap;
                        seeking.Mirror = wantMirror;
                        seeking.Weight = math.saturate(resolvedWeight);
                        seeking.Speed = speed;
                        states[existingIdx] = seeking;
                        if (needsSeek)
                        {
                            cmd.AppliedToken = cmd.CommandToken;
                            commands[i] = cmd;
                        }
                        SyncWarpOnSeek(entity, layer, cmd.Clip, seeking.Phase, seeking.Wrap, ref warpLookup);
                    }
                    else
                    {
                        var existing = states[existingIdx];
                        existing.Wrap = cmd.Wrap;
                        existing.Weight = math.saturate(resolvedWeight);
                        existing.Speed = speed;
                        states[existingIdx] = existing;
                    }
                    continue;
                }

                var mask = ResolveMask(masks, cmd.MaskMode);
                if (mask.IsNone)
                    continue;

                var options = PlayOptions.Default
                    .WithLayer(layer)
                    .WithMode(cmd.Mode)
                    .WithMask(mask)
                    .WithWrap(cmd.Wrap)
                    .WithSpeed(speed)
                    .WithMirror(cmd.Mirror != 0)
                    .WithRestart(needsSeek || cmd.Synced == 0);

                if (hasInertial && layer == 0)
                {
                    var seq = ++board.TransitionKey;
                    if (!needsSeek && cmd.Synced != 0)
                        TransitionPlayback.PlaySynced(ref states, ref intents, seq, cmd.Clip, blend, options);
                    else
                        TransitionPlayback.Play(ref states, ref intents, seq, cmd.Clip, blend, options);
                }
                else if (!needsSeek && cmd.Synced != 0)
                {
                    Span<ClipId> singleClip = stackalloc ClipId[1];
                    Span<float> singleWeight = stackalloc float[1];
                    singleClip[0] = cmd.Clip;
                    singleWeight[0] = resolvedWeight;
                    Playback.Blend(ref states, singleClip, singleWeight, blend, options);
                }
                else
                {
                    Playback.CrossFade(ref states, cmd.Clip, blend, options);
                }

                var idx = Playback.Find(states, layer, cmd.Clip);
                if (idx >= 0)
                {
                    var st = states[idx];
                    st.Weight = math.saturate(resolvedWeight);
                    if (needsSeek)
                    {
                        st.Phase = Sampling.Wrapped(cmd.TargetPhase, st.Wrap);
                        cmd.AppliedToken = cmd.CommandToken;
                        commands[i] = cmd;
                    }
                    states[idx] = st;
                    if (needsSeek || cmd.Synced == 0)
                        SyncWarpOnSeek(entity, layer, cmd.Clip, st.Phase, st.Wrap, ref warpLookup);
                }
            }
        }

        static void SyncWarpOnSeek(Entity entity, byte layer, ClipId clip, float phase, global::SA.Wrap wrap, ref ComponentLookup<MotionWarpTarget> warpLookup)
        {
            if (!warpLookup.HasComponent(entity))
                return;
            var warp = warpLookup[entity];
            if (warp.WatchLayer != layer || warp.WatchClip.Index != clip.Index)
                return;
            warp.PreviousPhase = Sampling.Shape(phase, wrap);
            warp.PreviousStepAdvance = 0f;
            warp.Initialized = 1;
            warpLookup[entity] = warp;
        }

        static MaskId ResolveMask(in DynamicBuffer<MaskAsset> masks, LayerMaskMode mode) =>
            global::SA.Tl.TimelineClipSystem.ResolveMask(masks, mode);
    }
}
