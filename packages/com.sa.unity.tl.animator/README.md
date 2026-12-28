# SA clips on a scene Animator

In **Window > Package Manager > + > Install package from disk**, select each of these manifests in order. Use both SA packages from the same checkout.

1. `unity/com.tl.unity/package.json` in the Tl checkout. Use a revision that includes the GameObject host, per-track targets (`TlTrack.TargetOf`) and the Tl #817 generator for defaults and tooltips. Older builds share the version number `0.4.0-preview.1`.
2. `packages/com.sa.unity.tl/package.json` in SA.
3. `packages/com.sa.unity.tl.animator/package.json` in SA.

These three packages and their Unity dependencies support a scene Animator without Entities. For a mixed project add [the baked rig dependencies](../com.sa.unity.tl/README.md#install). The native Animation Track package is independent.

## Route gameplay tracks

Add a **Tl Director** beside the Playable Director. For each track, drag the receiving GameObject onto its Timeline binding. For an unbound track on the director itself, add the receiver to **Tl Director > Bindings**. Use separate tracks for simultaneous clips and keep clips on each track non-overlapping. The receivers use the director's logical ticks. Select the director and use **Tl > Export** to export its actor routes and clip fields. The scene stores bone and listener references.

### SA/Event Marker

Add **Tl > SA > Event Marker** on the receiving GameObject. In **On Marker**, choose a dynamic listener with a signature such as `public void Handle(uint eventId, uint tagMask, float scalarValue)`. In Play Mode each clip sends its values once when the playhead first reaches its start going forward. A forward seek from an existing position includes crossed starts. An initial seek past zero and a backward seek reconstruct the destination silently. Moving forward across a start again sends the event again. Edit Mode preview is silent.

### SA/Look At Weight

Install `packages/com.sa.motion.unity/package.json` for the SA aim solver. Add **Tl > SA > Look At Weight** to the Animator GameObject and drag its head or another child into **Bone**. Set **Forward** to the bone's local aim axis. In the clip Inspector, set **Target Local Offset** in actor space, **Weight** and **Max Radians**. For example, use (2, 1.6, 2) to turn toward a point to the right and ahead of the actor.

Concurrent tracks on one character combine targets by weight and use the highest influence and smallest turn limit. A zero weight, gap or stop releases the bone. The receiver aims after Play Clip or Scrub Clip and leaves nested Animators alone. Each receiver takes input from one director at a time.

Run **SA.Tl.Animator.Events.Tests** in Play Mode. With the motion package installed, run **SA.Tl.Animator.LookAt.Tests** in Edit Mode to check aiming and actor-specific Tl JSON export.

## Bind Play Clip and Scrub Clip

1. Give a scene Playable Director a Timeline. Add **SA/Play Clip** or **SA/Scrub Clip** from the Tl track menu. Drag the GameObject with the Animator onto the track binding. An initially unbound track can use the Animator on the director itself. Use a separate track per character and one director per Animator.
2. Drag a compatible non-legacy AnimationClip onto **Clip** in the Timeline clip Inspector. For Scrub use **Layer** 0, **Blend Mode** Override and **Weight** 1 for full motion. The default phase range runs from 0 to 1. Set Start Phase to 1 and End Phase to 0 to reverse it.
3. Select the director GameObject and choose **Tools > SA > Bind Tl Animator Clips**. This adds Tl Director and the typed receivers, and saves direct asset references on each actor for the player. Repeat after changing clips or targets, including a switch to another animation in the same model. Save the scene and Timeline.
4. Seek in Timeline or play the director. Play measures seconds from the start at the delivering director’s tick rate and respects End. Scrub maps the window to phase and applies the weight curve. Stopping or disabling the director restores the captured transform pose. Undo reverses setup.

You can leave the Animator Controller assigned. During Play Mode the controller keeps running and SA displays the selected pose after it. Pausing the director holds that sample. On release the controller shows its current state, including parameter changes made during playback.

Leave Clock on **Logical** for tick sampling. For a purely visual skeleton choose **Interpolated** on Play Clip or Scrub Clip to see fractional poses between ticks. Unity Scaled and Unity Unscaled use TL’s frame deltas during playback. Seeking resamples from the director time. Keep gameplay root motion, hitboxes, physics, event callbacks and simulation on logical tracks. Use event-free animation on a separate visual hierarchy with Apply Root Motion off. The clip stays at zero speed between director samples. Scrub reaches the end phase at the last logical tick of its window.

Each Animator owns its transform hierarchy up to the next Animator. Keep the parent clip free of curves targeting a nested character. Saving a scene during Edit Mode preview restores the captured pose before writing it. Move the playhead to resume preview.

Use non-overlapping clips on a single track per Animator. A gap holds the last sampled pose. Clip changes cut immediately. Blend Seconds, the baked layer stack, additive blending and autonomous playback after a window are ECS operations. Scrub uses layer 0 and Override. Avoid a simultaneous native Animation Track on that target. Use skeletal transform clips. Material and component curves are outside the pose restore scope.

Run **SA.Tl.Animator.Tests** in Edit Mode with `com.sa.unity.tl.animator` in the project manifest under `testables`. Repeat with the ECS packages and `com.sa.unity.tl` in `testables` to check the shared menu and rig path with **SA.Tl.Tests**.
