using Tl;
using Unity.Mathematics;

#if SA_TL_ECS && SA_TL_MOTION
using BlendModeType = SA.ClipMode;
#else
using BlendModeType = SA.Tl.AnimatorBlendMode;
#endif

namespace SA.Tl
{
#if (!SA_TL_ECS || !SA_TL_MOTION)
    public enum AnimatorBlendMode : byte { Override, Additive }
#endif

    [TlPresentation]
    [TlClip("SA/Scrub Clip")]
    public struct ScrubClip
    {
#if SA_TL_ECS && SA_TL_MOTION && SA_TL_ANIMATOR
        [System.ComponentModel.Description("Choose a non-legacy AnimationClip for a scene Animator and run Tools > SA > Bind Tl Animator Clips after changes. For a baked rig choose a clip from its animation packs.")]
#elif SA_TL_ECS && SA_TL_MOTION
        [System.ComponentModel.Description("Choose an animation from this character's Rig Authoring > Animation packs.")]
#elif SA_TL_ANIMATOR
        [System.ComponentModel.Description("Choose a non-legacy AnimationClip for a scene Animator and run Tools > SA > Bind Tl Animator Clips after changes.")]
#else
        [System.ComponentModel.Description("Install com.sa.unity for baked rigs or com.sa.unity.tl.animator for scene Animators to play this clip.")]
#endif
        public AnimationClipRef Clip;
#if SA_TL_ECS && SA_TL_MOTION && SA_TL_ANIMATOR
        [System.ComponentModel.Description("Use layer 0 for a scene Animator. Baked rigs support layers 0 to 7.")]
#elif SA_TL_ECS && SA_TL_MOTION
        [System.ComponentModel.Description("Animation layer from 0 to 7. Layer 0 is the base.")]
#elif SA_TL_ANIMATOR
        [System.ComponentModel.Description("Use layer 0 for a scene Animator.")]
#else
        [System.ComponentModel.Description("Animation layer from 0 to 7 when com.sa.unity is installed.")]
#endif
        public byte Layer;
#if SA_TL_ECS && SA_TL_MOTION && SA_TL_ANIMATOR
        [System.ComponentModel.Description("Use Override for a scene Animator. Baked rigs also support Additive.")]
#elif SA_TL_ECS && SA_TL_MOTION
        [System.ComponentModel.Description("Choose how this layer combines with the pose below it.")]
#elif SA_TL_ANIMATOR
        [System.ComponentModel.Description("Use Override for a scene Animator.")]
#else
        [System.ComponentModel.Description("Choose how this layer combines with the pose below it.")]
#endif
        public BlendModeType BlendMode;
        [System.ComponentModel.Description("Animation phase at the start, from 0 to 1.")]
        public float StartPhase;
        [System.ComponentModel.Description("Animation phase at the end, from 0 to 1. Two zero phases play the full animation.")]
        public float EndPhase;
        [System.ComponentModel.Description("Influence from 0 to 1. Set 1 for full effect or 0 to hide this animation.")]
        [System.ComponentModel.DefaultValue(1f)]
        public float Weight;
        [System.ComponentModel.Description("Weight multiplier from 0 to 1 over the duration of this clip.")]
        public TlCurve WeightCurve;
        [System.ComponentModel.Description("Multiply Weight by the Weight Curve. A flat zero curve hides the animation.")]
        public bool UseWeightCurve;
        [System.ComponentModel.Description("Hold the sampled pose while editing or scrubbing.")]
        public bool FreezeInEditAndScrub;
    }

    public struct ScrubSample
    {
        public AnimationClipRef Clip;
        public byte Layer;
        public BlendModeType BlendMode;
        public float NormalizedPhase;
        public float Weight;
        public bool Freeze;
        public bool Active;
    }

    public struct ScrubClipTrack : ITlTrack<ScrubClip>
    {
        [Feeds(typeof(ScrubClipKind))]
        public static ScrubSample Evaluate(in TlFrame<ScrubClip> frame) => SampleOf(frame.Clip, frame.Progress);

        public static bool CanSampleOnAnimator(in ScrubClip clip) =>
            clip.Layer == 0 && clip.BlendMode == BlendModeType.Override;

        public static ScrubSample SampleOf(in ScrubClip clip, float progress)
        {
            if (!clip.Clip.IsSet)
                return default;
            var baseWeight = math.saturate(clip.Weight);
            var curveWeight = clip.UseWeightCurve ? math.saturate(clip.WeightCurve.Evaluate(progress)) : 1f;
            var end = clip.EndPhase != 0f || clip.StartPhase != 0f ? clip.EndPhase : 1f;
            var phase = math.lerp(clip.StartPhase, end, math.saturate(progress));
            return new ScrubSample
            {
                Clip = clip.Clip,
                Layer = clip.Layer,
                BlendMode = clip.BlendMode,
                NormalizedPhase = phase,
                Weight = baseWeight * curveWeight,
                Freeze = clip.FreezeInEditAndScrub,
                Active = true
            };
        }
    }

    [TlKind]
    public struct ScrubClipKind
    {
        public static void Combine(ref ScrubSample total, in ScrubSample next)
        {
            if (!next.Active)
                return;
            if (!total.Active || next.Weight >= total.Weight)
                total = next;
        }

        public static void Apply(in ScrubSample sample, ref TimelineScrubState state)
        {
            if (!sample.Active)
                return;
            state.Clip = sample.Clip;
            state.Layer = sample.Layer;
            state.BlendMode = sample.BlendMode;
            state.NormalizedPhase = sample.NormalizedPhase;
            state.Weight = sample.Weight;
            state.Freeze = sample.Freeze;
            state.Active = true;
            state.Version++;
        }
    }

    [TlState]
    public partial struct TimelineScrubState
    {
        public AnimationClipRef Clip;
        public byte Layer;
        public BlendModeType BlendMode;
        public float NormalizedPhase;
        public float Weight;
        public bool Freeze;
        public bool Active;
        public uint Version;
        public uint AppliedVersion;
        public bool Scrubbing;
        public AnimationClipRef ScrubbedClip;
        public byte ScrubbedLayer;
#if SA_TL_ECS && SA_TL_MOTION
        public global::SA.Wrap SavedWrap;
#endif
        public float SavedSpeed;
        public float SavedWeight;
        public float SavedFade;
        public float SavedFadeRate;
        public bool HadPriorState;
        public uint AppliedScrubs;
        public byte AppliedScrubLayer;
        public ushort AppliedScrubClipIndex;
    }
}
