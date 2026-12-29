using System;
using SA.Animation;
using SA.Motion.Numerics;
using Unity.Burst;
using Unity.Collections;
using Unity.Collections.LowLevel.Unsafe;
using Unity.Entities;
using Unity.Mathematics;

namespace SA.Layers
{
    [BurstCompile]
    [UpdateInGroup(typeof(LayersSystemGroup))]
    [UpdateAfter(typeof(TrajectorySystem))]
    public partial struct MotionMatchingSystem : ISystem
    {
        ComponentLookup<Rig> rigLookup;
        BufferLookup<MaskAsset> maskLookup;
        ComponentLookup<MotionQueryBudget> budgetLookup;

        [BurstCompile]
        public void OnCreate(ref SystemState state)
        {
            rigLookup = state.GetComponentLookup<Rig>(true);
            maskLookup = state.GetBufferLookup<MaskAsset>(true);
            budgetLookup = state.GetComponentLookup<MotionQueryBudget>(false);
        }

        [BurstCompile]
        public void OnUpdate(ref SystemState state)
        {
            rigLookup.Update(ref state);
            maskLookup.Update(ref state);
            budgetLookup.Update(ref state);
            var dt = math.clamp(SystemAPI.Time.DeltaTime, 0f, 0.1f);
            state.Dependency = new MotionMatchJob
            {
                DeltaTime = dt,
                RigLookup = rigLookup,
                MaskLookup = maskLookup,
                BudgetLookup = budgetLookup
            }.ScheduleParallel(state.Dependency);
        }

        [BurstCompile]
        [WithNone(typeof(RigCulled))]
        unsafe partial struct MotionMatchJob : IJobEntity
        {
            public float DeltaTime;
            [ReadOnly] public ComponentLookup<Rig> RigLookup;
            [ReadOnly] public BufferLookup<MaskAsset> MaskLookup;
            [NativeDisableParallelForRestriction] public ComponentLookup<MotionQueryBudget> BudgetLookup;

