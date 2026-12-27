using System.Globalization;
using SA.Humanoid;
using SA.Motion.Unity;
using Unity.Collections;
using Unity.Entities;
using Unity.Mathematics;
using Unity.Physics;
using Unity.Physics.Extensions;
using Unity.Physics.Systems;
using Unity.Transforms;
using GroundedRecoveryAnchor = SA.Animation.GroundedRecoveryAnchor;
using MotionPose = SA.Motion.Numerics.Pose;

namespace SA.Reactions
{
    [UpdateInGroup(typeof(BeforePhysicsSystemGroup))]
    public partial struct RagdollControlSystem : ISystem
    {
        public void OnUpdate(ref SystemState state)
        {
            var manager = state.EntityManager;
            var dt = SystemAPI.Time.DeltaTime;
            using var rigs = new NativeList<Entity>(Allocator.Temp);
            foreach (var (ragdoll, entity) in SystemAPI.Query<RefRO<Ragdoll>>().WithEntityAccess())
                if (ragdoll.ValueRO.Spawned == 1)
                    rigs.Add(entity);
            foreach (var rig in rigs)
                Control(manager, rig, dt);
        }

        static void Control(EntityManager manager, Entity rig, float dt)
        {
            if (manager.HasComponent<RagdollGetUp>(rig))
            {
                var getUp = manager.GetComponentData<RagdollGetUp>(rig);
                if (!HasUnitRootScale(manager, rig))
                {
                    DropSuspendedHits(manager, rig, false);
                    SuspendMotors(manager, rig);
                    if (getUp.Decision != GetUpDecision.NonUnitScale)
                    {
                        getUp.Decision = GetUpDecision.NonUnitScale;
                        getUp.Warned = 1;
                        manager.SetComponentData(rig, getUp);
                        Report(manager, rig, getUp.Decision, "");
                    }
                    return;
                }
                if (getUp.Decision == GetUpDecision.NonUnitScale)
                {
                    DropSuspendedHits(manager, rig, true);
                    getUp.Decision = GetUpDecision.None;
                    getUp.Warned = 0;
                    manager.SetComponentData(rig, getUp);
                }
            }
            var ragdoll = manager.GetComponentData<Ragdoll>(rig);
            var bodies = manager.GetBuffer<RagdollBody>(rig).ToNativeArray(Allocator.Temp);
            var specs = manager.GetBuffer<RagdollRoleSpec>(rig).ToNativeArray(Allocator.Temp);
            var before = ragdoll.Mode;
            ApplyHits(manager, rig, ref ragdoll, bodies);
            if (ragdoll.Mode == RagdollMode.Limp && before != RagdollMode.Limp)
                KnockedDown(manager, rig, before);
            if (ragdoll.Mode == RagdollMode.Limp)
            {
                ragdoll.Strength = 0f;
                ragdoll.Timer += dt;
                if (ragdoll.Timer >= ragdoll.LimpSeconds)
                    Recover(manager, rig, ref ragdoll, bodies);
            }
            else
            {
                ragdoll.Strength = math.min(ragdoll.MaxStrength, ragdoll.Strength + ragdoll.RecoverRate * dt);
                if (ragdoll.Mode == RagdollMode.GetUp)
                    GettingUp(manager, rig, ref ragdoll, bodies);
            }
            manager.SetComponentData(rig, ragdoll);
            var balanced = ragdoll.Mode == RagdollMode.Tracking && manager.HasComponent<BalanceControl>(rig) && manager.GetComponentData<BalanceControl>(rig).Enabled != 0 && manager.GetComponentData<BalanceControl>(rig).Ready != 0;
            var tone = ragdoll.Mode == RagdollMode.Limp ? ragdoll.LimpTone : ragdoll.Strength;
            WriteTargets(manager, rig, balanced ? 0f : ragdoll.Strength, balanced ? 0f : tone, bodies, specs);
        }

        internal static bool GetUpScaleIsUnsupported(EntityManager manager, Entity rig) =>
            manager.HasComponent<RagdollGetUp>(rig) && !HasUnitRootScale(manager, rig);

        static bool HasUnitRootScale(EntityManager manager, Entity rig)
        {
            const float minScale = 0.98f;
            const float maxScale = 1.02f;
            if (!manager.HasComponent<LocalTransform>(rig) || !manager.HasComponent<LocalToWorld>(rig))
                return false;
            var scale = manager.GetComponentData<LocalTransform>(rig).Scale;
            if (!(scale >= minScale && scale <= maxScale))
                return false;
            var basis = manager.GetComponentData<LocalToWorld>(rig).Value;
            var x = basis.c0.xyz;
            var y = basis.c1.xyz;
            var z = basis.c2.xyz;
            var axes = new float3(math.length(x), math.length(y), math.length(z));
            return math.all(axes >= minScale) && math.all(axes <= maxScale)
                && math.all(math.abs(new float3(math.dot(x, y), math.dot(y, z), math.dot(z, x))) <= 1e-4f)
                && math.dot(math.cross(x, y), z) > 0f;
        }

