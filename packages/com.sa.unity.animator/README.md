# Animate a scene character in Timeline

In Unity 7, open Package Manager, choose **Install package from disk** and select `packages/com.sa.unity.animator/package.json`. This Editor tool needs Unity Timeline. A player uses Unity's own Playable Director and Animator.

1. Drag your character into the Hierarchy. Select the scene object with its Animator or a bone under it. Exit Play mode and Prefab Mode first.
2. Choose **Tools > SA > Set Up Animator Timeline**. The Timeline window opens the sequence. The Console names the Animation Track and its director.
3. Expand a model in the Project window and drag an AnimationClip onto the empty part of that track. Use a clip compatible with the rig. Move the playhead forward and back and press Play in Timeline. Enable Preview if the pose stays still.
4. Stop preview and save the scene and project. New directors have **Play On Awake** off. For automatic playback when you press Play in the Editor, select the new Timeline object and tick **Play On Awake** in its Playable Director.

Setup opens the first Animation Track already bound to the character in its scene. Otherwise it uses a Playable Director on the Animator or its nearest parent with a Timeline or empty asset slot. Adding a track to a shared Timeline makes it visible to other users of that asset. Each director has its own scene bindings. Existing tracks keep their clips and bindings.

With no suitable director, setup adds a separate root object in the same scene. New assets use a unique `Assets/Animator Timeline.playable` path. Undo reverses scene and track edits. The project asset can be reused or deleted separately. To remove playback later, stop the director, remove the binding and delete the dedicated director object if you created one. Keep shared tracks needed by other directors.

Use Unity's **Animation Track** for an Animator. The **SA/Play Clip** and **SA/Scrub Clip** menu items in [SA Timeline Clips](../com.sa.unity.tl/README.md) use a baked SA rig and Entities. Inbetween tracks generate motion.

## Edit Mode checks

Open [tests/AnimatorTimeline](../../tests/AnimatorTimeline) in a disposable Unity 7 checkout. Its manifest installs this local package and Test Framework. Run `SA.AnimatorTimeline.Tests` in Edit Mode. The fixture creates a temporary additive scene, controller, prefab, Timeline and clip and removes its assets during teardown. For the manual check, repeat steps 1–4 after reopening the saved scene. Running the menu again should open the same bound track.
