using System;
using SA.Animation;
using SA.Editor;
using SA.IK;
using SA.Reactions;
using SA.Tl;
using Unity.Collections;
using Unity.Entities;
using Unity.Mathematics;
using UnityEngine;

namespace SA.Layers.Editor
{
    [TemporaryBakingType]
    public struct LayeredCharacterBakeData : IComponentData
    {
        public uint RootBoneHash;
        public uint PelvisBoneHash;
        public uint LeftFootBoneHash;
        public uint RightFootBoneHash;
        public uint ChestBoneHash;
        public float SampleRateHz;
        public float3 Horizons;
        public int LeafSize;
        public FootLockParams FootLock;
        public MotionDatabaseWeights DatabaseWeights;
        public float QueryIntervalSeconds;
        public float PoseVelToleranceSq;
        public float PoseAngVelToleranceSq;
        public float PoseMotionlessSeconds;
        public float PoseBlendSeconds;
        public float PoseSampleRateHz;
        public float PosePositionWeight;
        public float PoseVelocityWeight;
        public float PoseMainFlagPenalty;
        public float PoseLimbFlagPenalty;
        public byte EnableFootLock;
        public byte HasMotionDatabase;
        public byte HasPoseRecovery;
    }

    [TemporaryBakingType]
    public struct LayeredMotionSpecBake : IBufferElementData
    {
        public uint ClipNameHash;
        public uint Tags;
        public byte AllowMirror;
        public byte Looping;
        public byte UseFallbackVelocity;
        public float2 FallbackPlanarVelocity;
        public float FallbackTurnRateRadians;
        public float ExcludeStartSeconds;
        public float ExcludeEndSeconds;
    }

    [TemporaryBakingType]
    public struct LayeredPoseSpecBake : IBufferElementData
    {
        public uint ClipNameHash;
        public StandardPoseMainFlags MainFlags;
        public StandardPoseLimbFlags LimbFlags;
        public uint Tags;
        public byte EntryPointOnly;
    }

    [TemporaryBakingType]
    public struct LayeredPoseBoneBake : IBufferElementData
    {
        public uint BoneNameHash;
    }