        static void DropSuspendedHits(EntityManager manager, Entity rig, bool restoring)
        {
            const int capacityLimit = 32;
            if (!manager.HasBuffer<RagdollHit>(rig))
                return;
            var hits = manager.GetBuffer<RagdollHit>(rig);
            if (hits.Length > 0)
                hits.Clear();
            if (restoring || hits.Capacity > capacityLimit)
                hits.TrimExcess();
        }

        internal static void SuspendMotors(EntityManager manager, Entity rig)
        {
            if (!manager.HasBuffer<RagdollBody>(rig))
                return;
            foreach (var entry in manager.GetBuffer<RagdollBody>(rig, true))
            {
                var body = entry.Body;
                if (manager.HasComponent<PoseTrack>(body))
                {
                    var track = manager.GetComponentData<PoseTrack>(body);
                    if (track.Gain != 0f)
                    {
                        track.Gain = 0f;
                        manager.SetComponentData(body, track);
                    }
                }
                if (manager.HasComponent<PoseDrive>(body))
                {
                    var drive = manager.GetComponentData<PoseDrive>(body);
                    if (drive.Strength != 0f || drive.MaxTorque != 0f)
                    {
                        drive.Strength = 0f;
                        drive.MaxTorque = 0f;
                        manager.SetComponentData(body, drive);
                    }
                }
                if (manager.HasComponent<TorqueDrive>(body))
                {
                    var torque = manager.GetComponentData<TorqueDrive>(body);
                    if (torque.Stiffness != 0f || torque.Damping != 0f || torque.MaxTorque != 0f)
                    {
                        torque.Stiffness = 0f;
                        torque.Damping = 0f;
                        torque.MaxTorque = 0f;
                        manager.SetComponentData(body, torque);
                    }
                }
            }
        }

        const float LocalShare = 0.4f;
        const float MaxLocalSpeed = 4f;
        const float ResetStrength = 0.8f;

        static void ApplyHits(EntityManager manager, Entity rig, ref Ragdoll ragdoll, NativeArray<RagdollBody> bodies)
        {
            var hits = manager.GetBuffer<RagdollHit>(rig);
            if (hits.Length == 0)
                return;
            using var ownedStaging = new NativeArray<PhysicsVelocity>(bodies.Length, Allocator.Temp);
            var staged = ownedStaging;
            for (var i = 0; i < hits.Length; i++)
            {
                var hit = hits[i];
                if (hit.Role < 0 || hit.Role >= bodies.Length
                    || !math.all(math.isfinite(hit.Impulse)) || !math.all(math.isfinite(hit.Point)))
                    continue;
                var magnitude = math.length(hit.Impulse);
                if (!math.isfinite(magnitude))
                    continue;
                var totalMass = 0f;
                for (var role = 0; role < bodies.Length; role++)
                    totalMass += 1f / math.max(1e-6f, manager.GetComponentData<PhysicsMass>(bodies[role].Body).InverseMass);
                var valid = true;
                for (var role = 0; role < bodies.Length; role++)
                {
                    var body = bodies[role].Body;
                    var velocity = manager.GetComponentData<PhysicsVelocity>(body);
                    var mass = manager.GetComponentData<PhysicsMass>(body);
                    velocity.ApplyLinearImpulse(mass, hit.Impulse * ((1f - LocalShare) / mass.InverseMass / totalMass));
                    if (role == hit.Role)
                    {
                        var transform = manager.GetComponentData<LocalTransform>(body);
                        var local = hit.Impulse * LocalShare;
                        var cap = MaxLocalSpeed / mass.InverseMass;
                        var length = math.length(local);
                        if (length > cap)
                            local *= cap / length;
                        velocity.ApplyImpulse(mass, transform.Position, transform.Rotation, local, hit.Point);
                    }
                    staged[role] = velocity;
                    valid &= math.all(math.isfinite(velocity.Linear)) && math.all(math.isfinite(velocity.Angular));
                }
                if (!valid)
                    continue;
                for (var role = 0; role < bodies.Length; role++)
                    manager.SetComponentData(bodies[role].Body, staged[role]);
                HitReactions.Play(manager, rig);
                ragdoll.Strength = math.max(0f, ragdoll.Strength - magnitude * ragdoll.StrengthLossPerImpulse);
                if (magnitude >= ragdoll.LimpImpulse && ragdoll.Mode != RagdollMode.Limp)
                {
                    ragdoll.Mode = RagdollMode.Limp;
                    ragdoll.Timer = 0f;
                }
            }
            hits.Clear();
        }

