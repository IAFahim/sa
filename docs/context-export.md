# Export code with gc

In this workspace, run:

```sh
gc
```

The saved `.gc` preferences select C# files from portable `src/`, Unity `Runtime/` and `Editor/` in the [SA workspace](sa-workspace.md). Tests, samples, caches and local worktrees are excluded. The result is Markdown parts of at most **50,000 UTF-8 bytes each**, saved in a temporary folder whose path is printed.

To collect a specific folder, pass its path:

```sh
gc inbetween/src
```

From the workspace root, `gc src` selects its source folder. A full folder path works from any directory. A file path selects just that file. You can paste or drag a folder path after `gc`.

The files are named `context-001.md`, `context-002.md`, etc. Attach or paste them in numbered order. The accompanying manifest records byte ranges and hashes for lossless reconstruction of the collected export. Large files and long Unicode lines are split safely; the byte limit includes Markdown framing.

The native `gc` build with context parts is installed on the original Linux PC. This workspace's preferences require that new build; published v1.8.0 binaries do not yet contain the feature. The implementation is in the [GC repository](https://github.com/IAFahim/GC), tracked by [issue 11](https://github.com/IAFahim/GC/issues/11).

On another project, use `gc -k` for 50 KB parts or `gc -u -k` for Unity source selection. Save preferences once with `gc init -u -k --temp -e cs` if desired, then use `gc` there too. `--output-dir` can select a new or empty parts folder. No Python helper or clipboard session is required.
