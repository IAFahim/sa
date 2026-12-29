using System;
using System.Runtime.CompilerServices;
using Tl.Unity;
using UnityEngine;

[assembly: InternalsVisibleTo("SA.Tl.Reactions.GameObject.Tests")]

namespace SA.Tl.Reactions
{
    [DisallowMultipleComponent, AddComponentMenu("Tl/SA/Reaction Drive")]
    public sealed class GameObjectReactionDrive : TlBinding<TimelineReactionClip>, ITlTickEnd
    {
        [SerializeField, Tooltip("Dynamic pelvis or other hit body belonging to this actor. Use Restore Reaction Drives before moving the rig to an unrelated actor.")]
        Rigidbody hitBody;
        [SerializeField, Tooltip("World-space hit point from this transform. The hit travels opposite the bound actor's forward axis.")]
        Transform hitPoint;
        [SerializeField, Min(0f), Tooltip("Impulse in newton-seconds at full hit weight.")]
        float fullHitImpulse = 10f;
        [SerializeField, Tooltip("The existing Slerp drives on this actor's dynamic ragdoll joints.")]
        ConfigurableJoint[] drives = Array.Empty<ConfigurableJoint>();

        struct Drive
        {
            public ConfigurableJoint Joint;
            public Rigidbody Body;
            public Rigidbody Connected;
            public JointDrive Baseline;
            public JointDrive Written;
            public bool Owned;
            public bool Yielded;
        }

        TlDirector owner;
        Rigidbody body;
        Transform point;
        Drive[] bound = Array.Empty<Drive>();
        ReactionSample total;
        TimelineReactionState state;
        bool prepared;
        bool pending;
        bool live;
        bool limp;
        bool hasDriveWrites;
        bool warned;

        public override ITlTickEnd TickEnd => this;

        public bool TryBeginTicks(TlDirector director, uint rate)
        {
            if (owner != null && owner != director)
                return false;
            ResetState();
            owner = director;
            return true;
        }

        protected override void Apply(in TimelineReactionClip value, int tick, int within, int length)
        {
            var sample = TimelineReactionTrack.SampleOf(value, length > 0 ? within / (float)length : 0f);
            if (!float.IsFinite(sample.PhysicsWeight))
                sample.PhysicsWeight = 0f;
            if (!float.IsFinite(sample.HitImpulseWeight))
                sample.HitImpulseWeight = 0f;
            TimelineReactionKind.Combine(ref total, sample);
        }

        public void EndTick(TlDirector director, int tick, uint rate)
        {
            if (director != owner)
                return;
            var sample = total;
            total = default;
            if (!Application.IsPlaying(gameObject))
                return;
            QueueSample(sample, director.IsLiveForwardPlayback);
        }

        internal void QueueSample(in ReactionSample sample, bool livePlayback)
        {
            TimelineReactionKind.Apply(sample, ref state);
            pending = true;
            live = livePlayback;
        }

        internal void FixedUpdate()
        {
            if (!pending)
                return;
            pending = false;
            if (owner == null || !isActiveAndEnabled)
                return;
            var driveWeight = state.PhysicsWeight;
            var impact = live && state.HitImpulseWeight > 1e-4f;
            var trigger = live && state.TriggerRagdoll;
            if (!trigger && !impact && driveWeight <= 1e-4f)
            {
                if (!limp)
                    ReleaseDrives();
                return;
            }
            if (!Prepare())
            {
                RestoreControl();
                if (!warned)
                    Debug.LogWarning($"{name}: assign this actor's dynamic Hit Body and Hit Point and its existing dynamic Slerp Drives.", this);
                warned = true;
                return;
            }
            if (trigger)
                limp = true;
            if (limp || driveWeight > 1e-4f)
                SetStrength(limp ? 0f : 1f - driveWeight);
            else
                ReleaseDrives();
            if (!impact)
                return;
            var magnitude = fullHitImpulse * state.HitImpulseWeight;
            var force = -transform.forward * magnitude;
            var position = point.position;
            if (magnitude <= 0f || !Finite(force) || !Finite(position))
                return;
            var lever = position - body.worldCenterOfMass;
            if (Finite(lever) && Finite(Vector3.Cross(lever, force)))
                body.AddForceAtPosition(force, position, ForceMode.Impulse);
        }

        bool Prepare()
        {
            if (!Dynamic(hitBody) || hitPoint == null || !hitPoint.gameObject.activeInHierarchy || drives == null ||
                drives.Length == 0 || !float.IsFinite(fullHitImpulse) || fullHitImpulse < 0f ||
                NearestReceiver(hitBody) != this || NearestReceiver(hitPoint) != this)
                return false;
            if (!prepared)
                return PrepareDrives();
            if (body != hitBody || point != hitPoint || bound.Length != drives.Length)
                return false;
            for (var i = 0; i < bound.Length; i++)
            {
                ref var drive = ref bound[i];
                if (drive.Joint == null || drive.Joint != drives[i] || !Dynamic(drive.Body) ||
                    drive.Joint.rotationDriveMode != RotationDriveMode.Slerp ||
                    (drive.Body != body && NearestReceiver(drive.Joint) != this))
                    return false;
                var connected = drive.Connected;
                if (drive.Joint.connectedBody != connected ||
                    (connected != null && connected != body && NearestReceiver(connected) != this))
                    return false;
            }
            return true;
        }

