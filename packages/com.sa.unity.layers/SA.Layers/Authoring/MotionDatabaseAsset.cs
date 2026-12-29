using System;
using System.Collections.Generic;
using SA.Animation;
using Unity.Mathematics;
using UnityEngine;

namespace SA.Layers
{
    [CreateAssetMenu(menuName = "SA/Motion Matching Database", fileName = "MotionMatchingDatabase")]
    public sealed class MotionDatabaseAsset : ScriptableObject
    {
        [Serializable]
        public struct ClipEntry
        {
            public AnimationClip Clip;
            public uint Tags;
            public bool AllowMirror;
            public bool Looping;
            public bool UseFallbackVelocity;
            public Vector2 FallbackPlanarVelocity;
            public float FallbackTurnRateRadians;
            public float ExcludeStartSeconds;
            public float ExcludeEndSeconds;
        }

        public float SampleRateHz = 30f;
        public Vector3 Horizons = new Vector3(0.2f, 0.4f, 0.6f);
        public int LeafSize = 16;
        public string RootBoneName = "Root";
        public string PelvisBoneName = "Hips";
        public string LeftFootBoneName = "LeftFoot";
        public string RightFootBoneName = "RightFoot";
        public string ChestBoneName = "Chest";
        public MotionDatabaseWeights Weights = MotionDatabaseWeights.Default;
        public FootLockParams FootLock = FootLockParams.Default;
        public List<ClipEntry> Clips = new List<ClipEntry>();
    }
}