            void Execute(
                Entity entity,
                ref MotionBlackboard board,
                in MotionDatabaseRef db,
                in DynamicBuffer<ClipAsset> clips,
                in DynamicBuffer<ClipState> states,
                ref DynamicBuffer<LayerCommand> commands)
            {
                if (!db.Value.IsCreated || clips.Length == 0)
                    return;

                ref var blob = ref db.Value.Value;
                var hasV2 = blob.StandardizedFeatures.Length > 0 && blob.BvhNodes.Length > 0 && blob.FrameMeta.Length > 0;
                var hasV1 = blob.Features.Length > 0;
                if (!hasV2 && !hasV1)
                    return;

                var actualTime = board.ActiveClipTime;
                var actualClipIdx = board.ActiveClipIndex;
                var actualMirrored = board.ActiveMirrored;
                var actualWrap = global::SA.Wrap.Loop;
                var playingFound = false;
                var clipSpan = clips.AsNativeArray().AsReadOnlySpan();

                if (board.RecoveryActive != 0 && board.RecoveryLayer == (byte)AnimationLayerSlot.Locomotion && !board.RecoveryClip.IsNone)
                {
                    if (TryGetPendingCommand(commands, AnimationLayerSlot.Locomotion, board.RecoveryClip, clipSpan, out var recClipIdx, out var recClipTime, out var recMirrored))
                    {
                        if (hasV2)
                            SyncContactsFromActualPlayback(ref board, ref blob, recClipIdx, recClipTime, recMirrored);
                        else
                            ClearContacts(ref board);
                        board.ActiveClipTime = recClipTime;
                        return;
                    }

                    var recPlayingIdx = Playback.Find(states, (byte)AnimationLayerSlot.Locomotion, board.RecoveryClip);
                    if (recPlayingIdx >= 0 && states[recPlayingIdx].FadeRate >= 0f && board.RecoveryClip.Index < clipSpan.Length && clipSpan[board.RecoveryClip.Index].Value.IsCreated)
                    {
                        var recDur = math.max(0f, clipSpan[board.RecoveryClip.Index].Value.Value.Duration);
                        var recPhase = Sampling.Shape(states[recPlayingIdx].Phase, states[recPlayingIdx].Wrap);
                        var recTime = recPhase * recDur;
                        var recMirror = states[recPlayingIdx].Mirror ? (byte)1 : (byte)0;
                        if (hasV2)
                            SyncContactsFromActualPlayback(ref board, ref blob, board.RecoveryClip.Index, recTime, recMirror);
                        else
                            ClearContacts(ref board);
                        board.ActiveClipTime = recTime;
                        return;
                    }

                    ClearContacts(ref board);
                    return;
                }

                if (board.ActiveClipIndex >= 0 && board.ActiveClipIndex < clipSpan.Length && clipSpan[board.ActiveClipIndex].Value.IsCreated)
                {
                    var activeClipId = Names.ClipAt(clipSpan, board.ActiveClipIndex);
                    var playingIdx = Playback.Find(states, (byte)AnimationLayerSlot.Locomotion, activeClipId);
                    if (playingIdx >= 0 && states[playingIdx].FadeRate >= 0f)
                    {
                        var activeDuration = math.max(0f, clipSpan[board.ActiveClipIndex].Value.Value.Duration);
                        var activePhase = Sampling.Shape(states[playingIdx].Phase, states[playingIdx].Wrap);
                        actualTime = activePhase * activeDuration;
                        actualMirrored = states[playingIdx].Mirror ? (byte)1 : (byte)0;
                        actualWrap = states[playingIdx].Wrap;
                        actualClipIdx = board.ActiveClipIndex;
                        playingFound = true;
                    }
                }
                if (!playingFound)
                {
                    var bestScore = 0f;
                    for (var i = 0; i < states.Length; i++)
                    {
                        var st = states[i];
                        if (st.Layer != (byte)AnimationLayerSlot.Locomotion || st.Clip.IsNone || st.FadeRate < 0f)
                            continue;
                        var cIdx = st.Clip.Index;
                        if (cIdx >= clipSpan.Length || !clipSpan[cIdx].Value.IsCreated)
                            continue;
                        var score = math.max(0f, st.Weight * st.Fade);
                        if (!playingFound || score > bestScore)
                        {
                            bestScore = score;
                            actualClipIdx = cIdx;
                            var activeDuration = math.max(0f, clipSpan[cIdx].Value.Value.Duration);
                            var activePhase = Sampling.Shape(st.Phase, st.Wrap);
                            actualTime = activePhase * activeDuration;
                            actualMirrored = st.Mirror ? (byte)1 : (byte)0;
                            actualWrap = st.Wrap;
                            playingFound = true;
                        }
                    }
                }

                if (board.PauseMotionMatching != 0 || board.RecoveryActive != 0)
                {
                    if (hasV2 && playingFound)
                        SyncContactsFromActualPlayback(ref board, ref blob, actualClipIdx, actualTime, actualMirrored);
                    else
                        ClearContacts(ref board);
                    board.ActiveClipTime = actualTime;
                    return;
                }

                var reqTags = board.RequiredTags | board.TimelineRequiredTags;
                var forbTags = board.ForbiddenTags | board.TimelineForbiddenTags;
                var hasBudget = BudgetLookup.HasComponent(entity);
                var budget = hasBudget ? BudgetLookup[entity] : default;

                board.SearchTimer -= DeltaTime;
                if (hasBudget)
                {
                    budget.FrameCounter++;
                    var groupCount = budget.BudgetGroupCount > 0 ? budget.BudgetGroupCount : (byte)1;
                    var groupMatch = (budget.FrameCounter % groupCount) == (budget.BudgetGroupIndex % groupCount);
                    var speedDelta = math.abs(board.DesiredSpeed - budget.LastSearchDesiredSpeed);
                    var turnDelta = math.abs(TrajectoryMath.ShortestAngleDelta(budget.LastSearchDesiredFacing, board.DesiredFacingRadians));
                    var urgent = board.ActiveClipIndex < 0
                        || (budget.ForceSearchSpeedDelta > 0f && speedDelta >= budget.ForceSearchSpeedDelta)
                        || (budget.ForceSearchTurnRadians > 0f && turnDelta >= budget.ForceSearchTurnRadians)
                        || reqTags != budget.LastSearchRequiredTags
                        || forbTags != budget.LastSearchForbiddenTags;

                    if (!urgent && (board.SearchTimer > 0f || !groupMatch))
                    {
                        BudgetLookup[entity] = budget;
                        if (hasV2 && playingFound)
                            SyncContactsFromActualPlayback(ref board, ref blob, actualClipIdx, actualTime, actualMirrored);
                        else
                            ClearContacts(ref board);
                        board.ActiveClipTime = actualTime;
                        return;
                    }
                }
                else if (board.SearchTimer > 0f && board.ActiveClipIndex >= 0)
                {
                    if (hasV2 && playingFound)
                        SyncContactsFromActualPlayback(ref board, ref blob, actualClipIdx, actualTime, actualMirrored);
                    else
                        ClearContacts(ref board);
                    board.ActiveClipTime = actualTime;
                    return;
                }

                var interval = hasBudget && budget.QueryIntervalSeconds > 0f
                    ? budget.QueryIntervalSeconds
                    : (db.QueryIntervalSeconds > 0f ? db.QueryIntervalSeconds : 0.08f);
                board.SearchTimer = interval;

                var localVel = TrajectoryMath.WorldToLocalPlanar(
                    new Float2(board.PlanarVelocity.x, board.PlanarVelocity.y),
                    board.FacingRadians);

                if (hasV2)
                {
                    ExecuteV2(
                        entity,
                        ref board,
                        in db,
                        ref blob,
                        clipSpan,
                        states,
                        ref commands,
                        localVel,
                        reqTags,
                        forbTags,
                        actualClipIdx,
                        actualTime,
                        actualMirrored,
                        actualWrap,
                        playingFound,
                        hasBudget,
                        ref budget);
                    if (hasBudget)
                        BudgetLookup[entity] = budget;
                    return;
                }

                var query = new MotionFeatureDescriptor
                {
                    TrajPosNear = new Float2(board.HorizonNear.LocalPosition.X, board.HorizonNear.LocalPosition.Z),
                    TrajPosMid = new Float2(board.HorizonMid.LocalPosition.X, board.HorizonMid.LocalPosition.Z),
                    TrajPosFar = new Float2(board.HorizonFar.LocalPosition.X, board.HorizonFar.LocalPosition.Z),
                    TrajDirFar = TrajectoryMath.PlanarDirection(board.HorizonFar.RelativeFacingRadians),
                    PlanarVelocity = localVel
                };

                var weights = db.Weights.TrajectoryPosition > 0f || db.Weights.Velocity > 0f
                    ? db.Weights
                    : MotionFeatureWeights.Default;

                var span = new ReadOnlySpan<MotionFeatureDescriptor>(UnsafeUtility.AddressOf(ref blob.Features[0]), blob.Features.Length);
                var result = MotionMatch.Search(
                    query,
                    span,
                    weights,
                    reqTags,
                    forbTags,
                    board.ActiveClipIndex,
                    actualTime);

                if (hasBudget)
                {
                    RecordBudget(ref budget, board, reqTags, forbTags, result.Found != 0 ? result.CandidateIndex : -1);
                    BudgetLookup[entity] = budget;
                }

                if (result.Found == 0)
                {
                    board.ActiveClipTime = actualTime;
                    return;
                }

                ApplySelection(ref board, clipSpan, ref commands, result.ClipIndex, result.ClipTimeSeconds, result.NormalizedPhase, 0, global::SA.Wrap.Loop, actualTime, actualWrap, out _);
            }