        static void WriteTargets(EntityManager manager, Entity rig, float strength, float tone, NativeArray<RagdollBody> bodies, NativeArray<RagdollRoleSpec> specs)
        {
            if (!RagdollPose.Evaluate(manager, rig, out var modelPosition, out var model))
                return;
            var origin = manager.GetComponentData<LocalToWorld>(rig);
            var originRotation = math.normalize(origin.Rotation);
            for (var i = 0; i < specs.Length; i++)
            {
                var spec = specs[i];
                var boneIndex = bodies[spec.Role].BoneIndex;
                if (boneIndex < 0)
                    continue;
                var body = bodies[spec.Role].Body;
                var track = manager.GetComponentData<PoseTrack>(body);
                track.Position = origin.Position + math.rotate(originRotation, modelPosition[boneIndex]);
                track.Rotation = math.mul(originRotation, model[boneIndex]);
                track.Gain = spec.TrackGain * strength;
                manager.SetComponentData(body, track);
                if (spec.ParentRole < 0)
                    continue;
                var parentBone = bodies[spec.ParentRole].BoneIndex;
                if (parentBone < 0)
                    continue;
                var drive = manager.GetComponentData<PoseDrive>(body);
                drive.Target = math.mul(math.inverse(model[parentBone]), model[boneIndex]);
                drive.Strength = tone;
                drive.MaxTorque = spec.MaxTorque * tone;
                manager.SetComponentData(body, drive);
            }
        }

        static void BeginBlend(EntityManager manager, Entity rig, ref Ragdoll ragdoll)
        {
            if (!manager.HasBuffer<TransitionIntent>(rig) || !manager.HasBuffer<BoneTransition>(rig) || ragdoll.BlendSeconds <= 0f)
                return;
            var intents = manager.GetBuffer<TransitionIntent>(rig);
            TransitionPlayback.Inertialize(ref intents, ragdoll.BlendSeconds);
            ragdoll.BlendLeft = ragdoll.BlendSeconds;
        }

        static void Recover(EntityManager manager, Entity rig, ref Ragdoll ragdoll, NativeArray<RagdollBody> bodies)
        {
            if (manager.HasComponent<RagdollGetUp>(rig))
            {
                var getUp = manager.GetComponentData<RagdollGetUp>(rig);
                var decision = BeginGetUp(manager, rig, ref ragdoll, ref getUp, bodies, out var reason);
                var announce = decision != getUp.Decision || getUp.Warned == 0;
                getUp.Warned = 1;
                getUp.Decision = decision;
                manager.SetComponentData(rig, getUp);
                if (announce)
                    Report(manager, rig, decision, reason);
                if (decision != GetUpDecision.Unsupported)
                    return;
            }
            ResetToAnimation(manager, rig, bodies);
            BeginBlend(manager, rig, ref ragdoll);
            ragdoll.Mode = RagdollMode.Tracking;
            ragdoll.Timer = 0f;
            ragdoll.Strength = ResetStrength;
        }

        static void KnockedDown(EntityManager manager, Entity rig, RagdollMode before)
        {
            if (!manager.HasComponent<RagdollGetUp>(rig))
                return;
            var getUp = manager.GetComponentData<RagdollGetUp>(rig);
            getUp.Decision = before == RagdollMode.GetUp ? GetUpDecision.KnockedDown : GetUpDecision.None;
            getUp.Warned = 0;
            manager.SetComponentData(rig, getUp);
        }

