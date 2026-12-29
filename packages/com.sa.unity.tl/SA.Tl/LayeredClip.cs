#if SA_TL_MOTION && (SA_TL_ECS || SA_TL_ANIMATOR)
using System;
using SA.Animation;
using Tl;
#if SA_TL_ECS
using LayerBlend = SA.ClipMode;
#else
using LayerBlend = SA.Animation.ClipMode;
#endif

[assembly: System.Runtime.CompilerServices.InternalsVisibleTo("SA.Tl.Animator.Motion")]

namespace SA.Tl
{
    [TlClip("SA/Play Layer")]
    public struct LayeredClip
    {
#if SA_TL_ANIMATOR
        [System.ComponentModel.Description("Assign a non-legacy scene animation and run Tools > SA > Bind Tl Animator Clips. For a baked rig choose an animation from its animation packs.")]
#else
        [System.ComponentModel.Description("Choose an animation from this character's Rig Authoring > Animation packs.")]
#endif
        public AnimationClipRef Clip;
        [System.ComponentModel.Description("Animation layer from 0 to 7. Layer 0 is the base.")]
        public byte Layer;
        [System.ComponentModel.Description("Choose how this layer combines with the pose below it.")]
        public LayerBlend BlendMode;
        [System.ComponentModel.Description("Choose which bones this layer affects. The mask must be available on the rig.")]
        public LayerMaskMode MaskMode;
        [System.ComponentModel.Description("Influence from 0 to 1. Set 1 for full effect or 0 to hide this animation.")]
        [System.ComponentModel.DefaultValue(1f)]
        public float Weight;
        [System.ComponentModel.Description("Transition time in seconds. 0 switches immediately.")]
        public float BlendSeconds;
        [System.ComponentModel.Description("Playback multiplier. Both 0 and 1 play at normal speed.")]
        public float Speed;
        [System.ComponentModel.Description("Use the animation's Loop Time, loop continuously or hold the final pose.")]
        public ClipEnd End;
        [System.ComponentModel.Description("Fade out this layer when the Timeline clip ends.")]
        public bool StopOnExit;
        [System.ComponentModel.Description("Keep the current cycle phase when switching looping animations.")]
        public bool Synced;
        [System.ComponentModel.Description("Swap left and right on a rig set up for mirroring.")]
        public bool Mirror;
    }

    public struct LayeredPlayRequest
    {
        public AnimationClipRef Clip;
        public byte Layer;
        public LayerBlend BlendMode;
        public LayerMaskMode MaskMode;
        public float Weight;
        public float BlendSeconds;
        public float Speed;
        public bool Loop;
        public bool UseSourceLoop;
        public bool StopRequested;
        public bool Synced;
        public bool Mirror;
        public ushort TrackIndex;
        public bool Valid;

        internal readonly byte BlendModeValue => (byte)BlendMode;
    }

    public struct LayeredClipTrack : ITlTrack<LayeredClip>
    {
        [Pulse(typeof(LayeredPlayKind), On = ClipEvent.Start)]
        public static LayeredPlayRequest PlayAtStart(in TlFrame<LayeredClip> frame) =>
            PlayRequestOf(frame.Clip, frame.Direction > 0, frame.TrackIndex);

        [Pulse(typeof(LayeredPlayKind), On = ClipEvent.End)]
        public static LayeredPlayRequest StopAtEnd(in TlFrame<LayeredClip> frame) =>
            StopRequestOf(frame.Clip, frame.Direction > 0, frame.TrackIndex);

        public static LayeredPlayRequest PlayRequestOf(in LayeredClip clip, bool forward, ushort trackIndex = 0)
        {
            if (!forward || !clip.Clip.IsSet)
                return default;
            return new LayeredPlayRequest
            {
                Clip = clip.Clip,
                Layer = clip.Layer,
                BlendMode = clip.BlendMode,
                MaskMode = clip.MaskMode,
                Weight = clip.Weight <= 0f ? 0f : (clip.Weight >= 1f ? 1f : clip.Weight),
                BlendSeconds = clip.BlendSeconds,
                Speed = clip.Speed != 0f ? clip.Speed : 1f,
                Loop = clip.End == ClipEnd.Loop || (clip.End == ClipEnd.AsClip && clip.Clip.Loops),
                UseSourceLoop = clip.End == ClipEnd.AsClip,
                StopRequested = false,
                Synced = clip.Synced,
                Mirror = clip.Mirror,
                TrackIndex = trackIndex,
                Valid = true
            };
        }

