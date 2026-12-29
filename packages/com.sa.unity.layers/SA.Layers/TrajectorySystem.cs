using System;
using SA.Animation;
using SA.Motion.Numerics;
using Unity.Burst;
using Unity.Collections;
using Unity.Entities;
using Unity.Mathematics;
using Unity.Transforms;

namespace SA.Layers
{
    [BurstCompile]
    [UpdateInGroup(typeof(LayersSystemGroup), OrderFirst = true)]
    public partial struct TrajectorySystem : ISystem
    {
        ComponentLookup<MotionDatabaseRef> dbLookup;

        [BurstCompile]
        public void OnCreate(ref SystemState state)
        {
            dbLookup = state.GetComponentLookup<MotionDatabaseRef>(true);
        }

        [BurstCompile]
        public void OnUpdate(ref SystemState state)
        {
            dbLookup.Update(ref state);
            var dt = math.clamp(SystemAPI.Time.DeltaTime, 0f, 0.1f);
            state.Dependency = new TrajectoryJob
            {
                DeltaTime = dt,
                DbLookup = dbLookup
            }.ScheduleParallel(state.Dependency);
        }

        [BurstCompile]
        [WithNone(typeof(RigCulled))]
        partial struct TrajectoryJob : IJobEntity
        {
            public float DeltaTime;
            [ReadOnly] public ComponentLookup<MotionDatabaseRef> DbLookup;

            void Execute(Entity entity, in LocalTransform transform, ref MotionBlackboard board)
            {
                var desiredDir = board.MoveInput;
                var dirSq = math.lengthsq(desiredDir);
                var normDir = dirSq > 1e-6f ? math.normalize(desiredDir) : float2.zero;
                var targetVel = normDir * math.max(0f, board.DesiredSpeed);
                var halfLife = board.HalfLifeSeconds > 1e-4f ? board.HalfLifeSeconds : 0.16f;

                var vx = board.PlanarVelocity.x;
                var vz = board.PlanarVelocity.y;
                var rvx = board.VelocityRate.x;
                var rvz = board.VelocityRate.y;
                TrajectoryMath.CriticallyDampedSpring(ref vx, ref rvx, targetVel.x, halfLife, DeltaTime);
                TrajectoryMath.CriticallyDampedSpring(ref vz, ref rvz, targetVel.y, halfLife, DeltaTime);
                board.PlanarVelocity = new float2(vx, vz);
                board.VelocityRate = new float2(rvx, rvz);

                var facing = board.FacingRadians;
                var facingRate = board.FacingRate;
                TrajectoryMath.CriticallyDampedSpringAngle(ref facing, ref facingRate, board.DesiredFacingRadians, halfLife, DeltaTime);
                board.FacingRadians = facing;
                board.FacingRate = facingRate;

                board.TurnAngleRadians = TrajectoryMath.ComputeTurnAngle(
                    TrajectoryMath.PlanarDirection(facing),
                    new Float2(normDir.x, normDir.y),
                    facing);

                var input = new TrajectoryInput
                {
                    CurrentPosition = new Float3(transform.Position.x, transform.Position.y, transform.Position.z),
                    CurrentVelocity = new Float2(vx, vz),
                    DesiredInputDirection = new Float2(normDir.x, normDir.y),
                    DesiredSpeed = math.max(0f, board.DesiredSpeed),
                    CurrentFacingRadians = facing,
                    DesiredFacingRadians = board.DesiredFacingRadians,
                    HalfLifeSeconds = halfLife,
                    DeltaSeconds = DeltaTime
                };

                var horizons = MotionDatabaseBuilder.DefaultHorizons;
                if (DbLookup.TryGetComponent(entity, out var dbRef) && dbRef.Value.IsCreated)
                    horizons = MotionDatabaseBuilder.ResolveHorizons(dbRef.Value.Value.Horizons);

                Span<float> offsets = stackalloc float[3];
                offsets[0] = horizons.x;
                offsets[1] = horizons.y;
                offsets[2] = horizons.z;
                Span<TrajectoryPoint> predicted = stackalloc TrajectoryPoint[3];
                TrajectoryMath.PredictFuture(input, offsets, predicted);
                board.HorizonNear = predicted[0];
                board.HorizonMid = predicted[1];
                board.HorizonFar = predicted[2];

                var contact = FootPhase.EvaluateContact(new FootCycleInput
                {
                    CyclePhase = board.CyclePhase,
                    LeftContactWeight = board.LeftContactWeight,
                    RightContactWeight = board.RightContactWeight,
                    LeftPlantThreshold = 0.5f,
                    RightPlantThreshold = 0.5f
                });
                board.Stance = contact.Stance;
            }
        }
    }
}
