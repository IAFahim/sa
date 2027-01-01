using NUnit.Framework;
using Unity.Core;
using Unity.Entities;
using Unity.Mathematics;
using Unity.Transforms;

namespace SA.IK.Tests
{
    public class IKTests
    {
        static Entity Node(EntityManager manager, Entity parent, float3 position)
        {
            var node = manager.CreateEntity(typeof(LocalTransform));
            manager.SetComponentData(node, LocalTransform.FromPosition(position));
            if (parent != Entity.Null)
                manager.AddComponentData(node, new Parent { Value = parent });
            return node;
        }

        static float4x4 Matrix(EntityManager manager, Entity node)
        {
            var result = float4x4.identity;
            while (node != Entity.Null)
            {
                result = math.mul(manager.GetComponentData<LocalTransform>(node).ToMatrix(), result);
                node = manager.HasComponent<Parent>(node) ? manager.GetComponentData<Parent>(node).Value : Entity.Null;
            }
            return result;
        }

        sealed class Character
        {
            public Entity Rig, Head, Upper, Middle, End, Look, Reach;
            public float3 Origin;

            public Entity[] Everything => new[] { Rig, Head, Upper, Middle, End, Look, Reach };
        }

        static Character Spawn(EntityManager manager, float3 origin)
        {
            var character = new Character { Origin = origin };
            character.Rig = Node(manager, Entity.Null, origin);
            character.Head = Node(manager, character.Rig, new float3(0, 3, 0));
            character.Upper = Node(manager, character.Rig, new float3(0, 2, 0));
            character.Middle = Node(manager, character.Upper, new float3(0, -1, 0));
            character.End = Node(manager, character.Middle, new float3(0, -1, 0));
            character.Look = Node(manager, Entity.Null, origin + new float3(2, 3, 0));
            character.Reach = Node(manager, Entity.Null, origin + new float3(0.5f, 0.6f, 0.2f));
            Constrain(manager, character);
            return character;
        }

        static void Constrain(EntityManager manager, Character character)
        {
            manager.AddComponent<CpuEngine>(character.Rig);
            manager.AddComponent<IKEnabled>(character.Rig);
            var bones = manager.AddBuffer<BoneEntity>(character.Rig);
            foreach (var bone in new[] { character.Head, character.Upper, character.Middle, character.End })
                bones.Add(new BoneEntity { Value = bone });
            manager.AddBuffer<LookAtConstraint>(character.Rig).Add(new LookAtConstraint
            {
                Bone = character.Head, Target = character.Look, Position = character.Origin + new float3(0, 3, -2),
                Forward = new float3(0, 0, 1), Weight = 1, MaxRadians = math.PI
            });
            manager.AddBuffer<TwoBoneConstraint>(character.Rig).Add(new TwoBoneConstraint
            {
                Upper = character.Upper, Middle = character.Middle, End = character.End, Target = character.Reach,
                Position = character.Origin + new float3(-0.4f, 0.7f, 0.3f),
                PolePosition = character.Origin + new float3(0, 1, 1), Weight = 1
            });
        }

        static void Solve(World world, SystemHandle system)
        {
            system.Update(world.Unmanaged);
            world.EntityManager.CompleteAllTrackedJobs();
        }

        static void AssertAims(EntityManager manager, Character character, float3 look, float3 reach)
        {
            var head = Matrix(manager, character.Head);
            Assert.Less(math.distance(head.c2.xyz, math.normalize(character.Origin + look - head.c3.xyz)), 1e-4f, "head");
            Assert.Less(math.distance(Matrix(manager, character.End).c3.xyz, character.Origin + reach), 1e-4f, "hand");
        }

        static readonly float3 LookStart = new float3(2, 3, 0), ReachStart = new float3(0.5f, 0.6f, 0.2f);
        static readonly float3 LookMoved = new float3(0, 3, 2), ReachMoved = new float3(0.3f, 0.5f, -0.4f);

