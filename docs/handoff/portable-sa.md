# Portable SA review

The two `packet/portable-sa` worktrees contain the source changes for A, B, and C. The review patches in `portable-sa/artifacts/review/` apply in that order.

| Change | Worktree patches |
|---|---|
| A | `A-portable-sa.patch` |
| B | `B-portable-sa.patch` and `B-com.sa.unity.patch` |
| C | `C-portable-sa.patch` and `C-com.sa.unity.patch` |

## A. Pose-drive impulse

`SA.Motion.Mechanics.PoseDriveImpulse` takes the inertia basis, inverse principal inertia and world angular velocity from each body. It applies the spring, builds the world-space response in the original multiplication order, checks the determinant at `1e-18f`, and limits the impulse by torque times timestep. The determinant guard and the reciprocal used by the inverse retain their separate arithmetic. Unity converts joint and inertia frames and normalizes strength and torque inputs with Unity math to preserve signed zero. The physics system still reads the world and applies the equal-and-opposite impulses.

## B. Canonical translation and inertial offsets

`RetargetTable.ApplyWithTranslations` uses the same two passes as Unity did. The first computes the model-space rotations and hip motion. The second applies non-hip offsets to the target locals using the animated parent rotations and the binding height ratio. `targetModel` contains the first pass as it did for the previous Unity callers. The shared-family runtime and the clip baker both call the new portable entry point.

`FramedPoseTransition` transports the decaying translation through the outgoing parent basis into rig space and through the current parent inverse for CPU output. It retains the identity interpretation of a zero stored frame, the `1e-12f` determinant check and the rig-space fallback. The GPU upload receives the same rig-space offset that the shader adds after its parent multiply.

## C. Playback and transition policy

The convergence and request rules run over state spans. The Unity adapter appends to its dynamic buffer when a new state is needed and preserves mirror identity, the membership hash and survivor order. Its phase synchronization still averages cycle lengths, and the bounded portable API still averages rates and can replace the weakest unselected state when full. The adapter converts state fields through a constrained value type, which preserves the public Unity buffer element and its assembly references. The playback regression test exercises growth past 1,024 states and checks that repeating the warmed request preserves capacity.

## Build and install the bridge

Run these commands from `portable-sa` for all three changes.

```sh
dotnet build src/SA.Motion/SA.Motion.csproj --configuration Release --framework netstandard2.1
dotnet build src/SA.Animation/SA.Animation.csproj --configuration Release --framework netstandard2.1
```

| Change | Release DLLs to refresh |
|---|---|
| A | `SA.Motion.dll` |
| B | `SA.Motion.dll` and `SA.Animation.dll` |
| C | `SA.Animation.dll` |

Copy each DLL from its project's `bin/Release/netstandard2.1/` into `portable-sa/packages/com.sa.motion.unity/Runtime/Plugins/`. This is the bridge package used by both worktrees. The reviewer's normal bridge packaging workflow can regenerate the artifact hashes and fixtures.

## Verification

- `dotnet build SA.Motion.sln --configuration Release --disable-build-servers -m:1 -p:UseSharedCompilation=false` produced 32 targets before and after, with 0 warnings and 0 errors on both runs. It used the installed .NET 10.0.404 SDK, a cached NuGet source, and a local `SA.Motion` package for `PackageSmoke`.
- The repo's `eng/verify.sh --no-unity` reported one source-rules pass and 14 incomplete .NET steps before and after. The `eng/dotnet_test.sh` steps hit restricted restore and VSTest socket errors. The focused suites were built with the repo settings and executed in process through xUnit against both library targets.
- `SA.Motion.Tests` passed 330 before and 330 after on each target. `SA.Animation.Tests` passed 201 before and 202 after on each target. The focused runs had 0 failures and 0 skips. Build and test logs are under `artifacts/`.
- The final `PackageSmoke` run loaded the exact DLL bytes from the locally packed `SA.Motion` NuGet and reported only .NET assembly references.
- The standalone Burst compiler from Unity 7000.0.0a22 ran the old and new kernels on Linux for SSE4 and AVX2. A matched 512 pose-drive cases on each target and in managed code. B matched 512 CPU, GPU upload-offset and outgoing-parent cases on each target and in managed code. The .NET retarget test compares 128 animated frames and both passes' outputs.
- C matched 64 playback programs per Burst target. Each runs 256 commands and a 1,100-entry blend. The comparison covers the Unity state and intent fields, phase, fades, clip membership, transition decisions and removal order. A separate consumer compiled using the original Unity reference set. The portable warm-path allocation test passed.
- The Unity Editor compile, EditMode suites, scene walkthrough and GPU readback remain for the reviewer. GitHub fetch and issue comments were unreachable from the sandbox.
