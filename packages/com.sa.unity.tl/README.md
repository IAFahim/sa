SA Timeline Clips
=================

**Presentation Clock** on Play Clip and Scrub Clip controls the optional scene Animator receiver. Choose **Logical** for baked rigs. The Burst consumer processes Play requests and Scrub phases on simulation ticks. Rendering reads the rig’s existing pose. Use a separate [scene Animator](../com.sa.unity.tl.animator/README.md) for fractional visual playback.


## Install

Use **Window > Package Manager > + > Install package from disk** and choose each package's `package.json` in order. Keep all SA packages on the same revision. Install `com.tl.unity` from `unity/com.tl.unity` in the Tl checkout first. Both SA Timeline packages require Tl `0.4.0-preview.1`. Several revisions share this version. Choose a checkout with per-track GameObject targets (`TlTrack.TargetOf`) and the field defaults and tooltips from Tl #817. For the root installation example, verify that Tl main includes these changes before importing.

- **Scene Animator** — add `packages/com.sa.unity.tl` and `packages/com.sa.unity.tl.animator`. Follow [SA Tl Animator](../com.sa.unity.tl.animator/README.md) to bind **SA/Play Clip** and **SA/Scrub Clip**. This path works without Entities.
- **Baked ECS rig** — add `packages/com.sa.motion.unity`, `packages/com.sa.unity` and `packages/com.sa.unity.tl`. Installing `com.sa.unity` enables the systems, baker and **SA/Play Layer**. The [first animation walkthrough](../../README.md#install) explains the rig setup.
- **Both** — add `packages/com.sa.unity.tl.animator` to the baked rig installation. For a native Unity Animation Track, see the independent [SA Animator Timeline](../com.sa.unity.animator/README.md) package.

New **Play Layer** and **Scrub Clip** clips start at **Weight** 1 with the updated Tl generator. On older clips that still have **Weight** 0, picking the first animation sets it to 1. After that your value stays, including 0, when you reopen the Timeline or pick another animation. The Inspector says so when a clip cannot show.

The optional **Clip Switcher** sample requires the baked ECS rig installation and `com.humanoid.clips` for its mannequin and animations. With that package available, import **Clip Switcher** from **Package Manager > SA Timeline Clips > Samples**, choose **Tools > SA > Build Clip Switcher** and press Play. [Sample instructions](Samples~/ClipSwitcher/README.md)

## Play Clip on a baked rig

Play SA animation clips from a Tl timeline. In the Timeline window, add an **SA/Play Clip** clip and drag an animation clip onto its **Clip** field. When the timeline reaches the clip's start, the character switches to that animation.

| Field | What it does |
|---|---|
| Clip | The animation to play. Drag any clip the character's `RigAuthoring` lists. The clip is matched by asset, so two clips with the same name stay apart. |
| Blend Seconds | How long the switch takes. On a rig with **Inertialize** ticked this is the decay time; otherwise a cross-fade. 0 switches at once. Picking the first clip sets it to 0.25. |
| End | **As Clip** loops when the clip's own Loop Time is on. **Loop** and **Hold** override it. |

How it works: the clip sends one pulse at its start (`PlayClipTrack`). `PlayClipKind` writes it into the entity's `TimelineClip` column. `TimelineClipSystem` finds the clip in the rig's `ClipSource` buffer (each clip's asset, baked in the rig's clip order) and plays the clip through `TransitionPlayback.Play` (inertialized rigs) or `Playback.CrossFade` (others), last in `TlSimulationGroup`, before SA's `AnimationSystemGroup` in the same frame.

Put the Playable Director on the same object as the `RigAuthoring`, so the timeline and the rig bake to one entity.

Limits: playing time backward over a clip's start plays nothing. A clip the character does not list plays nothing either.


## Foot IK Weight

Install **SA Reactions** (`com.sa.unity.reactions` 0.2.2 or later) to add **SA/Foot IK Weight** to the Tl track menu. Enable **Foot IK** on Rig Authoring or add **Leg IK Authoring** on a baked character with humanoid feet. On the animation clip, leave **Plant** enabled. The solver multiplies the timeline weight by the clips’ planting strength. The track controls the strength of planting while the character's Leg IK component is enabled.

Create a Tl track with **SA/Foot IK Weight**, then add a clip. Leave **Target** empty to use the Playable Director’s rig, or bind the baked rig object the feet belong to. The Playable Director Inspector identifies missing Leg IK and offers **Add LegIKAuthoring** on the target. You can undo that addition. **Weight** is 1 by default. Set it to 0 to release the feet for a jump. To fade planting, enable **Use Weight Curve** and draw a multiplier between 0 and 1 across the clip. The strongest overlapping clip wins. The track samples the current project tick, including a seek or reverse playback, and returns the previous weight when the last clip ends. It leaves the rig's other settings and enabled state alone.

Use the baked Entities director in a SubScene. Scene Animators have no Leg IK weight component. Tl’s JSON export includes the clip data and routes a bound track to its actor. Run the sample in Play mode to see the result of the physics solver.
