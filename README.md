# SA

SA provides engine-independent .NET libraries for character animation, motion, physical reactions and motion generation. Unity adapters handle authoring, conversion, scheduling and rendering. One [IAFahim/sa](https://github.com/IAFahim/sa) checkout contains both hosts, the tools and their tests. Studio uses `libs/sa`.

## Install

Start with an empty **Unity 7000.0.0b2 Universal 3D (URP)** project and Git on your PATH. For the first animation, bring a skinned character with a valid Avatar and two compatible animations such as idle and walk. You can use your own animated FBX.

Close Unity. Paste these entries **inside the existing `dependencies` object** in the project's `Packages/manifest.json`. Keep the URP entries and put a comma between groups. Unity needs a direct URL for each Git package. Reopen the project and let Unity finish importing and compiling the Timeline menus.

```json
  "com.tl.unity": "https://github.com/IAFahim/tl.git?path=/unity/com.tl.unity#4a941af2f6945199c00b9a1d1cd52fcecee83600",
  "com.sa.motion.unity": "https://github.com/IAFahim/sa.git?path=/packages/com.sa.motion.unity#9bc978d2c8b86c4531537668d64dfa02b47972c4",
  "com.sa.unity": "https://github.com/IAFahim/sa.git?path=/packages/com.sa.unity#9bc978d2c8b86c4531537668d64dfa02b47972c4",
  "com.sa.unity.tl": "https://github.com/IAFahim/sa.git?path=/packages/com.sa.unity.tl#9bc978d2c8b86c4531537668d64dfa02b47972c4"
```

For **animation without Tl**, keep just `com.sa.motion.unity` and `com.sa.unity`. These install the motion libraries and ECS character tools. Set **Start animation** on **Rig Authoring** and play the character in a SubScene.

To use **Window > Package Manager > + > Install package from git URL** instead, paste one URL above at a time, without quotes. Wait for each install to finish. For Timeline, add **com.tl.unity**, **com.sa.motion.unity**, **com.sa.unity**, then **com.sa.unity.tl**. For basic playback, add **com.sa.motion.unity** then **com.sa.unity**. The example pins SA `9bc978d2` and Tl `4a941af2`. Keep all SA URLs on one revision when updating.

### Play your first animation

1. Save the main scene. In the Hierarchy, right-click and choose **New Sub Scene > Empty Scene**. Keep the camera and light in the main scene. Drag your character into the open SubScene. Position the camera so you can see the character in the Game view.
2. Select the character root in the Hierarchy and choose **Tools > SA > Set Up Character**. In **Rig Authoring**, check **Resolved animations**. If the walk is missing, drag its model or folder into **Animation packs**. Choose idle for **Start animation**.
3. Add **Playable Director** to the same GameObject as **Rig Authoring**. Choose **Assets > Create > Tl > Timeline**, save the asset under Assets and drag it into **Playable**. Enable **Play On Awake**.
4. Select the character and open **Window > Sequencing > Timeline**. Choose **+ > SA > Play Clip**. Right-click the new track at one second and choose **Add Tl Clip**. Select the block, drag the walk animation from the expanded model in the Project window onto **Clip**, and set **End** to **Loop**.
5. Save the SubScene and main scene. Close the SubScene for baking, leave the main scene open and press **Play**. Once the character loads, it should idle for a second and then walk in place. If it stays idle, check the clip's Inspector for a missing animation and confirm both components share the same GameObject.

See [SA Timeline Clips](packages/com.sa.unity.tl/README.md) for blending and the optional Clip Switcher sample.

## Projects

Start with the [workspace guide](docs/sa-workspace.md) for cloning, local Unity installation and verification.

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
