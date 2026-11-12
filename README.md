# SA

One workspace for the SA animation repositories. Each repository remains independent and is pinned here as a Git submodule.

| Repository | Purpose |
| --- | --- |
| [com.sa.unity](https://github.com/IAFahim/com.sa.unity) | Unity ECS animation playback, blending, CPU/GPU skinning, and animation authoring. |
| [sa-motion](https://github.com/IAFahim/sa-motion) | Portable .NET motion, humanoid, animation, and shape libraries, plus Unity motion, IK, and reaction adapters. |
| [sa-inbetween](https://github.com/IAFahim/sa-inbetween) | Character motion generation between key poses, with CLI and Unity tools. |

Clone everything:

```sh
git clone --recurse-submodules https://github.com/IAFahim/sa.git
cd sa
```

Initialize an existing clone, or check out the versions pinned by this repository:

```sh
git submodule update --init --recursive
```

Commit code changes inside the relevant submodule first, then commit its updated pointer in this repository. Each submodule retains its own build instructions, agent instructions, dependencies, and licence.

## Local working folders

`worktrees/` contains preserved local working folders when present. `.local/` holds the local migration inventory and backups. Both are ignored and are excluded from commits and GitHub pushes. Uncommitted changes inside any repository or worktree remain local.

Compatibility links at the previous folder paths keep existing Unity project references working. The actual repositories and retained working folders live inside this workspace.

## Export code for AI conversations

Use `scripts/gc-context.py <folder-or-file>` to collect C# code into Markdown parts of at most 50,000 bytes, with temporary output and printed file paths. Add `--unity` for source/Runtime/Editor selection and `--submodules` to collect across this workspace. See [context export](docs/context-export.md).

## Motion generation model

SA Inbetween uses `mmm_v6_soma_fp32.onnx` (757,864,273 bytes). Its filename, SHA-256, and upstream source are recorded in [models/manifest.json](models/manifest.json). See [models/README.md](models/README.md) for the runtime layout. The model binary is supplied separately from this source repository.

## Publish this workspace

```sh
./scripts/publish.sh
```

This uses the GitHub CLI to create `IAFahim/sa` as a private repository if needed and push `main`. It publishes the workspace files and submodule pointers. It does not commit or push changes inside the submodules or local worktrees.
