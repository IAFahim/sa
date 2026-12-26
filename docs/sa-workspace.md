# SA workspace

Clone once outside your Unity project. A single revision selects all the library sources, adapters and tests.

```sh
git clone https://github.com/IAFahim/sa.git
cd sa
scripts/verify-sa.sh --no-unity
```

Use Bash, Python 3 and the .NET 10 SDKs selected by [global.json](../global.json) and [inbetween/global.json](../inbetween/global.json). SDK 10.0.404 satisfies both. Run commands from the indicated module so the CLI selects the correct test runner.

| Module | Portable code and tools | Unity packages |
| --- | --- | --- |
| Motion, animation, humanoids and shape | `src/`, `tools/`, `tests/`, `SA.Motion.sln` | `packages/com.sa.motion.unity` |
| ECS playback and skinning | Uses the motion bridge | `packages/com.sa.unity` |
| Optional features | Balance and reaction control under `src/` | `packages/com.sa.unity.ik`, `packages/com.sa.unity.reactions`, `packages/com.sa.unity.layers`, `packages/com.sa.unity.tl` |
| Standalone Inbetween and CLI | `inbetween/src/`, `inbetween/apps/`, `inbetween/SA.Inbetween.sln` | `inbetween/unity/com.sa.inbetween` |
| Optional generated clip playback and Timeline | `tools/SA.Soma.Bake` converts `.saib` to `.saclip` | `inbetween/unity/com.sa.inbetween.sa`, `inbetween/unity/com.sa.inbetween.sa.timeline` |

For .NET, reference the required `.csproj` directly. Keep Unity references in the host packages. Inbetween runs independently through `.saib` generation. The [model and its notices](../models/README.md) are separate from the source checkout.

## Install local Unity packages

With Unity closed, point your project's `Packages/manifest.json` dependencies at the package directories. For example, if `sa` and the Unity project are siblings, merge these entries into `dependencies` for playback on Unity 7.

```json
{
  "com.sa.motion.unity": "file:../../sa/packages/com.sa.motion.unity",
  "com.sa.unity": "file:../../sa/packages/com.sa.unity"
}
```

Add each optional package and its SA dependencies from the same checkout. Check `package.json` for the Unity dependencies. For clip authoring include FBX Exporter and for Timeline include Unity Timeline. The Inbetween core package compiles the shared sources under `Runtime/Portable`. Run `tools/sync-unity.sh --check` before import to check both source mirrors. The release installer (`com.sa.inbetween.install`) targets published tools and can rewrite the manifest. Use the local paths above for source development. See the [Inbetween guide](../inbetween/README.md) for tools and project settings.

## Verify and update

`scripts/verify-sa.sh --no-unity` runs [Motion verification](../eng/verify.sh) and [Inbetween verification](../scripts/verify-inbetween.sh), including both benchmark builds, formatting and all four Inbetween test projects. Each module reports its own results. Motion logs go to `artifacts/verify/`. Private evaluation data controls the availability of corpus tests.

[Source rules](../eng/check_source_rules.py) check portable math in both source trees and their Unity mirrors. Runtime and sample code share the environment and temporary-file restrictions. The checker pins reviewed reflection statements by path and rejects missing or changed statements. The profile tests inspect field coverage and the architecture tests read PE metadata to catch forbidden dependencies without loading the assemblies.

Unity exceptions require an Editor-only assembly. FBX export restores scene dirtiness after preview, Timeline recalculates hold times and the drag test queries Timeline’s actual drop targets. The installer discovers optional rendering support and clip preview opens the internal Game view window. Timeline discovers constructible extensions and serializes public payload fields in declaration order. Review these calls and rerun the matching Editor tests when Unity or Timeline changes.

For the existing Unity checks use `SA_PROJECT=/absolute/path/to/project scripts/verify-sa.sh` with a configured test project. Include the external `SA.Inspect.Tests` assembly in this project. Verification packs the bridge assemblies and runs the [configured assemblies](../eng/unity-test-assemblies.txt) through the shared Editor. `--demo` adds the Reactions demo. Run optional package tests separately with the package in manifest `testables` and the matching assembly, for example `SA_PROJECT=/absolute/path/to/project eng/unity.sh test SA.Inbetween.Clips.Tests`.

For an [older workspace](legacy-workspace.md), save local edits in each checkout and clone to a fresh sibling directory. Keep the original worktrees, ignored models and `.local/` data. Back up the Unity manifest and lock file, replace the old package paths as a group and check the resolved directories after reopening. For later updates, close Unity, check `git status`, save edits, then use `git pull --ff-only` on the tracking branch or switch to a reviewed revision. Rebuild generated plugins and repeat verification.

Preserve the [root licence](../LICENSE), [component provenance including GPL-3.0-only reaction control](provenance.md), package notices and Inbetween's [Apache-2.0 licence](../inbetween/LICENSE) and [NOTICE](../inbetween/NOTICE).
