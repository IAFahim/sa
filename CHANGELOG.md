Unreleased
----------

- SA Motion Unity Bridge 0.1.4 compiles the portable sources directly. Update all dependent Unity packages from the same checkout and remove older portable DLLs before import.

- SA Reactions: every ragdoll joint keeps the ball and socket that pins a limb to its parent. `PhysicsJoint.CreateRagdoll` puts it in the second joint it returns, which spawn and refit threw away, so limbs hung from angle limits only: after a shove the mannequin's pelvis dropped between its standing legs and its legs drew up to 86 cm under the floor for about 3 s, and its hands lay on the floor. `RagdollRefit.AttachedRagdollJoint` builds the joint; during the get-up blend the rig is lifted so no bone is under the floor. The Reactions demo no longer draws its IK targets as floating spheres, and stopping Play no longer logs a NullReferenceException.
- Motion matching scales each feature group by the mean spread of its channels instead of each channel by its own. Per-channel scaling multiplied the Humanoid Clips mannequin's 5 cm sideways foot axis by 18, so the playing Idle won every search below sprint speed (sa-motion#30). `MotionMatchingLocomotionLadderTests` replays that database. Separate in-place loops still need trajectory-led weights (see `docs/animation.md`).
- `SharedClip.SampleMany` samples many characters on one clip in one call. It expands each segment it needs once into caller scratch (`KeyScratchLength` poses, `SegmentKeys.ExpandCompact`) and interpolates every character on that segment from the expanded keys (`SegmentKeys.Interpolate`). The output is bit-identical to calling `Sample` per character, and a warm call allocates nothing. `dotnet tests/SA.Motion.Benchmarks/bin/Release/net10.0/SA.Motion.Benchmarks.dll crowd each|many` compares the two.
- On .NET hosts with hardware `Vector256`, `SegmentKeys.Interpolate` processes eight bones per step with bit-identical results to the scalar path. The netstandard2.1 build, and so the Unity bridge, keeps the scalar loop.
- The leg solver (`Fulcrum`, `LegRig`, `Planting`, `SoftReach`) and `CriticalSpring` compute `Asin`, `Acos`, `Atan2`, `Exp` and `Cos` in double precision and round once, as they did before the ARMv8/inlining optimization. Their output bits are the pre-optimization bits again and no longer depend on the host's single-precision C runtime. `HostExactTests` pins them, and `eng/check_source_rules.py` rejects `MathF` transcendentals under `src/`.
- SA Motion Unity Bridge 0.1.2 adds compact flat clip storage and span-only segment sampling for Burst jobs. Packed reads preserve the existing clip bytes and sampled poses.
- Shape and family descriptors check out with LF on all platforms.
- SA Timeline Clips 0.1.2, SA IK 0.1.2 and SA Reactions 0.2.2 require SA 0.4.0 and SA Motion Unity Bridge 0.1.2. SA Reactions also requires SA IK 0.1.2.

- Synced playback ignores zero effective weights and blends the cycle-weighted forward and reverse rates as their weights change.
- Canonical override evaluation uses caller-owned ordering scratch for large layers. Packed clip decoding and transition requests handle malformed data and interrupted blends more reliably.
- The Unity bridge now owns the shared clip-source contract. Timeline clip binding, IK scheduling, and ragdoll setup and refitting include fixes in their matching package releases.

- Frames, inertia conversions and a bounded quaternion drive (`SA.Motion.Mechanics`).
- Humanoid role contract, role mapping and a cited anthropometric profile (`SA.Humanoid`).
- Idempotent transition request logic; finished-transition early-out; totality guards.
- Contract review of the inertialization kernel against the plan, and a hostile-input fuzz.
- `ScalarDecay` no longer shortens a blend when the outgoing motion already moves toward the target. It caps that speed at the blend's own peak speed (1.875 x offset / blend time) instead, so a correction always lasts the blend time the caller asked for, never overshoots, and never snaps to the destination. A weapon that turned 158 deg in the outgoing clip's last frame (Dual Sword `Combo_Attack_05_All`, `Weapon_L`, -4680 deg/s) used to cut a 0.3 s blend to 0.123 s and turn 91.5 deg per frame; it now takes 0.3 s at up to 23.8 deg per frame. Speeds below the cap still carry over unchanged.
- `MotionBlend` gives blend weights the way Unity's blend trees do: `Linear` blends the two thresholds around the value (1D), `Planar` gives the 2D Freeform Cartesian gradient-band weights, and `Directional` blends the two headings around the velocity and the idle by speed (2D Simple Directional), for 8, 4 or 2 headings. Every case tested against weights read from Unity 7000.0.0a21 blend trees with `GetCurrentAnimatorClipInfo`, within 2e-4. Without an idle, the idle's share is spread evenly over the headings, as Unity does. Where two neighbouring headings are half a turn or more apart, Unity's weights jump (forward and back only: 0.05 right of forward plays the idle, 0.05 left plays half forward and half back), so each heading there takes its share of the velocity instead.
- Leg IK: a swinging foot follows raised or lowered ground only near it. Higher than `MaxStepHeight` above the followed ground the lift fades out over twice that height and the leg moves with the pelvis, so a foot high in a sprint stride keeps its animated shape. The fade uses the foot's height above the smoothed terrain level, so crossing a rock edge does not make it jump. `LegIKSystem` no longer writes the solved bones into the inertialization history, so a clip switch does not apply the leg IK correction twice. HumanM rough course, largest leg-bone step within 0.3 s of a switch: 40.0 to 32.9 degrees (leg IK off 32.7).
- `eng/verify.sh` runs every check in one command; `eng/unity.sh` and `eng/unity_start.sh` drive a headless Editor; GitHub Actions runs the portable checks.

0.1.0
-----

- Portable inertialization kernels, local NuGet consumer, Unity bridge, Linux player proof, cost probe.
