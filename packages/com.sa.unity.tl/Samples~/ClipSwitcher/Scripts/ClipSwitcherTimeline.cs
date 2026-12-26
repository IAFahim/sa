using Tl;
using Unity.Entities;

namespace SA.Tl.ClipSwitcher
{
    public struct ClipSwitcherTimeline : IComponentData
    {
        public TlTimeline Timeline;
    }
}
