using System.Collections.Generic;
using UnityEngine;

namespace SA
{
    public interface IRigClipSource
    {
        void CollectClips(List<AnimationClip> clips);
    }
}