            void ExecuteV2(
                Entity entity,
                ref MotionBlackboard board,
                in MotionDatabaseRef db,
                ref MotionDatabaseBlob blob,
                ReadOnlySpan<ClipAsset> clipSpan,
                in DynamicBuffer<ClipState> states,
                ref DynamicBuffer<LayerCommand> commands,
                in Float2 localVel,
                uint reqTags,
                uint forbTags,
                int actualClipIdx,
                float actualTime,
                byte actualMirrored,
                global::SA.Wrap actualWrap,
                bool playingFound,
                bool hasBudget,
                ref MotionQueryBudget budget)
            {
                var leftFootPos = Float3.Zero;
                var leftFootVel = Float3.Zero;
                var rightFootPos = Float3.Zero;
                var rightFootVel = Float3.Zero;
                var hipVel = Float3.Zero;
                var chestDir = new Float3(0f, 0f, 1f);

                if (RigLookup.TryGetComponent(entity, out var rigComp) && rigComp.Value.IsCreated)
                {
                    ref var rig = ref rigComp.Value.Value;
                    var bones = blob.RigBones;
                    MaskLookup.TryGetBuffer(entity, out var masks);
                    var maskSpan = masks.IsCreated ? masks.AsNativeArray().AsReadOnlySpan() : default;
                    MotionPoseSampler.SampleLivePoseFeatures(
                        ref rig,
                        clipSpan,
                        maskSpan,
                        states.AsNativeArray().AsReadOnlySpan(),
                        bones,
                        1f / 30f,
                        out leftFootPos,
                        out leftFootVel,
                        out rightFootPos,
                        out rightFootVel,
                        out hipVel,
                        out chestDir);
                }

                if (hipVel.X * hipVel.X + hipVel.Z * hipVel.Z < 1e-5f)
                {
                    hipVel.X = localVel.X;
                    hipVel.Z = localVel.Y;
                }

                var query = new MotionFeature32
                {
                    TrajPosNear = new Float2(board.HorizonNear.LocalPosition.X, board.HorizonNear.LocalPosition.Z),
                    TrajPosMid = new Float2(board.HorizonMid.LocalPosition.X, board.HorizonMid.LocalPosition.Z),
                    TrajPosFar = new Float2(board.HorizonFar.LocalPosition.X, board.HorizonFar.LocalPosition.Z),
                    TrajDirNear = TrajectoryMath.PlanarDirection(board.HorizonNear.RelativeFacingRadians),
                    TrajDirMid = TrajectoryMath.PlanarDirection(board.HorizonMid.RelativeFacingRadians),
                    TrajDirFar = TrajectoryMath.PlanarDirection(board.HorizonFar.RelativeFacingRadians),
                    PlanarVelocity = localVel,
                    LeftFootPos = leftFootPos,
                    LeftFootVel = leftFootVel,
                    RightFootPos = rightFootPos,
                    RightFootVel = rightFootVel,
                    HipVelocity = hipVel,
                    ChestDirection = chestDir
                };

                var w = db.DatabaseWeights.TrajectoryPosition > 0f || db.DatabaseWeights.FootPosition > 0f || db.DatabaseWeights.PlanarVelocity > 0f
                    ? db.DatabaseWeights
                    : (blob.DefaultWeights.TrajectoryPosition > 0f || blob.DefaultWeights.FootPosition > 0f
                        ? blob.DefaultWeights
                        : MotionDatabaseWeights.Default);

                var stdSpan = new ReadOnlySpan<MotionFeature32>(UnsafeUtility.AddressOf(ref blob.StandardizedFeatures[0]), blob.StandardizedFeatures.Length);
                var metaSpan = new ReadOnlySpan<MotionFrameMeta>(UnsafeUtility.AddressOf(ref blob.FrameMeta[0]), blob.FrameMeta.Length);
                var bvhSpan = new ReadOnlySpan<MotionBvhNode>(UnsafeUtility.AddressOf(ref blob.BvhNodes[0]), blob.BvhNodes.Length);

                var result = MotionDatabaseCore.SearchBvh(
                    query,
                    stdSpan,
                    metaSpan,
                    bvhSpan,
                    blob.Mean,
                    blob.InvStd,
                    w,
                    reqTags,
                    forbTags,
                    board.ActiveClipIndex,
                    actualTime,
                    hasBudget ? budget.LastCandidateIndex : -1,
                    board.ActiveMirrored);

                if (hasBudget)
                    RecordBudget(ref budget, board, reqTags, forbTags, result.Found != 0 ? result.CandidateIndex : -1);

                if (result.Found == 0)
                {
                    if (playingFound)
                        SyncContactsFromActualPlayback(ref board, ref blob, actualClipIdx, actualTime, actualMirrored);
                    else
                        ClearContacts(ref board);
                    board.ActiveClipTime = actualTime;
                    return;
                }

                var winMirror = (byte)((result.Flags & MotionFrameFlags.Mirrored) != 0 ? 1 : 0);
                var winWrap = (result.Flags & MotionFrameFlags.NonLooping) != 0 ? global::SA.Wrap.Clamp : global::SA.Wrap.Loop;

                ApplySelection(ref board, clipSpan, ref commands, result.ClipIndex, result.ClipTimeSeconds, result.NormalizedPhase, winMirror, winWrap, actualTime, actualWrap, out var appliedJump);
                if (appliedJump)
                {
                    board.ActiveCandidateIndex = result.CandidateIndex;
                    board.LeftContactWeight = (result.Flags & MotionFrameFlags.LeftFootPlanted) != 0 ? 1f : 0f;
                    board.RightContactWeight = (result.Flags & MotionFrameFlags.RightFootPlanted) != 0 ? 1f : 0f;
                }
                else if (playingFound)
                {
                    SyncContactsFromActualPlayback(ref board, ref blob, actualClipIdx, actualTime, actualMirrored);
                }
                else
                {
                    ClearContacts(ref board);
                }
            }

