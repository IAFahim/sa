# SA Animation & In-Between Stack — Senior Engineer Architecture & Verdict Brief

> **Purpose of this document**
> Give a senior Unity / DOTS / graphics / character-animation engineer a complete, unvarnished technical view of the **SA stack** across all three repositories (`com.sa.unity`, `sa-motion`, `sa-inbetween`), its public APIs, internal data flow, performance characteristics, incomplete subsystems, and licensing boundaries—so you can issue an architectural **Go / No-Go / Refactor** verdict.

---

## 1. Repository & License Inventory

All code lives inside the superproject `D:\GitHub\sa` as three submodules pinned at:

| Repository / Package | Version / Head | Role | License |
| --- | --- | --- | --- |
| `com.sa.unity` (`0.3.7`, Unity `7000.0`, Entities `6.7.0`) | `5a9ce4d` | Unity DOTS animation runtime, GPU compute skinning, `SharedFamily` playback, `SA.Shape.Unity` adapter, bakers & conformance sweep tools | MIT |
| `sa-motion` | `e56b12f` | Engine-independent .NET math, inertialization (`SA.Motion`), 56-bone canonical `humanoid-v1` family (`SA.Animation`), 15-role humanoid mapping (`SA.Humanoid`), SOMA↔SA retargeter & `sa-soma-bake` (`SA.Soma`), proportional shape math (`SA.Shape`), `com.sa.motion.unity`, `com.sa.unity.ik`, `com.sa.unity.reactions` | **MIT** |
| `sa-motion/src/SA.ReactionControl` | `e56b12f` | Ported balance, fall, catch-fall, brace, coordination, and get-up state controller (from Delirium Physics rev `8e4ad4e`) | **GPL-3.0-only** *(quarantined; NOT wired to Unity packages or builds)* |
| `sa-inbetween` (`v0.10.0`) | `868625d` | 77-joint SOMA motion in-betweening engine (`SA.Inbetween.*`), ONNX CPU runner, CLI (`sa-inbetween`), Unity Editor tooling, `InbetweenRecipe`, Timeline `ChainTrack`/`GenTrack`, `SaClipPlayer`/`SaChainPlayer`, one-click installer | Apache-2.0 *(excludes third-party NVIDIA model/files)* |
| **External Weights & Sample Assets** *(not in git)* | `models/manifest.json` | NVIDIA MotionBricks weights `mmm_v6_soma_fp32.onnx` (`757,864,273` B, sha256 `856419dc72ae...`) + SOMA USD bind constants (`SomaRig`) + client-extracted `soma_rest.pose` | **NVIDIA Open Model Agreement** (model); **CC-BY-4.0** (USD bind geometry); **Evaluation-only** (sample `.bvh` used for `soma_rest.pose`) |

---

## 2. Executive Architecture Summary: The Core Split

The biggest architectural reality in the codebase is that **SA currently runs two disconnected animation pipelines inside `com.sa.unity`**, with critical features trapped on opposite sides of the wall:

```text
Offline AI / Retarget Tooling                         Unity ECS Runtime
─────────────────────────────                         ─────────────────
Poses / .saclip / .anim                               Path A: Native Rig Path (Fast / Crowd)
  │  (cold subprocess per gap/frame)                  ├─ Authoring: RigAuthoring + SkinAuthoring (no SkinnedMeshRenderer)
  ▼                                                   ├─ Systems: MotionSystem -> PlaybackSystem -> CpuPoseSystem
sa-inbetween (ONNX CPU, 1 thread) -> .saib            │           (ALL Burst IJobEntity, tagged [WithNone(SharedTimeline)])
  │  (cold subprocess)                                └─ Engine.Gpu: SkinningSystem -> Animation.compute -> _SaSkin shader
  ▼                                                      Engine.Cpu: spawns BoneEntity hierarchy; supports TransitionPlayback
sa-soma-bake (retarget to 56-bone humanoid-v1)
  │  (bake-time SeamFix + FootFix)                    Path B: SharedFamily / Shape Path (Slow / Compatibility)
  ▼                                                   ├─ Authoring: SharedFamilyAuthoring / SaClipPlayer / SaChainPlayer
.saclip / Generic .anim / Humanoid .anim / FBX        │           (SaCharacterSetup forces rig.Engine = Engine.Cpu)
  └─────────────────────────────────────────────────► └─ Systems: SharedFamilySystem / ShapeTimelineSystem
                                                                  (SINGLE-THREADED managed SystemBase on main thread,
                                                                   writes BoneEntity LocalTransform, evaluates zeroVelocity)
                                                                  SharedFamilyPaletteSystem / ShapeSkinPaletteSystem
                                                                  (CPU SkinPalette.Build + per-entity GraphicsBuffer.SetData)
```

