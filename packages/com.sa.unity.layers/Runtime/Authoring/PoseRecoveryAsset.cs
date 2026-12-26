using System;
using System.Collections.Generic;
using SA.Animation;
using UnityEngine;

namespace SA.Layers
{
    [CreateAssetMenu(menuName = "SA/Pose Recovery Database", fileName = "PoseRecoveryDatabase")]
    public sealed class PoseRecoveryAsset : ScriptableObject
    {
        [Serializable]
        public struct PoseEntry
        {
            public AnimationClip Clip;
            public StandardPoseMainFlags MainFlags;
            public StandardPoseLimbFlags LimbFlags;
            public uint Tags;
            public bool EntryPointOnly;
        }

        public float SampleRateHz = 30f;
        public float VelToleranceSq = 0.20f;
        public float AngVelToleranceSq = 0.50f;
        public float MotionlessSeconds = 0.60f;
        public float BlendSeconds = 0.25f;
        public float PositionWeight = 1f;
        public float VelocityWeight = 0.25f;
        public float MainFlagPenalty = 25f;
        public float LimbFlagPenalty = 2f;
        public List<string> TrackedBoneNames = new List<string>();
        public List<PoseEntry> Entries = new List<PoseEntry>();
    }
}
