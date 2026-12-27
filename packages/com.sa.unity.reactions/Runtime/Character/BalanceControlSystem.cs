using System.Collections.Generic;
using SA.Balance;
using SA.Humanoid;
using Unity.Entities;
using Unity.Mathematics;
using Unity.Physics;
using Unity.Physics.Systems;
using Unity.Transforms;
using Float3 = SA.Motion.Numerics.Float3;
using MotionQuaternion = SA.Motion.Numerics.Quaternion;

namespace SA.Reactions
{
    [UpdateInGroup(typeof(BeforePhysicsSystemGroup))]
    [UpdateAfter(typeof(RagdollControlSystem))]
    public partial class BalanceControlSystem : SystemBase
    {
        const float ControllerStep = 1f / 60f;
        const float ContactDistance = 0.06f;
        const int ReadyTicks = 240;

        sealed class Runner
        {
            public BalanceParams Parameters = TunedParams.Tuned;
            public BalanceState State;
            public readonly RagdollBody[] BodyLinks = new RagdollBody[Roles.Count];
            public readonly quaternion[] CanonicalOffset = new quaternion[Roles.Count];
            public readonly BodyState[] Bodies = new BodyState[Roles.Count];
            public readonly FootContact[] Feet = new FootContact[2];
            public readonly BodyDrive[] Drives = new BodyDrive[Roles.Count];
            public readonly MotionQuaternion[] Targets = new MotionQuaternion[Roles.Count];
            public float Accumulator = ControllerStep;
            public bool Limp;
            public int Grounded;
        }

        readonly Dictionary<Entity, Runner> runners = new Dictionary<Entity, Runner>();
        readonly List<Entity> active = new List<Entity>();
        readonly List<Entity> retired = new List<Entity>();

        protected override void OnCreate()
        {
            RequireForUpdate<PhysicsWorldSingleton>();
        }

        protected override void OnStopRunning() => ReleaseRunners();

        protected override void OnDestroy() => ReleaseRunners();

        static MotionQuaternion Bind(int role) =>
            role == (int)Role.FootLeft || role == (int)Role.FootRight ? MotionQuaternion.AxisAngle(new Float3(1f, 0f, 0f), SA.Motion.Numerics.Scalar.Pi * 0.5f) : MotionQuaternion.Identity;

        protected override void OnUpdate()
        {
            var manager = EntityManager;
            var dt = SystemAPI.Time.DeltaTime;
            var world = SystemAPI.GetSingleton<PhysicsWorldSingleton>().PhysicsWorld;
            RetireRunners(manager);
            active.Clear();
            foreach (var (ragdoll, control, entity) in SystemAPI.Query<RefRO<Ragdoll>, RefRO<BalanceControl>>()
                .WithAll<RagdollBody>().WithEntityAccess())
            {
                if (ragdoll.ValueRO.Spawned == 1 && control.ValueRO.Enabled != 0)
                    active.Add(entity);
            }
            foreach (var rig in active)
                Control(manager, world, rig, dt);
        }

        void RetireRunners(EntityManager manager)
        {
            retired.Clear();
            foreach (var entry in runners)
            {
                if (IsCurrentRunner(manager, entry.Key, entry.Value))
                    continue;
                ReleaseRunner(manager, entry.Key, entry.Value);
                retired.Add(entry.Key);
            }
            foreach (var rig in retired)
                runners.Remove(rig);
        }

        void ReleaseRunners()
        {
            foreach (var entry in runners)
                ReleaseRunner(EntityManager, entry.Key, entry.Value);
            runners.Clear();
        }

        static bool IsCurrentRunner(EntityManager manager, Entity rig, Runner runner)
        {
            if (!manager.HasComponent<Ragdoll>(rig) || !manager.HasComponent<BalanceControl>(rig)
                || !manager.HasBuffer<RagdollBody>(rig) || manager.HasComponent<Disabled>(rig))
                return false;
            var ragdoll = manager.GetComponentData<Ragdoll>(rig);
            return ragdoll.Spawned == 1 && manager.GetComponentData<BalanceControl>(rig).Enabled != 0
                && ValidBodies(manager, manager.GetBuffer<RagdollBody>(rig, true), ragdoll.Mode, runner);
        }

