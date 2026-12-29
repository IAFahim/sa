using System;
using System.Collections.Generic;
#if UNITY_EDITOR
using UnityEditor.SceneManagement;
using UnityEngine.SceneManagement;
#endif
using Tl.Unity;
using UnityEngine;
using UnityEngine.Animations;
using UnityEngine.Playables;

[assembly: System.Runtime.CompilerServices.InternalsVisibleTo("SA.Tl.Animator.Motion")]

namespace SA.Tl
{
    public interface IAnimatorPoseModifier
    {
        void RestorePose();
        void ApplyPose();
    }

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
        Coroutine watching;
        float sampledWeight;
        float outputWeight;
        Support support;
        IAnimatorPoseModifier modifier;
        readonly List<Pose> original = new List<Pose>();
        Animator poseOwner;
        bool reported;

        readonly struct Pose
        {
            readonly Transform bone;
            readonly Transform parent;
            readonly Vector3 position;
            readonly Quaternion rotation;
            readonly Vector3 scale;

            public Pose(Transform item, bool owned)
            {
                bone = item;
                parent = owned ? item.parent : null;
                position = item.localPosition;
                rotation = item.localRotation;
                scale = item.localScale;
            }

            public bool OwnedBy(Animator owner) => owner != null && bone != null &&
                ReferenceEquals(bone.parent, parent) && bone.GetComponentInParent<Animator>(true) == owner;

            public void Blend(float weight)
            {
                if (bone == null)
                    return;
                bone.GetLocalPositionAndRotation(out var sampledPosition, out var sampledRotation);
                bone.SetLocalPositionAndRotation(
                    Vector3.LerpUnclamped(position, sampledPosition, weight),
                    Quaternion.SlerpUnclamped(rotation, sampledRotation, weight));
                bone.localScale = Vector3.LerpUnclamped(scale, bone.localScale, weight);
            }

            public void Restore()
            {
                if (bone == null)
                    return;
                bone.SetLocalPositionAndRotation(position, rotation);
                bone.localScale = scale;
            }
        }

