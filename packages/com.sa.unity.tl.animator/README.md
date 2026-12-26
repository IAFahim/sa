# SA clips on a scene Animator

Install com.tl.unity from the revision with the GameObject host and `TlTrack.TargetOf`. Install com.sa.unity.tl and com.sa.unity.tl.animator from this checkout. For baked rigs also install com.sa.unity and its motion dependency. Unity Timeline setup in com.sa.unity.animator is independent.

1. Give a scene Playable Director a Timeline. Add **SA/Play Clip** or **SA/Scrub Clip** from the Tl track menu. Drag the GameObject with the Animator onto the track binding. An initially unbound track can use the Animator on the director itself. Use a separate track per character and one director per Animator.
2. Drag a compatible non-legacy AnimationClip onto **Clip** in the Timeline clip Inspector. For Scrub set Weight to 1 for full motion. The default phase range runs from 0 to 1. Set Start Phase to 1 and End Phase to 0 to reverse it.
3. Select the director GameObject and choose **Tools > SA > Bind Tl Animator Clips**. This adds Tl Director and the typed receivers, and saves direct asset references on each actor for the player. Repeat after changing clip assets or targets. Save the scene and Timeline.
4. Seek in Timeline or play the director. Play measures seconds from the start at 60 Tl ticks per second and respects End. Scrub maps the window to phase and applies the weight curve. Stopping or disabling the director restores the captured transform pose. Undo reverses setup.

Use non-overlapping clips on a single track per Animator. A gap holds the last sampled pose. Clip changes cut immediately. Blend Seconds, the baked layer stack, additive blending and autonomous playback after a window are ECS operations. Scrub uses layer 0 and Override. Avoid a simultaneous native Animation Track on that target. Use skeletal transform clips. Material and component curves are outside the pose restore scope.

Run **SA.Tl.Animator.Tests** in Edit Mode with this package in testables. Repeat with the ECS packages and **SA.Tl.Tests** installed to check the shared menu and rig path.