**Why this matters for the verdict:**
- **`Engine.Gpu` and Burst parallel jobs ONLY run on native `Rig` / `ClipState` clips** (`AnimationSystems.cs` explicitly decorates `StepJob`, `PoseJob`, and `InertialPoseJob` with `[WithNone(typeof(SharedTimeline))]`).
- **Every `sa-inbetween` `.saclip`, `SharedFamilyAuthoring`, and `SA.Shape` character falls back to Path B**: a managed `SystemBase` running on the Unity main thread that requires `BoneEntity` game-object-like transform entities and calls `GraphicsBuffer.SetData(...)` once **per skin entity per frame**.
- Meanwhile, **`com.sa.unity.ik` and `com.sa.unity.reactions` (`Ragdoll`, `LegIKSystem`) target Path A (`Rig` + `CpuEngine` + `ClipState`)** — `RagdollPose.Evaluate` doesn't read `SharedTimeline`/`SharedContribution`, and `com.sa.inbetween.install` does not install `com.sa.unity.ik` or `com.sa.unity.reactions`.

---

## 3. Public API, Components & Shader Contract

### 3.1 `com.sa.unity` Runtime Components & Static APIs

- **Authoring (`MonoBehaviour` -> Baker):**
  - `RigAuthoring`: `Clips`, `DiscoverClips`, `AnimationLibraries`, `InPlace`, `ClipOptions` (`ClipSettings`), `MotionBone`, `Masks`, `ExtraBones`, `SampleRate` (`30f`), `Engine` (`Engine.Gpu` | `Engine.Cpu`), `Autoplay`, `TimeScale`, `Inertialize`, `FootIK`.
  - `SkinAuthoring`: `Rig`, `Bones[]`, `LocalBounds` (requires `MeshFilter` + `MeshRenderer`; `RigBaker` errors if any `SkinnedMeshRenderer` remains under the rig—users must run `Tools/SA/Convert Skinned Mesh Renderers` or `Tools/SA/Set Up Character`, which completely unpacks prefab instances).
  - `SharedFamilyAuthoring`: `Rig`, `Clips`, `Autoplay`, `TransitionSeconds`, `Twist` (`HumanoidTwist.Avatar` | `HumanoidTwist.PerBone`).
  - Motion preset authoring (`IMotionClips`): `SingleMotionAuthoring`, `LinearMotionAuthoring`, `PlanarMotionAuthoring`, `DirectionalMotionAuthoring`.
  - `ShapeAuthoring` (`SA.Shape.Unity`): `Family`, `Definition` (`.sashape`), `LivePhysical`, `MassPolicy`, `Wardrobe`, `Requests` — **explicitly hidden from Add Component in `0.3.7` via `[AddComponentMenu("")]`**.

- **ECS Data & Control Surface:**
  - `Rig` (`BlobAssetReference<RigBlob>`), `TimeScale`, `ClipAsset`, `MaskAsset`, `ClipState` (`DynamicBuffer`), `CpuEngine` / `PoseDriven` / `ExternalPoseControl` (`IEnableableComponent`), `BoneEntity` buffer, `Skin` / `SkinBinding` (`[MaterialProperty("_SaSkin")]`), `TransitionIntent`, `BoneTransition`.
  - `SharedTimeline`, `ShapeDriven`, `SharedRig`, `SharedClock` (`Seconds`, `Tick`, `Continuity`, `Transition`, `Seek`, `Paused`), `SharedClipAsset` (`BlobAssetReference<SharedClipData>`), `SharedContribution`, `SharedRetarget`.
  - **Imperative Burst-safe APIs (`SA` namespace):**
    - `Playback.Play / CrossFade / Blend / Stop / Find / IsPlaying / NormalizedTime / HasFinished` using `PlayOptions` (`Layer`, `ClipMode` `Override|Additive`, `MaskId`, `Wrap` `Loop|Clamp|PingPong`, `Speed`, `Restart`).
    - `TransitionPlayback.Play / PlaySynced / Blend` (CPU rigs only; writes `TransitionIntent` + drives `Inertial.Step`).
    - `BlendSpace.Linear / Cartesian / Directional`.
    - `Names.Hash / Clip / Mask / Bone`.

