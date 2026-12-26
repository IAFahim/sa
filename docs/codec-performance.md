# SACA encoder and CRC performance

These numbers cover clip **encoding** and IEEE CRC-32, not gameplay frame rate, clip playback, compressed asset size, or an overall reduction in process memory.

## What changed

- Each segment writer reuses a bounded scratch buffer. The data stream starts at its predicted size; the file writer copies its used span directly into the final container without a separate full-stream array.
- For identical local poses (holds and root-motion-only clips), a bitwise comparison proves every input frame equals the previous one before skipping repeated work. Such clips cannot have dynamic local tracks. One pair of frames still exercises every interpolated sample phase, error budget and marker for the unique pose. Each separate root sample is still validated and encoded. A difference in even the last frame takes the ordinary path.
- The checksum uses the same IEEE polynomial via a slicing-by-four table. It adds a one-time 4 KiB lookup table, not a per-call allocation.

The wire fixtures in `SacaWireCompatibilityTests` use baseline `04b0bb05` as the oracle, with a single frame, raw and packed tracks, a mixed packed/raw fallback, changing root motion, and a last-frame local change.

## Reproduce

On the same machine, build the opt-in harness in Release mode. The benchmark-only commit, `57df865`, retains the original encoder. Compare it with this revision using the same SDK and flags.

```sh
dotnet build tests/SA.Motion.Benchmarks -c Release
DOTNET_TieredCompilation=0 dotnet tests/SA.Motion.Benchmarks/bin/Release/net10.0/SA.Motion.Benchmarks.dll codec
```

Each invocation warms up each case and reports median wall time and per-operation current-thread allocated bytes over seven rounds. The synthetic fixture is a 64-bone, 257-frame clip. In the root-motion-only case, one bone holds a constant offset while the root translates each frame. All reported hashes matched the baseline.

Two process medians per revision, in baseline/changed/changed/baseline order, .NET 10.0.12, SDK 10.0.401, Linux x86-64, pinned to one logical CPU on a shared machine:

| Workload | Baseline ms/op | Changed ms/op | Baseline → changed allocated bytes/op |
|---|---:|---:|---:|
| 1 MiB CRC-32 | 11.60–21.22 | 1.04–1.09 | 0 → 0 |
| Packed clip, animated local tracks | 57.50–71.60 | 70.28–102.30 | 2,804,576 → 632,408 |
| Raw clip, animated local tracks | 51.69–75.16 | 49.49–50.62 | 4,087,344 → 1,063,944 |
| Root-motion-only clip | 40.56–43.35 | 0.234–0.245 | 41,936 → 40,936 |

The repeat-pose case is over 160× faster here. The animated clips allocate 74–77% fewer bytes, but packed encoding latency varied, including a **slower** observed run; no general packed throughput improvement is claimed. Allocated bytes are not peak RSS or retained heap.

This is a .NET source change. To ship the new encoder in the Unity bridge, rebuild the precompiled plugin DLLs using the repository's `eng/pack_bridge.py` packaging flow and run the Unity-specific checks.
