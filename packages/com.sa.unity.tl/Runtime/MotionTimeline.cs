using Tl;
using Unity.Mathematics;

namespace SA.Tl
{
    [TlClip("SA/Look At Weight")]
    public struct TimelineLookAtClip
    {
        [System.ComponentModel.Description("Look target in metres relative to the character. Set a nonzero offset to aim away from the origin.")]
        public float3 TargetLocalOffset;
        [System.ComponentModel.Description("Look influence from 0 to 1. Zero disables the look target.")]
        [System.ComponentModel.DefaultValue(1f)]
        public float Weight;
        [System.ComponentModel.Description("Maximum turn in radians. Zero uses a quarter turn (1.57 radians).")]
        public float MaxRadians;
        [System.ComponentModel.Description("Look multiplier from 0 to 1 over this clip.")]
        public TlCurve BlendCurve;
        [System.ComponentModel.Description("Multiply Weight by the Blend Curve. A flat zero curve disables the look.")]
        public bool UseBlendCurve;
    }

    public struct LookAtSample
    {
        public float3 TargetLocalOffset;
        public float Weight;
        public float WeightSum;
        public float MaxRadians;
    }

    public struct TimelineLookAtTrack : ITlTrack<TimelineLookAtClip>
    {
        [Feeds(typeof(TimelineLookAtKind))]
        public static LookAtSample Evaluate(in TlFrame<TimelineLookAtClip> frame) => SampleOf(frame.Clip, frame.Progress);

        public static LookAtSample SampleOf(in TimelineLookAtClip clip, float progress)
        {
            var curve = clip.UseBlendCurve ? math.saturate(clip.BlendCurve.Evaluate(progress)) : 1f;
            var w = math.saturate(clip.Weight) * curve;
            return new LookAtSample
            {
                TargetLocalOffset = clip.TargetLocalOffset * w,
                Weight = w,
                WeightSum = w,
                MaxRadians = clip.MaxRadians > 0f ? clip.MaxRadians : math.PI * 0.5f
            };
        }
    }

    [TlKind]
    public struct TimelineLookAtKind
    {
        public static void Combine(ref LookAtSample total, in LookAtSample next)
        {
            total.TargetLocalOffset += next.TargetLocalOffset;
            total.WeightSum += next.WeightSum;
            total.Weight = math.max(total.Weight, next.Weight);
            if (next.MaxRadians > 0f)
                total.MaxRadians = total.MaxRadians > 0f ? math.min(total.MaxRadians, next.MaxRadians) : next.MaxRadians;
        }

        public static void Apply(in LookAtSample value, ref TimelineLookAtState state)
        {
            state.Weight = math.saturate(value.Weight);
            state.TargetOffset = value.WeightSum > 1e-4f ? value.TargetLocalOffset / value.WeightSum : value.TargetLocalOffset;
            state.MaxRadians = value.MaxRadians > 0f ? value.MaxRadians : math.PI * 0.5f;
            state.Active = value.Weight > 1e-4f;
            state.Version++;
        }

        public static void Idle(ref TimelineLookAtState state)
        {
            if (!state.Active && state.Weight == 0f)
                return;
            state.Weight = 0f;
            state.Active = false;
            state.Version++;
        }
    }

    [TlState]
    public partial struct TimelineLookAtState
    {
        public float3 TargetOffset;
        public float Weight;
        public float MaxRadians;
        public bool Active;
        public uint Version;
        public uint ConsumedVersion;

        public bool TryConsume()
        {
            if (ConsumedVersion == Version)
                return false;
            ConsumedVersion = Version;
            return true;
        }
    }

    [TlClip("SA/Reaction Drive")]
    public struct TimelineReactionClip
    {
        [System.ComponentModel.Description("Physics influence from 0 to 1. Raise this to soften the character's control.")]
        public float PhysicsWeight;
        [System.ComponentModel.Description("Hit strength from 0 to 1. Zero adds no impulse.")]
        public float HitImpulseWeight;
        [System.ComponentModel.Description("Start a ragdoll reaction. With both weights at zero, enable this for a reaction.")]
        public bool TriggerRagdoll;
        [System.ComponentModel.Description("Reaction multiplier from 0 to 1 over this clip.")]
        public TlCurve Envelope;
        [System.ComponentModel.Description("Scale the reaction by the envelope. A flat zero curve suppresses it.")]
        public bool UseEnvelope;
    }

    public struct ReactionSample
    {
        public float PhysicsWeight;
        public float HitImpulseWeight;
        public bool TriggerRagdoll;
    }