            static void ClearContacts(ref MotionBlackboard board)
            {
                board.ActiveCandidateIndex = -1;
                board.LeftContactWeight = 0f;
                board.RightContactWeight = 0f;
            }

            static bool TryGetPendingCommand(
                in DynamicBuffer<LayerCommand> commands,
                AnimationLayerSlot slot,
                ClipId clip,
                ReadOnlySpan<ClipAsset> clipSpan,
                out int clipIndex,
                out float clipTime,
                out byte mirrored)
            {
                for (var i = 0; i < commands.Length; i++)
                {
                    var cmd = commands[i];
                    if (cmd.Slot == slot
                        && cmd.Clear == 0
                        && cmd.Active != 0
                        && !cmd.Clip.IsNone
                        && cmd.Clip.Index == clip.Index
                        && cmd.CommandToken != 0u
                        && cmd.CommandToken != cmd.AppliedToken)
                    {
                        clipIndex = cmd.Clip.Index;
                        var dur = clipIndex >= 0 && clipIndex < clipSpan.Length && clipSpan[clipIndex].Value.IsCreated
                            ? math.max(0f, clipSpan[clipIndex].Value.Value.Duration)
                            : 0f;
                        clipTime = Sampling.Shape(cmd.TargetPhase, cmd.Wrap) * dur;
                        mirrored = cmd.Mirror;
                        return true;
                    }
                }

                clipIndex = -1;
                clipTime = 0f;
                mirrored = 0;
                return false;
            }

