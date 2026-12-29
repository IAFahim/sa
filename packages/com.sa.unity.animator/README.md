# Animate a scene character in Timeline

In Unity 7, open **Window > Package Manager > + > Install package from git URL** and enter this tested package URL.

```text
https://github.com/IAFahim/sa.git?path=/packages/com.sa.unity.animator#2a2e689680d7bba7b4ad8e12379436e37a5f2354
```

For a local SA checkout, select `packages/com.sa.unity.animator/package.json` with **Install package from disk**. This Editor tool uses Unity Timeline. A player uses Unity's own Playable Director and Animator.

1. Drag your character into the Hierarchy. Select the scene object with its Animator or a bone under it. Exit Play mode and Prefab Mode first.
2. Choose **Tools > SA > Set Up Animator Timeline**. The Timeline window opens the sequence. The Console names the Animation Track and its director.
3. Expand a model in the Project window and drag an AnimationClip onto the empty part of that track. Use a clip compatible with the rig. Move the playhead forward and back and press Play in Timeline. Enable Preview if the pose stays still.
4. Stop preview and save the scene and project. New directors have **Play On Awake** off. For automatic playback when you press Play in the Editor, select the new Timeline object and tick **Play On Awake** in its Playable Director.

Setup opens the first Animation Track already bound to the character in its scene. Otherwise it uses a Playable Director on the Animator or its nearest parent with a Timeline or empty asset slot. Adding a track to a shared Timeline makes it visible to other users of that asset. Each director has its own scene bindings. Existing tracks keep their clips and bindings.

With no suitable director, setup adds a separate root object in the same scene. New assets use a unique `Assets/Animator Timeline.playable` path. Undo reverses scene and track edits. The project asset can be reused or deleted separately. To remove playback later, stop the director, remove the binding and delete the dedicated director object if you created one. Keep shared tracks needed by other directors.

This setup opens a native Unity **Animation Track**. To route **SA/Play Clip** or **SA/Scrub Clip** to a scene Animator, install the separate [SA Tl Animator packages](../com.sa.unity.tl.animator/README.md). A baked SA rig uses the [Entities setup](../com.sa.unity.tl/README.md#install).

## Edit Mode checks

Run `SA.AnimatorTimeline.Tests` in Edit Mode in a disposable Unity 7 checkout of [tests/AnimatorTimeline](../../tests/AnimatorTimeline). Its manifest installs this local package and Test Framework. For an interactive run, open a saved scene and close the Timeline window first. The menu test selects a character and its child, opens Timeline twice and closes the window it created.

The fixture uses an additive scene alongside a saved scene. In batch mode it can replace a single clean untitled startup scene with an empty test scene. It stops before creating test assets if the active untitled scene has unsaved edits. Teardown removes the fixture assets. For the manual check, reopen your saved character scene and repeat steps 1–4. Running the menu again should open the same bound track.
