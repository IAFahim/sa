using UnityEngine;

namespace SA.Tl
{
    [ExecuteAlways, DisallowMultipleComponent, AddComponentMenu("Tl/SA/Play Clip")]
    public sealed class AnimatorPlayClip : AnimatorClipBinding<PlayClip>
    {
        protected override void ReleaseOtherBinding()
        {
            if (TryGetComponent<AnimatorScrubClip>(out var other))
                other.ResetState();
        }

        protected override void Apply(in PlayClip value, int tick, int within, int length)
        {
            var request = PlayClipTrack.RequestOf(value, true);
            var asset = Resolve(request.Clip);
            var seconds = within / 60d;
            if (asset != null && request.Loop && asset.length > 0)
                seconds %= asset.length;
            SamplePose(asset, seconds, 1f);
        }
    }
}
