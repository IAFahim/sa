# Reactions system lifecycle

The collider cleanup uses an unmanaged `ISystem` with Burst entry points. It still waits for
tracked physics work before freeing collider blobs and removes cleanup tags on the main thread.
The cleanup tests cover a disabled body with a retired collider and a body whose collider is
still active.

The Leg IK watcher uses an unmanaged system and keeps its contact notices per ECS world.
Its Editor update reads the contact display preference, looks up names for Console messages
and draws Scene view lines. The watcher test checks that a planted foot is reported once.

Disabling balance on a rig clears the last per-body torque and resets contact readiness.
Re-enabling starts the existing readiness check again. Moving balance execution to a worker
would require an unmanaged alternative to the arrays in `BalanceInput` and a job-safe version
of the pose and IK sampling that uses `EntityManager`, along with a setup phase for attaching
torque components.

The Unity 7000.0.0a23 C# compiler and Entities generators compiled `SA.Reactions.Character`,
`SA.Reactions.Editor` and `SA.Reactions.Tests` with warnings treated as errors. Burst BCL emitted
a Linux AVX2 CoreCLR library for the cleanup create, update and destroy paths. A Unity Editor
test run is pending. Use the hosted project with the Reactions test assembly enabled.

```sh
SA_PROJECT=/path/to/host eng/unity.sh test SA.Reactions.Tests
```
