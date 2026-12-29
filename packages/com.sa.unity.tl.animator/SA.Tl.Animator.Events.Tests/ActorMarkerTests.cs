using System.Collections.Generic;
using NUnit.Framework;
using Tl.Generated;
using Tl.Unity;
using UnityEngine;
using UnityEngine.Playables;
using UnityEngine.Timeline;

namespace SA.Tl.Tests
{
    public sealed class ActorMarkerTests
    {
        [Test]
        public void ForwardCrossingsReachEachListenerOnceAndReplayStaysSilent()
        {
            var timeline = ScriptableObject.CreateInstance<TimelineAsset>();
            var host = new GameObject("Cues");
            var actor = new GameObject("Character");
            try
            {
                var player = host.AddComponent<PlayableDirector>();
                player.playOnAwake = false;
                player.timeUpdateMode = DirectorUpdateMode.Manual;
                var receiver = actor.AddComponent<ActorEventMarker>();
#if UNITY_EDITOR
                var persistent = actor.AddComponent<MarkerListener>();
                UnityEditor.Events.UnityEventTools.AddPersistentListener<uint, uint, float>(receiver.OnMarker, persistent.Receive);
                Assert.That(receiver.OnMarker.GetPersistentEventCount(), Is.EqualTo(1));
#endif
                var observed = new List<(uint, uint, float)>();
                receiver.OnMarker.AddListener((id, mask, value) => observed.Add((id, mask, value)));
                var other = host.AddComponent<ActorEventMarker>();
                var local = 0;
                other.OnMarker.AddListener((id, mask, value) => local++);
                void Add(double start, uint id)
                {
                    var track = timeline.CreateTrack<TlTrack>(null, id.ToString());
                    track.Template = new SA_Tl_TimelineActionMarkerClip_TlData();
                    var item = track.CreateClip<TlClip>();
                    item.start = start;
                    item.duration = 1;
                    ((TlClip)item.asset).Data = new SA_Tl_TimelineActionMarkerClip_TlData
                    {
                        EventId = id, TagMask = 0x80000001u, ScalarValue = -2.25f
                    };
                    player.SetGenericBinding(track, actor);
                }
                Add(0.25, 9);
                Add(0.5, 10);
                Add(0.5, 11);
                player.playableAsset = timeline;
                player.time = 0.375;
                var director = host.AddComponent<TlDirector>();
                director.Bind(other);
                director.Seek(0.375);
                Assert.That(director.BindingError, Is.Null);
                Assert.That(director.Tick, Is.GreaterThan(0));
                Assert.That(observed, Is.Empty);
                director.Seek(0.75);
                Assert.That(director.Tick, Is.GreaterThan(0));
                director.Seek(0.75);
                Assert.That(observed, Is.EquivalentTo(new[] { (10u, 0x80000001u, -2.25f), (11u, 0x80000001u, -2.25f) }));
                director.Seek(0.25);
                Assert.That(observed.Count, Is.EqualTo(2));
                director.Seek(0);
                director.Seek(0.125);
                var begin = System.GC.GetAllocatedBytesForCurrentThread();
                for (var tick = 9; tick <= 23; tick++)
                    director.Seek(tick / 60d);
                var allocated = System.GC.GetAllocatedBytesForCurrentThread() - begin;
                Assert.That(allocated, Is.Zero, "Warmed director ticks, including the marker and its listeners.");
                Assert.That(observed[2], Is.EqualTo((9u, 0x80000001u, -2.25f)));
                Assert.That(observed.Count, Is.EqualTo(3));
#if UNITY_EDITOR
                Assert.That(persistent.EventId, Is.EqualTo(9u));
                Assert.That(persistent.TagMask, Is.EqualTo(0x80000001u));
                Assert.That(persistent.ScalarValue, Is.EqualTo(-2.25f));
#endif
                Assert.That(local, Is.Zero);
                receiver.enabled = false;
                director.Seek(0.75);
                receiver.enabled = true;
                director.Seek(0.875);
                Assert.That(observed.Count, Is.EqualTo(3));
                Object.DestroyImmediate(actor);
                director.Seek(0);
                director.Seek(0.875);
                Assert.That(observed.Count, Is.EqualTo(3));
                Assert.That(local, Is.Zero);
                director.Stop();
            }
            finally
            {
                Object.DestroyImmediate(host);
                if (actor != null)
                    Object.DestroyImmediate(actor);
                Object.DestroyImmediate(timeline);
            }
        }
    }
}
