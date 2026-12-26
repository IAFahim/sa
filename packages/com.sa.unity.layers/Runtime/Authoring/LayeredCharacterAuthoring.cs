using System.Collections.Generic;
using SA.Animation;
using UnityEngine;

namespace SA.Layers
{
    [DisallowMultipleComponent]
    public sealed class LayeredCharacterAuthoring : MonoBehaviour, IRigClipSource
    {
        public MotionDatabaseAsset MotionDatabase;
        public PoseRecoveryAsset PoseRecovery;
        public float QueryIntervalSeconds = 0.08f;
        public float ForceSearchTurnRadians = 0.45f;
        public float ForceSearchSpeedDelta = 1.5f;
        public byte BudgetGroupCount = 1;
        public byte BudgetGroupIndex = 0;
        public bool EnableFootLock = false;
        public FootLockParams FootLock = FootLockParams.Default;
        public bool EnableMotionWarp = true;
        public bool EnableTimelineDrivers = true;
        public Transform RootBone;
        public Transform PelvisBone;
        public Transform LeftFootBone;
        public Transform RightFootBone;
        public Transform ChestBone;

        public void CollectClips(List<AnimationClip> clips)
        {
            if (MotionDatabase != null && MotionDatabase.Clips != null)
            {
                foreach (var entry in MotionDatabase.Clips)
                    if (entry.Clip != null && !clips.Contains(entry.Clip))
                        clips.Add(entry.Clip);
            }
            if (PoseRecovery != null && PoseRecovery.Entries != null)
            {
                foreach (var entry in PoseRecovery.Entries)
                    if (entry.Clip != null && !clips.Contains(entry.Clip))
                        clips.Add(entry.Clip);
            }
        }
    }
}