            static void SyncContactsFromActualPlayback(
                ref MotionBlackboard board,
                ref MotionDatabaseBlob blob,
                int clipIndex,
                float clipTime,
                byte mirrored)
            {
                if (clipIndex < 0 || blob.FrameMeta.Length == 0)
                {
                    ClearContacts(ref board);
                    return;
                }

                var metaLen = blob.FrameMeta.Length;
                var bestIdx = -1;
                var bestErr = float.PositiveInfinity;
                var hint = board.ActiveCandidateIndex;

                if ((uint)hint < (uint)metaLen)
                {
                    ref var hm = ref blob.FrameMeta[hint];
                    var hmMirror = (byte)((hm.Flags & MotionFrameFlags.Mirrored) != 0 ? 1 : 0);
                    if (hm.ClipIndex == clipIndex && hmMirror == mirrored)
                    {
                        var cur = hint;
                        var curErr = math.abs(hm.ClipTimeSeconds - clipTime);
                        while (cur + 1 < metaLen)
                        {
                            ref var nxt = ref blob.FrameMeta[cur + 1];
                            var nxtMirror = (byte)((nxt.Flags & MotionFrameFlags.Mirrored) != 0 ? 1 : 0);
                            if (nxt.ClipIndex != clipIndex || nxtMirror != mirrored)
                                break;
                            var e = math.abs(nxt.ClipTimeSeconds - clipTime);
                            if (e > curErr)
                                break;
                            curErr = e;
                            cur++;
                        }
                        if (cur == hint)
                        {
                            while (cur - 1 >= 0)
                            {
                                ref var prv = ref blob.FrameMeta[cur - 1];
                                var prvMirror = (byte)((prv.Flags & MotionFrameFlags.Mirrored) != 0 ? 1 : 0);
                                if (prv.ClipIndex != clipIndex || prvMirror != mirrored)
                                    break;
                                var e = math.abs(prv.ClipTimeSeconds - clipTime);
                                if (e > curErr)
                                    break;
                                curErr = e;
                                cur--;
                            }
                        }
                        bestIdx = cur;
                        bestErr = curErr;
                    }
                }

                if (bestIdx < 0 || bestErr > 0.2f)
                {
                    for (var i = 0; i < metaLen; i++)
                    {
                        ref var m = ref blob.FrameMeta[i];
                        var mMirror = (byte)((m.Flags & MotionFrameFlags.Mirrored) != 0 ? 1 : 0);
                        if (m.ClipIndex != clipIndex || mMirror != mirrored)
                            continue;
                        var err = math.abs(m.ClipTimeSeconds - clipTime);
                        if (err < bestErr)
                        {
                            bestErr = err;
                            bestIdx = i;
                        }
                    }
                }

                if (bestIdx >= 0)
                {
                    var flags = blob.FrameMeta[bestIdx].Flags;
                    board.ActiveCandidateIndex = bestIdx;
                    board.LeftContactWeight = (flags & MotionFrameFlags.LeftFootPlanted) != 0 ? 1f : 0f;
                    board.RightContactWeight = (flags & MotionFrameFlags.RightFootPlanted) != 0 ? 1f : 0f;
                }
                else
                {
                    ClearContacts(ref board);
                }
            }

