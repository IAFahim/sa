# SA

[IAFahim/sa](https://github.com/IAFahim/sa) is the shared home of the portable libraries, Unity adapters in `packages/`, and Inbetween in `inbetween/src/` and `inbetween/unity/`. Studio checks out this repository at `libs/sa`. See the [SA workspace](docs/sa-workspace.md) for the combined layout and build commands.

SA.Motion is an engine-independent .NET motion library plus thin Unity adapters. Portable inertialization kernels and mechanics live in `src/SA.Motion`, the 15-role humanoid contract/mapping/profile in `src/SA.Humanoid`, a ported reaction controller in `src/SA.ReactionControl`, and five Unity packages with their demos under `packages/`. Everything portable is pure functions over caller-owned `readonly` structs: same input, same output, no throw on bad data. Unity only converts, schedules, and calls.

## What exists today

| Layer | Paths | Licence |
|---|---|---|
| Portable library | `src/SA.Motion`: inertialization, frames/inertia, bounded quaternion drive | MIT |
| Humanoid | `src/SA.Humanoid`: roles, rig mapping, cited mass profile, ragdoll layout | MIT |
| Controller port | `src/SA.ReactionControl`: balance, fall, brace, drive, coordination, get-up | GPL-3.0-only |
| Unity packages | `packages/com.sa.motion.unity` (portable motion, animation, content and shape with Unity conversions), `packages/com.sa.unity.reactions` (ragdoll and hit reactions), `packages/com.sa.unity.ik` (look-at and two-bone IK), `packages/com.sa.unity.layers` (layered ECS controller: trajectory, motion matching, 8-layer arbitration, warping), `packages/com.sa.unity.tl` (Tl timeline clip that plays an SA clip) | MIT |
| Demos | `packages/com.sa.unity.reactions/Samples~/ReactionsDemo`: inertialized switcher plus physical-animation ragdoll; `packages/com.sa.unity.tl/Samples~/ClipSwitcher`: a Tl timeline that switches a character's clips | MIT |

How it fits together: `docs/architecture.md`. Every document: `docs/index.md`. Measured results: `docs/verification.md`.

## Sharing source with Unity

Run `scripts/verify-sa.sh --no-unity` for the portable workspace checks. Use `SA_PROJECT=/absolute/project scripts/verify-sa.sh` for the combined run with Unity.

Edit the portable C# in `src/`. Run `tools/sync-unity.sh` and commit the regenerated files with the change. The command copies source bytes, generates assembly definitions from project references and assigns stable asset GUIDs by package path. It also invokes the Inbetween sync tool when installed. Run `tools/sync-unity.sh --check` to detect drift without writing anything.

Unity imports `SA.Motion`, `SA.Animation`, `SA.Animation.Content` and `SA.Shape` from `com.sa.motion.unity`, and `SA.Humanoid` and `SA.Balance` from `com.sa.unity.reactions`. Add the assemblies you use to your asmdef's `references`. For example, replace `SA.Motion.dll` in `precompiledReferences` with `SA.Motion` in `references`. The portable assemblies have no engine references. Unity adapters and Burst jobs stay in their own assemblies.

`python3 eng/pack_bridge.py` builds the four NuGet packages for net10.0 and netstandard2.1, checks a local consumer against the Unity numerical fixture and refreshes the mirrors. `python3 eng/pack_humanoid.py` and `python3 eng/pack_balance.py` build their libraries and refresh the same source tree. Each package's `artifact.json` records SHA-256 identities for its portable source sets. `python3 eng/check_artifact.py` checks the manifests, mirrors, metadata, assembly definitions and fixture. `eng/verify.sh --no-unity` includes these checks and the drift regression test.

## Checks

`eng/verify.sh` runs every check in one command; `eng/verify.sh --demo` adds the headless Reactions demo. Real output, run 2026-10-31 on this branch:

```text
source-rules                   pass     0s
dotnet-SA.Harness              pass     0s
dotnet-SA.Harness.Tests        pass     5s
dotnet-SA.Humanoid.Tests       pass     2s
dotnet-SA.Motion.Tests         pass     2s
dotnet-SA.ReactionControl.Tests pass     2s
bridge-pack                    pass     2s
humanoid-pack                  pass     1s
bridge-artifact-consistent     pass     0s
unity-start                    pass     0s
unity-compile                  pass   307s
unity-SA.Tests                 pass     1s
unity-SA.Motion.Unity.Tests    pass     1s
unity-SA.Reactions.Tests       pass     1s
reactions-demo                 pass    35s
failures: 0 (logs and report.json in artifacts/verify)
```

That is 290 .NET tests (Motion 146, Humanoid 57, ReactionControl 79, Harness 8), three Unity suites, and 7 of 7 demo telemetry checks (`knockdown puts the pelvis on the floor`: pass). `python3 eng/check_source_rules.py` prints `source rules: ok`.

## Licence map

`src/SA.Motion`, `src/SA.Humanoid`, and the five Unity packages are MIT (see `LICENSE`). `src/SA.ReactionControl` and `tests/SA.ReactionControl.Tests` are GPL-3.0-only, translated from Delirium Physics rev `8e4ad4e` under Gate L; any build containing them stays private, with no registry, public repo, or binary release (see `docs/provenance.md`). No GTA files, game values, or unlock bypasses anywhere.

## Not built yet

From `docs/work-packets.md`: R9 (assemble and tune one controller from the merged areas), then a GPL adapter package feeding it from `RoleBody` snapshots; recovery animation content (X2, so get-up returns "no suitable clip"); public IL2CPP/platform claims (X3); any release of `SA.ReactionControl` (X4, needs legal advice). From `docs/demo.md`: the demo is physical animation, not a balance controller; limp joints are ball-and-socket; recovery is a reset; single character, no crowd figures.