    public struct TimelineReactionTrack : ITlTrack<TimelineReactionClip>
    {
        [Feeds(typeof(TimelineReactionKind))]
        public static ReactionSample Evaluate(in TlFrame<TimelineReactionClip> frame) => SampleOf(frame.Clip, frame.Progress);

        public static ReactionSample SampleOf(in TimelineReactionClip clip, float progress)
        {
            var env = clip.UseEnvelope ? math.saturate(clip.Envelope.Evaluate(progress)) : 1f;
            return new ReactionSample
            {
                PhysicsWeight = math.saturate(clip.PhysicsWeight) * env,
                HitImpulseWeight = math.saturate(clip.HitImpulseWeight) * env,
                TriggerRagdoll = clip.TriggerRagdoll && env > 0.01f
            };
        }
    }

    [TlKind]
    public struct TimelineReactionKind
    {
        public static void Combine(ref ReactionSample total, in ReactionSample next)
        {
            total.PhysicsWeight = math.max(total.PhysicsWeight, next.PhysicsWeight);
            total.HitImpulseWeight = math.max(total.HitImpulseWeight, next.HitImpulseWeight);
            total.TriggerRagdoll |= next.TriggerRagdoll;
        }

        public static void Apply(in ReactionSample value, ref TimelineReactionState state)
        {
            state.PhysicsWeight = math.saturate(value.PhysicsWeight);
            state.HitImpulseWeight = math.saturate(value.HitImpulseWeight);
            state.TriggerRagdoll = value.TriggerRagdoll;
            state.Active = value.TriggerRagdoll || value.PhysicsWeight > 1e-4f || value.HitImpulseWeight > 1e-4f;
            state.Version++;
        }

        public static void Idle(ref TimelineReactionState state)
        {
            if (!state.Active && state.PhysicsWeight == 0f && state.HitImpulseWeight == 0f && !state.TriggerRagdoll)
                return;
            state.PhysicsWeight = 0f;
            state.HitImpulseWeight = 0f;
            state.TriggerRagdoll = false;
            state.Active = false;
            state.Version++;
        }
    }

    [TlState]
    public partial struct TimelineReactionState
    {
        public float PhysicsWeight;
        public float HitImpulseWeight;
        public bool TriggerRagdoll;
        public bool Active;
        public uint Version;
        public uint ConsumedVersion;
        public bool OwnsRagdollStrength;
        public float BaseRagdollStrength;
        public float LastAppliedRagdollStrength;

        public bool TryConsume()
        {
            if (ConsumedVersion == Version)
                return false;
            ConsumedVersion = Version;
            return true;
        }

        public float ApplyRagdollPhysicsWeight(float currentStrength, float maxStrength, float physicsWeight)
        {
            if (!OwnsRagdollStrength)
            {
                BaseRagdollStrength = math.max(0f, currentStrength);
                OwnsRagdollStrength = true;
            }
            else if (currentStrength <= 0f && LastAppliedRagdollStrength > 0f)
            {
                BaseRagdollStrength = 0f;
            }
            else
            {
                var delta = currentStrength - LastAppliedRagdollStrength;
                var nextBase = math.max(0f, BaseRagdollStrength + delta);
                if (maxStrength > 0f)
                    nextBase = math.min(maxStrength, nextBase);
                BaseRagdollStrength = nextBase;
            }
            var applied = BaseRagdollStrength * (1f - math.saturate(physicsWeight));
            LastAppliedRagdollStrength = applied;
            return applied;
        }

        public bool TryReleaseRagdollStrength(float currentStrength, float maxStrength, out float restoredStrength)
        {
            if (!OwnsRagdollStrength)
            {
                restoredStrength = currentStrength;
                return false;
            }
            if (currentStrength <= 0f && LastAppliedRagdollStrength > 0f)
            {
                restoredStrength = 0f;
            }
            else
            {
                var delta = currentStrength - LastAppliedRagdollStrength;
                var nextBase = math.max(0f, BaseRagdollStrength + delta);
                if (maxStrength > 0f)
                    nextBase = math.min(maxStrength, nextBase);
                restoredStrength = nextBase;
            }
            BaseRagdollStrength = 0f;
            LastAppliedRagdollStrength = 0f;
            OwnsRagdollStrength = false;
            return true;
        }

        public void ClearRagdollStrengthOwnership()
        {
            OwnsRagdollStrength = false;
            BaseRagdollStrength = 0f;
            LastAppliedRagdollStrength = 0f;
        }
    }

