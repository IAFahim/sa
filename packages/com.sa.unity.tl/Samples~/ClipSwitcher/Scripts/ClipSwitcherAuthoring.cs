using Tl;
using Unity.Entities;
using UnityEngine;
using UnityEngine.Timeline;

namespace SA.Tl.ClipSwitcher
{
    public sealed class ClipSwitcherAuthoring : MonoBehaviour
    {
        [Tooltip("The timeline the Play timeline button starts again. Use the one on this object's Playable Director.")]
        public TimelineAsset Timeline;
    }

    public sealed class ClipSwitcherBaker : Baker<ClipSwitcherAuthoring>
    {
        public override void Bake(ClipSwitcherAuthoring authoring)
        {
            if (authoring.Timeline == null)
                return;
            AddComponent(GetEntity(TransformUsageFlags.Dynamic), new ClipSwitcherTimeline { Timeline = TlBaking.GetTimeline(this, authoring.Timeline) });
        }
    }
}
