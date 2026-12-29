# SA Timeline GameObject Reactions

Install this package to drive an existing GameObject physics rig from **SA/Reaction Drive**. It uses Unity's built-in 3D Physics module and the SA Timeline Clips package. It works in a project without the SA Motion package, Entities or DOTS Physics.

## Install

In Unity 7, open **Window > Package Manager** and install **Tl Unity Playback** from this Git URL. The pin includes the merged Director playback change that supplies `TlDirector.IsLiveForwardPlayback`. Several revisions share package version `0.4.0-preview.1`, so use the commit pin to select the tested API. [Tl #891](https://github.com/IAFahim/tl/pull/891)

```text
https://github.com/IAFahim/tl.git?path=/unity/com.tl.unity#aea547f13dc5989aebd718aef365cdc2a9dd8dda
```

For a local Tl checkout, choose `unity/com.tl.unity/package.json` at the same revision. Then use **Install package from disk** for these two manifests, in order, from the same SA checkout.

1. `packages/com.sa.unity.tl/package.json`
2. `packages/com.sa.unity.tl.reactions.gameobject/package.json`

## Bind an existing rig

1. Add **Tl Director** to the GameObject with the **Playable Director** and assign its Timeline asset.
2. On the actor's GameObject add **Tl > SA > Reaction Drive**. Assign the actor's dynamic pelvis or other intended **Hit Body**, and a child transform at the **Hit Point**. The impulse travels opposite the actor's forward direction. **Full Hit Impulse** is the impulse in newton-seconds at weight 1.
3. Assign the actor's existing dynamic **Drives**. Set those Configurable Joints to **Slerp** with working drive gains. Use joints and bodies owned by this actor. Use the rig's Animator or another pose driver to supply its joint targets.
4. Add **SA/Reaction Drive** from Tl's track menu and bind it to the actor. Set **Physics Weight**, **Hit Impulse Weight** and **Trigger Ragdoll** in the clip Inspector. Turn on **Use Envelope** to scale the reaction with the **Envelope** curve. Use separate tracks for simultaneous windows. Overlapping tracks contribute their maximum physics and hit weights, and any active ragdoll request. Start the Director in Play Mode to trigger live hits and ragdoll requests.
5. To move a track to another actor while playing, change the Playable Director binding and rebuild its graph. Choose **Tl > Export** to export the track's target and clip fields. The physics references are saved on the scene actor or its prefab.

**Physics Weight** reduces the configured springs, dampers and torque limits while a window contributes. Before a ragdoll trigger, gaps and stop restore strength the receiver still owns. If gameplay changes a drive's strength while the track controls it, that drive is left under gameplay control until the window releases. Edit Mode preview leaves physics alone.

**Hit Impulse Weight** and **Trigger Ragdoll** run only during live forward playback. Each physics step consumes its latest available Timeline sample once. Playback initialization, seeking, reversing, loop wrap and Editor preview send no hit or limp request. A previously accepted live sample can still reach the next physics step if an evaluation produces no logical tick. Stop, rewind reconstruction, graph release and disable discard pending samples.

An authored body, hit point, joint or connected body belongs to its nearest active, enabled Reaction Drive receiver. One Director owns each receiver until it releases the binding. A nested receiver restores any drive settings still owned by the enclosing receiver before taking control. Disabling the nested receiver lets an enclosing receiver with valid references regain control on its next sample. Before moving physics objects to an unrelated actor, choose **Restore Reaction Drives** on the old receiver and clear or reroute its Timeline binding before reparenting. The old receiver discards its queued work and the new receiver starts from the restored settings. Hits with a nonfinite impulse or torque are discarded before applying any impulse.

**Trigger Ragdoll** releases the authored drives and leaves the rig limp when the clip ends or the director stops. The rig owner can call `RestoreControl()` or choose **Restore Reaction Drives** on the component to restore its drive settings. Disabling the component also relinquishes those settings. Existing physical movement remains in the simulation.

This receiver expects an already dynamic, driven rig. An Animator alone, a kinematic-only ragdoll, or a joint bound outside the actor needs a different setup. The receiver changes the assigned joint strengths and applies a built-in Physics impulse to the assigned body. Simulation and recovery belong to the authored rig.

Run **SA.Tl.Reactions.GameObject.Tests** in Edit Mode with this package in the project's `testables`. The fixture also enters Play Mode to exercise the actual native body, stop and rebinding.