    [TlClip("SA/Event Marker")]
    public struct TimelineActionMarkerClip
    {
        [System.ComponentModel.Description("Unsigned event number sent when playback crosses the start of this clip forward.")]
        public uint EventId;
        [System.ComponentModel.Description("32-bit tag mask sent with this event.")]
        public uint TagMask;
        [System.ComponentModel.Description("Number sent with the event. The receiving system determines its units.")]
        public float ScalarValue;
    }

    public struct TimelineActionEvent
    {
        public uint EventId;
        public uint TagMask;
        public float ScalarValue;
        public bool Valid;
    }

    [TlKind(Accepts = KindEntries.Pulses, Mode = KindMode.Each)]
    public struct TimelineActionMarkerKind
    {
        public static void Apply(in TimelineActionEvent value, ref TimelineActionMarkerState state)
        {
            if (!value.Valid)
                return;
            state.LastEventId = value.EventId;
            state.LastTagMask = value.TagMask;
            state.LastScalar = value.ScalarValue;
            state.FiredCount++;
        }
    }

    [TlState]
    public partial struct TimelineActionMarkerState
    {
        public uint LastEventId;
        public uint LastTagMask;
        public float LastScalar;
        public uint FiredCount;
        public uint ConsumedCount;

        public bool TryConsume()
        {
            if (ConsumedCount == FiredCount)
                return false;
            ConsumedCount = FiredCount;
            return true;
        }
    }

    public struct TimelineActionMarkerTrack : ITlTrack<TimelineActionMarkerClip>
    {
        [Pulse(typeof(TimelineActionMarkerKind), On = ClipEvent.Start)]
        public static TimelineActionEvent EmitState(in TlFrame<TimelineActionMarkerClip> frame) =>
            new TimelineActionEvent
            {
                EventId = frame.Clip.EventId,
                TagMask = frame.Clip.TagMask,
                ScalarValue = frame.Clip.ScalarValue,
                Valid = frame.Direction > 0
            };

        public static void OnClipStart(in TlFrame<TimelineActionMarkerClip> frame, ref Events<TimelineActionEvent> events)
        {
            if (frame.Direction > 0)
            {
                events.Raise(new TimelineActionEvent
                {
                    EventId = frame.Clip.EventId,
                    TagMask = frame.Clip.TagMask,
                    ScalarValue = frame.Clip.ScalarValue
                });
            }
        }
    }

    [TlClip("SA/Motion Control")]
    public struct TimelineMotionControlClip
    {
        [System.ComponentModel.Description("32-bit mask of tags a matching pose must have. Zero requires none.")]
        public uint RequiredTags;
        [System.ComponentModel.Description("32-bit mask of tags to exclude. Zero excludes none.")]
        public uint ForbiddenTags;
        [System.ComponentModel.Description("Suspend automatic pose selection while this clip is active.")]
        public bool PauseMotionMatching;
        [System.ComponentModel.Description("Full body action influence from 0 to 1. Zero removes the action's influence.")]
        [System.ComponentModel.DefaultValue(1f)]
        public float FullBodyActionWeight;
        [System.ComponentModel.Description("Action weight multiplier from 0 to 1 over this clip.")]
        public TlCurve ActionCurve;
        [System.ComponentModel.Description("Multiply Full Body Action Weight by the Action Curve. A flat zero curve removes its influence.")]
        public bool UseActionCurve;
    }

    public struct MotionControlSample
    {
        public uint RequiredTags;
        public uint ForbiddenTags;
        public bool PauseMotionMatching;
        public float FullBodyActionWeight;
    }

    public struct TimelineMotionControlTrack : ITlTrack<TimelineMotionControlClip>
    {
        [Feeds(typeof(TimelineMotionControlKind))]
        public static MotionControlSample Evaluate(in TlFrame<TimelineMotionControlClip> frame) => SampleOf(frame.Clip, frame.Progress);

        public static MotionControlSample SampleOf(in TimelineMotionControlClip clip, float progress)
        {
            var curve = clip.UseActionCurve ? math.saturate(clip.ActionCurve.Evaluate(progress)) : 1f;
            return new MotionControlSample
            {
                RequiredTags = clip.RequiredTags,
                ForbiddenTags = clip.ForbiddenTags,
                PauseMotionMatching = clip.PauseMotionMatching,
                FullBodyActionWeight = math.saturate(clip.FullBodyActionWeight) * curve
            };
        }
    }