            static void RecordBudget(ref MotionQueryBudget budget, in MotionBlackboard board, uint reqTags, uint forbTags, int candidateIdx)
            {
                budget.LastSearchDesiredSpeed = board.DesiredSpeed;
                budget.LastSearchDesiredFacing = board.DesiredFacingRadians;
                budget.LastSearchRequiredTags = reqTags;
                budget.LastSearchForbiddenTags = forbTags;
                budget.LastCandidateIndex = candidateIdx;
            }

            static void ApplySelection(
                ref MotionBlackboard board,
                ReadOnlySpan<ClipAsset> clipSpan,
                ref DynamicBuffer<LayerCommand> commands,
                int clipIndex,
                float clipTimeSeconds,
                float normalizedPhase,
                byte mirrored,
                global::SA.Wrap wrap,
                float actualTime,
                global::SA.Wrap actualWrap,
                out bool appliedJump)
            {
                appliedJump = false;
                if ((uint)clipIndex >= (uint)clipSpan.Length)
                {
                    board.ActiveClipTime = actualTime;
                    return;
                }
                var clip = Names.ClipAt(clipSpan, clipIndex);
                if (clip.IsNone || !clipSpan[clipIndex].Value.IsCreated)
                {
                    board.ActiveClipTime = actualTime;
                    return;
                }

                var jumpNeeded = board.ActiveClipIndex != clipIndex
                    || board.ActiveMirrored != mirrored
                    || math.abs(clipTimeSeconds - actualTime) > 0.25f;
                if (!jumpNeeded)
                {
                    SyncLocomotionWrap(ref commands, in board, clip, wrap, mirrored, actualWrap);
                    board.ActiveClipTime = actualTime;
                    return;
                }

                var winDuration = math.max(0f, clipSpan[clipIndex].Value.Value.Duration);
                var rawPhase = normalizedPhase > 0f || winDuration <= 1e-5f
                    ? normalizedPhase
                    : clipTimeSeconds / winDuration;
                var targetPhase = wrap == global::SA.Wrap.Clamp ? math.saturate(rawPhase) : FootPhase.WrapPhase(rawPhase);

                board.ActiveClipIndex = clipIndex;
                board.ActiveClipTime = clipTimeSeconds;
                board.ActiveMirrored = mirrored;
                var token = ++board.CommandSequence;
                appliedJump = true;

                var speedRatio = ProportionWarp.SafeRatio(1f, board.Proportions.LegRatio);
                var entry = new LayerCommand
                {
                    Slot = AnimationLayerSlot.Locomotion,
                    Clip = clip,
                    MaskMode = LayerMaskMode.FullBody,
                    Mode = global::SA.ClipMode.Override,
                    Wrap = wrap,
                    Weight = 1f,
                    BlendSeconds = 0.16f,
                    Speed = speedRatio > 0f ? speedRatio : 1f,
                    TargetPhase = targetPhase,
                    SeekPhase = 1,
                    CommandToken = token,
                    AppliedToken = 0,
                    Synced = 0,
                    Mirror = mirrored,
                    Active = 1,
                    Clear = 0
                };

                Upsert(ref commands, entry);
            }