        static GetUpDecision BeginGetUp(EntityManager manager, Entity rig, ref Ragdoll ragdoll, ref RagdollGetUp getUp, NativeArray<RagdollBody> bodies, out string reason)
        {
            reason = "";
            if (!Supported(manager, rig, getUp, bodies, out var clip, out reason))
                return GetUpDecision.Unsupported;
            var skeleton = manager.GetComponentData<Rig>(rig).Value;
            ref var blob = ref skeleton.Value;
            var bones = manager.GetBuffer<BoneEntity>(rig).ToNativeArray(Allocator.Temp);
            var count = math.min(bones.Length, blob.Bones.Length);
            var pelvis = bodies[(int)Role.Pelvis].BoneIndex;
            var torso = bodies[(int)Role.Torso].BoneIndex;
            var head = bodies[(int)Role.Head].BoneIndex;
            var root = manager.GetComponentData<LocalTransform>(rig);
            var locals = Locals(manager, bones, count);
            Model(ref blob, locals, out var position, out var rotation);
            if (!RagdollPose.EvaluateClip(manager, rig, clip, 0f, out var clipPosition, out var clipRotation))
            {
                reason = "the get-up clip could not be sampled.";
                return GetUpDecision.Unsupported;
            }
            var rootRotation = math.normalize(root.Rotation);
            getUp.UpAgreement = math.min(UpAgreement(math.mul(rootRotation, rotation[pelvis]), clipRotation[pelvis]),
                UpAgreement(math.mul(rootRotation, rotation[torso]), clipRotation[torso]));
            if (!(getUp.UpAgreement >= getUp.MinUpAgreement))
                return getUp.UpAgreement < 0f ? GetUpDecision.FaceDown : GetUpDecision.OnItsSide;
            var settledPelvis = World(root, rootRotation, position[pelvis]);
            var settledHeading = World(root, rootRotation, position[head]) - settledPelvis;
            var clipPelvis = clipPosition[pelvis] * root.Scale;
            var clipHeading = clipPosition[head] - clipPosition[pelvis];
            var fitted = Fit(root, settledPelvis, settledHeading, clipPelvis, clipHeading, getUp.MaxRootMove, getUp.MaxPelvisHeightError, out var anchor);
            var placeable = Fit(root, settledPelvis, settledHeading, clipPelvis, clipHeading, float.MaxValue, float.MaxValue, out var candidate);
            getUp.RootMove = math.distance(candidate.Position, root.Position);
            getUp.Turn = Turn(rootRotation, candidate.Rotation);
            getUp.PelvisHeightError = math.abs(candidate.Position.y + clipPelvis.y - settledPelvis.y);
            if (!placeable)
                reason = "the pelvis-to-head direction of the body or of the get-up clip's first frame is too steep to give a heading.";
            if (!fitted)
                return GetUpDecision.NoFit;
            var transitions = manager.GetBuffer<BoneTransition>(rig);
            Rebase(manager, ref blob, pelvis, bones, locals, position, rotation, clipPosition, clipRotation, transitions, root, anchor, true);
            Place(manager, rig, anchor);
            var states = manager.GetBuffer<ClipState>(rig);
            var intents = manager.GetBuffer<TransitionIntent>(rig);
            TransitionPlayback.Play(ref states, ref intents, getUp.Clip, clip, ragdoll.BlendSeconds, PlayOptions.Default.WithWrap(Wrap.Clamp).WithRestart(true));
            getUp.MotionStartPhase = -1f;
            ragdoll.Mode = RagdollMode.GetUp;
            ragdoll.Timer = 0f;
            ragdoll.BlendLeft = 0f;
            ragdoll.Strength = ResetStrength;
            return GetUpDecision.GettingUp;
        }

        static void GettingUp(EntityManager manager, Entity rig, ref Ragdoll ragdoll, NativeArray<RagdollBody> bodies)
        {
            var getUp = manager.HasComponent<RagdollGetUp>(rig) ? manager.GetComponentData<RagdollGetUp>(rig) : default;
            var clips = manager.GetBuffer<ClipAsset>(rig, true).AsNativeArray().AsReadOnlySpan();
            var clip = Names.Clip(clips, getUp.Clip);
            var states = manager.GetBuffer<ClipState>(rig);
            var alone = !clip.IsNone && AloneOnBaseLayer(states, clip);
            if (alone && !Playback.HasFinished(states, 0, clip))
                return;
            var reason = "";
            var decision = alone ? StandUp(manager, rig, ref ragdoll, getUp, bodies, out reason) : GetUpDecision.Interrupted;
            if (!alone)
            {
                ResetToAnimation(manager, rig, bodies);
                BeginBlend(manager, rig, ref ragdoll);
                ragdoll.Mode = RagdollMode.Tracking;
                ragdoll.Timer = 0f;
            }
            if (manager.HasComponent<RagdollGetUp>(rig))
            {
                getUp.Decision = decision;
                manager.SetComponentData(rig, getUp);
            }
            Report(manager, rig, decision, reason);
        }

