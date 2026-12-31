## Start here

Pull and read [Unity CLI field notes](https://github.com/IAFahim/unity-cli-skill/blob/main/skills/unity-cli-field-notes/SKILL.md) before Unity work. Follow its owner rules, including one locked Editor, generated serialized assets, per-world Burst jobs, Inspector references, no code comments and zero new warnings.

# Rules for every agent working in this repository

Read this file and your one work packet in `docs/work-packets.md`.

For Unity work, also load the official `unity-cli` skill (`unity skill show` if it is not available in your client) and the maintained SA companion at [`.claude/skills/sa-unity-cli/SKILL.md`](.claude/skills/sa-unity-cli/SKILL.md). Claude loads the project rules through `CLAUDE.md`; Codex discovers the same companion through `.agents/skills/sa-unity-cli`. Do not customize the managed Unity plugin cache: keep project lessons in this companion so plugin updates preserve them.

## What this repository is

An engine-agnostic .NET motion library plus thin Unity adapters. The goal is that the logic can move to any engine and Unity only converts, schedules and calls.

## Where code goes

| If the code... | It lives in |
|---|---|
| compiles without Unity | `src/` (netstandard2.1, C# 9) |
| must touch Entities, Physics, Burst attributes or rendering | `packages/` |
| exchanges data with a physics engine | `src/` as plain structs: snapshot in, intent out. Never an interface, never a callback |

Default to `src/`. Move code to `packages/` only when it cannot compile without Unity, and say why in your handoff note.

## Shared portable source

The active repository is [IAFahim/sa](https://github.com/IAFahim/sa), checked out at `libs/sa` in Studio. Keep engine-free code in `src/` and Inbetween's portable code in `inbetween/src/`. After editing a mirrored assembly run `tools/sync-unity.sh`, then `tools/sync-unity.sh --check`. Commit both sides. The generator owns `<assembly>/` for SA.Motion, SA.Animation, SA.Animation.Content, SA.Shape and SA.Soma in com.sa.motion.unity and SA.Humanoid, SA.Balance, SA.Balance.Abstractions and SA.Balance.Arms in com.sa.unity.reactions. It regenerates those source files from `src/` while preserving Unity-generated `.meta` files. Put host adapters outside them. Use explicit asmdef references to portable assemblies. Keep NuGet binaries under build output. Run `python3 tests/test_unity_sync.py` when changing the mirror contract.

## Build it for a person

The owner works in the Unity Editor with a mouse. A change that passes every test and still costs them time has failed. Each rule below is a real incident from this repository.

### Before you say "done", do the person's walk

1. Open the scene the owner opens and press Play on its defaults. Everything starts where it should, and nothing moves that was not told to.
2. Do the task as they would: click the button, tick the box, read the Console and the inspector. Every time you had to open a file, guess, or run a script to learn what happened, the person would be stuck at the same place. Fix that place, not the symptom.
3. For every control you touched, name what changes on screen. If nothing visible changes, add feedback, or say on screen why not.
4. Reload the scene from disk and Play again. Anything that only works in your session is broken.

### Rules

| Rule | Incident |
|---|---|
| **Leave no test harness where the owner works.** Probes, telemetry drivers and fake input run from an Editor menu item, a scratch scene in `Assets/_Scratch/`, or a test. Delete them when the job ends. Never in a demo scene, a prefab, or a sample the demo builder uses. `eng/check_source_rules.py` fails on a probe in a demo scene. | A `LegIKProbe` left in `ReactionsDemo.unity` moved Kyle 29 m back on Play and drove him forward like root motion. The owner thought the animation was broken |
| **No hidden switches.** Behaviour never depends on a file in `Temp/`, an environment variable, or a setting with no visible control. A control is an inspector field or a menu item with a checkmark. `eng/check_source_rules.py` fails on runtime or sample code that reads `Temp/` or the environment | `Temp/sa/leg_probe_mode.txt` silently turned the solver off. `Temp/sa/demo_stop_after.txt` silently ended Play mode |
| **A feature that cannot work says so.** A checkbox either changes something visible or shows why it cannot: inspector help box, bake warning, or a Console line naming the object and the fix. Silence is a bug | Plant feet on ground did nothing on Kyle, and said nothing. A saved Hip override made the bake see the skeleton 1.06 m low, so every foot looked a metre off the ground |
| **Make bakes robust and loud.** A baker validates what it reads from the scene (poses, scales, missing bones), repairs what it can, and warns with the object and the fix when it cannot. Run a real bake of a real scene before you call a baker done: synthetic tests do not bake | The leg solver passed 22 portable and 4 Unity tests while the demo's baked foot shape was 0.95 m long |
| **A feature that works says so.** After the person acts, something confirms it: a Console line naming the object, a marker in the Scene view | Idle foot IK moves feet by millimetres. The owner saw nothing and concluded it was off |
| **Buttons report.** A button that changes things logs what it found and changed, in plain words, with the object as the Console context. Nothing selected or nothing found is a warning, not silence | Set Up Character ran silently |
| **Put the next step where the eye is.** If the person must add a component to continue, the inspector has a button for it | Motions had to be found by name in Add Component |
| **Remove your own mess without asking.** Delete the leftover, then tell the owner what went and what they must click (for example Reload on the "scene changed on disk" dialog) | The probe's removal was offered as a question, which cost the owner an interruption |
| **Look before you touch what the owner has open.** Before you edit a scene, prefab or script: `eng/unity.sh eval` a state check (`isPlaying`, open scenes, `isDirty`). Never start a second Editor, never stop theirs, and list the files you changed under them | The owner's Editor had been open for 11 hours when a scene and a script changed on disk under it |

Also: press Play on defaults must give a sensible result, so nothing teleports, spawns far away or starts moving unasked. Labels, tooltips and messages say what happens on screen and which control to use, and numbers carry units. Editor actions go through `Undo`.

## Code rules (checked by `python3 eng/check_source_rules.py`)

- No comments. Names carry the meaning. Explanations go in `docs/`.
- Pure functions over `readonly` data. Same input, same output. No hidden state, no statics that change.
- Total functions: every input has a defined output. Return a default or a diagnostic. Do not throw on bad data.
- Plain structs with `StructLayout.Sequential`. No managed allocation per call. No reflection. No LINQ.
- Same bits on every host. In `src/`, transcendentals run in double precision and round once: `(float)Math.Asin(x)`, never `MathF.Asin(x)`. On Linux x64, `MathF.Asin` and `MathF.Atan2` differ from the double result in 7% and 16% of random inputs in [-1, 1], and the single-precision C runtime functions behind `MathF` are not required to agree between Linux, macOS and Windows. `MathF.Sqrt`, `Abs`, `Floor`, `Min` and `Max` are exact and stay. `HostExactTests` pins the leg solver's bits on all three CI hosts.
- Small orthogonal pieces that compose. If you delete a piece, only its own tests fail.
- Do not rename or reformat code you did not need to change.

## Commands

| Command | Time | Use |
|---|---|---|
| `eng/dotnet_test.sh` | seconds | every change in `src/` and `tests/` |
| `python3 eng/check_source_rules.py` | instant | before every commit |
| `eng/unity.sh compile` | about 5 minutes | only for packages/ work |
| `eng/unity.sh test <assembly>` | minutes | only for packages/ work |

`eng/unity.sh` holds a lock, because one Editor serves everyone. Never start a second Editor. Never run Unity commands for a pure `src/` packet.

## Controlling Unity from a shell

You cannot click in Unity, and you do not need to. One Unity Editor per project runs a Pipeline server on `127.0.0.1:7801`. The `unity command` CLI sends it commands and returns JSON. Everything below was run on this machine (Unity 7000.0.0a12, project `/home/i/ruk2`).

### Select the right code and project first

- Run `git status --short --branch` and `git fetch origin` in every involved repository. Read the requested issue and its latest comments, then identify the published handoff branch. A fetch updates remote refs, not your checkout; a local package branch can still be old. Preserve local edits when integrating. `ruk2` itself need not be a Git repository, while `Packages/com.sa.unity` is one.
- The scripts below run from a `sa` checkout. Pass `SA_PROJECT=/absolute/path/to/project` on **every** wrapper command when the project is not `/home/i/ruk2`. For direct CLI calls, pass `--project-path /absolute/path/to/project` and the SA labels `--caller plugin --skill unity-cli`. `sa-demo` and `ruk2` are different targets even on the same machine.
- Check `unity status --format json`, process arguments and the Editor log before starting anything. A single failed command during import/reload does not mean the Editor is closed. Source worktrees share the SA Editor and wrapper lock; do not launch an Editor per source packet. Use `eng/unity.sh` for all compile/test/eval operations.
- On a different machine, `SA_UNITY_EDITOR` selects its installed executable for the starter. Check `ProjectSettings/ProjectVersion.txt`; do not upgrade the project or CLI as an incidental fix for a task.

`script recompile_status` can finish with `completed` **or `up_to_date`**. Check its failure/error fields too; do not wait out the polling timeout on `up_to_date`. Zero tests, a compile failure or a timeout is not a passing test run. Keep stderr separate when parsing JSON; CLI hint text can otherwise trail it. The wrapper decodes the first JSON object for compatibility.

### Start and stop

| Goal | Command |
|---|---|
| Is the Editor reachable | `unity command --result-only console get --tail 1` (exit 0 means yes) |
| Start headless (default) | `eng/unity_start.sh` (waits up to 10 minutes) |
| Start with a window, so the owner can watch | `SA_UNITY_WINDOW=1 eng/unity_start.sh` |
| Quit cleanly | `eng/unity.sh eval <file>` where the file is `UnityEditor.EditorApplication.delayCall += () => UnityEditor.EditorApplication.Exit(0); return "quitting";`, then wait until the process is gone and `Temp/UnityLockfile` is gone |
| Never | `kill` or `SIGTERM` a windowed Editor. It dumps core and the owner sees a crash |

If `eng/unity.sh` prints `Unity Editor is not running`, run `eng/unity_start.sh`. Do not start a second Editor on the same project. Unity holds `Temp/UnityLockfile` for the one that is running.

### Command shape

```
unity command --result-only [--timeout <seconds>] <group> <name> [--arg value ...]
```

- Discover commands: `unity command --query <term> --detail compact`. Exact parameters: `unity command --json --limit 400`, then read `data.commands[].parameters`.
- Default timeout is 30 seconds. Pass `--timeout` for anything slow.
- Groups you will use:

| Group and name | Use |
|---|---|
| `script recompile`, `script recompile_status` | compile. `eng/unity.sh compile` wraps both and polls |
| `script eval_file --file x.cs` | run C# in the Editor. The last statement must `return` a string. Use fully qualified names (`UnityEditor.AssetDatabase`, not `using`). `eng/unity.sh eval` wraps it |
| `test run --mode EditMode --filter <assembly> --filter-type assembly [--include_explicit true]` | tests. `eng/unity.sh test <assembly>` wraps it and prints failures |
| `scene open --path Assets/...unity`, `scene get_hierarchy`, `scene save` | scenes |
| `editor.playmode start`, `editor.playmode stop` | Play mode |
| `editor invoke_menu --path "Tools/SA/Build Reactions Demo"` | run a menu item, which is how builders are exposed |
| `capture game_view --save_path Assets/x.png`, `capture scene_view` | screenshots. A `--save_path` is written under `Assets/` and gets imported, so delete it afterwards |
| `console get --tail N`, `console clear`, `console status` | read errors. `console status` shows the compile-failure flag |
| `asset find`, `asset get_import_settings`, `component get_fields`, `prefab instantiate` | inspect assets and objects without eval |
| `package add`, `package resolve` | edit packages. A domain reload follows, so poll `script recompile_status` |

### Recipes that work

1. **Compile and test.** `eng/unity.sh compile` (about 5 minutes, exit 0 on success), then `eng/unity.sh test SA.Reactions.Tests`. Assemblies are listed in `eng/unity-test-assemblies.txt`.
2. **Change any asset or setting in the Editor.** Write a `.cs` file under `$CLAUDE_JOB_DIR/tmp` or `/tmp`, never inside the Unity project, and run `eng/unity.sh eval <file>`. Example: the Humanoid import of the Quaternius libraries set `ModelImporter.animationType = Human`, `avatarSetup = CreateFromThisModel`, `motionNodeName = "root"`, then `SaveAndReimport()` and returned the avatar validity as the string.
3. **Measure a running simulation.** Eval cannot watch Play mode. Have the Play-mode script write a CSV to `Temp/sa/`, then run `scene open`, `editor.playmode start`, wait, `editor.playmode stop`, and read the file. `eng/demo_check.py <game_seconds> [scene] [--stepped]` is the template (`--stepped` steps the world by hand at exactly 1/60 s, because the throttled Editor gives 0.33 s frames and fails the pop check on them): it makes the demo stop itself at a game-time target (the visible `Stop After Seconds` field on the Reactions Demo component, set by the script and cleared by reopening the scene, because wall time lies when the Editor is throttled), then prints eight pass/fail lines from `Temp/sa/demo_telemetry.csv`.
4. **Show the owner.** Start with `SA_UNITY_WINDOW=1`, open the scene in Edit mode, tell them to press Play. Do not stop their Editor.
5. **Reproduce a Play-mode behaviour offline.** A throttled Editor makes real-time Play useless for timing, so step the world yourself. (a) Add a temporary `DynamicBuffer` to the entity and append the solver inputs and outputs per frame from the job (revert the code afterwards). (b) In one eval: pause the Editor, set `World.GetExistingSystemManaged<UpdateWorldTimeSystem>().Enabled = false` (it overwrites `World.SetTime` with Unity's own 0.33 s delta every frame, which made the clip phase jump 0.4 per frame and every foot input repeat every 12 frames), move the root, call `world.SetTime(new TimeData(t, 1f/60f))`, then `Update()` on `InitializationSystemGroup`, `SimulationSystemGroup` and `PresentationSystemGroup`, in a loop. 1,680 frames take about 2 seconds. (c) Dump the buffer to a CSV and replay it through the portable code in a console project, where the cause can be read frame by frame. When the replay matches Unity's recorded state (3358 of 3360 foot frames for LegIK), the replay is a faithful test bed for fixes. Run the whole thing again in Play afterwards to confirm.
6. **Debug output.** `Debug.Log` from eval rarely arrives. Write files under `Temp/sa/` and read them. Use `console get --tail 50` for compile errors.
7. **See the Inspector.** Package `com.sa.unity.inspect` (`/home/i/GitHub/com.sa.unity.inspect`, private repo `IAFahim/com.sa.unity.inspect`, in the project manifest) writes a PNG and a text file for any Inspector or open EditorWindow, from inside Unity. **Never capture the desktop** (no `grim`, no screenshot tool, no OS capture): the owner's screen can show private content. Write an eval file, run it with `eng/unity.sh eval`, then open the PNG with the Read tool and the `.txt` with a file reader. Paths are relative to the project root, so use `Temp/look/` and delete the files when done.
   - Inspector of an asset, full height: `return SA.Inspect.InspectorSnapshot.Report(SA.Inspect.Targets.Find("Assets/ReactionsDemo/Kyle Inertial.prefab"), "Temp/look/kyle.png", 700).ToString();`. The result names the PNG, the `.txt`, the pixel size and `contentHeight`. A scene object works too: `Targets.Find("Main Camera")` or `Targets.Find("Root/Child")`.
   - Inspector of the current selection: `InspectorSnapshot.ReportSelection("Temp/look/sel.png", 700)`. `Capture` and `CaptureSelection` write the PNG only.
   - Any open window by type name or title, as it looks now: `return SA.Inspect.WindowSnapshot.Report("Hierarchy", "Temp/look/h.png").ToString();`. Names come from `return SA.Inspect.Windows.List();`. Text only: `return SA.Inspect.VisualTreeDump.Of(SA.Inspect.Windows.Find("Console"));`.
   - The same through the CLI: `unity command --result-only inspect inspector --output Temp/look/kyle.png --target "Assets/ReactionsDemo/Kyle Inertial.prefab" --width 700`, `inspect window --window Hierarchy --output ...`, `inspect tree --window Console`, `inspect windows`.
   - **Exact:** the PNG pixels (the Inspector is scrolled page by page in a temporary floating Inspector locked to the target, then stitched, so it is not cut off) and the UI Toolkit tree (type, name, USS classes, layout rect, text, value, tooltip, disabled, display:none, hidden). **Best effort:** the `== editors ==` section, which lists the serialized properties each editor's target has, not what its IMGUI code draws. Nearly everything in the Inspector is IMGUI (headers, Transform, Rig Authoring), so the tree shows `IMGUIContainer [imgui: ...]` there, and help box text and IMGUI labels are only in the PNG.
   - A window on an unselected tab has no pixels and returns an error. The temporary Inspector flashes on screen for a moment, and the selection and your open windows are untouched. Eval that creates a GameObject in the open scene marks the scene dirty, and the next test run then opens a modal "Scene(s) Have Been Modified" dialog that blocks every command (`unity command --result-only editor status` shows `blocked_by_dialog`, other commands return 503). Create probe objects with `hideFlags = HideFlags.HideAndDontSave`.

   - If that dialog is already open, `unity command --result-only editor status` shows `blocked_by_dialog` with its buttons. Choose Cancel (it cannot lose anything) by sending Escape to that one window, never to the owner's active window: find its address with `hyprctl clients -j` (class Unity, title `Scene(s) Have Been Modified`), then `hyprctl dispatch "hl.dsp.send_shortcut({ mods = '', key = 'Escape', window = 'address:0x...' })"`. Afterwards reopen the scene from disk (`EditorSceneManager.OpenScene` through eval discards the dirty flag) and tell the owner.

### Traps

- One failed `unity command` does not mean the Editor is closed. It fails (exit 6) while the Editor is busy importing or reloading. Check `ps -eo pid,etime,cmd | grep '[p]rojectpath /home/i/ruk2'` and retry before you decide, and never start a second Editor on a guess.
- A saved override on a bone in a scene instance (for example the Hip moved to 0) changes the skeleton the bakers see, because bakers read the authoring transforms. `FootShapes.Posed` warns about it. Never save a scene while a character is posed by an Animator preview or a clip sample.
- The `unity` CLI can print a hint line after its JSON. Parse only the first JSON object, as `eng/unity.sh` does.
- `UnityEngine.Time.captureDeltaTime = 1f / 60f` through eval gives a fixed frame time on a throttled Editor, which makes foot and physics timing trustworthy. It persists, so reset it to 0 and stop Play when you finish.
- Closed SubScenes bake in an import worker. Its warnings and errors reach the Console as `[Worker2]` lines, but a plain `Debug.Log` from a baker only reaches `Logs/AssetImportWorker*.log`. Warn with `LogWarning` when a person must see it.
- Editing or deleting a scene or script on disk while the Editor has it open leaves the Editor holding the old one in memory. After the compile, reopen the scene (`UnityEditor.SceneManagement.EditorSceneManager.OpenScene` through `eng/unity.sh eval`) and tell the owner. If they save the stale scene first, the deleted component comes back as a missing script.
- `Time.captureDeltaTime` set from the Editor is reset to 0 when Play starts, so set it after Play has begun (wait for `Time.frameCount` above about 12). It fixes the frame time but not the frame rate: with the Editor window on a hidden workspace it still runs about 1.5 frames per second, so 30 game seconds take about 20 minutes and `eng/demo_check.py` gave up and stopped Play after 4 and 7.7 seconds. Use `eng/demo_check.py --stepped` or the hand-stepped loop in recipe 5 for anything that needs real frame times. A hand-stepped loop must keep world time moving forward: start at `world.Time.ElapsedTime` and add 1/60 s per frame. If it starts at a smaller time (for example the demo clock), the fixed-step group never runs, the physics world is never rebuilt, and anything you add (a step, a wall) is invisible to ray casts; this made a 12 cm step look ignored until it was found. The hand-stepped loop only works for the physical demo if you pause at the start of Play (frame 4); paused later, the ragdoll has already collapsed under 0.33 s frames.
- `unity command console get` does not show `[Worker]` lines. A baker warning from a closed SubScene is in `Logs/Editor.log` (`grep '\[Worker' Logs/Editor.log`) and in the Console window.
- A hand-stepped test only sees the ground that exists. Since the demo builds its physics ground from the visible Floor (20 m in the UAL scene), a run longer than that leaves the ground and every ray misses (the UAL sprint looked like it never planted for that reason). Replace the ground collider with a big box in memory for long runs (`PhysicsCollider` on the box entity with no `PhysicsVelocity`), and keep world time moving forward when you do, or the physics world is not rebuilt. Check the ground-hit column of any recording before drawing a conclusion.
- An eval that instantiates a prefab into the open scene (even with `InstantiatePrefab` and then `DestroyImmediate`) leaves the scene dirty, and the next test run or scene change opens the modal "Scene(s) Have Been Modified" dialog. Instantiate probes with `HideFlags.HideAndDontSave` on a fresh `new GameObject`, or work in `EditorSceneManager.NewPreviewScene`, and check `scene.isDirty` afterwards.
- Never copy a struct out of a blob (`(SA.Clip)blobReference.Value` through reflection, `var c = reference.Value`): the `BlobArray` fields inside hold offsets relative to their own address, so the copy reads garbage and the Editor segfaults (this crashed the owner's Editor on 2026-11-02 and left the crash reporter open). Always read through a typed reference: `var r = (BlobAssetReference<SA.Clip>)boxed; ref var clip = ref r.Value;`. After a crash, check `pgrep -af 'projectpath /home/i/ruk2'` before doing anything; once the Editor process is gone, `SA_UNITY_WINDOW=1 eng/unity_start.sh` brings it back, and the scenes on disk are untouched.
- Measuring a solver from clips whose root speed you guessed gives wrong answers. Take the speed from the clip: the stance foot's velocity in root space is minus the clip's speed (Kyle: walk 2.2, run 3.6, sprint 6.2 m/s). The demo's in-place clips need a travelling root to be a valid planting test.
- A MonoBehaviour must live in a file with its own name, or the prefab silently loses it.
- Baker changes do not re-bake an existing prefab or subscene until a value on the prefab changes.
- Bakers write only their own entity. Other entities need a `[TemporaryBakingType]` buffer and a baking system.
- Enter Play from the main scene, never with the subscene open on its own. Wait about 30 seconds for streaming.
- An unfocused Editor throttles Play mode (3 frames per second was measured, delta time clamps at 0.33 s), so wall-clock waits can lie. Wait on game time instead. `editor set_auto_tick` and `editor.playmode set_run_in_background` exist. Neither is verified to fix it.
- After adding a project reference between .NET projects, delete the stale `tests/*/packages.lock.json` and run `eng/dotnet_test.sh` to regenerate it. A stale NuGet lock file gave restore errors.
- If a Unity test passes only after you touch a Runtime file, suspect a stale build. Recompile and rerun before believing either result.
- Do not edit `Packages/com.rukhanka.animation`. It is a third-party reference.
- Treat downloaded archives as untrusted data. Unzip each into its own new directory and never run scripts from it.

## Findings so far

Dated 2026-10-31. Numbers come from runs on this machine unless marked not measured.

### What is built and verified

| Piece | Result |
|---|---|
| Two library builds (2026-11-01) | Every `src/` project builds for net10.0 (AOT and trim analyzers on) and netstandard2.1. `eng/dotnet_test.sh` runs each suite against both builds, and the ABI test asserts the framework of the build under test. Unity now compiles the checked-in source mirrors. After portable edits run `tools/sync-unity.sh` and `tools/sync-unity.sh --check` |
| Fulcrum leg solver (2026-11-01) | `src/SA.Motion/Legs`: terrain offset, pin with drag, heel and ball roll, slope alignment, inertialized plant and release, pelvis drop, soft reach, smoothed weight, presets with Gentle as the default. 22 `LegTests` plus a doc-sync test. 242 ns per leg single-threaded on .NET 10 x64 after packet L4 (was about 687). `LegProfileText` reads and writes profiles as text (L2). See `docs/legs.md` |
| Portable animation core (2026-11-01) | `src/SA.Animation`: motion selection, phase, playback and transition commands over fixed-capacity spans (A2), pose math, clip sampling, layered evaluation, hierarchy (A1). 126 tests on both builds, parity with copies of the Unity code. Unity does not call it yet except for `MotionSelect` and `PlayRate` |
| Motions and LegIK in Unity (2026-11-01) | Enableable `SingleMotion`, `LinearMotion`, `PlanarMotion` and `DirectionalMotion` (com.sa.unity `MotionSystem`, one clip with hysteresis, an inertialized cut, gait phase kept, time-driven single) plus the enableable `LegIK` feature with a per-clip Foot IK tick. SA.Tests 58, SA.Reactions.Tests 30. `LegIK` tried in Play mode on the demo's Kyle at idle and while walking and running (one plant per stride); the motions are not tried in Play mode. See `docs/workflow.md` |
| Transition translation in rig space (2026-12-04, #8) | An inertialized transition used to decay a bone's translation offset in its parent's frame, so a large offset (a sword thrown 3.5 m) swung with the destination clip's arm, about 2 m a frame. com.sa.unity 2dedb04 holds it in rig space, frozen to the parent's drawn transform at the switch. The GPU kernel adds it after the parent multiply; the CPU path converts it back to local each frame. Vex dual sword: 225 to 102.5 cm a frame at 0.3 s. A longer SA blend alone did not help (0.75 s: 211), because the swing came from the arm's motion, not from the decay. Halfway through, an inertialized switch moves about 1.9 times as fast as a cross-fade of the same length; SA 0.5625 s against Unity 0.3 s passes 11 of 14. The harness's "own motion" baseline leaves out every frame inside a blend window, so a clip that starts fast (a roll) reads as a failure even when SA follows it exactly |
| Blend motions (2026-12-03) | `LinearMotion`, `PlanarMotion` and `DirectionalMotion` have an opt-in `Blend`: weights from `SA.Animation.MotionBlend`, matching weights read from Unity blend trees within 2e-4 (1D, Freeform Cartesian, Simple Directional with 8, 4 and 2 headings). On Dual Sword's walk loops against Unity trees set to SA's phase (sa-animation-showcase `--blend-trees`): Generic 0.001 cm between two headings, 0.69 cm with the idle (cause not known); Humanoid up to 14 cm at the toes (Unity blends muscles, SA baked bones). A synced blend's cycle is the weighted average of clip lengths, as Unity's. Not tried in Play mode on a demo scene |
| Kyle's feet never planting (2026-11-01) | Cause: a saved Hip override in `ReactionsDemoSub.unity` put the skeleton 1.06 m low at bake time, so the baked heel and ball were 0.95 m from the ankle. Fixed by removing the override and by `FootHeight` in the baker, which now estimates a sane shape and warns. `LegIKWatchSystem` explains a missing plant in the Console after 3 s. See `docs/legs.md` |
| Portable libraries (`src/`) | Motion 159, Humanoid 73, ReactionControl 110, Harness 14 tests, all passing at `cbc0bb0`. Balance and Evaluation tests were added after |
| Unity packages | `SA.Tests` 58, `SA.Motion.Unity.Tests` 3, `SA.Reactions.Tests` 30, `SA.IK.Tests` 3 passing |
| Inertialized transitions (CPU) | Verified live on Kyle, with a test that the switch frame does not pop (`TransitionTests`) |
| U5 character setup and IK | `Tools/SA/Set Up Character` discovers bones, Avatar and model/controller clips, converts all skin materials, and exposes animation packs plus per-clip in-place. The UAL mannequin now animates both material render entities, with 86 discovered clips and zero manual clips/bones. A baked UAL2 walk plays on the UAL1 target. Optional `com.sa.unity.ik` provides head look and two-bone reach; ground foot locking and hit flinches live in Reactions. See `docs/handoff/U5.md` for exact validation and limits |
| Kyle Run/Sprint U5 | The demo preserves gait phase with `TransitionPlayback.PlaySynced`. Abrupt foot-lock release was also producing thigh spikes; foot corrections now blend in/out over 0.1 seconds. Live capture at roughly 60 Hz showed the largest leg step in the checked sprint window drop from about 50 degrees to 25.5; the latter is dominated by the source clip's roughly 24.8-degree ankle step. This is a visual-correctness measurement, not a performance benchmark |
| Physical-animation ragdoll demo | `eng/verify.sh --demo` passed all 21 steps and `eng/demo_check.py` 8 of 8: stands, light shove deflects the head, strength dips, no explosion, knockdown goes limp and reaches the floor, recovers, and recovery is inertialized |
| Ragdoll recovery by inertialization (Gears of War style) | The write-back system feeds the displayed ragdoll pose into each bone's inertial history. On recovery the control system starts a `TransitionIntent` of `RagdollAuthoring.BlendSeconds` (0.7) and write-back pauses until it ends. Largest one-frame bone rotation jump at the recovery frame: 87.3 degrees with `BlendSeconds = 0` (the old reset), 1.7 degrees with 0.7. Slow-motion captures show the fallen character rising smoothly. Requires `RigAuthoring.Inertialize = true` on the ragdoll prefab |
| Balance controller race | Scored on one evaluator in the pure .NET harness. Best honest score 93 (tuned capture point). One entry scored 100 by holding still, which violates the 450 N-s rule |

### Shape renderer and portable demo (2026-11-04)

- SH5 is integrated into `main` in sa-motion, com.sa.unity and sa-demo. Final pinned Git packages passed **95/95 SA.Tests** and **3/3 SA.Motion.Unity.Tests**, Unity 7000.0.0a12, Linux, Intel RPL-S, **Vulkan**. The earlier OpenGL run passed 94/94 before the extra startup test. See `docs/handoff/SH5.md` and sa-demo's `docs/evidence/` for the actual receipts.
- CPU/blob affines stay 3 x 4 (48 bytes); GPU palette buffers, uploads and readbacks use `float4x4` (64 bytes), including an affine `(0,0,0,1)` row. Normals use the inverse transpose of the **blended** position matrix; tangents use its forward transform and orthogonalization. Do not weaken parity tests to hide a layout mismatch.
- Shared/shape palette upload follows `SkinningSystem` and precedes `EntitiesGraphicsSystem`. Keep `NoSkin` on shaped rigs so compute does not overwrite their palette. Vulkan requires valid structured-buffer bindings even on the unskinned branch: retain the startup identity/influence sentinels and the Edit-mode preview bindings with reload/quit cleanup.
- A shape profile pairs parent skin stretch with matching child offsets and derives its stretch basis from the real child direction. Keep the original inverse binds. Reference support grounding is not terrain planting or live physics resizing.
- Git UPM packages resolve under `Library/PackageCache`; use `PackageInfo.FindForAssetPath(...).resolvedPath` for filesystem access and declare test packages in manifest `testables`. Publish immutable Git dependencies, not absolute home-directory symlinks. Verify the resolved package source/commit, not only the manifest text.
- sa-demo's saved host is `Assets/Scenes/ShapeWalk.unity`; its character SubScene is `Assets/ShapeWalk/Character.unity`. Play from the host. `Tools/SA/Shape Workshop/Frame Game View` sets the actual 1280 x 720 render resolution. A CLI capture size alone can stretch the old texture. Reopen the saved scene and verify materials, textures and profiles survive scratch cleanup.
- The measured Synty scene has 52 rigid bones and 50 palette entries. At fixed Idle time zero, shape changed 50,345 viewport pixels above 3/255; Restore neutral reproduced the poses/palettes exactly with zero changed viewport pixels. This verifies that rig and renderer, not every Humanoid/Generic rig or a player build.
- Compactness removes runtime Animator state machines/parameters, not ordinary Humanoid/Generic coverage. SA already has authoring Avatar conversion, Generic sampling, hierarchy and multi-material handling. Consult the companion's `references/rig-coverage.md` and Rukhanka's read-only rig/clip/skin paths before replacing them. Keep ordinary playback, shared-family retargeting and runtime proportions as separately measured claims.

### What is NOT working or NOT verified

- **Balance and stepping do not hold in Unity Physics.** The capture-point controller (`SA.Balance`) scores 93 in the harness, but when wired into `BalanceControlSystem` the character still collapses. It is off by default (`RagdollAuthoring.BalanceController = false`). Suspects, in order: its assumed canonical frames (segment along local +Y, identity bind except feet), its hardcoded hip offset and leg lengths tuned on a 70 kg body, and torque drives applied at one rate where the harness used 480 Hz.
- **The demo is physical animation, not balance.** Velocity tracking plus angular drives keep the pose. Recovery blends back through inertialization after `LimpSeconds`; it has no get-up animation.
- **Universal retargeting and mannequin physical thresholds are not verified.** U5 fixes the UAL multi-material T-pose and verifies Humanoid clips from UAL2 on UAL1. Generic clips still require compatible skeleton bindings. The old UAL physical run passed 6 of 7 checks; its head deflection was 0.03 m against Kyle's 0.05 m threshold. That assertion was not weakened. This does not establish support for every body type.
- Not measured: crowd or frame-time cost of the ragdoll, GPU inertialization, wall and ground contact reactions in the demo, a Windows or Mac run.
- R2 (the Delirium-port balance tick) never stood. It stays on `origin/integrate/r2`, red on purpose.

### Demo traps that made it look broken

- The physics ground in `ReactionsDemo` used to be a flat 60 m box that ignored the visible Floor plane, so a tilted or moved Floor left characters standing on an invisible floor. It now follows the Floor object (position, tilt, size), and rigs are lowered or raised to the plane at their position when they first appear. A Floor needs no collider of its own for this.

- The Showcase sample's `ShowcaseSystem` and `HeadLookSystem` (in `Assets/SA Demo/Scripts`) run on every rig in the world. They blend Kyle's clip names and fade out anything else, which erased every clip state on a different character. `ReactionsDemo` now disables both at start (`DisabledSystems`).
- The default directional light faced the camera side of the characters, so they rendered as black silhouettes. The builder now sets the light rotation to (48, 155, 0). If a character looks black, check the light before the shader.
- The on-screen labels said which side is the ragdoll. The ragdoll is at x = -1, which the camera shows on the right.

### Unity Physics facts that cost hours

- `MotionVelocity.AngularVelocity` and `PhysicsVelocity.Angular` are in inertia space. Convert before you use them as world angular velocity. A damping term that used them as world values made ragdolls explode.
- `PhysicsWorld.CalculateVelocityToTarget` takes the step frequency and returns an inertia-space angular result. Compute the velocities yourself in world space.
- A ragdoll joint with a perpendicular cone of full range is degenerate. Use `PhysicsJoint.CreateRagdoll` primary only, cone at most about 63 degrees, twist about plus or minus 0.1 to 1.2 rad, and add `Constraint.BallAndSocket()` to it (`RagdollRefit.AttachedRagdollJoint`): the ball and socket lives in the perpendicular joint, and without it limbs come off their parents under load.
- Apply the pose drive with `PhysicsWorld.ApplyAngularImpulse` between `PhysicsInitializeGroup` and `PhysicsSimulationGroup`. Gains must be rate-independent or a 480 Hz step blows up.
- Do not copy body positions back to the render skeleton. Write rotations only, plus the pelvis offset at the skeleton root. Copying positions stretched Kyle's mesh.
- The first controller tick sees no foot contacts because the bodies are not in the physics world yet. Gate on contacts (`BalanceControlSystem.ReadyTicks`).
- `JointDrive.Target` is a world rotation in the harness and parent-relative in Unity `PoseDrive`. No document records the mapping yet. Packet R2b was meant to write `docs/contract.md` and is parked.
- The harness clamps velocity at 8 m/s, so 200, 300 and 450 N-s pushes score identically there. Real Unity bodies do not clamp.

### Rules the owner set

- No comments in code. Pure, total, deterministic, data separated from behavior. Tests enforce it (`eng/check_source_rules.py`).
- Licence is decided in `docs/provenance.md`. Delirium-derived code stays in `src/SA.ReactionControl` only.
- The owner forwards messages to their coordinator verbatim. When asked to hand something over, give one self-contained message.

## Hard stops

- No code translated or adapted from Delirium until `docs/provenance.md` records the Gate L decision. That is a human decision. Language, names or storage layout changing does not clear it.
- No GTA files, no `kv.bin`, no extracted game tuning, no unlock bypass.
- Never delete or loosen an assertion, a guard or a test to get green. Fix the cause.
- Never claim a result you did not run. Write "not measured" for anything you did not measure.

## Working protocol

1. One packet, one branch, one worktree: `git worktree add ../sa-wt/<ID> -b packet/<ID>`. Unity packets run in the main checkout, one at a time, under the lock.
2. Commit after every green step. A WIP commit is fine if the message says exactly what fails and why.
3. If you are told you are low on budget, stop and write `docs/handoff/<ID>.md` at once: done, not done, the exact failing command and its output, and the next step. Commit and push the branch.
4. Push your branch, never `main`. The integrator merges.
5. You are done only when the packet's "Done when" line is true and `docs/handoff/<ID>.md` exists.

## Reporting

End with: what changed, the commands you ran with their actual results, what you did not verify. Numbers come from runs, not memory.