        static void Move(EntityManager manager, Character character)
        {
            manager.SetComponentData(character.Look, LocalTransform.FromPosition(character.Origin + LookMoved));
            manager.SetComponentData(character.Reach, LocalTransform.FromPosition(character.Origin + ReachMoved));
        }

        [Test]
        public void DestroyingACharacterLeavesItsNeighborSolvingAndItsReplacementWorks()
        {
            using var world = new World("SA.IK.Destroy");
            var manager = world.EntityManager;
            var system = world.GetOrCreateSystem<IKSystem>();
            var first = Spawn(manager, float3.zero);
            var second = Spawn(manager, new float3(10, 0, 0));
            Solve(world, system);
            AssertAims(manager, first, LookStart, ReachStart);
            AssertAims(manager, second, LookStart, ReachStart);
            foreach (var entity in first.Everything)
                manager.DestroyEntity(entity);
            Move(manager, second);
            Solve(world, system);
            AssertAims(manager, second, LookMoved, ReachMoved);
            var replacement = Spawn(manager, float3.zero);
            Solve(world, system);
            AssertAims(manager, replacement, LookStart, ReachStart);
            AssertAims(manager, second, LookMoved, ReachMoved);
        }

        [Test]
        public void ARigRebuiltOverTheSameBonesSolvesThem()
        {
            using var world = new World("SA.IK.Rebuild");
            var manager = world.EntityManager;
            var system = world.GetOrCreateSystem<IKSystem>();
            var character = Spawn(manager, float3.zero);
            Solve(world, system);
            manager.DestroyEntity(character.Rig);
            Move(manager, character);
            character.Rig = Node(manager, Entity.Null, character.Origin);
            manager.SetComponentData(character.Head, new Parent { Value = character.Rig });
            manager.SetComponentData(character.Upper, new Parent { Value = character.Rig });
            Constrain(manager, character);
            Solve(world, system);
            AssertAims(manager, character, LookMoved, ReachMoved);
        }

        [Test]
        public void ADestroyedTargetFallsBackToTheStoredPoint()
        {
            using var world = new World("SA.IK.LostTarget");
            var manager = world.EntityManager;
            var system = world.GetOrCreateSystem<IKSystem>();
            var character = Spawn(manager, float3.zero);
            Solve(world, system);
            manager.DestroyEntity(character.Look);
            manager.DestroyEntity(character.Reach);
            Solve(world, system);
            AssertAims(manager, character, new float3(0, 3, -2), new float3(-0.4f, 0.7f, 0.3f));
        }

        [Test]
        public void HeadFollowsMovingTargetUnderRotatedParentAndYieldsToPhysics()
        {
            using var world = new World("SA.LookAt");
            var manager = world.EntityManager;
            var rig = Node(manager, Entity.Null, new float3(2, 0, 3));
            manager.SetComponentData(rig, LocalTransform.FromPositionRotation(new float3(2, 0, 3), quaternion.RotateY(math.PI / 2)));
            manager.AddComponent<CpuEngine>(rig);
            manager.AddComponent<IKEnabled>(rig);
            var head = Node(manager, rig, new float3(0, 1, 0));
            var target = Node(manager, Entity.Null, new float3(2, 1, 5));
            manager.AddBuffer<BoneEntity>(rig).Add(new BoneEntity { Value = head });
            manager.AddBuffer<LookAtConstraint>(rig).Add(new LookAtConstraint
            { Bone = head, Target = target, Forward = new float3(0, 0, 1), Weight = 1, MaxRadians = math.PI });
            var system = world.GetOrCreateSystem<IKSystem>();
            world.SetTime(new TimeData(0.02, 0.02f));
            system.Update(world.Unmanaged);
            manager.CompleteAllTrackedJobs();
            Assert.Less(math.distance(Matrix(manager, head).c2.xyz, new float3(0, 0, 1)), 1e-4f);
            manager.SetComponentData(target, LocalTransform.FromPosition(new float3(0, 1, 3)));
            system.Update(world.Unmanaged);
            manager.CompleteAllTrackedJobs();
            Assert.Less(math.distance(Matrix(manager, head).c2.xyz, new float3(-1, 0, 0)), 1e-4f);
            manager.AddComponent<ExternalPoseControl>(rig);
            var rotation = manager.GetComponentData<LocalTransform>(head).Rotation;
            manager.SetComponentData(target, LocalTransform.FromPosition(new float3(2, 4, 3)));
            system.Update(world.Unmanaged);
            manager.CompleteAllTrackedJobs();
            Assert.AreEqual(rotation, manager.GetComponentData<LocalTransform>(head).Rotation);
        }

