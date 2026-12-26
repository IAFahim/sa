using System;
using Tl.Unity;
using UnityEngine;
using UnityEngine.Animations;
using UnityEngine.Playables;

namespace SA.Tl
{
    [Serializable]
    internal struct AnimatorClipSource
    {
        public AnimationClipRef Key;
        public AnimationClip Asset;
    }

    public abstract class AnimatorClipBinding<T> : TlBinding<T> where T : unmanaged
    {
        [SerializeField, HideInInspector] AnimatorClipSource[] sources = Array.Empty<AnimatorClipSource>();
        Animator target;
        PlayableGraph graph;
        AnimationClipPlayable current;
        AnimationPlayableOutput output;
        AnimationClip active;
        Pose[] original;
        bool reported;

        readonly struct Pose
        {
            readonly Transform bone;
            readonly Vector3 position;
            readonly Quaternion rotation;
            readonly Vector3 scale;

            public Pose(Transform item)
            {
                bone = item;
                position = item.localPosition;
                rotation = item.localRotation;
                scale = item.localScale;
            }

            public void Restore()
            {
                if (bone == null)
                    return;
                bone.SetLocalPositionAndRotation(position, rotation);
                bone.localScale = scale;
            }
        }

        public void Register(AnimationClipRef key, AnimationClip asset)
        {
            if (!key.IsSet || asset == null)
                return;
            ResetState();
            var index = 0;
            while (index < sources.Length && !sources[index].Key.Is(key))
                index++;
            if (index == sources.Length)
                Array.Resize(ref sources, index + 1);
            sources[index] = new AnimatorClipSource { Key = key, Asset = asset };
        }

        protected abstract void ReleaseOtherBinding();

        protected AnimationClip Resolve(in AnimationClipRef key)
        {
            foreach (var source in sources)
                if (source.Key.Is(key) && source.Asset != null && !source.Asset.legacy)
                    return source.Asset;
            if (!reported)
            {
                Debug.LogWarning($"{name}: assign a non-legacy AnimationClip in Timeline and run Tools > SA > Bind Tl Animator Clips on the director.", this);
                reported = true;
            }
            return null;
        }

        protected void SamplePose(AnimationClip asset, double seconds, float weight)
        {
            if (asset == null || !(weight > 0f) || !double.IsFinite(seconds))
            {
                Release();
                return;
            }
            if (target == null)
                target = GetComponent<Animator>();
            if (target == null || !target.isActiveAndEnabled)
            {
                Release();
                if (!reported)
                {
                    Debug.LogWarning($"{name}: add and enable an Animator on the Tl track target.", this);
                    reported = true;
                }
                return;
            }
            if (active != asset || !graph.IsValid())
            {
                Release();
                ReleaseOtherBinding();
                var bones = target.GetComponentsInChildren<Transform>(true);
                original = new Pose[bones.Length];
                for (var i = 0; i < bones.Length; i++)
                    original[i] = new Pose(bones[i]);
                graph = PlayableGraph.Create(name);
                graph.SetTimeUpdateMode(DirectorUpdateMode.Manual);
                current = AnimationClipPlayable.Create(graph, asset);
                current.SetSpeed(0);
                output = AnimationPlayableOutput.Create(graph, name, target);
                output.SetSourcePlayable(current);
                graph.Play();
                active = asset;
            }
            var time = Math.Clamp(seconds, 0d, asset.length);
            if (asset.isLooping && time >= asset.length && asset.length > 0)
                time = asset.length * (1d - 1e-7d);
            current.SetTime(time);
            output.SetWeight(weight);
            graph.Evaluate(0);
        }

        protected void UnsupportedLayer()
        {
            Release();
            if (reported)
                return;
            Debug.LogWarning($"{name}: set Scrub Clip to layer 0 and Override for scene Animator playback.", this);
            reported = true;
        }

        public override void ResetState()
        {
            reported = false;
            Release();
        }

        void Release()
        {
            if (graph.IsValid())
                graph.Destroy();
            if (original != null)
                foreach (var pose in original)
                    pose.Restore();
            original = null;
            active = null;
        }

        protected void OnDisable() => ResetState();
        protected void OnDestroy() => ResetState();
    }
}