    public sealed class LayeredCharacterBaker : Baker<LayeredCharacterAuthoring>
    {
        public override void Bake(LayeredCharacterAuthoring authoring)
        {
            var root = authoring.transform;
            DependsOn(root);

            var rigAuthoring = GetComponent<RigAuthoring>(authoring);
            if (rigAuthoring != null)
            {
                DependsOn(rigAuthoring);
                foreach (var src in rigAuthoring.AnimationLibraries)
                    if (src != null)
                        DependsOn(src);
                if (rigAuthoring.ExtraBones != null)
                    foreach (var bone in rigAuthoring.ExtraBones)
                        if (bone != null)
                            DependsOn(bone);
            }

            if (authoring.RootBone != null) DependsOn(authoring.RootBone);
            if (authoring.PelvisBone != null) DependsOn(authoring.PelvisBone);
            if (authoring.LeftFootBone != null) DependsOn(authoring.LeftFootBone);
            if (authoring.RightFootBone != null) DependsOn(authoring.RightFootBone);
            if (authoring.ChestBone != null) DependsOn(authoring.ChestBone);

            var mm = authoring.MotionDatabase;
            if (mm != null)
                DependsOn(mm);
            var poseRec = authoring.PoseRecovery;
            if (poseRec != null)
                DependsOn(poseRec);

            var clips = rigAuthoring != null ? AnimationDiscovery.Clips(rigAuthoring) : new System.Collections.Generic.List<AnimationClip>();
            if (rigAuthoring == null)
                authoring.CollectClips(clips);
            foreach (var c in clips)
                if (c != null)
                    DependsOn(c);

            var entity = GetEntity(TransformUsageFlags.Dynamic);
            AddComponent(entity, MotionBlackboard.Default);
            AddBuffer<LayerCommand>(entity);
            AddComponent(entity, new MotionQueryBudget
            {
                QueryIntervalSeconds = authoring.QueryIntervalSeconds > 0f ? authoring.QueryIntervalSeconds : 0.08f,
                ForceSearchTurnRadians = authoring.ForceSearchTurnRadians > 0f ? authoring.ForceSearchTurnRadians : 0.45f,
                ForceSearchSpeedDelta = authoring.ForceSearchSpeedDelta > 0f ? authoring.ForceSearchSpeedDelta : 1.5f,
                BudgetGroupCount = authoring.BudgetGroupCount > 0 ? authoring.BudgetGroupCount : (byte)1,
                BudgetGroupIndex = authoring.BudgetGroupIndex,
                LastCandidateIndex = -1
            });

            if (authoring.EnableMotionWarp)
            {
                AddComponent<MotionWarpTarget>(entity);
                SetComponentEnabled<MotionWarpTarget>(entity, false);
            }

            if (authoring.EnableTimelineDrivers)
            {
                AddComponent(entity, new TimelineMotionControlState());
                AddComponent(entity, new TimelineMotionWarpState());
            }

            var hasMm = mm != null && mm.Clips != null && mm.Clips.Count > 0;
            var hasPose = poseRec != null && poseRec.Entries != null && poseRec.Entries.Count > 0;

            var bakeData = new LayeredCharacterBakeData
            {
                RootBoneHash = ResolveBoneHash(authoring.RootBone, mm != null ? mm.RootBoneName : null),
                PelvisBoneHash = ResolveBoneHash(authoring.PelvisBone, mm != null ? mm.PelvisBoneName : null),
                LeftFootBoneHash = ResolveBoneHash(authoring.LeftFootBone, mm != null ? mm.LeftFootBoneName : null),
                RightFootBoneHash = ResolveBoneHash(authoring.RightFootBone, mm != null ? mm.RightFootBoneName : null),
                ChestBoneHash = ResolveBoneHash(authoring.ChestBone, mm != null ? mm.ChestBoneName : null),
                SampleRateHz = mm != null && mm.SampleRateHz > 1f ? mm.SampleRateHz : 30f,
                Horizons = mm != null && mm.Horizons.z > 0f ? new float3(mm.Horizons.x, mm.Horizons.y, mm.Horizons.z) : new float3(0.2f, 0.4f, 0.6f),
                LeafSize = mm != null && mm.LeafSize > 0 ? mm.LeafSize : 16,
                FootLock = authoring.FootLock.SpeedLockThreshold > 0f
                    ? authoring.FootLock
                    : (mm != null && mm.FootLock.SpeedLockThreshold > 0f ? mm.FootLock : FootLockParams.Default),
                DatabaseWeights = mm != null && (mm.Weights.TrajectoryPosition > 0f || mm.Weights.FootPosition > 0f) ? mm.Weights : MotionDatabaseWeights.Default,
                QueryIntervalSeconds = authoring.QueryIntervalSeconds > 0f ? authoring.QueryIntervalSeconds : 0.08f,
                PoseVelToleranceSq = poseRec != null && poseRec.VelToleranceSq > 0f ? poseRec.VelToleranceSq : 0.20f,
                PoseAngVelToleranceSq = poseRec != null && poseRec.AngVelToleranceSq > 0f ? poseRec.AngVelToleranceSq : 0.50f,
                PoseMotionlessSeconds = poseRec != null && poseRec.MotionlessSeconds > 0f ? poseRec.MotionlessSeconds : 0.60f,
                PoseBlendSeconds = poseRec != null && poseRec.BlendSeconds > 0f ? poseRec.BlendSeconds : 0.25f,
                PoseSampleRateHz = poseRec != null && poseRec.SampleRateHz > 1f ? poseRec.SampleRateHz : 30f,
                PosePositionWeight = poseRec != null && poseRec.PositionWeight > 0f ? poseRec.PositionWeight : 1f,
                PoseVelocityWeight = poseRec != null && poseRec.VelocityWeight >= 0f ? poseRec.VelocityWeight : 0.25f,
                PoseMainFlagPenalty = poseRec != null && poseRec.MainFlagPenalty > 0f ? poseRec.MainFlagPenalty : 25f,
                PoseLimbFlagPenalty = poseRec != null && poseRec.LimbFlagPenalty > 0f ? poseRec.LimbFlagPenalty : 2f,
                EnableFootLock = authoring.EnableFootLock ? (byte)1 : (byte)0,
                HasMotionDatabase = hasMm ? (byte)1 : (byte)0,
                HasPoseRecovery = hasPose ? (byte)1 : (byte)0
            };
            AddComponent(entity, bakeData);

            if (hasMm)
            {
                var mmBuf = AddBuffer<LayeredMotionSpecBake>(entity);
                for (var i = 0; i < mm.Clips.Count; i++)
                {
                    var e = mm.Clips[i];
                    if (e.Clip == null)
                        continue;
                    var clipName = rigAuthoring != null ? AnimationDiscovery.Name(rigAuthoring, e.Clip, clips) : e.Clip.name;
                    mmBuf.Add(new LayeredMotionSpecBake
                    {
                        ClipNameHash = HashName(clipName),
                        Tags = e.Tags,
                        AllowMirror = e.AllowMirror ? (byte)1 : (byte)0,
                        Looping = e.Looping ? (byte)1 : (byte)0,
                        UseFallbackVelocity = e.UseFallbackVelocity ? (byte)1 : (byte)0,
                        FallbackPlanarVelocity = new float2(e.FallbackPlanarVelocity.x, e.FallbackPlanarVelocity.y),
                        FallbackTurnRateRadians = e.FallbackTurnRateRadians,
                        ExcludeStartSeconds = math.max(0f, e.ExcludeStartSeconds),
                        ExcludeEndSeconds = math.max(0f, e.ExcludeEndSeconds)
                    });
                }
            }

            if (hasPose)
            {
                var poseBuf = AddBuffer<LayeredPoseSpecBake>(entity);
                for (var i = 0; i < poseRec.Entries.Count; i++)
                {
                    var e = poseRec.Entries[i];
                    if (e.Clip == null)
                        continue;
                    var clipName = rigAuthoring != null ? AnimationDiscovery.Name(rigAuthoring, e.Clip, clips) : e.Clip.name;
                    poseBuf.Add(new LayeredPoseSpecBake
                    {
                        ClipNameHash = HashName(clipName),
                        MainFlags = e.MainFlags,
                        LimbFlags = e.LimbFlags,
                        Tags = e.Tags,
                        EntryPointOnly = e.EntryPointOnly ? (byte)1 : (byte)0
                    });
                }

                if (poseRec.TrackedBoneNames != null && poseRec.TrackedBoneNames.Count > 0)
                {
                    var boneBuf = AddBuffer<LayeredPoseBoneBake>(entity);
                    for (var i = 0; i < poseRec.TrackedBoneNames.Count && i < PoseFeature14.MaxBones; i++)
                    {
                        var h = HashName(poseRec.TrackedBoneNames[i]);
                        if (h != 0u)
                            boneBuf.Add(new LayeredPoseBoneBake { BoneNameHash = h });
                    }
                }
            }
        }

