# Reactions on touch screens and scene changes

The imported Reactions sample now has Shove, Front, Head and Knockdown buttons. The keys 1–4 and the timer use the same impulses. Turn off Auto to repeat an impact by hand. The controls wait for the physical bodies to spawn. The hit name appears for two seconds.

This belongs in the Unity sample because input, the safe area, system handles, entity lifetime, frame pacing and the physics timestep belong to the host. The portable solver and the runtime packages are unchanged. The sample restores the previous physics step and disabled systems when a scene unloads. Its floor uses the existing collider cleanup system. Player telemetry is opt-in. Enable both Write Telemetry and Record In Player to write diagnostics to the app data directory on exit.

Studio's Animation Lab Play Mode suite ran on Linux Vulkan with the Android target. Four tests passed. The scene-switching test visited the Humanoid Clips Reactions scene twice. On each visit it triggered all four controls through the same handler, checked impulse magnitudes and consumption, and returned to the animated crowd. It checked both a new physics singleton and an existing one, and verified that no ragdoll or owned floor was left behind. This exercised the handlers in Play mode. It did not inject touchscreen events on a device.

After updating the package, refresh the imported sample script. Keep local edits when updating existing imports.

# Clip Switcher and foot-lock controls

Clip Switcher keeps its camera centred in the region left by the panel. In portrait the list moves below the actor. Choose a clip, pause or drag Position to inspect a frame, then Resume. Play timeline restarts the authored sequence. The panel drives the package's scrub state and returns control to playback on release. The camera returns to its starting rotation and field of view on exit.

When foot locking is turned off, the last contact could keep a leg pinned. A regression test initially found a weight of 0.5 on the released anchor. The system now drops the two owned IK weights once. It leaves external targets and unrelated constraints alone.

The five Unity motion suites passed 118 tests on Vulkan. Six Studio Play Mode tests also passed, including switching back to timeline playback after checking two fixed phases, holding a gait, releasing both foot constraints, replanting, warping and returning the actor to centre. The controls exercise Unity UI Toolkit, Unity Physics and Entities and require the host world.
