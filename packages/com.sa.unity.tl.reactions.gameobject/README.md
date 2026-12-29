# SA Timeline GameObject Reactions

Install this package to drive an existing GameObject physics rig from **SA/Reaction Drive**. It uses Unity's built-in 3D Physics module and the SA Timeline Clips package. It works in a project without the SA Motion package, Entities or DOTS Physics.

The minimum tested Tl Unity revision is `47ffe4301c9c9172f593809139b77f75003ff2a6` on `feat/867-director-playback`. Reaction Drive needs `TlDirector.IsLiveForwardPlayback` and its pause and rewind handling. Select this revision or a later one that includes the change. Older builds can carry the same package version. [Tl #867](https://github.com/IAFahim/tl/issues/867)

For a Git install, pin Tl Unity to the tested revision.

```text
https://github.com/IAFahim/tl.git?path=/unity/com.tl.unity#47ffe4301c9c9172f593809139b77f75003ff2a6
```

## Bind an existing rig

1. On the actor's GameObject add **Tl > SA > Reaction Drive**. Assign the actor's dynamic pelvis or other intended **Hit Body**, and a child transform at the **Hit Point**. The impulse travels opposite the actor's forward direction. **Full Hit Impulse** is the impulse in newton-seconds at weight 1.
2. Assign the actor's existing dynamic **Drives**. Set those Configurable Joints to **Slerp** with working drive gains. Use joints and bodies owned by this actor. Attach a separate Animator or another pose driver as required by the rig to supply its joint targets.
3. Add **SA/Reaction Drive** from Tl's track menu and bind it to the actor. Set **Physics Weight**, **Hit Impulse Weight**, **Trigger Ragdoll** and the optional **Envelope** in the clip Inspector. Use separate tracks for simultaneous windows. Overlapping tracks contribute their maximum physics and hit weights, and any active ragdoll request.
4. To move a track to another actor while playing, change the Playable Director binding and rebuild its graph. Choose **Tl > Export** to export the track's target and clip fields. The physics references are saved on the scene actor or its prefab.

**Physics Weight** reduces the configured springs, dampers and torque limits while a window contributes. Gaps, disable and stop release strength the receiver still owns. If gameplay changes a drive's strength while the track controls it, that drive is left under gameplay control until the window releases. Edit Mode preview leaves physics alone.

**Hit Impulse Weight** and **Trigger Ragdoll** run only during live forward playback. Each physics step consumes its latest available Timeline sample once. Playback initialization, seeking, reversing, loop wrap and Editor preview send no hit or limp request. A previously accepted live sample can still reach the next physics step if an evaluation produces no logical tick. Stop, rewind reconstruction, graph release and disable discard pending samples.

An authored body, hit point, joint or connected body belongs to its nearest enabled Reaction Drive receiver. A nested receiver hands off the enclosing receiver's drive settings before taking control. Disabling the nested receiver lets an enclosing receiver with valid references regain control on its next sample. Before moving physics objects to an unrelated actor, choose **Restore Reaction Drives** on the old receiver and clear or reroute its Timeline binding before reparenting. The old receiver discards its queued work and the new receiver starts from the restored settings. Hits with a nonfinite impulse or torque are discarded before applying any impulse.

**Trigger Ragdoll** releases the authored drives and leaves the rig limp when the clip ends or the director stops. The rig owner can call `RestoreControl()` or choose **Restore Reaction Drives** on the component to restore its drive settings. Disabling the component also relinquishes those settings. Existing physical movement remains in the simulation.

This receiver expects an already dynamic, driven rig. An Animator alone, a kinematic-only ragdoll, or a joint bound outside the actor needs a different setup. The receiver changes the assigned joint strengths and applies a built-in Physics impulse to the assigned body. Simulation and recovery belong to the authored rig.

Run **SA.Tl.Reactions.GameObject.Tests** in Edit Mode with this package in the project's `testables`. The fixture also enters Play Mode to exercise the actual native body, stop and rebinding.
