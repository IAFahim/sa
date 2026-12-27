# SA

SA provides engine-independent .NET libraries for character animation, motion, physical reactions and motion generation. Unity adapters handle authoring, conversion, scheduling and rendering. One [IAFahim/sa](https://github.com/IAFahim/sa) checkout contains both hosts, the tools and their tests. Studio uses `libs/sa`.

To use SA in a Unity project, follow the steps below. To work on SA itself, start with the [workspace guide](docs/sa-workspace.md) for cloning, local Unity installation and verification.

## Install in Unity

You need Unity 7 (7000.0) and a project that uses the Universal Render Pipeline.

1. Close Unity and add these lines to `dependencies` in your project's `Packages/manifest.json`:

   ```json
   "com.sa.motion.unity": "https://github.com/IAFahim/sa.git?path=/packages/com.sa.motion.unity#main",
   "com.sa.unity": "https://github.com/IAFahim/sa.git?path=/packages/com.sa.unity#main",
   "com.tl.unity": "https://github.com/IAFahim/tl.git?path=/unity/com.tl.unity#main",
   "com.sa.unity.tl": "https://github.com/IAFahim/sa.git?path=/packages/com.sa.unity.tl#main",
   ```

   The first two play animations. The last two add clips for Unity's Timeline window; leave both out if you don't need that. List every line yourself, because Unity doesn't fetch a Git package that another Git package needs. To stay on one version, replace `main` with a commit SHA and use the same one in all SA lines.

   With Unity open you can add them through **Package Manager > + > Install package from git URL** instead, one at a time, in this order.
2. Open the project. Drag a rigged character that comes with an animation into the scene, select it and choose **Tools > SA > Set Up Character**. The Console says what it found. If it says that it found no clips, drop a model that has them into **Rig Authoring > Animation packs** and pick one under **Start animation**.
3. Right-click the character and choose **New Sub Scene > From Selection**. SA characters play as entities, so they have to be in a SubScene.
4. Press Play. The character plays its start animation. Unity 7.0 versions before 7000.0.0b3 can hide everything in a SubScene when you press Play ([Unity bug UUM-164447](https://issuetracker.unity.com/issues/28468)). If that happens, select the SubScene during Play and click **Close** in the Inspector, or **Unload** and then **Load** if it is already closed.

To play animations from a timeline, choose **Assets > Create > Tl > Timeline**. Add a **Playable Director** to the object with **Rig Authoring** and assign the timeline to it. In the Timeline window choose **+ > SA > Play Clip**, add a clip to the new track, pick its animation, and press Play.

See [SA Timeline Clips](packages/com.sa.unity.tl/README.md) for blending, layers, the optional Clip Switcher sample, and optional host combinations (baked ECS rigs, scene Animators with [SA Tl Animator](packages/com.sa.unity.tl.animator/README.md) without Entities, or both together).

No character at hand? Add `"com.humanoid.clips": "https://github.com/IAFahim/humanoid-clips.git?path=/com.humanoid.clips#main"` and use `Mannequin_F` from its `Models` folder, with `UAL1_Standard` as the animation pack.

## What is in here

| Task | Portable projects | Unity integration |
| --- | --- | --- |
| Smooth transitions, sample and blend poses, encode clips, adjust proportions | `src/SA.Motion`, `SA.Animation`, `SA.Animation.Content`, `SA.Shape` | Motion bridge and ECS playback |
| Map humanoid roles, drive balance and add arm assistance | `src/SA.Humanoid`, `SA.Balance`, `SA.Balance.Abstractions`, `SA.Balance.Arms` | Reactions |
| Generate motion between poses | `inbetween/src/` and `inbetween/apps/SA.Inbetween.Cli` | Inbetween authoring |
| Retarget SOMA poses and bake a generated clip | `src/SA.Soma` and `tools/SA.Soma.Bake` | Motion bridge, generated clip playback and optional Timeline tools |

Inbetween can produce a `.saib` file independently. The [SOMA baker](docs/soma.md) converts it to a `.saclip` for an SA character. See the [architecture](docs/architecture.md), [Inbetween guide](inbetween/README.md) and [documentation index](docs/index.md).

For a scene character with an Animator, install [SA Animator Timeline](packages/com.sa.unity.animator/README.md) and choose **Tools > SA > Set Up Animator Timeline**. Drag an AnimationClip onto the bound Animation Track.

## Sharing source with Unity

Edit portable code in `src/` or `inbetween/src/`. Run `tools/sync-unity.sh` and commit the regenerated mirrors with the source. Run `tools/sync-unity.sh --check` to detect drift. Unity compiles the checked-in sources directly. Add the assembly names you use to your asmdef's `references`.

The seven packages in `packages/` include the motion bridge and ECS host. Four more in `inbetween/unity/` cover generation, playback, Timeline and installation. The [package table](docs/sa-workspace.md#unity-packages) lists their dependencies and roles.

### Upgrading local Unity packages

Before switching a local `file:` installation to source packages, save your work, close Unity and back up the project manifest, lock file and local changes. Update all SA packages together from the same revision. For Git installs, pin the package URLs to the same published SHA.

Run `tools/sync-unity.sh --check` before opening Unity. Older checkouts can retain ignored `inbetween/unity/com.sa.inbetween/Plugins/SA.Inbetween.*.dll` files after a pull. After backing up, move confirmed obsolete portable DLLs and their matching metadata outside the project and package directories. Check the project's `Assets` folder for separate copies too. For orphan metadata, restore the missing asset if needed or move the obsolete metadata with its backup. Leave Unity's package cache alone.

In your own asmdefs, replace old DLL entries under `precompiledReferences` with the corresponding assembly names under `references`. Repeat the check, reopen Unity, confirm the resolved package paths and let scripts recompile. Each portable assembly should resolve once.

## Checks

Run `scripts/verify-sa.sh --no-unity` for both portable modules. For a configured Unity test project use `SA_PROJECT=/absolute/path/to/project scripts/verify-sa.sh`. See the [workspace guide](docs/sa-workspace.md#verify-and-update) for individual checks and [verification records](docs/verification.md) for historical measurements.

## Licence map

The nine portable assemblies mirrored from `src/` and the seven Unity packages under `packages/` use the [MIT licence](LICENSE). The Delirium-derived controller in `src/SA.ReactionControl` and its tests are GPL-3.0-only and stay separate from the Unity mirrors. Builds containing the controller stay private under the [provenance decision](docs/provenance.md).

Inbetween carries its own [Apache-2.0 licence](inbetween/LICENSE) and [notices](inbetween/NOTICE). See the [model guide](models/README.md) for the separate model download and terms.