        static uint ResolveBoneHash(Transform explicitBone, string fallbackName)
        {
            if (explicitBone != null)
                return HashName(explicitBone.name);
            return HashName(fallbackName);
        }

        internal static uint HashName(string name)
        {
            if (string.IsNullOrEmpty(name))
                return 0u;
            var text = new FixedString64Bytes();
            text.CopyFromTruncated(name);
            return Names.Hash(text);
        }
    }

    [WorldSystemFilter(WorldSystemFilterFlags.BakingSystem)]
    [UpdateInGroup(typeof(BakingSystemGroup))]
    public partial class LayeredCharacterBakingSystem : SystemBase
    {
        protected override void OnUpdate()
        {
            var bakingSystem = World.GetExistingSystemManaged<BakingSystem>();
            var hasStore = bakingSystem != null && bakingSystem.BlobAssetStore.IsCreated;
            using var ecb = new EntityCommandBuffer(Allocator.Temp);

            foreach (var (dataRef, rigRef, clipBuffer, entity) in SystemAPI
                .Query<RefRO<LayeredCharacterBakeData>, RefRO<Rig>, DynamicBuffer<ClipAsset>>()
                .WithEntityAccess()
                .WithOptions(EntityQueryOptions.IncludePrefab | EntityQueryOptions.IncludeDisabledEntities))
            {
                if (!rigRef.ValueRO.Value.IsCreated || clipBuffer.Length == 0)
                {
                    ecb.AddComponent(entity, MotionRigBones.Invalid);
                    continue;
                }

                ref var rig = ref rigRef.ValueRO.Value.Value;
                var data = dataRef.ValueRO;
                var rigBones = ResolveRigBones(ref rig, data);
                ecb.AddComponent(entity, rigBones);

                if (data.EnableFootLock != 0)
                    BakeFootLock(entity, ref rig, rigBones, data, ecb);

                var clipSpan = clipBuffer.AsNativeArray().AsReadOnlySpan();

                if (data.HasMotionDatabase != 0 && EntityManager.HasBuffer<LayeredMotionSpecBake>(entity))
                {
                    var specBuffer = EntityManager.GetBuffer<LayeredMotionSpecBake>(entity);
                    using var specs = new NativeList<MotionClipSpec>(specBuffer.Length, Allocator.Temp);
                    for (var i = 0; i < specBuffer.Length; i++)
                    {
                        var s = specBuffer[i];
                        var clipIdx = FindClipByHash(clipSpan, s.ClipNameHash);
                        if (clipIdx < 0)
                            continue;
                        specs.Add(new MotionClipSpec
                        {
                            ClipIndex = clipIdx,
                            Tags = s.Tags,
                            AllowMirror = s.AllowMirror,
                            Looping = s.Looping,
                            UseFallbackVelocity = s.UseFallbackVelocity,
                            FallbackPlanarVelocity = s.FallbackPlanarVelocity,
                            FallbackTurnRateRadians = s.FallbackTurnRateRadians,
                            ExcludeStartSeconds = s.ExcludeStartSeconds,
                            ExcludeEndSeconds = s.ExcludeEndSeconds
                        });
                    }

                    if (specs.Length > 0)
                    {
                        var settings = new MotionDatabaseBuildSettings
                        {
                            SampleRateHz = data.SampleRateHz > 1f ? data.SampleRateHz : 30f,
                            Horizons = MotionDatabaseBuilder.ResolveHorizons(data.Horizons),
                            LeafSize = data.LeafSize > 0 ? data.LeafSize : 16,
                            RigBones = rigBones,
                            FootParams = data.FootLock.SpeedLockThreshold > 0f ? data.FootLock : FootLockParams.Default,
                            DefaultWeights = data.DatabaseWeights.TrajectoryPosition > 0f || data.DatabaseWeights.FootPosition > 0f
                                ? data.DatabaseWeights
                                : MotionDatabaseWeights.Default
                        };

                        var mmBlob = MotionDatabaseBuilder.Build(ref rig, clipSpan, specs.AsArray().AsReadOnlySpan(), settings, Allocator.Persistent);
                        if (mmBlob.IsCreated)
                        {
                            if (hasStore)
                            {
                                var store = bakingSystem.BlobAssetStore;
                                store.TryAdd(ref mmBlob);
                            }
                            ecb.AddComponent(entity, new MotionDatabaseRef
                            {
                                Value = mmBlob,
                                Weights = MotionFeatureWeights.Default,
                                QueryIntervalSeconds = data.QueryIntervalSeconds > 0f ? data.QueryIntervalSeconds : 0.08f,
                                DatabaseWeights = settings.DefaultWeights
                            });
                        }
                    }
                }

                if (data.HasPoseRecovery != 0 && EntityManager.HasBuffer<LayeredPoseSpecBake>(entity))
                {
                    var specBuffer = EntityManager.GetBuffer<LayeredPoseSpecBake>(entity);
                    using var specs = new NativeList<PoseClipSpec>(specBuffer.Length, Allocator.Temp);
                    for (var i = 0; i < specBuffer.Length; i++)
                    {
                        var s = specBuffer[i];
                        var clipIdx = FindClipByHash(clipSpan, s.ClipNameHash);
                        if (clipIdx < 0)
                            continue;
                        specs.Add(new PoseClipSpec
                        {
                            ClipIndex = clipIdx,
                            MainFlags = s.MainFlags,
                            LimbFlags = s.LimbFlags,
                            Tags = s.Tags,
                            EntryPointOnly = s.EntryPointOnly
                        });
                    }

                    var boneIndices = new NativeList<int>(PoseFeature14.MaxBones, Allocator.Temp);
                    try
                    {
                        if (EntityManager.HasBuffer<LayeredPoseBoneBake>(entity))
                        {
                            var tracked = EntityManager.GetBuffer<LayeredPoseBoneBake>(entity);
                            for (var i = 0; i < tracked.Length && boneIndices.Length < PoseFeature14.MaxBones; i++)
                            {
                                var bIdx = FindBoneByHash(ref rig, tracked[i].BoneNameHash);
                                if (bIdx >= 0 && !ContainsInt(boneIndices.AsArray().AsReadOnlySpan(), bIdx))
                                    boneIndices.Add(bIdx);
                            }
                        }
                        if (boneIndices.Length == 0)
                            ResolveValidatedPoseBones(entity, ref rig, rigBones, ref boneIndices);

                        if (specs.Length > 0 && boneIndices.Length > 0)
                        {
                            var poseBlob = PoseDatabaseBuilder.Build(
                                ref rig,
                                clipSpan,
                                specs.AsArray().AsReadOnlySpan(),
                                boneIndices.AsArray().AsReadOnlySpan(),
                                data.PoseSampleRateHz > 1f ? data.PoseSampleRateHz : 30f,
                                Allocator.Persistent);

                            if (poseBlob.IsCreated)
                            {
                                if (hasStore)
                                {
                                    var store = bakingSystem.BlobAssetStore;
                                    store.TryAdd(ref poseBlob);
                                }
                                ecb.AddComponent(entity, new PoseDatabaseRef
                                {
                                    Value = poseBlob,
                                    PositionWeight = data.PosePositionWeight > 0f ? data.PosePositionWeight : 1f,
                                    VelocityWeight = data.PoseVelocityWeight >= 0f ? data.PoseVelocityWeight : 0.25f,
                                    MainFlagPenalty = data.PoseMainFlagPenalty > 0f ? data.PoseMainFlagPenalty : 25f,
                                    LimbFlagPenalty = data.PoseLimbFlagPenalty > 0f ? data.PoseLimbFlagPenalty : 2f
                                });
                                ecb.AddComponent(entity, new PoseRecoveryConfig
                                {
                                    VelToleranceSq = data.PoseVelToleranceSq > 0f ? data.PoseVelToleranceSq : 0.20f,
                                    AngVelToleranceSq = data.PoseAngVelToleranceSq > 0f ? data.PoseAngVelToleranceSq : 0.50f,
                                    MotionlessSeconds = data.PoseMotionlessSeconds > 0f ? data.PoseMotionlessSeconds : 0.60f,
                                    BlendSeconds = data.PoseBlendSeconds > 0f ? data.PoseBlendSeconds : 0.25f,
                                    RecoveryHandoffPhase = 0.95f,
                                    TargetLayer = 0,
                                    Enabled = 1
                                });
                            }
                        }
                    }
                    finally
                    {
                        if (boneIndices.IsCreated)
                            boneIndices.Dispose();
                    }
                }
            }

            ecb.Playback(EntityManager);
        }