    [TlKind]
    public struct TimelineMotionControlKind
    {
        public static void Combine(ref MotionControlSample total, in MotionControlSample next)
        {
            total.RequiredTags |= next.RequiredTags;
            total.ForbiddenTags |= next.ForbiddenTags;
            total.PauseMotionMatching |= next.PauseMotionMatching;
            total.FullBodyActionWeight = math.max(total.FullBodyActionWeight, next.FullBodyActionWeight);
        }

        public static void Apply(in MotionControlSample value, ref TimelineMotionControlState state)
        {
            state.RequiredTags = value.RequiredTags;
            state.ForbiddenTags = value.ForbiddenTags;
            state.PauseMotionMatching = value.PauseMotionMatching;
            state.FullBodyActionWeight = math.saturate(value.FullBodyActionWeight);
            state.Active = true;
            state.Version++;
        }

        public static void Idle(ref TimelineMotionControlState state)
        {
            if (!state.Active && state.RequiredTags == 0u && state.ForbiddenTags == 0u && !state.PauseMotionMatching && state.FullBodyActionWeight == 0f)
                return;
            state.RequiredTags = 0u;
            state.ForbiddenTags = 0u;
            state.PauseMotionMatching = false;
            state.FullBodyActionWeight = 0f;
            state.Active = false;
            state.Version++;
        }
    }

    [TlState]
    public partial struct TimelineMotionControlState
    {
        public uint RequiredTags;
        public uint ForbiddenTags;
        public bool PauseMotionMatching;
        public float FullBodyActionWeight;
        public bool Active;
        public uint Version;
        public uint ConsumedVersion;

        public bool TryConsume()
        {
            if (ConsumedVersion == Version)
                return false;
            ConsumedVersion = Version;
            return true;
        }
    }

    [TlClip("SA/Motion Warp")]
    public struct TimelineMotionWarpClip
    {
        [System.ComponentModel.Description("Target position in metres relative to the character when the warp starts.")]
        public float3 TargetLocalOffset;
        [System.ComponentModel.Description("Target rotation in degrees about the local X, Y and Z axes.")]
        public float3 TargetEulerDegrees;
        [System.ComponentModel.Description("Animation layer from 0 to 7 whose phase drives the warp.")]
        public byte WatchLayer;
        [System.ComponentModel.Description("Start warping at this animation phase from 0 to 1.")]
        public float StartPhase;
        [System.ComponentModel.Description("Finish warping at this animation phase from 0 to 1. Zero means the end.")]
        public float EndPhase;
        [System.ComponentModel.Description("Maximum movement in metres per simulation step. Zero removes the limit.")]
        public float MaxTranslationPerStep;
        [System.ComponentModel.Description("Move towards the target. Enable translation or rotation for the warp to take effect.")]
        public bool WarpTranslation;
        [System.ComponentModel.Description("Turn towards the target orientation during the warp window.")]
        public bool WarpRotation;
        [System.ComponentModel.Description("Keep the vertical component of the original movement.")]
        public bool PreserveVerticalOffset;
    }

    public struct MotionWarpSample
    {
        public float3 TargetLocalOffset;
        public float3 TargetEulerDegrees;
        public byte WatchLayer;
        public float StartPhase;
        public float EndPhase;
        public float MaxTranslationPerStep;
        public bool WarpTranslation;
        public bool WarpRotation;
        public bool PreserveVerticalOffset;
        public bool Active;
    }

    public struct TimelineMotionWarpTrack : ITlTrack<TimelineMotionWarpClip>
    {
        [Feeds(typeof(TimelineMotionWarpKind))]
        public static MotionWarpSample Evaluate(in TlFrame<TimelineMotionWarpClip> frame) => SampleOf(frame.Clip);

        public static MotionWarpSample SampleOf(in TimelineMotionWarpClip clip) => new MotionWarpSample
        {
            TargetLocalOffset = clip.TargetLocalOffset,
            TargetEulerDegrees = clip.TargetEulerDegrees,
            WatchLayer = clip.WatchLayer,
            StartPhase = math.saturate(clip.StartPhase),
            EndPhase = clip.EndPhase > 0f ? math.saturate(clip.EndPhase) : 1f,
            MaxTranslationPerStep = math.max(0f, clip.MaxTranslationPerStep),
            WarpTranslation = clip.WarpTranslation,
            WarpRotation = clip.WarpRotation,
            PreserveVerticalOffset = clip.PreserveVerticalOffset,
            Active = true
        };
    }

    [TlKind]
    public struct TimelineMotionWarpKind
    {
        public static void Combine(ref MotionWarpSample total, in MotionWarpSample next)
        {
            if (next.Active)
                total = next;
        }