        public static LayeredPlayRequest StopRequestOf(in LayeredClip clip, bool forward, ushort trackIndex = 0)
        {
            if (!forward || !clip.StopOnExit)
                return default;
            return new LayeredPlayRequest
            {
                Clip = clip.Clip,
                Layer = clip.Layer,
                BlendSeconds = clip.BlendSeconds,
                StopRequested = true,
                TrackIndex = trackIndex,
                Valid = true
            };
        }
    }

    [Serializable]
    public struct LayerSlotRequest
    {
        public AnimationClipRef Clip;
        public AnimationClipRef ActiveClip;
        public ushort ActiveTrackIndex;
        public LayerBlend BlendMode;
        public LayerMaskMode MaskMode;
        public float Weight;
        public float BlendSeconds;
        public float Speed;
        public bool Loop;
        public bool UseSourceLoop;
        public bool StopRequested;
        public bool Synced;
        public bool Mirror;
        public uint Requests;
        public uint Played;
        public uint AppliedRestarts;
        public ushort AppliedClipIndex;
    }

    [TlKind(Accepts = KindEntries.Pulses, Mode = KindMode.Each)]
    public struct LayeredPlayKind
    {
        public static void Apply(in LayeredPlayRequest request, ref TimelineLayeredClip state)
        {
            if (!request.Valid || request.Layer >= LayerArbitration.LayerCount)
                return;
            var current = state.Get(request.Layer);
            if (request.StopRequested)
            {
                if (current.ActiveTrackIndex != request.TrackIndex)
                    return;
                if (request.Clip.IsSet && !current.ActiveClip.Is(request.Clip))
                    return;
                current.Clip = default;
                current.ActiveClip = default;
                current.BlendSeconds = request.BlendSeconds;
                current.StopRequested = true;
                current.Requests++;
                state.Set(request.Layer, current);
                return;
            }
            current.Clip = request.Clip;
            current.ActiveClip = request.Clip;
            current.ActiveTrackIndex = request.TrackIndex;
            current.BlendMode = request.BlendMode;
            current.MaskMode = request.MaskMode;
            current.Weight = request.Weight;
            current.BlendSeconds = request.BlendSeconds;
            current.Speed = request.Speed != 0f ? request.Speed : 1f;
            current.Loop = request.Loop;
            current.UseSourceLoop = request.UseSourceLoop;
            current.StopRequested = false;
            current.Synced = request.Synced;
            current.Mirror = request.Mirror;
            current.Requests++;
            state.Set(request.Layer, current);
        }
    }

    [TlState]
    public partial struct TimelineLayeredClip
    {
        public LayerSlotRequest Slot0;
        public LayerSlotRequest Slot1;
        public LayerSlotRequest Slot2;
        public LayerSlotRequest Slot3;
        public LayerSlotRequest Slot4;
        public LayerSlotRequest Slot5;
        public LayerSlotRequest Slot6;
        public LayerSlotRequest Slot7;

        public LayerSlotRequest Get(int layer)
        {
            switch (layer)
            {
                case 0: return Slot0;
                case 1: return Slot1;
                case 2: return Slot2;
                case 3: return Slot3;
                case 4: return Slot4;
                case 5: return Slot5;
                case 6: return Slot6;
                case 7: return Slot7;
                default: return default;
            }
        }

        public void Set(int layer, in LayerSlotRequest value)
        {
            switch (layer)
            {
                case 0: Slot0 = value; break;
                case 1: Slot1 = value; break;
                case 2: Slot2 = value; break;
                case 3: Slot3 = value; break;
                case 4: Slot4 = value; break;
                case 5: Slot5 = value; break;
                case 6: Slot6 = value; break;
                case 7: Slot7 = value; break;
            }
        }
    }
}
#endif
