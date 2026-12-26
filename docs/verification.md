# First motion-kernel checkpoint

This historical checkpoint used a DLL bridge. The Linux CoreCLR/native-Burst results below apply to that build.

For the current source packages, run `tools/sync-unity.sh` after portable edits, then `tools/sync-unity.sh --check` and `python3 eng/check_artifact.py`. The bridge's `artifact.json` records source hashes per assembly. Unity compiles the mirrored sources through asmdefs. Resolve the packages and run `SA_PROJECT=/absolute/path/to/project eng/unity.sh compile` before Unity tests. See the [workspace guide](sa-workspace.md) for installation and verification.

Environment: .NET SDK 10.0.401, netstandard2.1/C#9 library, .NET10 test/package-consumer host; Unity 7000.0.0a12, installed Burst2 integration (package metadata 2.0.0), Entities/Physics 6.7.0 in `/home/i/ruk2`.

| Check | Actual result |
|---|---|
| Portable numerical/edge/interruption/ABI/allocation tests | 38 passed, zero failed/skipped |
| Local packed NuGet consumer | Passed; restored the package from the task-local feed, not a ProjectReference |
| Unity bridge tests | 3 passed, zero failed/skipped |
| Native execution proof | Synchronous IJob and compiled function pointer both asserted native sentinel=1; managed negative control=0 |
| Cross-runtime data | Managed Unity/Burst matched the .NET package consumer fixture within tolerance |
| Artifact/ABI | Packed and imported DLL SHA256 matched; assembly references only `netstandard`; POD size checks passed |
| Existing SA regression suite | 35 passed, zero failed/skipped, before bridge integration |
| Standalone player/native Burst | Passed on Linux CoreCLR with actual variable-input native job, measured loaded DLL hash and full numerical report; see player-verification.md |
| Bounded kernel/conversion cost probe | Passed with native sentinel 1 / managed control 0; three runs recorded in the cost section below |
| Delirium-derived controller | Not implemented; source/data gates remain unresolved |

Bounded cost probe
------------------

Source: `packages/com.sa.motion.unity/Samples~/CostProbe`; raw report: `docs/cost-result.json`. Unity 7000.0.0a12 Editor, Burst 2 function pointers, i9-14900K, single thread, warmed, median of 5 samples of 200,000 calls over 64 cases. Each figure includes the loop, input copy, modulo index, checksum and one function-pointer boundary. Three consecutive runs:

| Per `PoseTransition.Apply` call | Managed | Burst |
|---|---|---|
| Unit scale (typical rigs) | 74-79 ns | 43-47 ns |
| Non-unit scale (log/exp path, worst case) | 114-124 ns | 76-81 ns |
| Conversion `float3`/`quaternion` round trip vs. empty loop | n/a | 1.09-1.15 ns vs 1.10-1.15 ns |

After packets N1 and N9 (finished-transition early-out and totality guards), three more runs on the same machine, DLL `1f55fef79f6a9351b1e9c39e1bb7747b2795c47257697533fc71ddbad87c8232`:

| Per `PoseTransition.Apply` call | Managed | Burst |
|---|---|---|
| Unit scale, active transition | 96-97 ns | 46.2-47.0 ns |
| Non-unit scale, active transition | 144-146 ns | 83.9-85.7 ns |
| Finished transition (new dataset) | 15.8-16.9 ns | 12.9-13.2 ns |

- A finished transition is about 3.5 times cheaper than an active unit-scale one. The finished figure before N1 was not measured; it was probably close to the active unit-scale cost, because the rotation sin/cos ran regardless.
- The totality guards and early-out checks cost a little on active transitions: Burst non-unit scale went from 76-81 ns to 84-86 ns, unit scale stayed within noise (43-47 ns before, 46-47 ns after). The managed numbers moved more between sessions (74-79 ns before, 96-97 ns after at unit scale), so treat managed figures as indicative only.

- Conversions are free at this resolution: the round trip is indistinguishable from the baseline loop.
- The kernel's transcendental calls are the likely cost (inferred from the code, not isolated by profiling): double-precision `Math.Sin`/`Cos` in `Quaternion.AxisAngle`, plus three `Log` and three `Exp` when scale differs from 1. Native execution is proven by the sentinel; Burst gains only about 1.7x over managed here.
- Order of magnitude: one active transition on a 50-bone character is about 2.2 us at unit scale. That is a per-transitioning-character estimate from this micro-batch, not a crowd result. `Apply` currently evaluates the rotation sin/cos even after the transition has finished; a caller-side or kernel-side early-out is untested.
- Not measured: GPU, crowd, memory bandwidth, multi-thread scaling, IL2CPP.

The first attempt failed its own guard because Burst direct-call redirected the managed control to native code. The probe now calls a non-attributed twin for the managed control; the native-execution assertion is unchanged.

Verified portable DLL SHA256:

`14cf3593e78d1c46653929f4abeabb8129d504df8c252f5b60f330958c85da4e`

The checkpoint used the `lib/netstandard2.1/SA.Motion.dll` payload from the locally packed NuGet. Its importer required an explicit reference.

Historical commands for the DLL checkpoint. The current `eng/pack_bridge.py` packs NuGet libraries and synchronizes Unity source packages.

```bash
TMPDIR="$PWD/artifacts/tmp" NUGET_PACKAGES="$PWD/artifacts/nuget" DOTNET_CLI_DO_NOT_USE_MSBUILD_SERVER=1 dotnet restore tests/SA.Motion.Tests/SA.Motion.Tests.csproj --force --locked-mode
TMPDIR="$PWD/artifacts/tmp" NUGET_PACKAGES="$PWD/artifacts/nuget" DOTNET_CLI_DO_NOT_USE_MSBUILD_SERVER=1 dotnet test tests/SA.Motion.Tests/SA.Motion.Tests.csproj --configuration Release --no-restore --disable-build-servers -m:1 -p:UseSharedCompilation=false --logger 'trx;LogFileName=portable.trx' --results-directory artifacts/test-results
python3 eng/pack_bridge.py
unity command --project-path /home/i/ruk2 test run --mode EditMode --filter SA.Motion.Unity.Tests --filter_type assembly --include_explicit false --async_tests true
unity command --project-path /home/i/ruk2 test status
```

The workspace links `packages/com.sa.motion.unity` through a local UPM file dependency and lists it in manifest `testables`. Resolve packages and compile before testing. Raw local results are in `artifacts/test-results/portable.trx`, `artifacts/package-smoke.json`, and Unity Pipeline's test-status output; artifacts are ignored rather than published with logs/caches.

A pre-pause attempt using shared temporary/cache state failed (SIGBUS from the old launch and later missing shared NuGet testhost binaries). The successful run uses task-owned compiler temp and package caches; the current ruk2 Editor starts and tests normally. No system/cache cleanup or modification of the other user's Editor was performed. No performance or multi-platform deployment result is claimed.
