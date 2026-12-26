SA Timeline Clips
=================

For an ordinary scene Animator, install [SA Animator Timeline](../com.sa.unity.animator/README.md) and use **Tools > SA > Set Up Animator Timeline**. For the same **SA/Play Clip** and **SA/Scrub Clip** entries on a scene Animator, install [SA Tl Animator](../com.sa.unity.tl.animator/README.md). For baked ECS rigs install com.sa.motion.unity and com.sa.unity explicitly alongside this package. The SA runtime package activates the ECS systems and baker.

## Install

Follow the [Unity 7 URP install and first animation walkthrough](https://github.com/IAFahim/sa/blob/main/README.md#install). Add `com.tl.unity`, `com.sa.motion.unity`, `com.sa.unity` and finally `com.sa.unity.tl`. Use the same SA revision for all three SA packages. The Git example uses Tl `0.4.0-preview.1` at `4a941af2`. Both this revision and the manifest's `0.3.0-preview.2` predate support for field defaults and tooltips. On these revisions set **Weight** to **1** yourself on **Play Layer** and **Scrub Clip**.

The optional **Clip Switcher** sample needs `com.humanoid.clips` for its mannequin and animations. With that package available, import **Clip Switcher** from **Package Manager > SA Timeline Clips > Samples**, choose **Tools > SA > Build Clip Switcher** and press Play. [Sample instructions](Samples~/ClipSwitcher/README.md)

## Play Clip

Play SA animation clips from a Tl timeline. In the Timeline window, add an **SA/Play Clip** clip and drag an animation clip onto its **Clip** field. When the timeline reaches the clip's start, the character switches to that animation.

| Field | What it does |
|---|---|
| Clip | The animation to play. Drag any clip the character's `RigAuthoring` lists. The clip is matched by asset, so two clips with the same name stay apart. |
| Blend Seconds | How long the switch takes. On a rig with **Inertialize** ticked this is the decay time; otherwise a cross-fade. 0 switches at once. Picking the first clip sets it to 0.25. |
| End | **As Clip** loops when the clip's own Loop Time is on. **Loop** and **Hold** override it. |

How it works: the clip sends one pulse at its start (`PlayClipTrack`). `PlayClipKind` writes it into the entity's `TimelineClip` column. `TimelineClipSystem` finds the clip in the rig's `ClipSource` buffer (each clip's asset, baked in the rig's clip order) and plays the clip through `TransitionPlayback.Play` (inertialized rigs) or `Playback.CrossFade` (others), last in `TlSimulationGroup`, before SA's `AnimationSystemGroup` in the same frame.

Put the Playable Director on the same object as the `RigAuthoring`, so the timeline and the rig bake to one entity.

Limits: playing time backward over a clip's start plays nothing. A clip the character does not list plays nothing either.