        static bool ValidBodies(EntityManager manager, DynamicBuffer<RagdollBody> bodies, RagdollMode mode, Runner runner)
        {
            if (bodies.Length != Roles.Count)
                return false;
            for (var role = 0; role < Roles.Count; role++)
            {
                var link = bodies[role];
                if (link.ParentRole >= Roles.Count || !manager.HasComponent<LocalTransform>(link.Body))
                    return false;
                if (mode == RagdollMode.Tracking &&
                    (!manager.HasComponent<PhysicsVelocity>(link.Body) || !manager.HasComponent<PhysicsMass>(link.Body)))
                    return false;
                if (runner != null)
                {
                    var previous = runner.BodyLinks[role];
                    if (previous.Body != link.Body || previous.BoneIndex != link.BoneIndex || previous.ParentRole != link.ParentRole
                        || !manager.HasComponent<TorqueDrive>(link.Body))
                        return false;
                }
            }
            return true;
        }

        static void ReleaseRunner(EntityManager manager, Entity rig, Runner runner)
        {
            Release(manager, runner.BodyLinks);
            if (manager.HasComponent<BalanceControl>(rig))
                ResetBalance(manager, rig);
        }

        static void ResetBalance(EntityManager manager, Entity rig)
        {
            var control = manager.GetComponentData<BalanceControl>(rig);
            if (control.Ready == 0 && control.FootContacts == 0)
                return;
            control.Ready = 0;
            control.FootContacts = 0;
            manager.SetComponentData(rig, control);
        }

        void Control(EntityManager manager, PhysicsWorld world, Entity rig, float dt)
        {
            var ragdoll = manager.GetComponentData<Ragdoll>(rig);
            if (RagdollControlSystem.GetUpScaleIsUnsupported(manager, rig))
            {
                if (runners.TryGetValue(rig, out var suspended))
                {
                    suspended.Limp = true;
                    suspended.Grounded = 0;
                }
                ResetBalance(manager, rig);
                RagdollControlSystem.SuspendMotors(manager, rig);
                return;
            }
            if (!runners.TryGetValue(rig, out var runner))
            {
                var bodyBuffer = manager.GetBuffer<RagdollBody>(rig, true);
                if (!ValidBodies(manager, bodyBuffer, ragdoll.Mode, null))
                    return;
                runner = new Runner();
                for (var role = 0; role < Roles.Count; role++)
                    runner.BodyLinks[role] = bodyBuffer[role];
                for (var role = 0; role < Roles.Count; role++)
                {
                    var body = runner.BodyLinks[role].Body;
                    var rotation = manager.GetComponentData<LocalTransform>(body).Rotation;
                    var bind = Bind(role);
                    runner.CanonicalOffset[role] = math.mul(math.inverse(rotation), new quaternion(bind.X, bind.Y, bind.Z, bind.W));
                    if (!manager.HasComponent<TorqueDrive>(body))
                        manager.AddComponentData(body, new TorqueDrive());
                }
                runners[rig] = runner;
            }
            var bodies = runner.BodyLinks;
            if (ragdoll.Mode != RagdollMode.Tracking)
            {
                runner.Limp = true;
                runner.Grounded = 0;
                var limpControl = manager.GetComponentData<BalanceControl>(rig);
                limpControl.Ready = 0;
                manager.SetComponentData(rig, limpControl);
                Release(manager, bodies);
                return;
            }
            if (runner.Limp)
            {
                runner.Limp = false;
                runner.State = new BalanceState();
                runner.Accumulator = ControllerStep;
            }
            var feetOnGround = Contact(manager, world, bodies[(int)Role.FootLeft].Body, out _).Hit
                && Contact(manager, world, bodies[(int)Role.FootRight].Body, out _).Hit;
            runner.Grounded = feetOnGround ? runner.Grounded + 1 : 0;
            var control = manager.GetComponentData<BalanceControl>(rig);
            if (runner.Grounded < ReadyTicks)
            {
                control.Ready = 0;
                manager.SetComponentData(rig, control);
                Release(manager, bodies);
                return;
            }
            if (control.Ready == 0)
            {
                control.Ready = 1;
                manager.SetComponentData(rig, control);
                runner.State = new BalanceState();
                runner.Accumulator = ControllerStep;
            }
            runner.Accumulator += dt;
            if (runner.Accumulator >= ControllerStep)
            {
                runner.Accumulator = math.max(0f, runner.Accumulator - ControllerStep);
                Tick(manager, world, rig, bodies, runner, ref ragdoll);
                manager.SetComponentData(rig, ragdoll);
            }
            Apply(manager, bodies, runner);
        }

        static void Release(EntityManager manager, RagdollBody[] bodies)
        {
            for (var role = 0; role < bodies.Length; role++)
                if (manager.HasComponent<TorqueDrive>(bodies[role].Body))
                    manager.SetComponentData(bodies[role].Body, new TorqueDrive());
        }

