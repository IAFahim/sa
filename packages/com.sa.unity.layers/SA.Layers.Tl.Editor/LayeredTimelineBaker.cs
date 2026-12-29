using SA.Tl;
using Unity.Entities;

namespace SA.Layers.Editor
{
    public sealed class LayeredTimelineBaker : Baker<LayeredCharacterAuthoring>
    {
        public override void Bake(LayeredCharacterAuthoring authoring)
        {
            if (!authoring.EnableTimelineDrivers)
                return;

            var entity = GetEntity(TransformUsageFlags.Dynamic);
            AddComponent(entity, new TimelineMotionControlState());
            AddComponent(entity, new TimelineMotionWarpState());
        }
    }
}
