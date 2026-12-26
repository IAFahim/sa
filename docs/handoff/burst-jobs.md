# Shared-family and Shape jobs

The motion bridge stores each clip's track descriptions once. Each segment range points to its encoded bytes and compact dynamic-track blocks. Unity copies this layout into world-owned blobs and keeps pose history on each rig. Family and Shape rig jobs schedule in the animation group. Presentation builds palettes on workers and uploads adjacent matrix ranges together.

Shared-family `PoseOnly` rigs retain their evaluated pose on the rig. Explicit culling advances clip time, holds the visible pose, and starts fresh transition history on resume. Palette relayout rebuilds the held matrices at their new locations. Shape pose and geometry publish together after evaluation succeeds.

The packet recordings measured 22.50 to 2.82 ms for 1,000 shared-family rigs, 15.63 to 2.68 ms for their palettes, and about 25 to 3.4 ms for 300 shaped rigs. Those measurements describe the original packets. The clock values in the imported pose traces reflect the current seek, pause, and live-physical rules.

The bridge was repacked with `python3 eng/pack_bridge.py` and verified with `python3 eng/check_artifact.py`. The Unity compile probe uses Roslyn, Unity 7000.0.0a22, and the studio package references and source generators. Unity EditMode, GPU readback, Burst execution, and player timings require an Editor or player run.

Release solution builds passed before and after with zero warnings and zero errors. `eng/verify.sh --no-unity` reached VSTest, which could not open its loopback socket in the sandbox. The same 12 xUnit test projects ran in process on each library target. Each target went from 897 passed and 2 skipped to 909 passed and 2 skipped, with zero failures. The skipped SOMA tests require the optional evaluation corpus. The sampler suite went from 227 to 239 passed on each target, including its zero-allocation check. Roslyn compiled 20 Unity assemblies with zero warnings and zero errors.
