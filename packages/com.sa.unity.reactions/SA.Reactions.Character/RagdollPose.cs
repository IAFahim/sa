using System;
using SA;
using Unity.Collections;
using Unity.Entities;
using Unity.Mathematics;

namespace SA.Reactions
{
    static class RagdollPose
    {
        public static bool Evaluate(EntityManager manager, Entity rig, out NativeArray<float3> position, out NativeArray<quaternion> rotation)
        {
            position = default;
            rotation = default;
            var skeleton = manager.GetComponentData<Rig>(rig).Value;
            if (!skeleton.IsCreated)
                return false;
            var states = manager.GetBuffer<ClipState>(rig).ToNativeArray(Allocator.Temp);
            Compose(manager, rig, ref skeleton.Value, states.AsReadOnlySpan(), out position, out rotation);
            SA.IK.ModelConstraints.Apply(manager, rig, position, rotation);
            return true;
        }

        public static bool EvaluateClip(EntityManager manager, Entity rig, ClipId clip, float phase, out NativeArray<float3> position, out NativeArray<quaternion> rotation)
        {
            position = default;
            rotation = default;
            var skeleton = manager.GetComponentData<Rig>(rig).Value;
            if (!skeleton.IsCreated || clip.IsNone)
                return false;
            Span<ClipState> only = stackalloc ClipState[1];
            only[0] = new ClipState { Clip = clip, Mask = MaskId.Full, Wrap = Wrap.Clamp, Phase = math.saturate(phase), Speed = 1f, Weight = 1f, Fade = 1f };
            Compose(manager, rig, ref skeleton.Value, only, out position, out rotation);
            return true;
        }

        static void Compose(EntityManager manager, Entity rig, ref RigBlob blob, ReadOnlySpan<ClipState> states, out NativeArray<float3> position, out NativeArray<quaternion> rotation)
        {
            var clips = manager.GetBuffer<ClipAsset>(rig).ToNativeArray(Allocator.Temp);
            var masks = manager.GetBuffer<MaskAsset>(rig).ToNativeArray(Allocator.Temp);
            position = new NativeArray<float3>(blob.Bones.Length, Allocator.Temp);
            rotation = new NativeArray<quaternion>(blob.Bones.Length, Allocator.Temp);
            for (var b = 0; b < blob.Bones.Length; b++)
            {
                var pose = Evaluation.Bone(ref blob, clips.AsReadOnlySpan(), masks.AsReadOnlySpan(), states, b);
                var parent = blob.Bones[b].Parent;
                rotation[b] = parent < 0 ? pose.Rotation : math.mul(rotation[parent], pose.Rotation);
                position[b] = parent < 0 ? pose.Position : position[parent] + math.rotate(rotation[parent], pose.Position);
            }
        }
    }
}
