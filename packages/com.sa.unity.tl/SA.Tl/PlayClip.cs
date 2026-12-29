using System;
using Tl;
#if SA_TL_ECS && SA_TL_MOTION
using Unity.Entities;
#endif

[assembly: Tl.Unity.TlMenuEntries]

namespace SA.Tl
{
    [Serializable]
    public struct AnimationClipRef
    {
        public uint AssetX;
        public uint AssetY;
        public uint AssetZ;
        public uint AssetW;
        public long LocalId;
        public bool Loops;

        public bool IsSet => LocalId != 0;

        public bool Is(in AnimationClipRef other) =>
            LocalId == other.LocalId && AssetX == other.AssetX && AssetY == other.AssetY && AssetZ == other.AssetZ && AssetW == other.AssetW;
    }

    public enum ClipEnd : byte
    {
        AsClip,
        Loop,
        Hold,
    }

    [TlPresentation]
    [TlClip("SA/Play Clip")]
    public struct PlayClip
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
        [System.ComponentModel.Description("Baked rig transition time in seconds. 0 switches immediately. Scene Animators always switch immediately.")]
#elif SA_TL_ECS && SA_TL_MOTION
        [System.ComponentModel.Description("Transition time in seconds. 0 switches immediately.")]
#elif SA_TL_ANIMATOR
        [System.ComponentModel.Description("Unused on a scene Animator; scene Animators always switch immediately.")]
#else
        [System.ComponentModel.Description("Transition time in seconds when com.sa.unity is installed. 0 switches immediately.")]
#endif
        public float BlendSeconds;
        [System.ComponentModel.Description("Use the animation's Loop Time, loop continuously or hold the final pose.")]
        public ClipEnd End;
    }

    public struct PlayRequest
    {
        public AnimationClipRef Clip;
        public float BlendSeconds;
        public bool Loop;
        public bool UseSourceLoop;
    }

    public struct PlayClipTrack : ITlTrack<PlayClip>
    {
        [Pulse(typeof(PlayClipKind), On = ClipEvent.Start)]
        public static PlayRequest PlayAtClipStart(in TlFrame<PlayClip> frame) => RequestOf(frame.Clip, frame.Direction > 0);

        public static PlayRequest RequestOf(in PlayClip clip, bool forward) => new PlayRequest
        {
            Clip = forward ? clip.Clip : default,
            BlendSeconds = clip.BlendSeconds,
            Loop = clip.End == ClipEnd.Loop || clip.End == ClipEnd.AsClip && clip.Clip.Loops,
            UseSourceLoop = clip.End == ClipEnd.AsClip,
        };
    }

    [TlKind(Accepts = KindEntries.Pulses, Mode = KindMode.Each)]
    public struct PlayClipKind
    {
        public static void Apply(in PlayRequest request, ref TimelineClip timeline)
        {
            if (!request.Clip.IsSet)
                return;
            timeline.Clip = request.Clip;
            timeline.BlendSeconds = request.BlendSeconds;
            timeline.Loop = request.Loop;
            timeline.UseSourceLoop = request.UseSourceLoop;
            timeline.Requests++;
        }
    }

    [TlState]
    public partial struct TimelineClip
    {
        public AnimationClipRef Clip;
        public float BlendSeconds;
        public bool Loop;
        public bool UseSourceLoop;
        public uint Requests;
        public uint Played;
        public uint AppliedRestarts;
        public ushort AppliedClipIndex;
    }

#if SA_TL_ECS && SA_TL_MOTION
    [InternalBufferCapacity(0)]
    public struct ClipSource : IBufferElementData
    {
        public uint AssetX;
        public uint AssetY;
        public uint AssetZ;
        public uint AssetW;
        public long LocalId;
        public bool Loop;
        public bool HasLoopMetadata;

        public bool Is(in AnimationClipRef clip) =>
            clip.Is(new AnimationClipRef { AssetX = AssetX, AssetY = AssetY, AssetZ = AssetZ, AssetW = AssetW, LocalId = LocalId });
    }
#endif
}