        static GetUpDecision StandUp(EntityManager manager, Entity rig, ref Ragdoll ragdoll, in RagdollGetUp getUp, NativeArray<RagdollBody> bodies, out string reason)
        {
            reason = "";
            var clips = manager.GetBuffer<ClipAsset>(rig, true).AsNativeArray().AsReadOnlySpan();
            var stand = Names.Clip(clips, getUp.Stand);
            var skeleton = manager.GetComponentData<Rig>(rig).Value;
            var pelvis = bodies.Length > (int)Role.Pelvis ? bodies[(int)Role.Pelvis].BoneIndex : -1;
            var bones = manager.GetBuffer<BoneEntity>(rig).ToNativeArray(Allocator.Temp);
            var count = skeleton.IsCreated ? math.min(bones.Length, skeleton.Value.Bones.Length) : 0;
            if (!stand.IsNone && pelvis >= 0 && pelvis < count && manager.HasBuffer<BoneTransition>(rig)
                && RagdollPose.EvaluateClip(manager, rig, stand, 0f, out var standPosition, out var standRotation))
            {
                ref var blob = ref skeleton.Value;
                var root = manager.GetComponentData<LocalTransform>(rig);
                var rootRotation = math.normalize(root.Rotation);
                var locals = Locals(manager, bones, count);
                Model(ref blob, locals, out var position, out var rotation);
                var forward = Forward(ref blob, pelvis);
                var standingPelvis = World(root, rootRotation, position[pelvis]);
                var standingHeading = math.rotate(math.mul(rootRotation, rotation[pelvis]), forward);
                var standPelvis = standPosition[pelvis] * root.Scale;
                var standHeading = math.rotate(standRotation[pelvis], forward);
                if (Fit(root, standingPelvis, standingHeading, standPelvis, standHeading, getUp.MaxRootMove, getUp.MaxPelvisHeightError, out var anchor))
                {
                    Rebase(manager, ref blob, pelvis, bones, locals, position, rotation, standPosition, standRotation, manager.GetBuffer<BoneTransition>(rig), root, anchor, false);
                    Place(manager, rig, anchor);
                    reason = "The root moved " + Metres(math.distance(anchor.Position, root.Position)) + " and turned " + Degrees(Turn(rootRotation, anchor.Rotation))
                        + " so the stand clip starts where the get-up clip ended.";
                }
                else
                    reason = "The stand clip's first frame does not fit where the get-up clip ended, so the root stays and the character may slide while it blends.";
            }
            if (!stand.IsNone)
            {
                var states = manager.GetBuffer<ClipState>(rig);
                var intents = manager.GetBuffer<TransitionIntent>(rig);
                TransitionPlayback.Play(ref states, ref intents, getUp.Stand, stand, ragdoll.BlendSeconds, PlayOptions.Default.WithWrap(getUp.StandWrap));
            }
            else
                reason = "The stand clip is not in the baked rig, so the get-up clip holds its last frame.";
            ResetToAnimation(manager, rig, bodies);
            if (ragdoll.BlendSeconds > 0f)
                ragdoll.BlendLeft = ragdoll.BlendSeconds;
            ragdoll.Mode = RagdollMode.Tracking;
            ragdoll.Timer = 0f;
            return GetUpDecision.Finished;
        }

        static bool Supported(EntityManager manager, Entity rig, in RagdollGetUp getUp, NativeArray<RagdollBody> bodies, out ClipId clip, out string reason)
        {
            clip = ClipId.None;
            reason = "";
            if (!manager.HasBuffer<ClipAsset>(rig) || !manager.HasComponent<Rig>(rig)
                || !manager.HasComponent<LocalTransform>(rig) || !manager.HasComponent<LocalToWorld>(rig))
            {
                reason = "its rig, clips, or transform components are missing.";
                return false;
            }
            var clips = manager.GetBuffer<ClipAsset>(rig, true).AsNativeArray().AsReadOnlySpan();
            clip = Names.Clip(clips, getUp.Clip);
            var skeleton = manager.GetComponentData<Rig>(rig).Value;
            var root = manager.GetComponentData<LocalTransform>(rig);
            if (clip.IsNone || Names.Clip(clips, getUp.Stand).IsNone)
                reason = "its get-up or stand clip is not in the baked rig. Re-bake: change a value on Ragdoll Authoring, or reimport the subscene.";
            else if (!manager.HasBuffer<TransitionIntent>(rig) || !manager.HasBuffer<BoneTransition>(rig))
                reason = "Rig Authoring > Inertialize is off, so the fallen pose cannot blend into the get-up clip.";
            else if (manager.HasComponent<Parent>(rig))
                reason = "its root has a parent, and a get-up moves the root in world space.";
            else if (!skeleton.IsCreated || bodies.Length <= (int)Role.Head)
                reason = "it has no baked skeleton or ragdoll bodies yet.";
            else if (!(root.Scale > 0f) || !math.isfinite(root.Scale) || !math.all(math.isfinite(root.Position)))
                reason = "its root transform is not usable (scale " + root.Scale.ToString("0.###", CultureInfo.InvariantCulture) + ").";
            else
            {
                ref var blob = ref skeleton.Value;
                var bones = manager.GetBuffer<BoneEntity>(rig, true);
                var count = math.min(bones.Length, blob.Bones.Length);
                for (var role = 0; role <= (int)Role.Head && reason.Length == 0; role++)
                    if (bodies[role].BoneIndex < 0 || bodies[role].BoneIndex >= count)
                        reason = "its " + (Role)role + " body has no bone.";
                for (var b = 0; b < count && reason.Length == 0; b++)
                    if (blob.Bones[b].Parent < 0 && (!manager.HasComponent<Parent>(bones[b].Value) || manager.GetComponentData<Parent>(bones[b].Value).Value != rig))
                        reason = "its root bone is not a child of the rig entity, so moving the root would not move the skeleton.";
            }
            return reason.Length == 0;
        }

        static bool AloneOnBaseLayer(DynamicBuffer<ClipState> states, ClipId clip)
        {
            var found = false;
            for (var i = 0; i < states.Length; i++)
            {
                var state = states[i];
                if (state.Layer != 0)
                    continue;
                if (!state.Clip.Is(clip) || state.Mode != ClipMode.Override)
                    return false;
                found = true;
            }
            return found;
        }

