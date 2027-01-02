# SA Reactions

Physics-driven characters for Unity Physics (Entities 6.7, Unity 7000.0).

## What it does

- `RagdollAuthoring` on a rig builds a 15-body ragdoll automatically: colliders, masses (published segment fractions), joints and per-joint drives. A humanoid Animator is used when there is one; otherwise the names are mapped by `SA.Humanoid` and validated (Robot Kyle is a generic rig and works that way).
- Each tick the ragdoll is pulled toward the animation by two things: per-joint angular drives (`PoseDriveSystem`) and velocity tracking of every body toward its animated pose (`PoseTrackSystem`). Strength scales both.
- `RagdollHit` buffer elements push the character. The impulse spreads over the whole body by mass, a share goes to the struck body, and strength drops with the size of the hit. A big enough hit makes the character limp.
- After `LimpSeconds` a character with no get-up clip is reset to the animation pose and strength ramps back. With a clip it gets up from its back instead (see Limits).
- Bones keep their animated lengths. Physics supplies rotations, plus the pelvis translation which moves the whole skeleton.

## Setup

Add `com.sa.motion.unity` and `com.sa.unity.reactions` to the project manifest next to `com.sa.unity`. Put `RagdollAuthoring` next to `RigAuthoring` (CPU engine) on a unit-scale rig inside a subscene.

## Demo

**Before importing Reactions Demo**, open **Window > Package Manager > Unity Registry**, install **Input System** (`com.unity.inputsystem`) and accept the Editor restart if prompted. Set **Project Settings > Player > Active Input Handling** to **Input System Package (New)** or **Both**. The demo scripts require this package to compile. The Reactions library works without it.

Import **Reactions Demo** and choose **Tools > SA > Build Reactions Demo**. With Humanoid Clips installed, the builder opens `ReactionsDemoUAL.unity` in the imported sample folder. **Build Reactions Demo (UAL)** always selects that version. When the project has its own Robot Kyle at `Assets/SA Demo/Kyle SA Cpu.prefab` and `Assets/SA Demo/UpperBody.mask`, the first menu opens `ReactionsDemo.unity` with Kyle instead. Both versions keep the scene and its dependencies together in the sample folder.

Open the built scene on its own for the sample floor, fixed-step timing and scripted system overrides. If you load it additively, your project supplies the physics floor, timestep and solver settings. Align that floor with the visible plane. The demo drives characters in its own streamed SubScene. Loading a second scene releases the sample's standalone overrides.

Tap **Shove**, **Front**, **Head** or **Knockdown**, or press 1 to 4. Tap **Auto on** to stop the timer and compare impacts by hand. Tap **Auto off** to restart automatic hits. The controls become available when the ragdoll is ready. See [the demo guide](../../docs/demo.md) for details.

## Limits

- Not a balance controller. The character stands because it is tracked toward its animation, not because it steps or shifts weight. The ported balance code in `SA.ReactionControl` is merged but not wired in.
- Joints are cone-and-twist with limits in the range of Unity's own ragdoll wizard (cone up to 63 degrees, twist -50 to 70). Cones near 170 degrees explode under a hard knockdown; `RagdollAuthoring.JointMode` 1 gives ball-and-socket.
- Get-up from the back only. With a clip in **Get Up From Back** (the UAL demo sets one), a character that lies on its back gets up where it lies. Face down or on its side it stays down and the Console says why. Without a clip it blends back to the animation where it stood.
- One unit-scale rig per ragdoll; pooled instances share collision groups.
- Disabling the character takes its bodies and joints out of the physics world. Enabling it brings them back, at rest, in the same pose relative to the character.
