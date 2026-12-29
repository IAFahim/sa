using System.Collections.Generic;
using UnityEngine;

namespace SA.Reactions
{
    [DisallowMultipleComponent]
    [RequireComponent(typeof(RigAuthoring))]
    public class RagdollAuthoring : MonoBehaviour, IMotionClips, IRigClipSource
    {
        public float TotalMass = 70f;
        public float GainScale = 1f;
        public int JointMode;
        public bool BalanceController;
        public float LimpTone = 0.05f;
        public float MaxStrength = 1f;
        public float RecoverSeconds = 1.2f;
        public float LimpSeconds = 4f;
        public float BlendSeconds = 0.7f;
        public float LimpImpulse = 260f;
        public float StrengthLossPerImpulse = 0.004f;
        public AnimationClip Flinch;
        [Range(0f, 1f)] public float FlinchWeight = 0.8f;
        [Header("Get up")]
        [Tooltip("Played once when the ragdoll lies on its back after Limp Seconds. Its first frame is placed on the body where it lies, so the character stands up there. Leave empty to blend straight back to the animation where the character stood.")]
        public AnimationClip GetUpFromBack;
        [Tooltip("The clip the character plays after the get-up ends, blended in over Blend Seconds. Usually the idle.")]
        public AnimationClip StandAfterGetUp;
        [Tooltip("Metres. The largest distance the character's root may move to reach the body. Farther away, the character stays down and the Console says why.")]
        [Min(0f)] public float GetUpMaxRootMove = 4f;
        [Tooltip("Metres. The largest difference between the pelvis height where the body lies and in the get-up clip's first frame. Larger, the character stays down and the Console says why.")]
        [Min(0f)] public float GetUpMaxPelvisHeightError = 0.25f;
        [Tooltip("Degrees. How far the pelvis and chest may be turned from the get-up clip's first frame. Face down is about 180, so the character stays down.")]
        [Range(0f, 90f)] public float GetUpMaxTilt = 50f;
        [Tooltip("Optional bone overrides. Avatar and bone-name discovery are used for empty entries.")]
        public Transform[] Overrides = new Transform[15];

        public void CollectClips(List<AnimationClip> clips)
        {
            if (Flinch != null)
                clips.Add(Flinch);
            if (GetUpFromBack != null)
                clips.Add(GetUpFromBack);
            if (StandAfterGetUp != null)
                clips.Add(StandAfterGetUp);
        }

        void Reset()
        {
            var rig = GetComponent<RigAuthoring>();
            rig.Engine = Engine.Cpu;
            rig.Inertialize = true;
        }
    }
}