        [Test]
        public void PhysicalControllersReceiveLookTargetsWithoutTeleportingBones()
        {
            using var world = new World("SA.IK.Targets");
            var manager = world.EntityManager;
            var rig = Node(manager, Entity.Null, float3.zero);
            manager.AddComponent<IKEnabled>(rig);
            manager.AddComponent<ExternalPoseControl>(rig);
            manager.AddComponentData(rig, new LocalToWorld { Value = float4x4.identity });
            var head = Node(manager, rig, new float3(0, 1, 0));
            var target = Node(manager, Entity.Null, new float3(2, 1, 0));
            manager.AddBuffer<BoneEntity>(rig).Add(new BoneEntity { Value = head });
            manager.AddBuffer<LookAtConstraint>(rig).Add(new LookAtConstraint
            { Bone = head, Target = target, Forward = new float3(0, 0, 1), Weight = 1, MaxRadians = math.PI });
            using var positions = new Unity.Collections.NativeArray<float3>(new[] { new float3(0, 1, 0) }, Unity.Collections.Allocator.Temp);
            using var rotations = new Unity.Collections.NativeArray<quaternion>(new[] { quaternion.identity }, Unity.Collections.Allocator.Temp);
            ModelConstraints.Apply(manager, rig, positions, rotations);
            Assert.Less(math.distance(math.rotate(rotations[0], new float3(0, 0, 1)), new float3(1, 0, 0)), 1e-4f);
            Assert.AreEqual(quaternion.identity, manager.GetComponentData<LocalTransform>(head).Rotation);
        }

        [Test]
        public void ReachTracksAnEntityTargetAndPreservesBoneLengths()
        {
            using var world = new World("SA.Reach");
            var manager = world.EntityManager;
            var rig = Node(manager, Entity.Null, float3.zero);
            manager.AddComponent<CpuEngine>(rig);
            manager.AddComponent<IKEnabled>(rig);
            var upper = Node(manager, rig, new float3(0, 2, 0));
            var middle = Node(manager, upper, new float3(0, -1, 0));
            var end = Node(manager, middle, new float3(0, -1, 0));
            var target = Node(manager, Entity.Null, new float3(0.5f, 0.6f, 0.2f));
            var bones = manager.AddBuffer<BoneEntity>(rig);
            bones.Add(new BoneEntity { Value = upper });
            bones.Add(new BoneEntity { Value = middle });
            bones.Add(new BoneEntity { Value = end });
            manager.AddBuffer<TwoBoneConstraint>(rig).Add(new TwoBoneConstraint
            { Upper = upper, Middle = middle, End = end, Target = target, PolePosition = new float3(0, 1, 1), Weight = 1 });
            var system = world.GetOrCreateSystem<IKSystem>();
            world.SetTime(new TimeData(0.02, 0.02f));
            system.Update(world.Unmanaged);
            manager.CompleteAllTrackedJobs();
            Assert.Less(math.distance(Matrix(manager, end).c3.xyz, new float3(0.5f, 0.6f, 0.2f)), 1e-4f);
            Assert.AreEqual(1f, math.distance(Matrix(manager, upper).c3.xyz, Matrix(manager, middle).c3.xyz), 1e-4f);
            Assert.AreEqual(1f, math.distance(Matrix(manager, middle).c3.xyz, Matrix(manager, end).c3.xyz), 1e-4f);
        }
    }
}