        void BakeFootLock(
            Entity entity,
            ref RigBlob rig,
            in MotionRigBones rigBones,
            in LayeredCharacterBakeData data,
            EntityCommandBuffer ecb)
        {
            var footParams = data.FootLock.SpeedLockThreshold > 0f ? data.FootLock : FootLockParams.Default;
            var hasCpu = EntityManager.HasComponent<CpuEngine>(entity) && EntityManager.HasBuffer<BoneEntity>(entity);
            DynamicBuffer<BoneEntity> boneEntities = hasCpu ? EntityManager.GetBuffer<BoneEntity>(entity) : default;

            if (!hasCpu
                || !TryResolveLegChain(ref rig, boneEntities, rigBones.LeftFootBone, rigBones.RootBone, rigBones.PelvisBone, out var lUpper, out var lMid, out var lEnd)
                || !TryResolveLegChain(ref rig, boneEntities, rigBones.RightFootBone, rigBones.RootBone, rigBones.PelvisBone, out var rUpper, out var rMid, out var rEnd))
            {
                Debug.LogWarning("SA.Layers: EnableFootLock requires Engine.Cpu (BoneEntity buffer) and 3-bone left and right leg chains; FootLock disabled.");
                ecb.AddComponent(entity, new FootLockConfig
                {
                    Params = footParams,
                    LeftFootConstraintIndex = -1,
                    RightFootConstraintIndex = -1,
                    Enabled = 0
                });
                return;
            }

            if (!EntityManager.HasComponent<IKEnabled>(entity))
                ecb.AddComponent<IKEnabled>(entity);

            var hadBuffer = EntityManager.HasBuffer<TwoBoneConstraint>(entity);
            var existing = hadBuffer ? EntityManager.GetBuffer<TwoBoneConstraint>(entity) : default;
            var outBuf = hadBuffer ? ecb.SetBuffer<TwoBoneConstraint>(entity) : ecb.AddBuffer<TwoBoneConstraint>(entity);
            if (hadBuffer)
            {
                for (var i = 0; i < existing.Length; i++)
                    outBuf.Add(existing[i]);
            }

            var leftIdx = outBuf.Length;
            outBuf.Add(new TwoBoneConstraint
            {
                Upper = lUpper,
                Middle = lMid,
                End = lEnd,
                Target = Entity.Null,
                Pole = Entity.Null,
                Weight = 0f
            });

            var rightIdx = outBuf.Length;
            outBuf.Add(new TwoBoneConstraint
            {
                Upper = rUpper,
                Middle = rMid,
                End = rEnd,
                Target = Entity.Null,
                Pole = Entity.Null,
                Weight = 0f
            });

            ecb.AddComponent(entity, new FootLockConfig
            {
                Params = footParams,
                LeftFootConstraintIndex = leftIdx,
                RightFootConstraintIndex = rightIdx,
                Enabled = 1
            });
            ecb.AddComponent(entity, new FootLockState());
        }