        bool PrepareDrives()
        {
            if (bound.Length != drives.Length)
                bound = new Drive[drives.Length];
            for (var i = 0; i < drives.Length; i++)
            {
                var joint = drives[i];
                if (joint == null || NearestReceiver(joint) != this)
                    return false;
                var jointBody = joint.GetComponent<Rigidbody>();
                if (!Dynamic(jointBody) || joint.rotationDriveMode != RotationDriveMode.Slerp)
                    return false;
                var connected = joint.connectedBody;
                if (connected != null && connected != hitBody && NearestReceiver(connected) != this)
                    return false;
                for (var j = 0; j < i; j++)
                    if (bound[j].Joint == joint)
                        return false;
                bound[i] = new Drive { Joint = joint, Body = jointBody, Connected = connected };
            }

            for (var parent = transform.parent; parent != null;)
            {
                var enclosing = NearestReceiver(parent);
                if (enclosing == null)
                    break;
                if (enclosing.prepared && enclosing.HasTargetsOwnedBy(this))
                    enclosing.RestoreControl();
                parent = enclosing.transform.parent;
            }

            for (var i = 0; i < bound.Length; i++)
                if (!HasStrength(bound[i].Joint.slerpDrive))
                    return false;
            body = hitBody;
            point = hitPoint;
            prepared = true;
            return true;
        }

        bool HasTargetsOwnedBy(GameObjectReactionDrive receiver)
        {
            if ((body != null && NearestReceiver(body) == receiver) ||
                (point != null && NearestReceiver(point) == receiver))
                return true;
            for (var i = 0; i < bound.Length; i++)
            {
                ref var drive = ref bound[i];
                if ((drive.Joint != null && NearestReceiver(drive.Joint) == receiver) ||
                    (drive.Connected != null && NearestReceiver(drive.Connected) == receiver))
                    return true;
            }
            return false;
        }

        static GameObjectReactionDrive NearestReceiver(Component target)
        {
            var receiver = target.GetComponentInParent<GameObjectReactionDrive>();
            while (receiver != null && !receiver.isActiveAndEnabled)
            {
                var parent = receiver.transform.parent;
                receiver = parent == null ? null : parent.GetComponentInParent<GameObjectReactionDrive>();
            }
            return receiver;
        }

        static bool Dynamic(Rigidbody target) => target != null && !target.isKinematic && target.gameObject.activeInHierarchy;
        static bool Finite(Vector3 value) => float.IsFinite(value.x) && float.IsFinite(value.y) && float.IsFinite(value.z);

        void SetStrength(float strength)
        {
            for (var i = 0; i < bound.Length; i++)
            {
                ref var entry = ref bound[i];
                if (entry.Yielded)
                    continue;
                var current = entry.Joint.slerpDrive;
                if (!entry.Owned)
                {
                    if (!HasStrength(current))
                        continue;
                    entry.Baseline = current;
                }
                else if (!SameDrive(current, entry.Written))
                {
                    entry.Owned = false;
                    entry.Yielded = true;
                    continue;
                }

                var drive = current;
                drive.positionSpring = strength > 0f ? entry.Baseline.positionSpring * strength : 0f;
                drive.positionDamper = strength > 0f ? entry.Baseline.positionDamper * strength : 0f;
                drive.maximumForce = strength > 0f ? entry.Baseline.maximumForce * strength : 0f;
                if (SameDrive(current, drive))
                    entry.Written = current;
                else
                {
                    entry.Joint.slerpDrive = drive;
                    entry.Written = entry.Joint.slerpDrive;
                }
                entry.Owned = true;
                hasDriveWrites = true;
            }
        }

        static bool SameDrive(in JointDrive a, in JointDrive b) =>
            a.positionSpring == b.positionSpring && a.positionDamper == b.positionDamper && a.maximumForce == b.maximumForce;

        static bool HasStrength(in JointDrive drive) =>
            float.IsFinite(drive.positionSpring) && float.IsFinite(drive.positionDamper) &&
            drive.positionSpring >= 0f && drive.positionDamper >= 0f &&
            (drive.positionSpring > 0f || drive.positionDamper > 0f) && drive.maximumForce > 0f;

        void ReleaseDrives()
        {
            if (!hasDriveWrites)
                return;
            for (var i = 0; i < bound.Length; i++)
            {
                ref var entry = ref bound[i];
                if (entry.Owned && entry.Joint != null && entry.Joint.transform.IsChildOf(transform) &&
                    entry.Joint.rotationDriveMode == RotationDriveMode.Slerp)
                {
                    var current = entry.Joint.slerpDrive;
                    if (SameDrive(current, entry.Written))
                    {
                        current.positionSpring = entry.Baseline.positionSpring;
                        current.positionDamper = entry.Baseline.positionDamper;
                        current.maximumForce = entry.Baseline.maximumForce;
                        entry.Joint.slerpDrive = current;
                    }
                }
                entry.Owned = false;
                entry.Yielded = false;
            }
            hasDriveWrites = false;
        }

        [ContextMenu("Restore Reaction Drives")]
        public void RestoreControl()
        {
            limp = false;
            ResetState();
            prepared = false;
        }

        public override void ResetState()
        {
            total = default;
            state = default;
            pending = false;
            live = false;
            if (!limp)
                ReleaseDrives();
        }

        public void ResetTicks(TlDirector director)
        {
            if (owner == director)
                ResetState();
        }

        public void ReleaseTicks(TlDirector director)
        {
            if (owner != director)
                return;
            ResetState();
            owner = null;
            warned = false;
        }

        void OnDisable() => RestoreControl();
    }
}