        static void Tick(EntityManager manager, PhysicsWorld world, Entity rig, RagdollBody[] bodies, Runner runner, ref Ragdoll ragdoll)
        {
            for (var role = 0; role < Roles.Count; role++)
            {
                var body = bodies[role].Body;
                var transform = manager.GetComponentData<LocalTransform>(body);
                var velocity = manager.GetComponentData<PhysicsVelocity>(body);
                var mass = manager.GetComponentData<PhysicsMass>(body);
                var angular = math.rotate(math.mul(transform.Rotation, mass.InertiaOrientation), velocity.Angular);
                var center = transform.Position + math.rotate(transform.Rotation, mass.CenterOfMass);
                var canonical = math.mul(transform.Rotation, runner.CanonicalOffset[role]);
                runner.Bodies[role] = new BodyState
                {
                    Position = new Float3(center.x, center.y, center.z),
                    Rotation = new MotionQuaternion(canonical.value.x, canonical.value.y, canonical.value.z, canonical.value.w),
                    LinearVelocity = new Float3(velocity.Linear.x, velocity.Linear.y, velocity.Linear.z),
                    AngularVelocity = new Float3(angular.x, angular.y, angular.z),
                    InverseMass = mass.InverseMass
                };
                runner.Drives[role] = BodyDrive.Passive;
            }
            runner.Feet[0] = Contact(manager, world, bodies[(int)Role.FootLeft].Body, out var leftDistance);
            runner.Feet[1] = Contact(manager, world, bodies[(int)Role.FootRight].Body, out var rightDistance);
            if (!RagdollPose.Evaluate(manager, rig, out _, out var model))
                return;
            var origin = manager.GetComponentData<LocalToWorld>(rig);
            var originRotation = math.normalize(origin.Rotation);
            for (var role = 0; role < Roles.Count; role++)
            {
                var bone = bodies[role].BoneIndex;
                var target = bone >= 0 ? math.mul(math.mul(originRotation, model[bone]), runner.CanonicalOffset[role]) : quaternion.identity;
                runner.Targets[role] = new MotionQuaternion(target.value.x, target.value.y, target.value.z, target.value.w);
            }
            var input = new BalanceInput(runner.Targets, ControllerStep);
            var report = StandingController.Tick(in runner.Parameters, ref runner.State, runner.Bodies, runner.Feet, in input, runner.Drives);
            manager.SetComponentData(rig, new BalanceControl { Enabled = 1, Ready = 1, Decision = (byte)report.Decision, FootContacts = (byte)((runner.Feet[0].Hit ? 1 : 0) | (runner.Feet[1].Hit ? 2 : 0)), Margin = report.Margin, DistanceLeft = leftDistance, DistanceRight = rightDistance });
            if (report.Decision == Decision.Falling)
            {
                ragdoll.Mode = RagdollMode.Limp;
                ragdoll.Timer = 0f;
            }
        }

        static FootContact Contact(EntityManager manager, PhysicsWorld world, Entity foot, out float distance)
        {
            var transform = manager.GetComponentData<LocalTransform>(foot);
            var index = world.GetRigidBodyIndex(foot);
            var origin = transform.Position;
            var input = new RaycastInput
            {
                Start = origin + new float3(0f, 0.2f, 0f),
                End = origin - new float3(0f, 0.6f, 0f),
                Filter = new CollisionFilter { BelongsTo = 0xFFFFFFFFu, CollidesWith = ~2u, GroupIndex = 0 }
            };
            if (index < 0 || !world.CastRay(input, out var hit))
            {
                distance = index < 0 ? -1f : -2f;
                return new FootContact { Normal = new Float3(0f, 1f, 0f) };
            }
            var bottom = world.Bodies[index].CalculateAabb().Min.y;
            distance = bottom - hit.Position.y;
            return new FootContact
            {
                Hit = distance <= ContactDistance,
                Point = new Float3(origin.x, hit.Position.y, origin.z),
                Normal = new Float3(hit.SurfaceNormal.x, hit.SurfaceNormal.y, hit.SurfaceNormal.z)
            };
        }

        static void Apply(EntityManager manager, RagdollBody[] bodies, Runner runner)
        {
            for (var role = 0; role < Roles.Count; role++)
            {
                var drive = runner.Drives[role];
                var target = math.mul(new quaternion(drive.TargetWorld.X, drive.TargetWorld.Y, drive.TargetWorld.Z, drive.TargetWorld.W), math.inverse(runner.CanonicalOffset[role]));
                var parent = bodies[role].ParentRole;
                manager.SetComponentData(bodies[role].Body, new TorqueDrive
                {
                    Parent = parent >= 0 ? bodies[parent].Body : Entity.Null,
                    TargetWorld = math.normalizesafe(target),
                    Stiffness = drive.Stiffness,
                    Damping = drive.Damping,
                    MaxTorque = drive.MaxTorque
                });
            }
        }
    }
}