        static bool TryResolveLegChain(
            ref RigBlob rig,
            DynamicBuffer<BoneEntity> boneEntities,
            int footBoneIdx,
            int rootBoneIdx,
            int pelvisBoneIdx,
            out Entity upper,
            out Entity mid,
            out Entity end)
        {
            upper = Entity.Null;
            mid = Entity.Null;
            end = Entity.Null;
            if ((uint)footBoneIdx >= (uint)rig.Bones.Length || (uint)footBoneIdx >= (uint)boneEntities.Length)
                return false;
            var midIdx = rig.Bones[footBoneIdx].Parent;
            if ((uint)midIdx >= (uint)rig.Bones.Length || (uint)midIdx >= (uint)boneEntities.Length)
                return false;
            var upperIdx = rig.Bones[midIdx].Parent;
            if ((uint)upperIdx >= (uint)rig.Bones.Length || (uint)upperIdx >= (uint)boneEntities.Length)
                return false;
            if (upperIdx == rootBoneIdx || upperIdx == pelvisBoneIdx || midIdx == rootBoneIdx || midIdx == pelvisBoneIdx)
                return false;
            upper = boneEntities[upperIdx].Value;
            mid = boneEntities[midIdx].Value;
            end = boneEntities[footBoneIdx].Value;
            return upper != Entity.Null && mid != Entity.Null && end != Entity.Null;
        }

