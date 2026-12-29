using System;
using System.Runtime.InteropServices;
using Tl;
using Tl.Unity;
using UnityEngine;

namespace SA.Tl
{
    [ExecuteAlways, DisallowMultipleComponent, AddComponentMenu("Tl/SA/Play Clip")]
    public sealed class AnimatorPlayClip : AnimatorClipBinding<PlayClip>, ITlPresentationSampler
    {
        protected override void ReleaseOtherBinding()
        {
            if (TryGetComponent<AnimatorScrubClip>(out var other))
                other.ResetState();
        }

        protected override void Apply(in PlayClip value, int tick, int within, int length) =>
            Show(value, within / (double)TickRate);

        void ITlPresentationSampler.SamplePresentation(in PresentationSample sample, ReadOnlySpan<byte> payload)
        {
            var value = MemoryMarshal.Read<PlayClip>(payload);
            Show(value, sample.Seconds);
        }

        void Show(in PlayClip value, double seconds)
        {
            var request = PlayClipTrack.RequestOf(value, true);
            var asset = Resolve(request.Clip);
            var length = asset != null ? asset.length : 0f;
            if (request.Loop && length > 0)
                seconds %= length;
            SamplePose(asset, seconds, 1f, length);
        }
    }
}
