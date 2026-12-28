using NUnit.Framework;
using SA.Reactions;
using Unity.Entities;
using Unity.Physics;

namespace SA.Reactions.Samples.Tests.Editor
{
    public class ReactionsDemoLifecycleTests
    {
        [UnityEngine.TestTools.UnityTest]
        public System.Collections.IEnumerator DemoRestoresOverridesAcrossDisableWorldChangeAndSceneUnload()
        {
            yield return new UnityEngine.TestTools.EnterPlayMode();
            yield return CheckDemo();
            yield return new UnityEngine.TestTools.ExitPlayMode();
        }

        static System.Collections.IEnumerator CheckDemo()
        {
            var rate = UnityEngine.Application.targetFrameRate;
            var sync = UnityEngine.QualitySettings.vSyncCount;
            using var first = new World("Borrowed step");
            using var second = new World("Created step");
            var group = first.GetOrCreateSystemManaged<FixedStepSimulationSystemGroup>();
            var replacement = second.GetOrCreateSystemManaged<FixedStepSimulationSystemGroup>();
            group.Timestep = replacement.Timestep = 1f / 60f;
            var firstCleanup = first.GetOrCreateSystem<RagdollColliderCleanupSystem>();
            var secondCleanup = second.GetOrCreateSystem<RagdollColliderCleanupSystem>();
            var step = PhysicsStep.Default;
            step.SolverIterationCount = 3;
            var borrowed = first.EntityManager.CreateSingleton(step);
            var original = UnityEngine.SceneManagement.SceneManager.GetActiveScene();
            var scene = default(UnityEngine.SceneManagement.Scene);
            UnityEngine.GameObject host = null;
            try
            {
                using var firstScope = new World.ActiveWorldScope(first);
                host = new UnityEngine.GameObject("Demo");
                host.SetActive(false);
                Assert.AreEqual(original, host.scene);
                Assert.AreEqual(1, UnityEngine.SceneManagement.SceneManager.sceneCount);
                var demo = host.AddComponent<ReactionsDemo>();
                Assert.That(demo, Is.Not.Null);
                demo.HighRatePhysics = true;
                demo.WriteTelemetry = false;
                demo.DisabledSystems = new[] { typeof(RagdollColliderCleanupSystem).FullName };
                host.SetActive(true);
                for (var cycle = 0; cycle < 2; cycle++)
                {
                    Assert.That(group.Timestep, Is.EqualTo(1f / 480f));
                    Assert.IsFalse(first.Unmanaged.ResolveSystemStateRef(firstCleanup).Enabled);
                    Assert.AreEqual(1, Floors(first));
                    demo.enabled = false;
                    Assert.AreEqual(0, Floors(first));
                    Assert.AreEqual(step, first.EntityManager.GetComponentData<PhysicsStep>(borrowed));
                    Assert.IsTrue(first.Unmanaged.ResolveSystemStateRef(firstCleanup).Enabled);
                    Assert.AreEqual(1f / 60f, group.Timestep);
                    Assert.AreEqual(rate, UnityEngine.Application.targetFrameRate);
                    Assert.AreEqual(sync, UnityEngine.QualitySettings.vSyncCount);
                    demo.enabled = true;
                }
                using var secondScope = new World.ActiveWorldScope(second);
                host.SendMessage("Update");
                Assert.AreEqual(0, Floors(first));
                Assert.IsTrue(first.Unmanaged.ResolveSystemStateRef(firstCleanup).Enabled);
                Assert.AreEqual(1, Floors(second));
                Assert.IsFalse(second.Unmanaged.ResolveSystemStateRef(secondCleanup).Enabled);
                using var steps = second.EntityManager.CreateEntityQuery(typeof(PhysicsStep));
                Assert.AreEqual(1, steps.CalculateEntityCount());
                scene = UnityEngine.SceneManagement.SceneManager.CreateScene("SA demo lifecycle");
                UnityEngine.SceneManagement.SceneManager.MoveGameObjectToScene(host, scene);
                var unload = UnityEngine.SceneManagement.SceneManager.UnloadSceneAsync(scene);
                while (!unload.isDone)
                    yield return null;
                Assert.AreEqual(0, Floors(second));
                Assert.IsTrue(steps.IsEmpty);
                Assert.IsTrue(second.Unmanaged.ResolveSystemStateRef(secondCleanup).Enabled);
                Assert.AreEqual(1f / 60f, replacement.Timestep);
                Assert.AreEqual(rate, UnityEngine.Application.targetFrameRate);
                Assert.AreEqual(sync, UnityEngine.QualitySettings.vSyncCount);
            }
            finally
            {
                if (host != null)
                    UnityEngine.Object.DestroyImmediate(host);
                if (scene.IsValid() && scene.isLoaded)
                    UnityEngine.SceneManagement.SceneManager.UnloadSceneAsync(scene);
                UnityEngine.Application.targetFrameRate = rate;
                UnityEngine.QualitySettings.vSyncCount = sync;
            }
        }

        static int Floors(World world)
        {
            using var floors = world.EntityManager.CreateEntityQuery(typeof(RagdollRefitTag), typeof(PhysicsCollider));
            return floors.CalculateEntityCount();
        }
    }
}