        void ResolveValidatedPoseBones(
            Entity entity,
            ref RigBlob rig,
            in MotionRigBones rigBones,
            ref NativeList<int> boneIndices)
        {
            if (EntityManager.HasBuffer<RagdollRoleSpec>(entity) && EntityManager.HasBuffer<BoneEntity>(entity))
            {
                var specs = EntityManager.GetBuffer<RagdollRoleSpec>(entity);
                var bones = EntityManager.GetBuffer<BoneEntity>(entity);
                for (var role = 0; role < 15 && boneIndices.Length < PoseFeature14.MaxBones; role++)
                {
                    for (var i = 0; i < specs.Length; i++)
                    {
                        if (specs[i].Role != role)
                            continue;
                        var idx = FindBoneEntityIndex(bones, specs[i].Bone);
                        TryAddBone(ref boneIndices, idx);
                        break;
                    }
                }
            }

            if (boneIndices.Length > 0)
                return;

            TryAddBone(ref boneIndices, rigBones.PelvisBone);
            TryAddBone(ref boneIndices, rigBones.ChestBone);
            TryAddBone(ref boneIndices, FindFirstBoneByNames(ref rig, "Head", "Neck"));
            TryAddBone(ref boneIndices, rigBones.LeftFootBone);
            TryAddBone(ref boneIndices, rigBones.RightFootBone);
            TryAddBone(ref boneIndices, FindFirstBoneByNames(ref rig, "LeftUpperLeg", "L_Thigh", "Thigh_L"));
            TryAddBone(ref boneIndices, FindFirstBoneByNames(ref rig, "LeftLowerLeg", "L_Calf", "Shin_L"));
            TryAddBone(ref boneIndices, FindFirstBoneByNames(ref rig, "RightUpperLeg", "R_Thigh", "Thigh_R"));
            TryAddBone(ref boneIndices, FindFirstBoneByNames(ref rig, "RightLowerLeg", "R_Calf", "Shin_R"));
            TryAddBone(ref boneIndices, FindFirstBoneByNames(ref rig, "LeftUpperArm", "L_UpperArm", "UpperArm_L"));
            TryAddBone(ref boneIndices, FindFirstBoneByNames(ref rig, "LeftForearm", "LeftLowerArm", "L_Forearm"));
            TryAddBone(ref boneIndices, FindFirstBoneByNames(ref rig, "LeftHand", "L_Hand", "Hand_L"));
            TryAddBone(ref boneIndices, FindFirstBoneByNames(ref rig, "RightUpperArm", "R_UpperArm", "UpperArm_R"));
            TryAddBone(ref boneIndices, FindFirstBoneByNames(ref rig, "RightHand", "R_Hand", "Hand_R"));
        }

