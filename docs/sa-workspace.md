# SA workspace

Clone once outside your Unity project. A single revision selects all the library sources, adapters and tests.

```sh
git clone https://github.com/IAFahim/sa.git
cd sa
scripts/verify-sa.sh --no-unity
```

Use Bash, Python 3 and the .NET 10 SDKs selected by [global.json](../global.json) and [inbetween/global.json](../inbetween/global.json). SDK 10.0.404 satisfies both. Run commands from the indicated module so the CLI selects the correct test runner.

| Module | Portable solution | Standalone use |
| --- | --- | --- |
| Motion and animation | `SA.Motion.sln`, projects in `src/`, tests in `tests/` | Reference a library project or run the tools in `tools/` |
| Inbetween | `inbetween/SA.Inbetween.sln`, projects in `inbetween/src/`, tests in `inbetween/tests/` | Generate a `.saib` with `inbetween/apps/SA.Inbetween.Cli` |

For .NET, reference the required `.csproj` directly. Inbetween generation needs the [model](../models/README.md). To convert a generated clip for playback, run this from the repository root with your own input and output paths.

```sh
dotnet run --project tools/SA.Soma.Bake -- families/humanoid-v1.safamily walk.saib walk.saclip
```

## Unity packages

The first seven directories are under `packages/`. The last four are under `inbetween/unity/`. Each directory matches its package ID.

| Package | Role |
| --- | --- |
| `com.sa.motion.unity` | Unity conversions and five portable assemblies covering motion, animation, content, shape and SOMA retargeting |
| `com.sa.unity` | ECS character authoring, playback, blending and CPU/GPU skinning |
| `com.sa.unity.ik` | Look-at and two-bone IK |
| `com.sa.unity.reactions` | Ragdolls and hits, plus portable humanoid mapping, balance, controller contracts and arm assistance |
| `com.sa.unity.tl` | SA clip playback on Tl (`com.tl.unity`) |
| `com.sa.unity.layers` | Layered locomotion, motion matching and warping |
| [`com.sa.unity.animator`](../packages/com.sa.unity.animator/README.md) | Editor setup for a scene Animator using Unity Timeline alone |
| `com.sa.inbetween` | Standalone Unity adapters and portable Contract, Engine, Generators and Soma assemblies |
| `com.sa.inbetween.sa` | Import and play baked `.saclip` files with SA Animation |
| `com.sa.inbetween.sa.timeline` | Author and bake generated sequences in Unity Timeline |
| `com.sa.inbetween.install` | Install published tools and packages from a release |

## Install from Git

