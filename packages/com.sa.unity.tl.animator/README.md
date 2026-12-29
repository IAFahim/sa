# SA clips on a scene Animator

In Unity 7, open **Window > Package Manager > + > Install package from git URL** and add these packages in order for **SA/Play Clip** and **SA/Scrub Clip**. Keep the SA packages at the same revision when updating.

```text
https://github.com/IAFahim/tl.git?path=/unity/com.tl.unity#7b5aaf66d8f6763f3517ef9769d8da668c12095d
https://github.com/IAFahim/sa.git?path=/packages/com.sa.unity.tl#f91e7eccdf7a1baab00c16817937b5c1f5d15b9a
https://github.com/IAFahim/sa.git?path=/packages/com.sa.unity.tl.animator#f91e7eccdf7a1baab00c16817937b5c1f5d15b9a
```

To install local checkouts, choose **Install package from disk** and select the `package.json` in each path above. Use a Tl revision with the GameObject host, per-track targets and the Tl #817 generator. Older Tl revisions share the package version `0.4.0-preview.1`. Install **Unity Mathematics** if it is absent.

For the Animator motion receivers below, use Tl `7b5aaf66` or a newer revision that includes [Tl #879](https://github.com/IAFahim/tl/pull/879). It keeps a replacement binding active when an Animator callback binds again during release. The package version alone cannot identify this fix.

These three packages and their Unity dependencies support a scene Animator without Entities. Each SA clip needs its matching receiver on the track's target. The binding command below pairs **SA/Play Clip** with **Play Clip** and **SA/Scrub Clip** with **Scrub Clip**.

**Look At Weight**, **Play Layer** and **Motion Control** also use `packages/com.sa.motion.unity`. Use one SA revision that includes the desired receiver for all three SA package paths. The independent [native Animation Track setup](../com.sa.unity.animator/README.md) uses Unity's Animation Track. Add [the baked rig dependencies](../com.sa.unity.tl/README.md#install) if the project also uses Entities rigs.

## Route gameplay tracks

Add a **Tl Director** beside the Playable Director. For each track, drag the receiving GameObject onto its Timeline binding. For an unbound track on the director itself, add the receiver to **Tl Director > Bindings**. Use separate tracks for simultaneous clips and keep clips on each track non-overlapping. The receivers use the director's logical ticks. Select the director and use **Tl > Export** to export its actor routes and clip fields. The scene stores bone and listener references.

### SA/Event Marker

Add **Tl > SA > Event Marker** on the receiving GameObject. In **On Marker**, choose a dynamic listener with a signature such as `public void Handle(uint eventId, uint tagMask, float scalarValue)`. In Play Mode each clip sends its values once when the playhead first reaches its start going forward. A forward seek from an existing position includes crossed starts. An initial seek past zero and a backward seek reconstruct the destination silently. Moving forward across a start again sends the event again. Edit Mode preview is silent.

### SA/Look At Weight

Install `packages/com.sa.motion.unity/package.json` for the SA aim solver. Add **Tl > SA > Look At Weight** to the Animator GameObject and drag its head or another child into **Bone**. Set **Forward** to the bone's local aim axis. In the clip Inspector, set **Target Local Offset** in actor space, **Weight** and **Max Radians**. For example, use (2, 1.6, 2) to turn toward a point to the right and ahead of the actor.

Concurrent tracks on one character combine targets by weight and use the highest influence and smallest turn limit. A zero weight, gap or stop releases the bone. The receiver aims after Play Clip or Scrub Clip and leaves nested Animators alone. Each receiver takes input from one director at a time.

Run **SA.Tl.Animator.Events.Tests** in Play Mode. With the motion package installed, run **SA.Tl.Animator.LookAt.Tests** in Edit Mode to check aiming and actor-specific Tl JSON export.

### SA/Motion Control

With the SA Motion package installed, add **Tl > SA > Motion Control** to an Animator with a controller. Under **Candidates**, enter the full path of each participating base layer state such as `Base Layer.Run` and its tags and sideways and forward velocity in metres per second. Set **Desired Velocity** in the Inspector or from your movement code. In **Action Layer**, name a full body override layer above the base layer. Author its action animation in the controller.

In Play Mode the Timeline clip filters candidates and can suspend selection while the current state keeps playing. The action curve drives the controller layer. Gaps and stop restore the action layer weight if the receiver still owns it. Before restoring the base state, an enabled Animator without root motion evaluates once at zero delta to resolve queued gameplay requests. Animator callbacks can run during that evaluation. A controller with Apply Root Motion enabled or root-motion data keeps authority over its base state when Motion Control releases it. Use the receiver on an Animator whose controller owns locomotion and action states.

### SA/Play Layer

Install the SA Motion package. Bind **SA/Play Layer** to its own Animator and run **Tools > SA > Bind Tl Animator Clips** after choosing animations in the Timeline Inspector. Give each layer its own track and use non-overlapping windows on it. Assign the **AvatarMask** asset for each mask you use. For **Mirror**, add the source clip and its prepared mirrored clip to **Mirrors** on the receiver. A looping **Synced** switch uses the outgoing clip's phase. Use cuts when changing mask or blend mode within a layer, and let a fade finish before starting another fade on that layer.

Play Layer works on logical ticks. **Stop On Exit** fades its layer out at the window end. Layers with this setting off keep advancing until replaced or the director stops. Keep Play Clip and Scrub Clip disabled on the layered Animator. Stop or disable the receiver to restore the captured pose of bones still under the same parent and Animator.

## Bind Play Clip and Scrub Clip

1. Give a scene Playable Director a Timeline. Add **SA/Play Clip** or **SA/Scrub Clip** from the Tl track menu. Drag the GameObject with the Animator onto the track binding. An initially unbound track can use the Animator on the director itself. Use a separate track per character and one director per Animator.
2. Drag a compatible non-legacy AnimationClip onto **Clip** in the Timeline clip Inspector. For Scrub use **Layer** 0, **Blend Mode** Override and **Weight** 1 for full motion. The default phase range runs from 0 to 1. Set Start Phase to 1 and End Phase to 0 to reverse it.
3. Select the director GameObject and choose **Tools > SA > Bind Tl Animator Clips**. This adds Tl Director and the typed receivers, and saves direct asset references on each actor for the player. Repeat after changing clips or targets, including a switch to another animation in the same model. Save the scene and Timeline.
4. Seek in Timeline or play the director. Play measures seconds from the start at the delivering director’s tick rate and respects End. Scrub maps the window to phase and applies the weight curve. Stopping or disabling the director restores the captured transform pose. Undo reverses setup.

You can leave the Animator Controller assigned. During Play Mode the controller keeps running and SA displays the selected pose after it. Pausing the director holds that sample. On release the controller shows its current state, including parameter changes made during playback.

Leave Clock on **Logical** for tick sampling. For a purely visual skeleton choose **Interpolated** on Play Clip or Scrub Clip to see fractional poses between ticks. Unity Scaled and Unity Unscaled use TL’s frame deltas during playback. Seeking resamples from the director time. Keep gameplay root motion, hitboxes, physics, event callbacks and simulation on logical tracks. Use event-free animation on a separate visual hierarchy with Apply Root Motion off. The clip stays at zero speed between director samples. Scrub reaches the end phase at the last logical tick of its window.

Each Animator owns its transform hierarchy up to the next Animator. Keep the parent clip free of curves targeting a nested character. Saving a scene during Edit Mode preview restores the captured pose before writing it. Move the playhead to resume preview.

For Play Clip and Scrub Clip, use non-overlapping clips on a single track per Animator. A gap holds the last sampled pose. Clip changes cut immediately. Scrub uses layer 0 and Override. Avoid a simultaneous native Animation Track on that target. Use skeletal transform clips. Material and component curves are outside the pose restore scope.

Run **SA.Tl.Animator.Tests** in Edit Mode with `com.sa.unity.tl.animator` in the project manifest under `testables`. Repeat with the ECS packages and `com.sa.unity.tl` in `testables` to check the shared menu and rig path with **SA.Tl.Tests**.
