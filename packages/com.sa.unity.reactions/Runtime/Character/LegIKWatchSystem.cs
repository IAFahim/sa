#if UNITY_EDITOR
using SA.Motion.Legs;
using SA.Motion.Unity;
using Unity.Collections;
using Unity.Entities;
using Unity.Mathematics;
using Unity.Transforms;
using UnityEditor;
using UnityEngine;

[assembly: System.Runtime.CompilerServices.InternalsVisibleTo("SA.Reactions.Tests")]

namespace SA.Reactions
{
    [UpdateInGroup(typeof(PresentationSystemGroup))]
    public partial struct LegIKWatchSystem : ISystem, ISystemStartStop
    {
        public const string ContactsKey = "SA.LegIK.Contacts";
        const float Gap = 0.5f;
        const float MarkerSize = 0.06f;

        enum Told : byte
        {
            Nothing,
            Warned,
            Working
        }

        struct Watch
        {
            public float Since;
            public float Seen;
            public Told Told;
            public uint Update;
        }

        NativeHashMap<Entity, Watch> watches;
        NativeList<Entity> tracked;
        ComponentLookup<Parent> parents;
        ComponentLookup<PostTransformMatrix> post;
        EntityQueryMask activeBones;
        uint update;

        internal int WatchCount => watches.Count;

        public void OnCreate(ref SystemState state)
        {
            activeBones = LegIKSystem.ActiveBones(ref state);
            parents = state.GetComponentLookup<Parent>(true);
            post = state.GetComponentLookup<PostTransformMatrix>(true);
            watches = new NativeHashMap<Entity, Watch>(16, Allocator.Persistent);
            tracked = new NativeList<Entity>(16, Allocator.Persistent);
            state.RequireForUpdate(SystemAPI.QueryBuilder().WithAll<LegIK, LegIKFoot>().Build());
        }

        public void OnStartRunning(ref SystemState state) { }

        public void OnStopRunning(ref SystemState state)
        {
            watches.Clear();
            tracked.Clear();
        }

        public void OnDestroy(ref SystemState state)
        {
            watches.Dispose();
            tracked.Dispose();
        }

        public void OnUpdate(ref SystemState state)
        {
            update++;
            var seen = 0;
            var manager = state.EntityManager;
            var now = (float)SystemAPI.Time.ElapsedTime;
            var contacts = EditorPrefs.GetBool(ContactsKey, true);
            manager.CompleteDependencyBeforeRO<LocalTransform>();
            manager.CompleteDependencyBeforeRO<LocalToWorld>();
            var transforms = SystemAPI.GetComponentLookup<LocalTransform>(true);
            var worlds = SystemAPI.GetComponentLookup<LocalToWorld>(true);
            var hierarchyReady = false;
            foreach (var (ik, feet, entity) in SystemAPI.Query<RefRO<LegIK>, DynamicBuffer<LegIKFoot>>().WithEntityAccess())
            {
                if (!transforms.HasComponent(entity) && !worlds.HasComponent(entity))
                    continue;
                var count = math.min(feet.Length, LegIKSystem.MaxLegs);
                var active = 0;
                var planted = false;
                for (var i = 0; i < count; i++)
                {
                    if (!LegIKSystem.Active(feet[i], activeBones))
                        continue;
                    active |= 1 << i;
                    if (feet[i].State.Planted == 0)
                        continue;
                    planted = true;
                    if (contacts)
                        Mark((Vector3)Conversions.ToUnity(feet[i].State.Anchor));
                }
                if (active == 0 && count > 0)
                    continue;
                seen++;
                if (!watches.TryGetValue(entity, out var watch))
                {
                    tracked.Add(entity);
                    watch.Since = now;
                }
                else if (active == 0 || now - watch.Seen > Gap || now < watch.Seen)
                    watch = new Watch { Since = now };
                watch.Update = update;
                watch.Seen = now;
                if (planted)
                {
                    watch.Since = now;
                    if (watch.Told != Told.Working)
                        Debug.Log("SA Leg IK on '" + Name(manager, entity) + "': feet are planted. Green crosses in the Scene view mark each planted foot (Tools > SA > Show Leg IK Contacts turns them off).");
                    watch.Told = Told.Working;
                }
                else if (active != 0 && watch.Told == Told.Nothing && now - watch.Since >= LegIKAdvice.Patience)
                {
                    var cause = Diagnose(ref state, entity, ik.ValueRO, feet, active, now - watch.Since, worlds, transforms, ref hierarchyReady);
                    if (cause != LegIKCause.Working)
                    {
                        Debug.LogWarning("SA Leg IK on '" + Name(manager, entity) + "': " + LegIKAdvice.Message(cause));
                        watch.Told = Told.Warned;
                    }
                }
                watches[entity] = watch;
            }
            if (seen == tracked.Length)
                return;
            for (var i = tracked.Length - 1; i >= 0; i--)
            {
                var entity = tracked[i];
                if (watches[entity].Update == update)
                    continue;
                watches.Remove(entity);
                tracked.RemoveAtSwapBack(i);
            }
        }