        public static void Apply(in MotionWarpSample value, ref TimelineMotionWarpState state)
        {
            if (!state.Active && value.Active)
                state.YieldedToExternal = false;
            state.TargetLocalOffset = value.TargetLocalOffset;
            state.TargetEulerDegrees = value.TargetEulerDegrees;
            state.WatchLayer = value.WatchLayer;
            state.StartPhase = value.StartPhase;
            state.EndPhase = value.EndPhase;
            state.MaxTranslationPerStep = value.MaxTranslationPerStep;
            state.WarpTranslation = value.WarpTranslation;
            state.WarpRotation = value.WarpRotation;
            state.PreserveVerticalOffset = value.PreserveVerticalOffset;
            state.Active = value.Active;
            state.Version++;
        }

        public static void Idle(ref TimelineMotionWarpState state)
        {
            if (!state.Active)
                return;
            state.TargetLocalOffset = float3.zero;
            state.TargetEulerDegrees = float3.zero;
            state.WatchLayer = 0;
            state.StartPhase = 0f;
            state.EndPhase = 1f;
            state.MaxTranslationPerStep = 0f;
            state.WarpTranslation = false;
            state.WarpRotation = false;
            state.PreserveVerticalOffset = false;
            state.Active = false;
            state.YieldedToExternal = false;
            state.Version++;
        }
    }

    [TlState]
    public partial struct TimelineMotionWarpState
    {
        public float3 TargetLocalOffset;
        public float3 TargetEulerDegrees;
        public byte WatchLayer;
        public float StartPhase;
        public float EndPhase;
        public float MaxTranslationPerStep;
        public bool WarpTranslation;
        public bool WarpRotation;
        public bool PreserveVerticalOffset;
        public bool Active;
        public uint Version;
        public uint ConsumedVersion;
        public bool OwnsWarpTarget;
        public bool YieldedToExternal;
        public float3 AnchoredLocalOffset;
        public float3 AnchoredEulerDegrees;
        public byte AnchoredWatchLayer;
        public float3 LastAppliedPosition;
        public quaternion LastAppliedRotation;
        public byte LastAppliedLayer;
        public int LastAppliedClipIndex;

        public bool TryConsume()
        {
            if (ConsumedVersion == Version)
                return false;
            ConsumedVersion = Version;
            return true;
        }

        public bool NeedsWorldAnchor(in float3 localOffset, in float3 eulerDegrees, byte watchLayer) =>
            !OwnsWarpTarget
            || math.any(AnchoredLocalOffset != localOffset)
            || math.any(AnchoredEulerDegrees != eulerDegrees)
            || AnchoredWatchLayer != watchLayer;

        public bool StillOwnsTarget(in float3 curPos, in quaternion curRot, byte curLayer, int curClipIndex) =>
            OwnsWarpTarget
            && math.distancesq(curPos, LastAppliedPosition) <= 1e-8f
            && math.abs(math.dot(curRot.value, LastAppliedRotation.value)) >= 1f - 1e-5f
            && curLayer == LastAppliedLayer
            && curClipIndex == LastAppliedClipIndex;

        public void RecordApplied(
            in float3 localOffset,
            in float3 eulerDegrees,
            byte watchLayer,
            in float3 appliedPos,
            in quaternion appliedRot,
            int appliedClipIndex)
        {
            OwnsWarpTarget = true;
            YieldedToExternal = false;
            AnchoredLocalOffset = localOffset;
            AnchoredEulerDegrees = eulerDegrees;
            AnchoredWatchLayer = watchLayer;
            LastAppliedPosition = appliedPos;
            LastAppliedRotation = appliedRot;
            LastAppliedLayer = watchLayer;
            LastAppliedClipIndex = appliedClipIndex;
        }

        public void ClearOwnership()
        {
            OwnsWarpTarget = false;
            AnchoredLocalOffset = float3.zero;
            AnchoredEulerDegrees = float3.zero;
            AnchoredWatchLayer = 0;
            LastAppliedPosition = float3.zero;
            LastAppliedRotation = quaternion.identity;
            LastAppliedLayer = 0;
            LastAppliedClipIndex = -1;
        }

        public void YieldOwnership()
        {
            ClearOwnership();
            YieldedToExternal = true;
        }

        public bool TryReleaseWarpOwnership(in float3 curPos, in quaternion curRot, byte curLayer, int curClipIndex)
        {
            if (!OwnsWarpTarget)
                return false;
            var owned = StillOwnsTarget(curPos, curRot, curLayer, curClipIndex);
            ClearOwnership();
            return owned;
        }
    }
}