        static NativeArray<LocalTransform> Locals(EntityManager manager, NativeArray<BoneEntity> bones, int count)
        {
            var locals = new NativeArray<LocalTransform>(count, Allocator.Temp);
            for (var b = 0; b < count; b++)
                locals[b] = manager.GetComponentData<LocalTransform>(bones[b].Value);
            return locals;
        }

        static void Model(ref RigBlob blob, NativeArray<LocalTransform> locals, out NativeArray<float3> position, out NativeArray<quaternion> rotation)
        {
            position = new NativeArray<float3>(locals.Length, Allocator.Temp);
            rotation = new NativeArray<quaternion>(locals.Length, Allocator.Temp);
            for (var b = 0; b < locals.Length; b++)
            {
                var parent = blob.Bones[b].Parent;
                var local = locals[b];
                var linked = parent >= 0 && parent < b;
                rotation[b] = linked ? math.mul(rotation[parent], local.Rotation) : local.Rotation;
                position[b] = linked ? position[parent] + math.rotate(rotation[parent], local.Position) : local.Position;
            }
        }

        static float3 Forward(ref RigBlob blob, int bone)
        {
            var rest = quaternion.identity;
            for (var b = bone; b >= 0 && b < blob.Bones.Length; b = blob.Bones[b].Parent < b ? blob.Bones[b].Parent : -1)
                rest = math.mul(blob.Bones[b].Rest.Rotation, rest);
            return math.rotate(math.inverse(math.normalize(rest)), new float3(0f, 0f, 1f));
        }

        static float UpAgreement(quaternion settled, quaternion clip)
        {
            var up = new float3(0f, 1f, 0f);
            return math.dot(math.rotate(math.inverse(math.normalize(settled)), up), math.rotate(math.inverse(math.normalize(clip)), up));
        }

        static float3 World(in LocalTransform root, quaternion rootRotation, float3 model) => root.Position + math.rotate(rootRotation, model * root.Scale);

        static bool Fit(in LocalTransform root, float3 pelvis, float3 heading, float3 clipPelvis, float3 clipHeading, float maxRootMove, float maxPelvisHeightError, out LocalTransform anchor)
        {
            var fitted = GroundedRecoveryAnchor.TryFit(Conversions.ToMotion(root.Position), Conversions.ToMotion(pelvis), Conversions.ToMotion(heading),
                Conversions.ToMotion(clipPelvis), Conversions.ToMotion(clipHeading), root.Position.y, maxRootMove, maxPelvisHeightError, out var pose);
            anchor = fitted
                ? LocalTransform.FromPositionRotationScale(Conversions.ToUnity(pose.Position), math.normalize(Conversions.ToUnity(pose.Rotation)), root.Scale)
                : root;
            return fitted;
        }

        static float Turn(quaternion from, quaternion to) =>
            math.degrees(2f * math.acos(math.saturate(math.abs(math.dot(math.normalize(from).value, math.normalize(to).value)))));

        static void Rebase(EntityManager manager, ref RigBlob blob, int pelvis, NativeArray<BoneEntity> bones,
            NativeArray<LocalTransform> locals, NativeArray<float3> modelPosition, NativeArray<quaternion> modelRotation,
            NativeArray<float3> clipPosition, NativeArray<quaternion> clipRotation,
            DynamicBuffer<BoneTransition> transitions, in LocalTransform from, in LocalTransform to, bool settle)
        {
            var fromRotation = math.normalize(from.Rotation);
            var toRotation = math.normalize(to.Rotation);
            var back = math.inverse(toRotation);
            using var onChain = new NativeArray<byte>(locals.Length, Allocator.Temp);
            var pelvisChain = SolePelvisChain(ref blob, locals.Length, pelvis, onChain);
            var ancestorsMatch = pelvisChain && (settle || AncestorsMatchClip(ref blob, locals, transitions, onChain, clipPosition, clipRotation));
            var hasParentFrame = ancestorsMatch && blob.Bones[pelvis].Parent >= 0;
            var fromParent = hasParentFrame
                ? LocalTransform.FromPositionRotationScale(World(from, fromRotation, modelPosition[blob.Bones[pelvis].Parent]),
                    math.normalizesafe(math.mul(fromRotation, modelRotation[blob.Bones[pelvis].Parent])), from.Scale)
                : from;
            var toParent = hasParentFrame
                ? LocalTransform.FromPositionRotationScale(World(to, toRotation, clipPosition[blob.Bones[pelvis].Parent]),
                    math.normalizesafe(math.mul(toRotation, clipRotation[blob.Bones[pelvis].Parent])), to.Scale)
                : to;
            var fromParentRotation = math.normalizesafe(fromParent.Rotation);
            var backParent = math.inverse(math.normalizesafe(toParent.Rotation));
            for (var b = 0; b < locals.Length; b++)
            {
                var top = blob.Bones[b].Parent < 0;
                var local = locals[b];
                if (ancestorsMatch && onChain[b] != 0)
                {
                    if (settle)
                    {
                        local = ClipLocal(ref blob, clipPosition, clipRotation, b, local.Scale);
                        manager.SetComponentData(bones[b].Value, local);
                    }
                }
                else if (ancestorsMatch && b == pelvis)
                {
                    local.Position = Moved(local.Position, fromParent, fromParentRotation, toParent, backParent);
                    local.Rotation = math.normalizesafe(math.mul(backParent, math.mul(fromParentRotation, local.Rotation)));
                    manager.SetComponentData(bones[b].Value, local);
                }
                else if (top)
                {
                    local.Position = Moved(local.Position, from, fromRotation, to, back);
                    local.Rotation = math.normalizesafe(math.mul(back, math.mul(fromRotation, local.Rotation)));
                    manager.SetComponentData(bones[b].Value, local);
                }
                if (b >= transitions.Length)
                    continue;
                var transition = transitions[b];
                if (settle)
                    transition.History.Reset(Inertial.ToMotion(new BonePose { Position = local.Position, Rotation = local.Rotation, Scale = new float3(local.Scale) }));
                else if (ancestorsMatch && b == pelvis && transition.History.Count > 0)
                {
                    transition.History.Current = Moved(transition.History.Current, fromParent, fromParentRotation, toParent, backParent);
                    transition.History.Previous = Moved(transition.History.Previous, fromParent, fromParentRotation, toParent, backParent);
                }
                else if (top && (!ancestorsMatch || onChain[b] == 0) && transition.History.Count > 0)
                {
                    transition.History.Current = Moved(transition.History.Current, from, fromRotation, to, back);
                    transition.History.Previous = Moved(transition.History.Previous, from, fromRotation, to, back);
                }
                transitions[b] = transition;
            }
        }

