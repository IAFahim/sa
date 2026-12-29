using SA.Animation;
using SA.Tl;
using Unity.Burst;
using Unity.Collections;
using Unity.Entities;
using Unity.Mathematics;
using Unity.Transforms;

namespace SA.Layers
{
    [BurstCompile]
    [UpdateInGroup(typeof(LayersSystemGroup))]
    [UpdateAfter(typeof(LayeredDirectorSystem))]
    public partial struct MotionWarpSystem : ISystem
    {
        BufferLookup<ClipAsset> clipLookup;
        ComponentLookup<TimeScale> scaleLookup;
        ComponentLookup<TimelineScrubState> scrubLookup;
        ComponentLookup<TimelineClip> timelineClipLookup;
        ComponentLookup<TimelineLayeredClip> timelineLayeredLookup;

        [BurstCompile]
        public void OnCreate(ref SystemState state)
        {
            clipLookup = state.GetBufferLookup<ClipAsset>(true);
            scaleLookup = state.GetComponentLookup<TimeScale>(true);
            scrubLookup = state.GetComponentLookup<TimelineScrubState>(true);
            timelineClipLookup = state.GetComponentLookup<TimelineClip>(true);
            timelineLayeredLookup = state.GetComponentLookup<TimelineLayeredClip>(true);
        }

        [BurstCompile]
        public void OnUpdate(ref SystemState state)
        {
            clipLookup.Update(ref state);
            scaleLookup.Update(ref state);
            scrubLookup.Update(ref state);
            timelineClipLookup.Update(ref state);
            timelineLayeredLookup.Update(ref state);
            state.Dependency = new MotionWarpJob
            {
                ClipLookup = clipLookup,
                ScaleLookup = scaleLookup,
                ScrubLookup = scrubLookup,
                TimelineClipLookup = timelineClipLookup,
                TimelineLayeredLookup = timelineLayeredLookup,
                DeltaTime = SystemAPI.Time.DeltaTime
            }.ScheduleParallel(state.Dependency);
        }

        [BurstCompile]
        [WithNone(typeof(RigCulled))]
        partial struct MotionWarpJob : IJobEntity
        {
            [ReadOnly] public BufferLookup<ClipAsset> ClipLookup;
            [ReadOnly] public ComponentLookup<TimeScale> ScaleLookup;
            [ReadOnly] public ComponentLookup<TimelineScrubState> ScrubLookup;
            [ReadOnly] public ComponentLookup<TimelineClip> TimelineClipLookup;
            [ReadOnly] public ComponentLookup<TimelineLayeredClip> TimelineLayeredLookup;
            public float DeltaTime;

            void Execute(Entity entity, ref LocalTransform transform, ref MotionWarpTarget warp, in DynamicBuffer<ClipState> states)
            {
                var idx = Playback.Find(states, warp.WatchLayer, warp.WatchClip);
                if (idx < 0)
                    return;

                var hasTlClip = TimelineClipLookup.HasComponent(entity);
                var tlState = hasTlClip ? TimelineClipLookup[entity] : default;
                var tlRestarts = hasTlClip ? tlState.AppliedRestarts : 0u;
                var hasLayered = TimelineLayeredLookup.HasComponent(entity) && warp.WatchLayer < LayerArbitration.LayerCount;
                var layeredSlot = hasLayered ? TimelineLayeredLookup[entity].Get(warp.WatchLayer) : default;
                var layeredRestarts = hasLayered ? layeredSlot.AppliedRestarts : 0u;
                var hasScrub = ScrubLookup.HasComponent(entity);
                var scrubState = hasScrub ? ScrubLookup[entity] : default;
                var scrubApplied = hasScrub ? scrubState.AppliedScrubs : 0u;

                var timelineRestarted =
                    (hasTlClip && warp.WatchLayer == 0
                        && tlRestarts != warp.LastTimelineClipRestart
                        && tlState.AppliedClipIndex == warp.WatchClip.Index)
                    || (hasLayered
                        && layeredRestarts != warp.LastLayeredSlotRestart
                        && layeredSlot.AppliedClipIndex == warp.WatchClip.Index);
                var scrubDiscontinuity = hasScrub
                    && ((scrubState.Scrubbing
                            && scrubState.ScrubbedLayer == warp.WatchLayer
                            && (scrubState.AppliedScrubs == 0u || scrubState.AppliedScrubClipIndex == warp.WatchClip.Index))
                        || (scrubApplied != warp.LastScrubApplied
                            && scrubState.AppliedScrubLayer == warp.WatchLayer
                            && scrubState.AppliedScrubClipIndex == warp.WatchClip.Index));

                var events = new WarpEvents
                {
                    BaseRestarts = tlRestarts,
                    LayerRestarts = layeredRestarts,
                    Scrubs = scrubApplied,
                    Restarted = timelineRestarted,
                    Scrubbed = scrubDiscontinuity
                };
                MotionWarpStep.Apply(entity, ref transform, ref warp, states, idx, ClipLookup, ScaleLookup, DeltaTime, events);
            }
        }
    }
}