        static int FindBoneEntityIndex(DynamicBuffer<BoneEntity> bones, Entity target)
        {
            if (target == Entity.Null)
                return -1;
            for (var i = 0; i < bones.Length; i++)
                if (bones[i].Value == target)
                    return i;
            return -1;
        }

        static int FindFirstBoneByNames(ref RigBlob rig, string a, string b = null, string c = null)
        {
            var idx = FindBoneByHash(ref rig, LayeredCharacterBaker.HashName(a));
            if (idx >= 0) return idx;
            idx = FindBoneByHash(ref rig, LayeredCharacterBaker.HashName(b));
            if (idx >= 0) return idx;
            return FindBoneByHash(ref rig, LayeredCharacterBaker.HashName(c));
        }

        static MotionRigBones ResolveRigBones(ref RigBlob rig, in LayeredCharacterBakeData data)
        {
            var bones = MotionPoseSampler.ResolveFromRigHashes(ref rig);
            var root = FindBoneByHash(ref rig, data.RootBoneHash);
            if (root >= 0) bones.RootBone = root;
            var pelvis = FindBoneByHash(ref rig, data.PelvisBoneHash);
            if (pelvis >= 0) bones.PelvisBone = pelvis;
            var lf = FindBoneByHash(ref rig, data.LeftFootBoneHash);
            if (lf >= 0) bones.LeftFootBone = lf;
            var rf = FindBoneByHash(ref rig, data.RightFootBoneHash);
            if (rf >= 0) bones.RightFootBone = rf;
            var chest = FindBoneByHash(ref rig, data.ChestBoneHash);
            if (chest >= 0) bones.ChestBone = chest;
            if (bones.RootBone < 0 && rig.Bones.Length > 0)
                bones.RootBone = 0;
            return bones;
        }

        static int FindBoneByHash(ref RigBlob rig, uint nameHash)
        {
            if (nameHash == 0u)
                return -1;
            for (var i = 0; i < rig.Bones.Length; i++)
                if (rig.Bones[i].NameHash == nameHash)
                    return i;
            return -1;
        }

        static int FindClipByHash(ReadOnlySpan<ClipAsset> clips, uint nameHash)
        {
            if (nameHash == 0u)
                return -1;
            for (var i = 0; i < clips.Length; i++)
                if (clips[i].NameHash == nameHash && clips[i].Value.IsCreated)
                    return i;
            return -1;
        }

        static bool ContainsInt(ReadOnlySpan<int> span, int value)
        {
            for (var i = 0; i < span.Length; i++)
                if (span[i] == value)
                    return true;
            return false;
        }

        static void TryAddBone(ref NativeList<int> list, int boneIndex)
        {
            if (boneIndex < 0 || list.Length >= PoseFeature14.MaxBones)
                return;
            if (!ContainsInt(list.AsArray().AsReadOnlySpan(), boneIndex))
                list.Add(boneIndex);
        }
    }
}
