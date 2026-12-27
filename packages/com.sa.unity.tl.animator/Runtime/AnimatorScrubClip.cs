using UnityEngine;

namespace SA.Tl
{
    [ExecuteAlways, DisallowMultipleComponent, AddComponentMenu("Tl/SA/Scrub Clip")]
    public sealed class AnimatorScrubClip : AnimatorClipBinding<ScrubClip>
    {
        protected override void ReleaseOtherBinding()
        {
            if (TryGetComponent<AnimatorPlayClip>(out var other))
                other.ResetState();
        }

        protected override void Apply(in ScrubClip value, int tick, int within, int length)
        {
            if (value.Layer != 0 || (byte)value.BlendMode != 0)
            {
                UnsupportedLayer();
                return;
            }
            var sample = ScrubClipTrack.SampleOf(value, within / (float)Mathf.Max(1, length - 1));
            var asset = Resolve(sample.Clip);
            SamplePose(asset, asset != null ? asset.length * sample.NormalizedPhase : 0d, sample.Weight);
        }
    }
}
