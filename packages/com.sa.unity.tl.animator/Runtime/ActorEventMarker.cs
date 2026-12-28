using System;
using Tl;
using Tl.Unity;
using UnityEngine;
using UnityEngine.Events;
using UnityEngine.Playables;

namespace SA.Tl
{
    [ExecuteAlways, DisallowMultipleComponent, AddComponentMenu("Tl/SA/Event Marker")]
    public sealed class ActorEventMarker : TlBinding<TimelineActionMarkerClip>, ITlTickEnd
    {
        [Tooltip("Dynamic arguments are the unsigned event ID, unsigned tag mask and scalar value.")]
        public UnityEvent<uint, uint, float> OnMarker = new UnityEvent<uint, uint, float>();

        TlDirector owner;
        PlayableDirector player;
        uint tickRate;
        int skipThrough = -1;

        public override ITlTickEnd TickEnd => this;

        public bool TryBeginTicks(TlDirector director, uint rate)
        {
            if (owner != null && owner != director)
                return false;
            owner = director;
            tickRate = rate;
            player = director.GetComponent<PlayableDirector>();
            skipThrough = player.time > 0 ? (int)Math.Round(player.time * rate) : -1;
            return true;
        }

        protected override void Apply(in TimelineActionMarkerClip value, int tick, int within, int length)
        {
            if (within != 0 || tick <= skipThrough || !Application.IsPlaying(gameObject))
                return;
            var frame = new Frame<TlNoSettings<TimelineActionMarkerClip>, TimelineActionMarkerClip>(
                default, value, (ushort)tick, (ushort)length, 0, 0, default);
            var pulse = TimelineActionMarkerTrack.EmitState(new TlFrame<TimelineActionMarkerClip>(frame));
            if (pulse.Valid)
                OnMarker.Invoke(pulse.EventId, pulse.TagMask, pulse.ScalarValue);
        }

        public void EndTick(TlDirector director, int tick, uint rate)
        {
            if (director == owner && tick >= skipThrough)
                skipThrough = -1;
        }

        public void ResetTicks(TlDirector director)
        {
            if (director == owner)
                skipThrough = (int)Math.Round(player.time * tickRate);
        }

        public void ReleaseTicks(TlDirector director)
        {
            if (director != owner)
                return;
            owner = null;
            player = null;
            ResetState();
        }

        public override void ResetState() => skipThrough = -1;
    }
}
