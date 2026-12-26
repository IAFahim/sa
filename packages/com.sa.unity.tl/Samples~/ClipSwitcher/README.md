Clip Switcher
=============

A mannequin plays a timeline that switches it from clip to clip: idle, walk, jog, sprint, roll, a sword combo, punches, a spell, a dance, then sitting down and getting up. The panel lists the Humanoid Clips motions beside the character, or underneath in portrait. Click one and the character switches to it at once, blending for the time on the slider.

Needs the `com.humanoid.clips` package (the mannequin and the clips) and a Universal render pipeline project.

Build and play
--------------

1. **Tools > SA > Build Clip Switcher.** It writes the character prefab, the timeline, two scenes and the panel settings into this folder, then opens `Clip Switcher.unity`.
2. Press Play. The timeline starts when the character's SubScene loads.
3. Click a clip in the panel. The panel stops the timeline so it does not switch the character back. Use **Blend** to set the transition duration in seconds.
4. Press **Pause** or drag **Position** to inspect a pose. **Resume** continues the selected clip from that point. **Play timeline** restarts the authored sequence.
5. If your character uses a different position or height, set **Preview**, **Focus** and **Height** on Clip Switcher Panel. Clear **Frame Character** to keep your own camera framing.

Change it
---------

| To | Do |
|---|---|
| Change the show | Open `Clip Switcher.playable` in the Timeline window. Each clip on the **Clips** track is an **SA/Play Clip**: drag a different animation onto its **Clip** field, move it, or add one from the track's menu. A clip plays from its start until the next clip starts. |
| Change how long a switch takes | **Blend Seconds** on the timeline clip, or the panel's slider for clicks. |
| List other clips in the panel | The **Choices** list on **Clip Switcher Panel**. Each entry needs a clip the character's `RigAuthoring` lists. |
| Use your own character | Replace the prefab in `Clip Switcher Character.unity`. Keep the **Playable Director** and **Clip Switcher Authoring** on the same object as its `RigAuthoring`, and add the two clip libraries to its **Animation Libraries**. |

Files
-----

| File | What it does |
|---|---|
| `Scripts/ClipSwitcherPanel.cs` | The panel. A click stops the character's timeline and writes the clip into its `TimelineClip` column, the same place the timeline writes. |
| `Scripts/ClipSwitcherAuthoring.cs` | Bakes the timeline that **Play timeline** starts again. |
| `Editor/ClipSwitcherBuilder.cs` | Builds everything above. |