            static void SyncLocomotionWrap(
                ref DynamicBuffer<LayerCommand> commands,
                in MotionBlackboard board,
                ClipId clip,
                global::SA.Wrap wrap,
                byte mirrored,
                global::SA.Wrap actualWrap)
            {
                for (var i = 0; i < commands.Length; i++)
                {
                    var cmd = commands[i];
                    if (cmd.Slot == AnimationLayerSlot.Locomotion
                        && cmd.Clear == 0
                        && cmd.Active != 0
                        && cmd.Clip.Index == clip.Index)
                    {
                        if (cmd.Wrap != wrap)
                        {
                            cmd.Wrap = wrap;
                            commands[i] = cmd;
                        }
                        return;
                    }
                }

                if (actualWrap == wrap)
                    return;

                var speedRatio = ProportionWarp.SafeRatio(1f, board.Proportions.LegRatio);
                Upsert(ref commands, new LayerCommand
                {
                    Slot = AnimationLayerSlot.Locomotion,
                    Clip = clip,
                    MaskMode = LayerMaskMode.FullBody,
                    Mode = global::SA.ClipMode.Override,
                    Wrap = wrap,
                    Weight = 1f,
                    BlendSeconds = 0.16f,
                    Speed = speedRatio > 0f ? speedRatio : 1f,
                    TargetPhase = 0f,
                    SeekPhase = 0,
                    CommandToken = 0u,
                    AppliedToken = 0u,
                    Synced = 0,
                    Mirror = mirrored,
                    Active = 1,
                    Clear = 0
                });
            }

            static void Upsert(ref DynamicBuffer<LayerCommand> commands, in LayerCommand entry)
            {
                for (var i = 0; i < commands.Length; i++)
                {
                    if (commands[i].Slot == entry.Slot)
                    {
                        commands[i] = entry;
                        return;
                    }
                }
                commands.Add(entry);
            }
        }
    }
}
