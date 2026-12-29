using SA.Reactions;
using Tl;
using Unity.Burst;
using Unity.Entities;
using Unity.Mathematics;

[assembly: Tl.Unity.TlMenuEntries]

namespace SA.Tl
{
    [TlClip("SA/Foot IK Weight")]
    public struct TimelineFootIKClip
    {
        [System.ComponentModel.Description("Foot planting from 0 to 1 on the target's enabled Leg IK. Zero releases the feet while the clip plays.")]
        [System.ComponentModel.DefaultValue(1f)]
        public float Weight;
        [System.ComponentModel.Description("Foot planting multiplier over this clip, from 0 to 1.")]
        public TlCurve WeightCurve;
        [System.ComponentModel.Description("Multiply Weight by the Weight Curve. Set all keys to zero to release the feet.")]
        public bool UseWeightCurve;
    }

    public struct TimelineFootIKTrack : ITlTrack<TimelineFootIKClip>
    {
        [Feeds(typeof(TimelineFootIKKind))]
        public static float Evaluate(in TlFrame<TimelineFootIKClip> frame) => SampleOf(frame.Clip, frame.Progress);

        public static float SampleOf(in TimelineFootIKClip clip, float progress)
        {
            var curve = clip.UseWeightCurve ? clip.WeightCurve.Evaluate(progress) : 1f;
            return Unit(clip.Weight) * Unit(curve);
        }

        static float Unit(float value) => math.isfinite(value) ? math.saturate(value) : 0f;
    }

    [TlKind]
    public struct TimelineFootIKKind
    {
        public static void Combine(ref float total, in float next) => total = math.max(total, next);

        public static void Apply(in float value, ref TimelineFootIKState state)
        {
            state.Weight = value;
            state.Active = true;
        }

        public static void Idle(ref TimelineFootIKState state)
        {
            state.Active = false;
        }
    }

    [TlState]
    public partial struct TimelineFootIKState
    {
        public float Weight;
        public bool Active;
        internal float Prior;
        internal float Applied;
        internal bool OwnsWeight;
    }

    [BurstCompile]
    [RequireMatchingQueriesForUpdate]
    [UpdateInGroup(typeof(TlSimulationGroup), OrderLast = true)]
    public partial struct TimelineFootIKSystem : ISystem
    {
        [BurstCompile]
        public void OnUpdate(ref SystemState state)
        {
            foreach (var (sample, legs, entity) in SystemAPI.Query<RefRW<TimelineFootIKState>, RefRW<LegIK>>()
                .WithOptions(EntityQueryOptions.IncludeDisabledEntities | EntityQueryOptions.IgnoreComponentEnabledState).WithEntityAccess())
            {
                ref var control = ref sample.ValueRW;
                if (!control.Active && !control.OwnsWeight)
                    continue;
                if (SystemAPI.HasComponent<Disabled>(entity) || !SystemAPI.IsComponentEnabled<LegIK>(entity)
                    || !SystemAPI.HasBuffer<global::Tl.Unity.Playback>(entity))
                    control.Active = false;

                ref var weight = ref legs.ValueRW.Weight;
                if (control.Active)
                {
                    if (!control.OwnsWeight || weight != control.Applied)
                        control.Prior = weight;
                    weight = control.Weight;
                    control.Applied = weight;
                    control.OwnsWeight = true;
                }
                else if (control.OwnsWeight)
                {
                    if (weight == control.Applied)
                        weight = control.Prior;
                    control.OwnsWeight = false;
                }
            }
        }
    }
}