- **Rendering / Shader Contract (`Runtime/Shaders/Skinning.hlsl` & `GpuData.cs`):**
  - Custom HLSL function `Skin_float(float2 skin, uint vertexId, float3 position, float3 normal, float3 tangent, out float3 skinnedPosition, out float3 skinnedNormal, out float3 skinnedTangent)`.
  - Reads global structured buffers `_SaSkinMatrices` (`float3x4`) and `_SaInfluences` (`uint4`, up to 4 bone influences per vertex) indexed via per-entity `MaterialProperty("_SaSkin")` (`SkinBinding.MatrixBase`, `InfluenceBase`) and `SV_VertexID`.
  - **Hard constraints (documented in `com.sa.unity/README.md`):** requires `baseVertex == 0` on meshes, max 4 bone influences per vertex, no `SkinnedMeshRenderer` / `Unity.Deformations` path, and no shipped ShaderGraph asset (must wire Custom Function node in URP shader manually or use SA's sample shader).

### 3.2 `sa-inbetween` Runtime & Editor Tooling APIs

- **Runtime (`com.sa.inbetween.sa`):**
  - `SaClipAsset` (`.saclip` ScriptedImporter wrapping raw byte payload), `SaClipPlayer` (`MonoBehaviour`), `SaChainPlayer` (`MonoBehaviour`), `SaClipRuntime` (`TryAttach` / `Detach` / `Clear`).
- **Generation Engine (Portable .NET, `SA.Inbetween.*`):**
  - `PortedGenerator` (local `INetwork` -> `EngineEncoder.Encode` -> `EngineDecoder.Decode` -> `EngineDecoder.NextContext`), `SidecarGenerator` (TCP `WireCodec` client, not used by Unity editor UI today), `OnnxNetwork` (`Microsoft.ML.OnnxRuntime`), `IkKernels` (4-limb two-bone pin IK, **currently uncalled in `Decode`**).
- **Unity Authoring (`Editor`):**
  - Installer (`com.sa.inbetween.install`): `SetupWindow` (`SA/Inbetween/Setup`) mutates `Packages/manifest.json`, downloads zip binaries (`sa-inbetween`, `sa-soma-bake`), prompts consent for NVIDIA model, extracts `soma_rest.pose`, sets `InbetweenSettings` (`Project Settings > SA Inbetween`).
  - Recipe & Windows: `InbetweenRecipe` (`MinSeconds = 0.6s`, `MaxSeconds = 1.93s`, `MaxGoals = 4`, `DurationSeconds = 1.0f`, `LandExactly = true`, `ModelPicksLength`, `SeamSettings`), `DemoWindow` / `DemoScene` (`SA/Inbetween/First Bridge Window`, `Create Demo Scene`), `DemoBackup` (`Save` / `Restore`), `SaCharacterSetup`, `SaClipExport` / `SaClipHumanoidExport` / `SaClipFbxExport`, `PoseCapture`.
  - Timeline (`com.sa.inbetween.sa.timeline`): `GenTrack` (`SA Inbetween/Generation Track`: `Source`, `Generate`, `Start/Goal Pose`, `Retarget/Bake`, `Export`, `Label`) and `ChainTrack` (`SA Inbetween/Chain Track`: auto-bakes gaps between clips on one row, exports per-gap `.saclip` + whole chain `.saclip`/Generic `.anim`/Humanoid `.anim`/FBX take), plus right-click `AnimationTrack` bridging (`TimelineBridge`).

---

## 4. Deep-Dive Audit by Concern (What Exists vs. What Is Missing / Fragile)

### 4.1 Initialization, Seeking & Joins ("Perfect frame-0 start and seams")

**What exists today:**
- **Frame-0 Start Seek:** `SaClipRuntime.TryAttach(..., startExactly: true)` sets `SharedClock.Seek = 1` with a negative time offset so `SharedFamilySystem` enters `FrameMode.Seek` on frame 0 and lands on exact frame 0 instead of blending from bind pose.
- **Runtime Inertialization (`SA.Motion.Inertialization`):** Burst-compiled damped spring offset smoothing (`PoseTransition.Create/Apply`, benchmarked at `43–47 ns` unit scale / `84–86 ns` non-unit scale in .NET harness). Wired into `TransitionPlayback` + `InertialPoseJob` on native `Rig` entities when `RigAuthoring.Inertialize == true` **and** `Engine == Engine.Cpu`.
- **Offline Bake Seams (`SeamFix` / `SeamBake` / `SeamDecay`):** When baking a generated chain/bridge `.saclip`, `SeamFix` computes endpoint discontinuities and applies `SeamCurve.Quintic` or exponential decay (`SeamDecay`) to hips height (`Y`) and bone local rotations so the generated bridge meets its neighbor clips smoothly.
- **Chain Concatenation (`GenChain` / `ChainTrack`):** Chains multiple clips with `GroundDelta` aligning hips planar `(X, Z)` + yaw between segments.

**Gaps & Defects Found:**
1. **`SharedFamilySystem` feeds `zeroVelocity` to `TimelinePose.Evaluate`:** `SharedFamilySystem` (`SharedFamilySystems.cs:332-335`) does not preserve outgoing bone angular/linear velocities for runtime inertialization; transitions rely primarily on offline bake seams (`SeamFix`) or simple `SharedClock.Transition`.
2. **GPU engine has NO runtime inertialization:** `com.sa.unity/README.md` explicitly notes no GPU inertialization (`TransitionIntent` / `BoneTransition` only execute in `InertialPoseJob` on CPU rigs).
3. **Offline `SeamFix` ignores planar root XZ & bone scale:** Root horizontal jumps or velocity mismatches between clips are not inertialized by `SeamFix`; `LandExactly` linearly spreads endpoint rotation/root delta (`ApplyEndpointDeltas`) across all generated frames.
4. **Prototype-grade `SaClipPlayer` & `SaChainPlayer` constraints:**
   - Both players (`SaClipPlayer.cs:94-110`, `SaChainPlayer.cs:94-120`) query all entities with `SharedClipAsset` + `SharedContribution` and **fail with an error if `count != 1`** (`"this player needs exactly one"`). Unusable for scenes with >=2 characters.
   - `SaChainPlayer.PieceByPiece` hot-swaps clips in `MonoBehaviour.Update()` with `startExactly: index == 0`, so `index > 0` does not seek cleanly with carry-over sub-frame time.
   - **`BlobAssetReference` leak in `SaClipRuntime.Detach`:** `SaClipRuntime.cs:114-120` only disposes `BlobAssetReference<SharedClipData>` when `clipIndex == clips.Length - 1`; removing or replacing earlier clip entries leaks unmanaged blob memory.

---

### 4.2 GPU-Instanced Animation & Skinning

**What exists today (`SkinningSystem.cs`, `Animation.compute`, `Skinning.hlsl`):**
- On `Rig` + `Skin` (`Engine.Gpu`), `RigBaker` strips `BoneEntity` transforms at bake time using `BakingOnlyEntity` (Gate G2), leaving only Rig + Skin entities.
- Every frame (`PresentationSystemGroup`, before `EntitiesGraphicsSystem`), `SkinningSystem` runs 5 Burst jobs (`RigCountJob`, `SkinCountJob`, `LayoutJob`, `RigFillJob`, `SkinFillJob`), uploads compact instance/header arrays, dispatches compute kernels `EvaluatePose` then `Skin`, and updates per-entity `_SaSkin` (`SkinBinding`).

**Performance & Scaling Gaps:**
1. **Benchmarks missed target on v0.2 and were NEVER re-run on v0.3.7:**
   - `com.sa.unity/Documentation~/benchmark.md` (i9-14900K, Mesa Intel GPU, OpenGLCore, synthetic 49-bone 31-frame Kyle-sized rig in `Benchmarks.cs`):
     - **10,000 chars:** `1.89 / 2.58 ms` CPU, `16.8 / 19.1 ms` CPU+GPU
     - **50,000 chars:** `9.02 / 16.7 ms` CPU, `84.3 / 105.0 ms` CPU+GPU (**Target `2 ms CPU / 2 ms GPU`: Not met**)
     - Rendering cost was not included in the measurement.
2. **Compute kernels are serialized per character (`1 thread = 1 entire character`):**
   - `Animation.compute` (`[numthreads(64, 1, 1)]`): `EvaluatePose` launches one thread per character and loops sequentially `for (uint bone = 0; bone < instance.BoneCount; bone++)`; `Skin` similarly uses one thread per skin entity looping sequentially `for (uint k = 0; k < skin.SkinBoneCount; k++)`, serialization that limits parallel bone/vertex-palette throughput on large skeletons (`MaxRigBones = 128`).
3. **No culling, LOD, frequency scaling, or dirty/static-pose skip:**
   - `com.sa.unity/README.md` explicitly states **"No animation culling"**. Off-screen, distant, or paused rigs still undergo full per-frame Burst layout + GPU compute evaluation + skin matrix generation.
4. **Append-only GPU registries with full buffer re-upload:**
   - `decisions.md`: GPU skeleton, clip, and mask registries are append-only for the lifetime of the ECS `World`. When buffers grow, existing data is re-uploaded; destroyed assets/characters never reclaim slots.
5. **OpenGLCore compute readback flakiness:**
   - `CHANGELOG.md` (`0.3.1–0.3.5`) and `docs/clip-sweep.md` document that batchmode compute readbacks came back stale on OpenGLCore (tests were skipped on OpenGLCore and require Vulkan).
6. **Total GPU bypass for `SharedFamily` & `SA.Shape`:**
   - Because `SharedFamilySystem` and `ShapeTimelineSystem` require `Engine.Cpu` (`BoneEntity`), `SkinFillJob` sets `job.Skin = GpuFrame.NoSkin` for shaped rigs (`SkinningSystem.cs:245`), while `SharedFamilyPaletteSystem` and `ShapeSkinPaletteSystem` compute matrix palettes on CPU and execute **one synchronous `GraphicsBuffer.SetData(...)` per renderer on the main thread** every frame.

---

### 4.3 Foot Planting & Inverse Kinematics

Two completely separate systems exist—neither works across both offline and GPU-crowd paths:

1. **Offline Bake-Time `FootFix` (`com.sa.inbetween.sa/Editor/Seams/FootFix.cs`):**
   - Runs at `.saclip` bake time using 2-bone analytical IK over predicted SOMA contact tracks.
   - **Hardcoded topology & foot geometry:** `Leg.Left = new Leg(48, 49, 50, 0)`, `Leg.Right = new Leg(52, 53, 54, 1)` (fixed `humanoid-v1` indices) and hardcoded `FootFix.Sole = new Float3(0f, -0.1f, 0.08f)`.
   - **Flat ground endpoint assumption:** Ground Y is estimated solely as `min(0, foot sole Y at frame 0 and count - 1)` — breaks on uneven terrain, slopes, stairs, or characters with non-matching ankle heights/shoe thicknesses.
   - Also, `sa-motion/docs/soma.md` notes unfixed SOMA retarget foot penetration of up to **2.8 cm** when relying purely on bake output.
2. **Runtime `LegIKSystem` (`com.sa.unity.reactions`) & `IKSystem` (`com.sa.unity.ik`):**
   - `LegIKSystem`: Burst `IJobEntity` (`[WithAll(typeof(CpuEngine))]`) casting 2 Unity Physics rays per foot (`Heel` & `Ball` derived from skeleton or `FootShapeOverride`), shifting pelvis height (`LegRig.Step`), and disabling during ragdoll knockdown (`ExternalPoseControl`). Needs `Unity.Physics` + `LegIKAuthoring` + `Engine.Cpu`.
   - `IKSystem`: Burst `IJobEntity` (`[WithAll(typeof(CpuEngine), typeof(IKEnabled))]`) solving `LookAtConstraint` and `TwoBoneConstraint`, updating `BoneTransition.History` for inertializer continuity.
   - **Disconnection:** Neither package is installed by `com.sa.inbetween.install`; neither runs on `Engine.Gpu`; and runtime `LegIKSystem` does not consume `.saib`/`.saclip` predicted `FootContacts` channels cleanly across `SharedTimeline`.

---

### 4.4 Ragdoll & Physics Reactions

**What exists today (`com.sa.unity.reactions`):**
- `RagdollAuthoring` auto-builds a 15-body Unity Physics ragdoll (`RagdollSpawnSystem`) mapped via Humanoid Avatar or `SA.Humanoid` names (works for Robot Kyle), computing published segment mass fractions.
- Physical animation pulls bodies toward animated targets via per-joint angular drives (`PoseDriveSystem`) + world velocity tracking (`PoseTrackSystem`), handles `RagdollHit` impulses distributed across body mass, plays a single `Flinch` clip (`HitReactions`), transitions to `RagdollMode.Limp` above `LimpImpulse`, and then resets back to animation (`RagdollControlSystem`, `RagdollWriteBackSystem` via `ExternalPoseControl`).

**Critical Gaps & Unfinished Work:**
1. **No real balance controller in Unity builds:**
   - The active balance / catch-fall / brace / get-up codebase (`SA.ReactionControl`) is **GPL-3.0-only** and explicitly **unmerged into Unity (`R9`/`X2` not built)**.
   - The MIT `SA.Balance` (`BalanceControlSystem` -> `StandingController`) collapses in Unity Physics due to a `60 Hz` controller step / parameter mismatch against `480 Hz` simulation and Robot Kyle vs `70 kg` assumptions (`sa-motion/docs/architecture.md`).
2. **Joint instability & no get-up recovery:**
   - `com.sa.unity.reactions/README.md` reports cone-twist joints near `170°` explode under hard knockdowns; users are pushed toward tight cone limits (`~63°`) or `JointMode == 1` (ball-and-socket without angular limits).
   - After `LimpSeconds`, there is **no get-up animation** (`X2` missing) — `RagdollControlSystem` hard-resets the ragdoll to the playing animation pose and blends back over `BlendSeconds`.
3. **Hard unit-scale requirement & incompatible with `SharedTimeline`:**
   - `RagdollSpawnSystem` (`lines 44-50`) logs an error and **disables ragdoll** if any bone's `LocalToWorld` scale is outside `[0.98, 1.02]`.
   - `RagdollPose.Evaluate` evaluates native `Rig` `ClipAsset`/`ClipState`, NOT `SharedTimeline` / `SharedContribution`.
4. **Main-thread performance limits:**
   - `RagdollControlSystem`, `RagdollWriteBackSystem`, and `BalanceControlSystem` iterate character-by-character on the main thread with managed `EntityManager` calls and temporary `Allocator.Temp` native array copies per rig (`15` bodies/rig); `BalanceControlSystem` holds a managed `Dictionary<Entity, Runner>` with per-entity heap arrays.

---

### 4.5 Body Part Size / Proportion Changes (`SA.Shape`)

**What exists today (`sa-motion/src/SA.Shape` + `com.sa.unity/Shape/` + `reactions/RagdollRefit`):**
- Conceptually solid foundation: `.sashape` definitions drive `ShapeTimelineSystem` (`ShapeMotionSpace` normalizes/composes local offsets around `HipReference` and `HeightRatio` so proportional size differences don't explode inertialization blends), `ShapeSkinPaletteSystem` builds affine skin matrices against original bind poses with inverse-transpose normal handling + `ShapeMorphs` corrective weights + sole contact markers, and `ShapePhysicalSyncSystem` + `RagdollRefit` rebuild capsule colliders, anchors, and `ShapeInertia` masses when proportions change.

**Why it is disabled / unready right now:**
- **`[AddComponentMenu("")]` in `0.3.7`:** Intentionally hidden so designers cannot add it accidentally (`CHANGELOG.md`).
- **Cannot change proportions during active ragdoll simulation:** `ShapePhysicalSyncSystem` and `RagdollRefit.SyncRig` explicitly refuse edits when `LivePhysical != 0` (`MidSimulationChange`: *"Squash shape edits while the ragdoll is live"*) and forbid bone scaling (`MinBoneScale = 0.98..1.02`, *"Refit moves colliders, never bones"*).
- **CPU-only / main-thread bottleneck:** Runs purely on managed `SystemBase` (`ShapeTimelineSystem`, `ShapeSkinPaletteSystem`) with per-skin `GraphicsBuffer.SetData`; completely unsupported on `Engine.Gpu` and unwired from `sa-inbetween`.

---

### 4.6 NVIDIA MotionBricks Model, Inference Pipeline & Licensing

**Engine Accuracy (Strong):**
- `SA.Inbetween.Engine` (`Kernels.cs`, `Network.cs`) is a zero-allocation portable C# port of MotionBricks preprocessing/decoding (`30 fps`, 77 SOMA joints, 30 predicted joints, 4 context frames, 1..4 target poses, 6..16 autoregressive tokens = 18..58 frames = `0.6s..1.93s`).
- Verified against NVIDIA TensorRT golden recordings within `1.4e-6` encode and `0.001 mm` / `4.1e-5 deg` decode; CLI ONNX end-to-end matches within `0.06 mm` / `0.2 deg` (`docs/engine/status.md`).

**Known Inference, SOMA Retarget & Licensing Flaws:**
1. **Severe latency / memory overhead in `OnnxNetwork.cs` & Unity UX:**
   - Every Unity generation/gap spawns a cold `sa-inbetween.exe` CLI subprocess (`StudioProcess`) AND `RecipeRunner.AddPoses` spawns separate `sa-soma-bake pose` subprocesses per keyframe!
   - `OnnxNetwork.cs` (`lines 36, 66, 83-94`) executes `File.ReadAllBytes(modelPath)` (`757.8 MB`), recomputes `SHA256` over all 758 MB on **every single process invocation**, passes the managed `byte[]` copy into `new InferenceSession(bytes, options)`, and configures **CPU-only `ORT_SEQUENTIAL` with `IntraOpNumThreads = 1` and `InterOpNumThreads = 1`**.
   - Result: ~4.1–6 seconds per gap (~18 seconds for a 4-gap Chain), reading and hashing all `757.8 MB` per cold process into a managed `byte[]` before creating `InferenceSession(bytes, options)`, while `SidecarGenerator` (persistent TCP daemon already built in `SA.Inbetween.Generators`) sits unused by Unity. Zero GPU execution provider (DirectML / CUDA / CoreML) support.
2. **SOMA decode & retarget losses (`README.md`, `sa-motion/docs/soma.md`):**
   - `EngineDecoder.Decode` omits NVIDIA's A-pose `reference_local`, freezing 47 non-model joints (fingers/hand-ends) to the last context frame (up to `0.36°` difference mid-clip vs reference).
   - `IkKernels` (4-limb pin IK) exists in `SA.Inbetween.Engine` but is not invoked inside `Decode`.
   - `SomaRig` drops `Neck1` vs `Neck2` split (causing up to `21.5 mm` head/jaw/eye shift on chain eval clips), collapses non-rest bone translations (`5.0 mm`), outputs root heading directly from the pelvis line (introducing stride yaw wobble), and uses **inferred-only forearm/hand twist alignment** (needs visual Unity verification).
3. **Unresolved Legal / Licensing Decisions (flagged in turn-1 handoff & `NOTICE`):**
   - `soma_rest.pose` is generated client-side from frame 0 of NVIDIA sample `combat_quickstep_ff_idle_180_R_002__A365.bvh` (**evaluation-only license** — owner still needs to approve a clean CC-BY/procedural rest pose derived from `soma_base_skel_minimal_no_root.usd` + procedural flat hand).
   - `SomaSkeleton.Parents` (77-joint parent array) is embedded in Apache-2.0 source — needs final legal check.

---

### 4.7 Editor Tooling, Installer & Platform Readiness

- **Destructive prefab & renderer conversion:** `CharacterSetup` unpacks prefab instances (`PrefabUtility.UnpackPrefabInstance(..., Completely)`) and `SkinnedMeshConversion` replaces `SkinnedMeshRenderer` with `MeshRenderer + SkinAuthoring` + custom URP shader—invasive for standard artist workflows, LODGroups, VFX Graph skinned sampling, or HDRP/Built-in projects.
- **Installer mutates project manifest & drops external executables:** `com.sa.inbetween.install` edits `Packages/manifest.json` directly from Editor code and downloads platform zips (`cli`, `bake`) outside Unity's UPM cache (`SaInbetween/` beside `Assets/`).
- **Platform verification gap:** Developed and rehearsed on **Linux** (requiring `LD_LIBRARY_PATH` shim for Unity's `libxml2` during FBX export). Per `sa-inbetween/docs/status.md`, **nothing has been run or clicked in the real UI on Windows or macOS as of `v0.10.0`**.
- **Calibration / Corpus Sweep Health (`docs/clip-sweep.md`):** On `0.3.6`, 1382 Humanoid clips × 9 characters pass per-frame conformance (`<= 1 deg / 1 cm`), `1379/1382` match Rukhanka under `HumanoidTwist.PerBone` (p90 `1.370°`, p99 `1.686°`, worst `2.36°`, adaptive `1x..8x` sampling, mean `89.3 KB/clip`), showing the offline/conformance math itself is thoroughly tested.

---

## 5. Summary Verdict Checklist for the Senior Engineer

Before scaling engineering effort, we need explicit technical verdicts on these 7 questions:

1. **Product Positioning — Authoring Tool vs. Crowd Runtime:**
   Should we narrow `sa-inbetween` strictly into a Unity Editor/Timeline authoring plugin that outputs standard `.anim`/FBX clips (de-coupling from DOTS/custom skinning shaders), *or* invest in fixing the DOTS crowd runtime (`com.sa.unity`) end-to-end?
2. **Unifying the Two Runtime Paths (`Rig` Burst/GPU vs `SharedFamily` Main-Thread CPU):**
   Can `SharedClipData` / `humanoid-v1` streams be compiled or uploaded into the `Rig` / `ClipAsset` / `GpuPipeline` + Burst pipeline (removing `SharedFamilySystem` main-thread `SystemBase` and per-skin `GraphicsBuffer.SetData`), or should `SharedFamily` evaluate in Burst jobs directly?
3. **Fixing GPU Compute Crowd Scaling:**
   Is refactoring `Animation.compute` (`EvaluatePose` / `Skin`) from *1 thread per character sequential loop* to **1 thread per bone / threadgroup collaborative evaluation**, adding **frustum/distance LOD culling & dirty-pose skip**, and replacing **append-only GPU buffers** worth the investment vs Unity's official deformation/compute direction (`Unity 7000.0` / `Entities.Graphics`)?
4. **Inertialization & Seams across CPU, GPU, and Chains:**
   How should we fix `SaClipPlayer`/`SaChainPlayer` (single-character guard + `SaClipRuntime.Detach` middle-blob memory leak), add true velocity tracking into `SharedFamilySystem` transitions, and decide whether GPU inertialization (`TransitionPlayback` on `Engine.Gpu`) is required?
5. **Ragdoll & Physics Direction (MIT vs. GPL Blocker):**
   With `SA.ReactionControl` quarantined under **GPL-3.0-only** and MIT `SA.Balance` unstable at `60 Hz` in Unity Physics, should we (a) drop active balance and ship purely physical-hit-reaction/ragdoll-reset (`RagdollAuthoring` Burst-ified), (b) invest in an MIT PD/MPC balance rewrite + get-up clips, or (c) replace `Unity.Physics` ragdoll with standard PhysX `ArticulationBody`/ragdoll?
6. **Proportions (`SA.Shape`) & Foot Planting (`LegIKSystem`):**
   Keep `SA.Shape` hidden until GPU palette + Burst support exist, or cut live runtime refit permanently and support bake-time proportion retargeting only? Wire `FootContacts` from `.saclip`/`.saib` directly into Burst `LegIKSystem`?
7. **NVIDIA ONNX UX & Legal Cleanup:**
   - Wire `SidecarGenerator` (persistent resident daemon keeping loaded `InferenceSession` warm) + `IntraOpNumThreads > 1` + DirectML/CUDA/CoreML EP instead of spawning cold `758 MB ReadAllBytes + SHA256` subprocesses per gap?
   - Replace evaluation-licensed `soma_rest.pose` extraction (`combat_quickstep_ff_idle_180_R_002__A365.bvh`) with a clean procedural/CC-BY-4.0 rest pose from `soma_base_skel_minimal_no_root.usd` and clear the `SomaSkeleton.Parents` table before any public/commercial shipment?
