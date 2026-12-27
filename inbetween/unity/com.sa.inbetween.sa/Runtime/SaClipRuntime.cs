using SA.Animation;
using SA.Animation.Content;
using SA.Motion.Numerics;
using System.Runtime.CompilerServices;
using Unity.Collections;
using Unity.Entities;

[assembly: InternalsVisibleTo("SA.Inbetween.Clips.Tests")]

namespace SA.Inbetween.Clips
{
    public readonly struct SaClipHandle
    {
        public int Slot { get; }
        public ulong Generation { get; }
        public bool IsValid => Generation != 0;

        internal SaClipHandle(int slot, ulong generation)
        {
            Slot = slot;
            Generation = generation;
        }
    }

    public static class SaClipRuntime
    {
        internal const string PlaybackUnavailable = "Stopped because the SA character or clip is no longer available.";

        public static bool TryAttach(EntityManager manager, Entity entity, byte[] bytes, bool loop, out SaClipHandle handle, out string error) =>
            TryAttach(manager, entity, bytes, loop, false, out handle, out error);

        public static bool TryAttach(EntityManager manager, Entity entity, byte[] bytes, bool loop, bool startExactly, out SaClipHandle handle, out string error) =>
            TryAttach(manager, entity, bytes, loop, startExactly, 1f, 0.0, out handle, out error);

        internal static bool TryAttach(EntityManager manager, Entity entity, byte[] bytes, bool loop, bool startExactly,
            float speed, double sample, out SaClipHandle handle, out string error)
        {
            handle = default;
            error = string.Empty;
            if (bytes == null || bytes.Length == 0)
            {
                error = "clip has no data";
                return false;
            }

            if (!manager.Exists(entity) || !manager.HasBuffer<SharedClipAsset>(entity) || !manager.HasBuffer<SharedContribution>(entity))
            {
                error = "entity is not a shared-family character";
                return false;
            }

            var clips = manager.GetBuffer<SharedClipAsset>(entity);
            if (clips.Length == 0 || !clips[0].Value.IsCreated)
            {
                error = "character has no clips to take the family from";
                return false;
            }

            var family = clips[0].Value.Value.Family;
            var parents = new int[CanonicalHumanoid.BoneCount];
            var reference = new Pose[CanonicalHumanoid.BoneCount];
            if (CanonicalHumanoid.WriteReference(parents, reference) != AnimationError.None)
            {
                error = "canonical reference unavailable";
                return false;
            }

            var load = SharedClipReader.Load(bytes, family, reference, out var clip);
            if (load != AnimationError.None || clip == null)
            {
                error = "clip rejected: " + load;
                return false;
            }

            manager.CompleteAllTrackedJobs();
            if (!manager.HasBuffer<SaClipSlot>(entity))
            {
                manager.World.GetOrCreateSystem<SaClipCleanupSystem>();
                manager.AddBuffer<SaClipSlot>(entity);
            }

            clips = manager.GetBuffer<SharedClipAsset>(entity);
            var slots = manager.GetBuffer<SaClipSlot>(entity);
            var slot = clips.Length;
            for (var i = 1; i < clips.Length; i++)
            {
                if (clips[i].Value.IsCreated) continue;
                slot = i;
                break;
            }

            var generation = slot < slots.Length ? slots[slot].Generation : 0;
            if (generation == ulong.MaxValue)
            {
                error = "clip slot generation exhausted";
                return false;
            }

            using var builder = new BlobBuilder(Allocator.Temp);
            ref var data = ref builder.ConstructRoot<SharedClipData>();
            data.Family = family;
            data.Artifact = ContentIdentity.Hash(bytes);
            data.Duration = clip.Duration;
            data.SampleCount = clip.SampleCount;
            data.BoneCount = clip.BoneCount;
            data.Loop = (byte)(loop ? 1 : 0);
            var stored = builder.Allocate(ref data.Bytes, bytes.Length);
            for (var i = 0; i < bytes.Length; i++)
                stored[i] = bytes[i];
            var blob = builder.CreateBlobAssetReference<SharedClipData>(Allocator.Persistent);
            if (slots.Length <= slot) slots.Resize(slot + 1, NativeArrayOptions.ClearMemory);
            slots[slot] = new SaClipSlot { Generation = generation + 1, Blob = blob };
            if (slot == clips.Length)
                clips.Add(new SharedClipAsset { Value = blob });
            else
                clips[slot] = new SharedClipAsset { Value = blob };
            var contributions = manager.GetBuffer<SharedContribution>(entity);
            var contribution = contributions.Length > 0 ? contributions[0] : new SharedContribution { Mask = ushort.MaxValue, Speed = 1f };
            contribution.Clip = slot;
            contribution.Weight = 1f;
            contribution.Speed = speed;
            contribution.Offset = (float)sample;
            contribution.Sample = sample;
            if ((startExactly || generation != 0) && manager.HasComponent<SharedClock>(entity))
            {
                var clock = manager.GetComponentData<SharedClock>(entity);
                if (startExactly)
                {
                    contribution.Offset = (float)(sample - clock.Seconds);
                    clock.Seek = 1;
                }
                else
                    clock.Continuity++;
                manager.SetComponentData(entity, clock);
            }

            contributions.Add(contribution);
            SharedFamilyControl.PlaySingle(ref contributions, slot);
            handle = new SaClipHandle(slot, generation + 1);
            return true;
        }

