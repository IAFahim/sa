using SA.Motion.Kinematics;
using SA.Motion.Numerics;
using Tl.Unity;
using UnityEngine;
#if UNITY_EDITOR
using UnityEditor.SceneManagement;
using UnityEngine.SceneManagement;
#endif
using Rotation = UnityEngine.Quaternion;

namespace SA.Tl
{
    [ExecuteAlways, DisallowMultipleComponent, RequireComponent(typeof(Animator)), AddComponentMenu("Tl/SA/Look At Weight")]
    public sealed class AnimatorLookAt : TlBinding<TimelineLookAtClip>, ITlTickEnd, IAnimatorPoseModifier
    {
        [SerializeField, Tooltip("Head or other bone owned by this Animator.")]
        Transform bone;
        [SerializeField, Tooltip("Direction this bone points in its own local space.")]
        Vector3 forward = Vector3.forward;

        Animator actor;
        TlDirector owner;
        Transform posed;
        Transform posedParent;
        Rotation before;
        Rotation after;
        LookAtSample total;
        TimelineLookAtState state;

        public override ITlTickEnd TickEnd => this;

        public bool TryBeginTicks(TlDirector director, uint rate)
        {
            if (owner != null && owner != director)
                return false;
            ResetState();
            actor = GetComponent<Animator>();
            owner = director;
            return true;
        }

        protected override void Apply(in TimelineLookAtClip value, int tick, int within, int length)
        {
            var sample = TimelineLookAtTrack.SampleOf(value, length > 0 ? within / (float)length : 0f);
            TimelineLookAtKind.Combine(ref total, sample);
        }

        public void EndTick(TlDirector director, int tick, uint rate)
        {
            if (director != owner)
                return;
            if (total.WeightSum > 0f)
                TimelineLookAtKind.Apply(total, ref state);
            else
                TimelineLookAtKind.Idle(ref state);
            total = default;
            ApplyPose();
        }

        public void ResetTicks(TlDirector director)
        {
            if (director == owner)
                ResetState();
        }

        public void ReleaseTicks(TlDirector director)
        {
            if (director != owner)
                return;
            owner = null;
            ResetState();
        }

        public override void ResetState()
        {
            RestorePose();
            total = default;
            state = default;
        }

        public void RestorePose() => RestorePose(null, null);

        void RestorePose(Transform ownedBone, Transform ownedParent)
        {
            if (posed != null && posed.localRotation.Equals(after))
            {
                bool alreadyChecked = ReferenceEquals(posed, ownedBone);
                if (ReferenceEquals(alreadyChecked ? ownedParent : posed.parent, posedParent) &&
                    (alreadyChecked || OwnsBone(posed)))
                    posed.localRotation = before;
            }
            posed = null;
            posedParent = null;
        }

        bool OwnsBone(Transform target) => actor != null && target != null && target != transform &&
            target.GetComponentInParent<Animator>(true) == actor;

        public void ApplyPose()
        {
            var target = state.Active && isActiveAndEnabled && actor != null && actor.isActiveAndEnabled && OwnsBone(bone)
                ? bone : null;
            var parent = target != null ? target.parent : null;
            RestorePose(target, parent);
            if (target == null)
                return;

            var offset = state.TargetOffset;
            var direction = transform.TransformPoint(new Vector3(offset.x, offset.y, offset.z)) - target.position;
            var rotation = target.rotation;
            var aimed = Aim.Solve(new Motion.Numerics.Quaternion(rotation.x, rotation.y, rotation.z, rotation.w),
                new Float3(forward.x, forward.y, forward.z), new Float3(direction.x, direction.y, direction.z),
                state.Weight, state.MaxRadians);
            before = target.localRotation;
            target.rotation = new Rotation(aimed.X, aimed.Y, aimed.Z, aimed.W);
            after = target.localRotation;
            posed = target;
            posedParent = parent;
        }

        void LateUpdate()
        {
            if (state.Active && Application.IsPlaying(gameObject))
                ApplyPose();
        }

#if UNITY_EDITOR
        void OnEnable() => EditorSceneManager.sceneSaving += BeforeSave;

        void BeforeSave(Scene scene, string path)
        {
            if (gameObject.scene == scene)
                ResetState();
        }
#endif

        void OnDisable()
        {
#if UNITY_EDITOR
            EditorSceneManager.sceneSaving -= BeforeSave;
#endif
            ResetState();
        }
    }
}
