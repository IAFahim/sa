# Former SA workspace

Use the [SA workspace guide](sa-workspace.md) for installation, verification and migration. Keep older clones and their local data intact while switching projects.

The last three gitlinks in `a4de830` and their imported histories map as follows. Each import retained the original commits as ancestors.

| Former path | Former pin | Imported tip | Current location |
| --- | --- | --- | --- |
| `sa-motion` | `735e64d` | `73c49af` | Repository root |
| `com.sa.unity` | `3bff4ba` | `cfa8df4` | `packages/com.sa.unity/` |
| `sa-inbetween` | `7493ddf` | `d8544f0` | `inbetween/` |

The workspace merge `e7eb4a0` replaced the gitlinks. Historical instructions for updating submodules or publishing pointers apply only to the previous layout. The old `scripts/publish.sh` created a remote and pushed main. It has been retired.