        internal static bool IsAttached(EntityManager manager, Entity entity, SaClipHandle handle) =>
            ContainsClip(manager, entity, handle.Slot, OwnedBlob(manager, entity, handle)) &&
            manager.HasBuffer<SharedContribution>(entity);

        public static void SetSpeed(EntityManager manager, Entity entity, SaClipHandle handle, float speed)
        {
            if (!IsAttached(manager, entity, handle)) return;
            manager.CompleteAllTrackedJobs();
            var contributions = manager.GetBuffer<SharedContribution>(entity);
            for (var i = 0; i < contributions.Length; i++)
            {
                if (contributions[i].Clip != handle.Slot) continue;
                var c = contributions[i];
                c.Speed = speed;
                contributions[i] = c;
            }
        }

        public static void Detach(EntityManager manager, Entity entity, SaClipHandle handle)
        {
            var blob = OwnedBlob(manager, entity, handle);
            if (!blob.IsCreated) return;

            manager.CompleteAllTrackedJobs();
            var slot = handle.Slot;
            if (ContainsClip(manager, entity, slot, blob))
            {
                if (manager.HasBuffer<SharedContribution>(entity))
                {
                    var contributions = manager.GetBuffer<SharedContribution>(entity);
                    for (var i = contributions.Length - 1; i >= 0; i--)
                        if (contributions[i].Clip == slot)
                            contributions.RemoveAt(i);
                }

                var clips = manager.GetBuffer<SharedClipAsset>(entity);
                clips[slot] = default;
                var kept = clips.Length;
                while (kept > 0 && !clips[kept - 1].Value.IsCreated)
                    kept--;
                clips.ResizeUninitialized(kept);
            }

            var slots = manager.GetBuffer<SaClipSlot>(entity);
            slots[slot] = new SaClipSlot { Generation = handle.Generation };
            blob.Dispose();
        }

        static BlobAssetReference<SharedClipData> OwnedBlob(EntityManager manager, Entity entity, SaClipHandle handle)
        {
            if (!handle.IsValid || !manager.Exists(entity) || !manager.HasBuffer<SaClipSlot>(entity)) return default;
            var slots = manager.GetBuffer<SaClipSlot>(entity, true);
            if (handle.Slot >= slots.Length) return default;
            var slot = slots[handle.Slot];
            return slot.Generation == handle.Generation ? slot.Blob : default;
        }

        static bool ContainsClip(EntityManager manager, Entity entity, int slot, BlobAssetReference<SharedClipData> blob)
        {
            if (!blob.IsCreated || !manager.HasBuffer<SharedClipAsset>(entity)) return false;
            var clips = manager.GetBuffer<SharedClipAsset>(entity, true);
            return slot < clips.Length && clips[slot].Value == blob;
        }
    }

    internal struct SaClipSlot : ICleanupBufferElementData
    {
        public ulong Generation;
        public BlobAssetReference<SharedClipData> Blob;
    }

    [UpdateInGroup(typeof(SimulationSystemGroup), OrderLast = true)]
    internal partial struct SaClipCleanupSystem : ISystem
    {
        EntityQuery owned;
        EntityQuery unloaded;

        public void OnCreate(ref SystemState state)
        {
            owned = new EntityQueryBuilder(Allocator.Temp).WithAll<SaClipSlot>()
                .WithOptions(EntityQueryOptions.IncludeDisabledEntities | EntityQueryOptions.IncludePrefab).Build(ref state);
            unloaded = new EntityQueryBuilder(Allocator.Temp).WithAll<SaClipSlot>().WithNone<SharedClipAsset>()
                .WithOptions(EntityQueryOptions.IncludeDisabledEntities | EntityQueryOptions.IncludePrefab).Build(ref state);
        }

        public void OnUpdate(ref SystemState state) => Release(state.EntityManager, unloaded, true);

        public void OnDestroy(ref SystemState state) => Release(state.EntityManager, owned, false);

        static void Release(EntityManager manager, EntityQuery query, bool removeSlots)
        {
            if (query.IsEmptyIgnoreFilter) return;
            manager.CompleteAllTrackedJobs();
            using var entities = query.ToEntityArray(Allocator.Temp);
            foreach (var entity in entities)
            {
                var slots = manager.GetBuffer<SaClipSlot>(entity, true);
                foreach (var slot in slots)
                {
                    var blob = slot.Blob;
                    if (blob.IsCreated) blob.Dispose();
                }
                if (removeSlots) manager.RemoveComponent<SaClipSlot>(entity);
            }
        }
    }
}
