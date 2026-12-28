using System.Collections;
using NUnit.Framework;
using SA.Reactions;
using Unity.Entities;
using Unity.Physics;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;

namespace SA.Reactions.Samples.Tests.Editor
{
    public class DemoHostOwnership28
    {
        [UnityTest]
        public IEnumerator AdditiveKeepsTheBorrowedHostStep()
        {
            yield return new EnterPlayMode();
            yield return Probe(true);
        }

        [UnityTest]
        public IEnumerator AdditiveKeepsAnUnconfiguredHost()
        {
            yield return new EnterPlayMode();
            yield return Probe(false);
        }

        [UnityTearDown]
        public IEnumerator Finish()
        {
            if (Application.isPlaying)
                yield return new ExitPlayMode();
        }

        static IEnumerator Probe(bool borrowed)
        {
            var oldRate = Application.targetFrameRate;
            var oldSync = QualitySettings.vSyncCount;
            using var world = new World("Host-owned shared world");
            using var installed = new World.ActiveWorldScope(world);
            var manager = world.EntityManager;
            var group = world.GetOrCreateSystemManaged<FixedStepSimulationSystemGroup>();
            var sentinel = world.GetOrCreateSystem<RagdollColliderCleanupSystem>();
            group.Timestep = 1f / 60f;
            var step = PhysicsStep.Default;
            step.SolverIterationCount = 7;
            step.SubstepCount = 2;
            var borrowedEntity = borrowed ? manager.CreateSingleton(step) : Entity.Null;
            using var steps = manager.CreateEntityQuery(typeof(PhysicsStep));
            using var floors = manager.CreateEntityQuery(typeof(PhysicsCollider), typeof(RagdollRefitTag));
            var home = SceneManager.GetActiveScene();
            var scene = SceneManager.CreateScene("SA additive " + System.Guid.NewGuid().ToString("N"));
            GameObject item = null;
            try
            {
                Assert.That(SceneManager.sceneCount, Is.GreaterThan(1));
                Assert.AreNotEqual(home, scene);
                Assert.That(floors.IsEmpty, Is.True);
                Application.targetFrameRate = 47;
                QualitySettings.vSyncCount = 1;
                var rate = Application.targetFrameRate;
                var sync = QualitySettings.vSyncCount;
                item = new GameObject("SA demo in secondary scene");
                item.SetActive(false);
                SceneManager.MoveGameObjectToScene(item, scene);
                var demo = item.AddComponent<ReactionsDemo>();
                demo.Scripted = false;
                demo.WriteTelemetry = false;
                demo.HighRatePhysics = true;
                demo.DisabledSystems = new[] { typeof(RagdollColliderCleanupSystem).FullName };
                item.SetActive(true);
                for (var i = 0; i < 3; i++)
                    yield return null;
                Assert.IsTrue(item.activeInHierarchy);
                Assert.AreEqual(home, SceneManager.GetActiveScene());
                var count = steps.CalculateEntityCount();
                var iterations = count == 1 ? steps.GetSingleton<PhysicsStep>().SolverIterationCount : 0;
                var running = world.Unmanaged.ResolveSystemStateRef(sentinel).Enabled;
                var state = $"SA13 host={home.name} additive={scene.name} borrowed={borrowed} steps={count} iterations={iterations} floors={floors.CalculateEntityCount()} timestep={group.Timestep:R} cleanup={running} rate={Application.targetFrameRate} sync={QualitySettings.vSyncCount}";
                Debug.Log(state);
                Assert.AreEqual(borrowed ? 1 : 0, count, state);
                if (borrowed)
                {
                    Assert.AreEqual(borrowedEntity, steps.GetSingletonEntity());
                    Assert.AreEqual(step, manager.GetComponentData<PhysicsStep>(borrowedEntity), state);
                }
                Assert.AreEqual(0, floors.CalculateEntityCount(), state);
                Assert.AreEqual(1f / 60f, group.Timestep, state);
                Assert.IsTrue(running, state);
                Assert.AreEqual(rate, Application.targetFrameRate, state);
                Assert.AreEqual(sync, QualitySettings.vSyncCount, state);
                yield return SceneManager.UnloadSceneAsync(scene);
                Assert.IsFalse(scene.isLoaded);
                Assert.AreEqual(borrowed ? 1 : 0, steps.CalculateEntityCount());
                if (borrowed)
                    Assert.AreEqual(step, manager.GetComponentData<PhysicsStep>(borrowedEntity));
                Assert.AreEqual(0, floors.CalculateEntityCount());
                Assert.AreEqual(1f / 60f, group.Timestep);
                Assert.IsTrue(world.Unmanaged.ResolveSystemStateRef(sentinel).Enabled);
                Assert.AreEqual(rate, Application.targetFrameRate);
                Assert.AreEqual(sync, QualitySettings.vSyncCount);
            }
            finally
            {
                if (item != null)
                    item.SetActive(false);
                if (scene.isLoaded)
                    SceneManager.UnloadSceneAsync(scene);
                Application.targetFrameRate = oldRate;
                QualitySettings.vSyncCount = oldSync;
            }
        }
    }
}