        static bool SolePelvisChain(ref RigBlob blob, int count, int pelvis, NativeArray<byte> onChain)
        {
            if (pelvis < 0 || pelvis >= count)
                return false;
            var parent = blob.Bones[pelvis].Parent;
            if (parent < 0 || parent >= count)
                return false;
            for (var steps = 0; parent >= 0 && parent < count && steps < count; steps++)
            {
                onChain[parent] = 1;
                parent = blob.Bones[parent].Parent;
            }
            for (var b = 0; b < count; b++)
            {
                if (b == pelvis || onChain[b] != 0)
                    continue;
                var bp = blob.Bones[b].Parent;
                if (bp >= 0 && bp < count && onChain[bp] != 0)
                    return false;
            }
            return true;
        }

        static bool AncestorsMatchClip(ref RigBlob blob, NativeArray<LocalTransform> locals, DynamicBuffer<BoneTransition> transitions,
            NativeArray<byte> onChain, NativeArray<float3> clipPosition, NativeArray<quaternion> clipRotation)
        {
            for (var b = 0; b < locals.Length; b++)
            {
                if (onChain[b] == 0)
                    continue;
                var expected = ClipLocal(ref blob, clipPosition, clipRotation, b, locals[b].Scale);
                if (!ClosePose(locals[b].Position, locals[b].Rotation, expected.Position, expected.Rotation))
                    return false;
                if (b < transitions.Length && transitions[b].History.Count > 0)
                {
                    var current = Inertial.ToBone(transitions[b].History.Current);
                    var previous = Inertial.ToBone(transitions[b].History.Previous);
                    if (!ClosePose(current.Position, current.Rotation, expected.Position, expected.Rotation)
                        || !ClosePose(previous.Position, previous.Rotation, expected.Position, expected.Rotation))
                        return false;
                }
            }
            return true;
        }

        static LocalTransform ClipLocal(ref RigBlob blob, NativeArray<float3> clipPosition, NativeArray<quaternion> clipRotation, int b, float scale)
        {
            var p = blob.Bones[b].Parent;
            if (p < 0 || p >= clipPosition.Length)
                return LocalTransform.FromPositionRotationScale(clipPosition[b], math.normalizesafe(clipRotation[b]), scale);
            var inv = math.inverse(math.normalizesafe(clipRotation[p]));
            return LocalTransform.FromPositionRotationScale(
                math.rotate(inv, clipPosition[b] - clipPosition[p]),
                math.normalizesafe(math.mul(inv, clipRotation[b])),
                scale);
        }

        static bool ClosePose(float3 aPos, quaternion aRot, float3 bPos, quaternion bRot) =>
            math.distancesq(aPos, bPos) <= 1e-8f
            && math.abs(math.dot(math.normalizesafe(aRot).value, math.normalizesafe(bRot).value)) >= 1f - 1e-6f;

        static float3 Moved(float3 position, in LocalTransform from, quaternion fromRotation, in LocalTransform to, quaternion back) =>
            math.rotate(back, from.Position + math.rotate(fromRotation, position * from.Scale) - to.Position) / to.Scale;

