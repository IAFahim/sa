using System.Collections.Generic;
using SA.Humanoid;
using Unity.Collections;
using Unity.Entities;
using Unity.Mathematics;
using UnityEngine;

namespace SA.Reactions.Editor
{
    class RagdollBaker : Baker<RagdollAuthoring>
    {
        public override void Bake(RagdollAuthoring authoring)
        {
            if (!math.isfinite(authoring.TotalMass) || authoring.TotalMass <= 0f)
            {
                Debug.LogError("SA: set Ragdoll Authoring > Total Mass to a finite value above 0 kg.", authoring);
                return;
            }
            var animator = GetComponentInChildren<Animator>();
            if (animator != null && animator.avatar != null)
                DependsOn(animator.avatar);
            var errors = new List<string>();
            var bones = RagdollGeometry.Resolve(authoring.transform, animator, authoring.Overrides, errors);
            if (errors.Count > 0)
            {
                Debug.LogError($"RagdollAuthoring on '{authoring.name}': {string.Join(", ", errors)}");
                return;
            }
            var group = -(1 + (math.abs(authoring.gameObject.GetEntityId().GetHashCode()) % 100000));
            var geometry = RagdollGeometry.Build(authoring.transform, bones, authoring.TotalMass, authoring.GainScale, group, errors);
            var entity = GetEntity(TransformUsageFlags.Dynamic);
            AddComponent<ExternalPoseControl>(entity);
            SetComponentEnabled<ExternalPoseControl>(entity, false);
            var rigAuthoring = GetComponent<RigAuthoring>();
            var animations = SA.Editor.AnimationDiscovery.Clips(rigAuthoring);
            var flinch = authoring.Flinch;
            if (flinch == null)
                flinch = animations.Find(c => c.name.ToLowerInvariant().Contains("hit_chest")) ?? animations.Find(c =>
                    c.name.ToLowerInvariant().Contains("hit_") || c.name.ToLowerInvariant().StartsWith("hit") || c.name.ToLowerInvariant().Contains("flinch"));
            if (flinch != null)
            {
                DependsOn(flinch);
                var flinchName = new FixedString64Bytes();
                flinchName.CopyFromTruncated(SA.Editor.AnimationDiscovery.Name(rigAuthoring, flinch, animations));
                AddComponent(entity, new HitReactionState
                {
                    ClipName = SA.Names.Hash(flinchName),
                    Layer = 2, Weight = authoring.FlinchWeight, FadeSeconds = 0.08f
                });
            }
            BakeGetUp(authoring, rigAuthoring, animations, entity);
            AddComponent(entity, new Ragdoll
            {
                MaxStrength = authoring.MaxStrength,
                JointMode = (byte)authoring.JointMode,
                RecoverRate = 1f / math.max(0.1f, authoring.RecoverSeconds),
                LimpSeconds = authoring.LimpSeconds,
                BlendSeconds = authoring.BlendSeconds,
                LimpImpulse = authoring.LimpImpulse,
                LimpTone = authoring.LimpTone,
                StrengthLossPerImpulse = authoring.StrengthLossPerImpulse
            });
            if (authoring.BalanceController)
                AddComponent(entity, new BalanceControl { Enabled = 1 });
            AddBuffer<RagdollBody>(entity);
            AddBuffer<RagdollHit>(entity);
            var specs = AddBuffer<RagdollRoleSpec>(entity);
            foreach (var item in geometry)
            {
                var shape = item.Shape;
                AddBlobAsset(ref shape, out _);
                specs.Add(new RagdollRoleSpec
                {
                    Bone = GetEntity(bones[item.Role], TransformUsageFlags.Dynamic),
                    Role = item.Role,
                    ParentRole = item.ParentRole,
                    Shape = shape,
                    Mass = item.Mass,
                    AnchorInParent = item.AnchorInParent,
                    JointFrameInParent = item.JointFrameInParent,
                    JointFrameInChild = item.JointFrameInChild,
                    ConeAngle = item.ConeAngle,
                    PlaneRange = new float2(-math.PI * 0.5f, math.PI * 0.5f),
                    TwistRange = item.TwistRange,
                    Frequency = item.Frequency,
                    DampingRatio = 1f,
                    MaxTorque = item.MaxTorque,
                    TrackGain = item.TrackGain
                });
            }
        }

        void BakeGetUp(RagdollAuthoring authoring, RigAuthoring rigAuthoring, List<AnimationClip> animations, Entity entity)
        {
            var getUp = authoring.GetUpFromBack;
            var stand = authoring.StandAfterGetUp;
            if (getUp == null)
                return;
            DependsOn(getUp);
            if (stand == null)
            {
                Debug.LogError($"SA: '{authoring.name}' has a Get Up From Back clip but no Stand After Get Up clip, so it cannot get up. Assign the clip to play after getting up (usually the idle), or clear Get Up From Back.", authoring);
                return;
            }
            DependsOn(stand);
            if (rigAuthoring == null || !rigAuthoring.Inertialize)
            {
                Debug.LogError($"SA: '{authoring.name}' cannot get up: tick Rig Authoring > Inertialize, which blends the fallen pose into the get-up clip.", authoring);
                return;
            }
            AddComponent(entity, new RagdollGetUp
            {
                Clip = ClipHash(rigAuthoring, getUp, animations),
                Stand = ClipHash(rigAuthoring, stand, animations),
                StandWrap = stand.isLooping ? Wrap.Loop : Wrap.Clamp,
                MaxRootMove = math.max(0f, math.isfinite(authoring.GetUpMaxRootMove) ? authoring.GetUpMaxRootMove : 0f),
                MaxPelvisHeightError = math.max(0f, math.isfinite(authoring.GetUpMaxPelvisHeightError) ? authoring.GetUpMaxPelvisHeightError : 0f),
                MinUpAgreement = math.cos(math.radians(math.clamp(math.isfinite(authoring.GetUpMaxTilt) ? authoring.GetUpMaxTilt : 0f, 0f, 90f)))
            });
        }

        static uint ClipHash(RigAuthoring rigAuthoring, AnimationClip clip, List<AnimationClip> animations)
        {
            var name = new FixedString64Bytes();
            name.CopyFromTruncated(SA.Editor.AnimationDiscovery.Name(rigAuthoring, clip, animations));
            return SA.Names.Hash(name);
        }
    }
}
