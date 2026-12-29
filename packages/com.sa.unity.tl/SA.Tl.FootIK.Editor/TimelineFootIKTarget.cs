using System;
using SA.Reactions;
using Tl.Unity;
using Tl.Unity.Editor;
using UnityEditor;
using UnityEngine;

namespace SA.Tl.Editor
{
    static class TimelineFootIKTarget
    {
        [InitializeOnLoadMethod]
        static void Register()
        {
            TlTargetTrackEditor.MissingComponent -= Missing;
            TlTargetTrackEditor.MissingComponent += Missing;
        }

        static Type Missing(TlTrack track, GameObject actor)
        {
            if (track.Template?.ClipType != typeof(TimelineFootIKClip) || actor.TryGetComponent<LegIKAuthoring>(out _))
                return null;
            return actor.TryGetComponent<RigAuthoring>(out var rig) && rig.FootIK ? null : typeof(LegIKAuthoring);
        }
    }
}
