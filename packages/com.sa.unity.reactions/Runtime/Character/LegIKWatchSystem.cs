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
        uint update;

        internal int WatchCount => watches.Count;

        public void OnCreate(ref SystemState state)
        {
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
            foreach (var (ik, feet, entity) in SystemAPI.Query<RefRO<LegIK>, DynamicBuffer<LegIKFoot>>().WithEntityAccess())
            {
                var planted = false;
                for (var i = 0; i < feet.Length; i++)
                {
                    if (feet[i].State.Planted == 0)
                        continue;
                    planted = true;
                    if (contacts)
                        Mark((Vector3)Conversions.ToUnity(feet[i].State.Anchor));
                }
                seen++;
                if (!watches.TryGetValue(entity, out var watch))
                {
                    tracked.Add(entity);
                    watch.Since = now;
                }
                else if (now - watch.Seen > Gap || now < watch.Seen)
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
                else if (watch.Told == Told.Nothing)
                {
                    var cause = LegIKAdvice.Diagnose(ik.ValueRO.Weight, ClipWeight(manager, entity), Reach(manager, feet), LegLength(manager, entity, ik.ValueRO), false, now - watch.Since);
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

        static float Reach(EntityManager manager, DynamicBuffer<LegIKFoot> feet)
        {
            var reach = 0f;
            for (var i = 0; i < feet.Length; i++)
            {
                var scale = math.length(manager.GetComponentData<LocalToWorld>(feet[i].Foot).Value.c0.xyz);
                var shape = math.max(math.length(Conversions.ToUnity(feet[i].Shape.Heel)), math.length(Conversions.ToUnity(feet[i].Shape.Ball)));
                reach = math.max(reach, scale * shape);
            }
            return reach;
        }

        static float LegLength(EntityManager manager, Entity entity, in LegIK ik) =>
            ik.BodyScale * LegParams.ReferenceLegLength * math.length(manager.GetComponentData<LocalToWorld>(entity).Value.c1.xyz);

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
