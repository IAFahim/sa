# Warm clip sampling performance

Sampling now decodes a packed quaternion's three components from one little-endian word instead of looping through four component slots. It also validates and bounds each dynamic track's sample pair as a unit and reuses an identical endpoint when a keyframe selects it twice. The file format, blend math and public validation rules are unchanged.

The benchmark-only commit `01018e5` provides the original delivered sampler with the same harness. Run it and the updated revision with the same runtime and CPU affinity:

```sh
dotnet build tests/SA.Motion.Benchmarks -c Release
DOTNET_TieredCompilation=0 taskset -c 8 dotnet tests/SA.Motion.Benchmarks/bin/Release/net10.0/SA.Motion.Benchmarks.dll sampling
```

Each case runs `SharedClip.Sample` for 32,768 pseudorandom times through an already loaded 129-frame animated clip. The harness reports the median of five measured batches after warmup, separately recording wall time, process CPU time and current-thread allocated bytes. Both revisions produce the same encoded clip hashes and the same hashes of sampled pose bits. All segments marked as packed in these cases were packed.

We ran baseline/candidate/candidate/baseline and then the reverse order, pinning each process to one logical CPU on shared Linux x86-64 AMD EPYC 9V74 hardware with .NET 10.0.12 and SDK 10.0.401. Both revisions allocated zero managed bytes during sampling. The table reports ranges across four process medians for each revision.

| Workload | Baseline elapsed µs/pose | Updated elapsed µs/pose | Baseline process CPU µs/pose | Updated process CPU µs/pose |
|---|---:|---:|---:|---:|
| Dense packed, 64 bones | 12.25–17.55 | 12.12–15.56 | 12.25–17.27 | 11.84–13.54 |
| Sparse packed, 128 bones | 11.99–14.46 | 12.08–17.02 | 11.99–14.44 | 11.29–16.27 |
| Dense raw, 64 bones | 8.67–10.10 | 8.41–13.78 | 8.67–10.10 | 8.26–8.73 |

Dense packed and raw each used less process CPU time in both comparison orders. The pooled process CPU medians were 13.07 → 12.33 µs/pose (5.6% lower) and 9.24 → 8.46 µs/pose (8.5% lower), respectively. Sparse CPU results varied, and the baseline and candidate wall-time ranges overlapped on all three workloads. This is a synthetic warmed sampler comparison, not an end-to-end frame-rate result. Unity prebuilt binaries and ARM results are not included.