        static MotionPose Moved(MotionPose pose, in LocalTransform from, quaternion fromRotation, in LocalTransform to, quaternion back)
        {
            var bone = Inertial.ToBone(pose);
            bone.Position = Moved(bone.Position, from, fromRotation, to, back);
            bone.Rotation = math.normalize(math.mul(back, math.mul(fromRotation, bone.Rotation)));
            return Inertial.ToMotion(bone);
        }

        static void Place(EntityManager manager, Entity rig, in LocalTransform root)
        {
            manager.SetComponentData(rig, root);
            manager.SetComponentData(rig, new LocalToWorld { Value = root.ToMatrix() });
        }

        static void Report(EntityManager manager, Entity rig, GetUpDecision decision, string reason)
        {
            var name = manager.GetName(rig);
            var who = "SA Reactions on '" + (string.IsNullOrEmpty(name) ? "a ragdoll" : name) + "': ";
            var getUp = manager.HasComponent<RagdollGetUp>(rig) ? manager.GetComponentData<RagdollGetUp>(rig) : default;
            var limit = math.degrees(math.acos(math.clamp(getUp.MinUpAgreement, -1f, 1f)));
            var tilt = math.degrees(math.acos(math.clamp(getUp.UpAgreement, -1f, 1f)));
            switch (decision)
            {
                case GetUpDecision.GettingUp:
                    UnityEngine.Debug.Log(who + "gets up from its back. The root moved " + Metres(getUp.RootMove) + " and turned " + Degrees(getUp.Turn)
                        + " so the get-up clip's first frame lies on the body; pelvis height differs by " + Metres(getUp.PelvisHeightError) + ".");
                    break;
                case GetUpDecision.Finished:
                    UnityEngine.Debug.Log(who + "got up and blends into the stand clip. " + reason);
                    break;
                case GetUpDecision.FaceDown:
                    UnityEngine.Debug.LogWarning(who + "stays down: it lies face down, " + Degrees(tilt) + " from the get-up clip's first frame (Get Up Max Tilt is " + Degrees(limit)
                        + "). Ragdoll Authoring has only a get-up from the back. A hit that rolls it onto its back lets it get up.");
                    break;
                case GetUpDecision.OnItsSide:
                    UnityEngine.Debug.LogWarning(who + "stays down: it lies on its side, " + Degrees(tilt) + " from the get-up clip's first frame (Get Up Max Tilt on Ragdoll Authoring is " + Degrees(limit) + ").");
                    break;
                case GetUpDecision.NoFit when reason.Length > 0:
                    UnityEngine.Debug.LogWarning(who + "stays down: " + reason);
                    break;
                case GetUpDecision.NoFit:
                    UnityEngine.Debug.LogWarning(who + "stays down: the get-up clip's first frame does not fit where the body lies. The root would move " + Metres(getUp.RootMove)
                        + " (Get Up Max Root Move " + Metres(getUp.MaxRootMove) + ") and the pelvis height differs by " + Metres(getUp.PelvisHeightError)
                        + " (Get Up Max Pelvis Height Error " + Metres(getUp.MaxPelvisHeightError) + ").");
                    break;
                case GetUpDecision.NonUnitScale:
                    UnityEngine.Debug.LogWarning(who + "cannot control its bodies without a unit-scale rig root. Restore unit local and world scale to resume; impacts are ignored while suspended.");
                    break;
                case GetUpDecision.Unsupported:
                    UnityEngine.Debug.LogWarning(who + "cannot play its get-up clip, so it blends back to the animation where it stood: " + reason);
                    break;
                case GetUpDecision.Interrupted:
                    UnityEngine.Debug.LogWarning(who + "another clip replaced the get-up clip on layer 0 before it finished, so the get-up ended early. Play nothing on layer 0 while Ragdoll.Mode is GetUp.");
                    break;
            }
        }

        static string Metres(float value) => value.ToString("0.00", CultureInfo.InvariantCulture) + " m";

        static string Degrees(float value) => value.ToString("0", CultureInfo.InvariantCulture) + " degrees";

        static void ResetToAnimation(EntityManager manager, Entity rig, NativeArray<RagdollBody> bodies)
        {
            if (!RagdollPose.Evaluate(manager, rig, out var position, out var rotation))
                return;
            var origin = manager.GetComponentData<LocalToWorld>(rig);
            var originRotation = math.normalize(origin.Rotation);
            for (var role = 0; role < bodies.Length; role++)
            {
                var index = bodies[role].BoneIndex;
                if (index < 0)
                    continue;
                var body = bodies[role].Body;
                manager.SetComponentData(body, LocalTransform.FromPositionRotation(origin.Position + math.rotate(originRotation, position[index]), math.mul(originRotation, rotation[index])));
                manager.SetComponentData(body, new PhysicsVelocity());
            }
        }
    }
}