        readonly struct Support
        {
            readonly Transform root;
            readonly Transform hips;
            readonly Transform left;
            readonly Transform right;
            readonly Transform leftToes;
            readonly Transform rightToes;
            readonly float rest;

            public Support(Animator actor)
            {
                root = actor.transform;
                hips = actor.GetBoneTransform(HumanBodyBones.Hips);
                left = actor.GetBoneTransform(HumanBodyBones.LeftFoot);
                right = actor.GetBoneTransform(HumanBodyBones.RightFoot);
                leftToes = actor.GetBoneTransform(HumanBodyBones.LeftToes);
                rightToes = actor.GetBoneTransform(HumanBodyBones.RightToes);
                rest = 0f;
                rest = Height();
            }

            public bool Valid => hips != null && left != null && right != null;

            public float Height()
            {
                if (!Valid)
                    return 0f;
                var normal = root.up;
                var low = Mathf.Min(Vector3.Dot(left.position, normal), Vector3.Dot(right.position, normal));
                if (leftToes != null && rightToes != null)
                    low = Mathf.Min(low, Mathf.Min(Vector3.Dot(leftToes.position, normal), Vector3.Dot(rightToes.position, normal)));
                return low - Vector3.Dot(root.position, normal);
            }

            public void Match(float sample, float weight)
            {
                if (Valid)
                    hips.position += root.up * (Mathf.LerpUnclamped(rest, sample, weight) - Height());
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

        protected void SamplePose(AnimationClip asset, double seconds, float weight) =>
            SamplePose(asset, seconds, weight, asset == null ? 0f : asset.length);

        internal void SamplePose(AnimationClip asset, double seconds, float weight, float length)
        {
            if (asset == null || !(weight > 0f) || !double.IsFinite(seconds))
            {
                Release();
                return;
            }
            if (target == null)
            {
                Release();
                target = GetComponent<Animator>();
            }
            if (target == null || !target.isActiveAndEnabled)
            {
                Release();
                if (isActiveAndEnabled && !reported)
                {
                    Debug.LogWarning($"{name}: add and enable an Animator on the Tl track target.", this);
                    reported = true;
                }
                return;
            }
            if (active != asset || !graph.IsValid() || (watching != null && target.runtimeAnimatorController != null))
            {
                Release();
                if (!isActiveAndEnabled)
                    return;
                ReleaseOtherBinding();
                modifier = target.GetComponent<IAnimatorPoseModifier>();
                modifier?.RestorePose();
                Capture(target.transform);
#if UNITY_EDITOR
                if (!Application.IsPlaying(gameObject))
                    EditorSceneManager.sceneSaving += BeforeSave;
#endif
                graph = PlayableGraph.Create(name);
                var live = Application.IsPlaying(gameObject);
                var controlled = live && target.runtimeAnimatorController != null;
                graph.SetTimeUpdateMode(controlled ? DirectorUpdateMode.GameTime : DirectorUpdateMode.Manual);
                current = AnimationClipPlayable.Create(graph, asset);
                current.SetSpeed(0);
                output = AnimationPlayableOutput.Create(graph, name, target);
                if (live)
                    output.SetSortingOrder(1);
                output.SetSourcePlayable(current);
                outputWeight = -1f;
                graph.Play();
                active = asset;
                if (live && !controlled)
                    watching = StartCoroutine(ObserveController());
            }
            var time = Math.Clamp(seconds, 0d, length);
            if (time >= length && length > 0 && asset.isLooping)
                time = length * (1d - 1e-7d);
            current.SetTime(time);
            sampledWeight = weight;
            var blendFromRest = weight < 1f && target.isHuman && target.runtimeAnimatorController == null;
            if (blendFromRest && !support.Valid)
            {
                foreach (var pose in original)
                    pose.Restore();
                support = new Support(target);
            }
            var influence = blendFromRest ? 1f : weight;
            if (outputWeight != influence)
            {
                output.SetWeight(influence);
                outputWeight = influence;
            }
            modifier?.RestorePose();
            graph.Evaluate(0);
            if (blendFromRest)
            {
                var height = support.Height();
                foreach (var pose in original)
                    pose.Blend(weight);
                support.Match(height, weight);
            }
            modifier?.ApplyPose();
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

        internal void CaptureOwnedPose(Animator owner)
        {
            poseOwner = owner;
            Capture(owner.transform);
        }

        protected void Capture(Transform bone)
        {
            original.Add(new Pose(bone, poseOwner != null));
            for (var i = 0; i < bone.childCount; i++)
            {
                var child = bone.GetChild(i);
                if (!child.TryGetComponent<Animator>(out _))
                    Capture(child);
            }
        }

#if UNITY_EDITOR
        void BeforeSave(Scene scene, string path)
        {
            if (gameObject.scene == scene)
                ResetState();
        }
#endif

        System.Collections.IEnumerator ObserveController()
        {
            while (target != null && target.isActiveAndEnabled && target.runtimeAnimatorController == null)
                yield return null;
            watching = null;
            if (target == null || !target.isActiveAndEnabled || !graph.IsValid())
            {
                Release();
                yield break;
            }
            var held = active;
            var time = current.GetTime();
            Release();
            SamplePose(held, time, sampledWeight);
        }

        void Release()
        {
            if (watching != null)
            {
                StopCoroutine(watching);
                watching = null;
            }
            if (graph.IsValid())
            {
                output.SetTarget(null);
                graph.Destroy();
            }
            if (original.Count == 0)
                return;
            modifier?.RestorePose();
            modifier = null;
#if UNITY_EDITOR
            EditorSceneManager.sceneSaving -= BeforeSave;
#endif
            foreach (var pose in original)
                if (ReferenceEquals(poseOwner, null) || pose.OwnedBy(poseOwner))
                    pose.Restore();
            original.Clear();
            poseOwner = null;
            support = default;
            active = null;
        }

        protected void OnDisable() => ResetState();
        protected void OnDestroy() => ResetState();
    }
}