        static float ClipWeight(EntityManager manager, Entity entity)
        {
            if (!manager.HasBuffer<ClipAsset>(entity) || !manager.HasBuffer<ClipState>(entity))
                return 1f;
            return LegIKSystem.ClipWeight(
                manager.GetBuffer<ClipAsset>(entity, true).AsNativeArray().AsReadOnlySpan(),
                manager.GetBuffer<ClipState>(entity, true).AsNativeArray().AsReadOnlySpan());
        }

        LegIKCause Diagnose(ref SystemState state, Entity entity, in LegIK ik, DynamicBuffer<LegIKFoot> feet,
            int active, float elapsed, in ComponentLookup<LocalToWorld> worlds, in ComponentLookup<LocalTransform> transforms,
            ref bool hierarchyReady)
        {
            var manager = state.EntityManager;
            var clipWeight = ik.Weight > 0f ? ClipWeight(manager, entity) : 1f;
            var reach = 0f;
            var length = 0f;
            if (ik.Weight > 0f && clipWeight > 0f)
            {
                if (!hierarchyReady)
                {
                    manager.CompleteDependencyBeforeRO<Parent>();
                    manager.CompleteDependencyBeforeRO<PostTransformMatrix>();
                    parents.Update(ref state);
                    post.Update(ref state);
                    hierarchyReady = true;
                }
                var root = worlds.TryGetComponent(entity, out var rootWorld)
                    ? rootWorld.Value : LegIKSystem.WorldMatrix(entity, transforms, parents, post, worlds);
                length = ik.BodyScale * LegParams.ReferenceLegLength * math.length(root.c1.xyz);
                for (var i = 0; i < math.min(feet.Length, LegIKSystem.MaxLegs); i++)
                {
                    if ((active & (1 << i)) == 0)
                        continue;
                    var foot = feet[i];
                    var ankle = worlds.TryGetComponent(foot.Foot, out var footWorld)
                        ? footWorld.Value : LegIKSystem.WorldMatrix(foot.Foot, transforms, parents, post, worlds);
                    var shape = math.max(math.length(Conversions.ToUnity(foot.Shape.Heel)), math.length(Conversions.ToUnity(foot.Shape.Ball)));
                    reach = math.max(reach, math.length(ankle.c0.xyz) * shape);
                }
            }
            return LegIKAdvice.Diagnose(ik.Weight, clipWeight, reach, length, false, elapsed);
        }

        static string Name(EntityManager manager, Entity entity)
        {
            var name = manager.GetName(entity);
            return string.IsNullOrEmpty(name) ? "a character" : name;
        }

        static void Mark(Vector3 point)
        {
            Debug.DrawLine(point - Vector3.right * MarkerSize, point + Vector3.right * MarkerSize, Color.green);
            Debug.DrawLine(point - Vector3.forward * MarkerSize, point + Vector3.forward * MarkerSize, Color.green);
            Debug.DrawLine(point, point + Vector3.up * MarkerSize * 2f, Color.green);
        }
    }
}
#endif