For a Unity project without a source checkout, use the [Git URLs and first animation walkthrough](../README.md#install-in-unity). Add the motion bridge before the ECS host. For Timeline, install Tl first and SA Timeline Clips last. Keep both Timeline packages in the project manifest when loading Tl from Git. Each Git dependency needs its own entry.

For a reproducible import, replace each `#main` with a full commit hash, check `Packages/packages-lock.json` against those hashes and keep it with `Packages/manifest.json`. The [Timeline package guide](../packages/com.sa.unity.tl/README.md) describes the Tl version used by the example.

## Install local Unity packages

With Unity closed, point your project's `Packages/manifest.json` dependencies at the package directories. For example, if `sa` and the Unity project are siblings, merge these entries into `dependencies` for playback on Unity 7.

```json
{
  "com.sa.motion.unity": "file:../../sa/packages/com.sa.motion.unity",
  "com.sa.unity": "file:../../sa/packages/com.sa.unity"
}
```

When upgrading from `com.sa.motion.unity` 0.1.3 or earlier, replace the DLL bridge with 0.1.4 and remove any separate copies of the five portable DLLs before import. Update all SA package paths together.

For optional packages, include their SA dependencies from the same checkout. Check each `package.json` for external dependencies. Include FBX Exporter for clip authoring and Unity Timeline for Timeline integration. For example, the generated clip importer uses the two packages above plus `file:../../sa/inbetween/unity/com.sa.inbetween.sa`. Standalone generation uses `file:../../sa/inbetween/unity/com.sa.inbetween`. See the [Inbetween guide](../inbetween/README.md) for tools, model and project settings. The release installer can rewrite the manifest, so omit it for local development.

For ordinary Layers, install `com.sa.unity.layers` and the dependencies in its manifest. Locomotion, motion matching, layer masks, warping, IK and recovery work without Tl. Existing projects that relied on Layers to pull in Tl must now keep `com.sa.unity.tl` 0.1.3 or later explicit in their project manifest. Include `com.tl.unity` explicitly for Git or local installs. Use the same checkout of SA for all three packages so they share the mask resolver in `SA.Runtime`.

The optional assemblies under `Runtime/Timeline`, `Editor/Timeline` and `Tests/Timeline` activate together when the SA Tl package is present. The original `LayeredCharacterAuthoring.EnableTimelineDrivers` field still controls baking of motion control and warp drivers. Without Tl the field is inert. A single `SA.Layers.MotionWarpSystem` runs in either installation. The Timeline variant reads restart and scrub state inside the same parallel job. Both variants use the same warp step.

Custom asmdefs should keep their `SA.Layers` reference. With Tl installed, code that invokes `MotionWarpSystem` or `PostAnimBridgeSystem` directly should also reference `SA.Layers.Tl` and `SA.Tl`. System names and namespaces stay the same. For assembly-qualified lookups, the scheduler lives in `SA.Layers` standalone and `SA.Layers.Tl` with Tl installed. Run `SA.Layers.Tests` in both configurations and add `SA.Layers.Tl.Tests` for the installed bridge.

Unity compiles the checked-in source mirrors. The Inbetween core package compiles its shared sources under `Runtime/Portable`. Run `tools/sync-unity.sh --check` before import to verify both sets of mirrors. Add explicit asmdef references for the portable APIs you call. For example, `SA.Soma` retargets clips and `SA.Inbetween.Soma` provides Inbetween's rig data. The reactions package exposes `SA.Balance.Abstractions` for the controller contract and `SA.Balance.Arms` for the optional implementation. The [GPL controller](provenance.md) stays outside both package trees.

## Verify and update

From the checkout root, run `tools/sync-unity.sh --check` to verify both sets of source mirrors. After portable edits run `tools/sync-unity.sh` and repeat the check. Commit the generated sources, assembly definitions, manifests and metadata with the originals.

Run `eng/verify.sh --no-unity` for Motion or `scripts/verify-inbetween.sh` for Inbetween. `scripts/verify-sa.sh --no-unity` runs both. Motion logs go to `artifacts/verify/`. Some tests need private evaluation data.

[Source rules](../eng/check_source_rules.py) check portable math in both source trees and their Unity mirrors. Runtime and sample code share the environment and temporary-file restrictions. The checker pins reviewed reflection statements by path and rejects missing or changed statements. The profile tests inspect field coverage and the architecture tests read PE metadata to catch forbidden dependencies without loading the assemblies.

Unity exceptions require an Editor-only assembly. FBX export restores scene dirtiness after preview, Timeline recalculates hold times and the drag test queries Timeline’s actual drop targets. The installer discovers optional rendering support and clip preview opens the internal Game view window. Timeline discovers constructible extensions and serializes public payload fields in declaration order. Review these calls and rerun the matching Editor tests when Unity or Timeline changes.

For the existing Unity checks use `SA_PROJECT=/absolute/path/to/project scripts/verify-sa.sh` with a configured test project. Include the external `SA.Inspect.Tests` assembly in that project. Verification checks the source mirrors, packs the bridge assemblies and runs the [configured assemblies](../eng/unity-test-assemblies.txt) through the shared Editor for the selected project. `--demo` adds the Reactions demo. Run optional package tests separately with the package in manifest `testables` and the matching assembly, for example `SA_PROJECT=/absolute/path/to/project eng/unity.sh test SA.Inbetween.Clips.Tests`.

For an [older workspace](legacy-workspace.md), save local edits in each checkout and clone to a fresh sibling directory. Keep the original worktrees, ignored models and `.local/` data. Back up the Unity manifest and lock file, replace the old package paths as a group and check the resolved directories after reopening. For later updates, close Unity, check `git status`, save edits, then use `git pull --ff-only` on the tracking branch or switch to a reviewed revision. Repeat the mirror check and verification.

Preserve the [root licence](../LICENSE), [component provenance including GPL-3.0-only reaction control](provenance.md), package notices and Inbetween's [Apache-2.0 licence](../inbetween/LICENSE) and [NOTICE](../inbetween/NOTICE).
