using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using NUnit.Framework;
using SA.Reactions;
using Tl;
using Tl.Gen.Tlb;
using Tl.Generated;
using Tl.Unity;
using Tl.Unity.Editor;
using TlUnityGenerated;
using Unity.Entities;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Playables;
using UnityEngine.SceneManagement;
using UnityEngine.Timeline;
using Hash128 = Unity.Entities.Hash128;
using Object = UnityEngine.Object;

namespace SA.Tl.Tests
{
    public sealed class TimelineFootIKTests
    {
        sealed class AuthoringScene : IDisposable
        {
            readonly Scene active = SceneManager.GetActiveScene();
            readonly Scene[] scenes = Enumerable.Range(0, SceneManager.sceneCount).Select(SceneManager.GetSceneAt).ToArray();
            readonly bool[] dirty;
            readonly GameObject[][] roots;
            readonly int previews = EditorSceneManager.previewSceneCount;
            readonly string folder;
            readonly Scene owned;
            readonly int group = -1;

            public AuthoringScene()
            {
                dirty = scenes.Select(scene => scene.isDirty).ToArray();
                roots = scenes.Select(scene => scene.isLoaded ? scene.GetRootGameObjects() : null).ToArray();
                var package = UnityEditor.PackageManager.PackageInfo.FindForAssembly(typeof(TimelineFootIKClip).Assembly);
                Assert.NotNull(package);
                try
                {
                    folder = AssetDatabase.GUIDToAssetPath(AssetDatabase.CreateFolder("Assets", "SAFeet" + Guid.NewGuid().ToString("N")));
                    Assert.IsNotEmpty(folder);
                    var path = folder + "/FootIK.unity";
                    Assert.IsTrue(AssetDatabase.CopyAsset(package.assetPath + "/SA.Tl.Tests/SceneGuardTemplate.unity", path));
                    owned = EditorSceneManager.OpenScene(path, OpenSceneMode.Additive);
                    Assert.That(scenes, Has.No.Member(owned));
                    Assert.AreEqual(path, owned.path);
                    Activate(owned);
                    Undo.IncrementCurrentGroup();
                    group = Undo.GetCurrentGroup();
                }
                catch
                {
                    Dispose();
                    throw;
                }
            }

            static void Activate(Scene scene)
            {
                Assert.IsTrue(scene.IsValid() && scene.isLoaded);
                if (SceneManager.GetActiveScene() != scene)
                    Assert.IsTrue(SceneManager.SetActiveScene(scene), scene.path);
                Assert.AreEqual(scene, SceneManager.GetActiveScene());
            }

            public void Dispose()
            {
                try
                {
                    if (group >= 0)
                        Undo.RevertAllDownToGroup(group);
                }
                finally
                {
                    Activate(active);
                    if (owned.IsValid() && owned.isLoaded)
                    {
                        Assert.That(scenes, Has.No.Member(owned));
                        Assert.AreEqual(folder + "/FootIK.unity", owned.path);
                        Assert.IsTrue(EditorSceneManager.CloseScene(owned, true));
                    }
                    if (!string.IsNullOrEmpty(folder) && AssetDatabase.IsValidFolder(folder))
                        Assert.IsTrue(AssetDatabase.DeleteAsset(folder));
                    Assert.AreEqual(scenes.Length, SceneManager.sceneCount);
                    Assert.AreEqual(previews, EditorSceneManager.previewSceneCount);
                    Assert.AreEqual(active, SceneManager.GetActiveScene());
                    for (var i = 0; i < scenes.Length; i++)
                    {
                        var scene = SceneManager.GetSceneAt(i);
                        Assert.AreEqual(scenes[i], scene);
                        Assert.AreEqual(dirty[i], scene.isDirty);
                        Assert.AreEqual(roots[i] != null, scene.isLoaded);
                        if (scene.isLoaded)
                            CollectionAssert.AreEqual(roots[i], scene.GetRootGameObjects());
                    }
                }
            }
        }

        [Test]
        public void InterruptedAuthoringPreservesThePreviousDirtySceneAndUndoEntry()
        {
            using var previous = new AuthoringScene();
            var scene = SceneManager.GetActiveScene();
            var sentinel = new GameObject("Prior action");
            Undo.IncrementCurrentGroup();
            var checkpoint = Undo.GetCurrentGroup();
            Undo.AddComponent<RigAuthoring>(sentinel);
            Assert.IsTrue(scene.isDirty);
            Assert.Throws<InvalidOperationException>(() =>
            {
                using var interrupted = new AuthoringScene();
                var actor = new GameObject("Receiver");
                Undo.AddComponent<LegIKAuthoring>(actor);
                throw new InvalidOperationException("Interrupted");
            });
            Assert.AreEqual(scene, SceneManager.GetActiveScene());
            Assert.IsTrue(scene.isDirty);
            Assert.IsNotNull(sentinel.GetComponent<RigAuthoring>());
            Undo.RevertAllDownToGroup(checkpoint);
            Assert.IsNull(sentinel.GetComponent<RigAuthoring>());
        }

        [Test]
        public void FootTrackAuthorsOnTheBoundActorAndExportsEveryField()
        {
            using var authoring = new AuthoringScene();
            var timeline = ScriptableObject.CreateInstance<TimelineAsset>();
            var host = new GameObject("Owner");
            var actor = new GameObject("Feet");
            var folder = Path.Combine(Path.GetTempPath(), "sa-feet-" + Guid.NewGuid().ToString("N"));
            try
            {
                timeline.name = "PlantFeet";
                var type = TypeCache.GetTypesDerivedFrom<TlMenuTrack>().Single(candidate => candidate.Name == "SA_Tl_TimelineFootIKClip_TlMenu");
                var stub = timeline.CreateTrack(type, null, "Feet");
                new TlMenuTrackEditor().OnCreate(stub, null);
                var track = (TlTrack)timeline.GetRootTracks().Single();
                var item = track.CreateClip<TlClip>();
                item.duration = 1;
                var clip = (SA_Tl_TimelineFootIKClip_TlData)((TlClip)item.asset).Data;
                Assert.AreEqual("SA/Foot IK Weight", clip.MenuName);
                Assert.AreEqual(1f, clip.Weight);
                clip.Weight = 0.625f;
                clip.WeightCurve = AnimationCurve.Linear(0, 0, 1, 1);
                clip.UseWeightCurve = true;
                Assert.AreEqual(0.3125f, TimelineFootIKTrack.SampleOf(clip.ToClip(), 0.5f), 1e-5f);

                var director = host.AddComponent<PlayableDirector>();
                director.playableAsset = timeline;
                Assert.AreSame(host, TlTrack.TargetOf(director, track));
                director.SetGenericBinding(track, actor);
                Assert.AreSame(actor, TlTrack.TargetOf(director, track));
                var names = TlExport.ExportJson(new[] { director }, folder);
                var actorName = names.Single(name => name.Contains("__tl_actor"));
                var json = File.ReadAllText(Path.Combine(folder, actorName + ".json"));
                StringAssert.Contains(nameof(TimelineFootIKClip), json);
                StringAssert.Contains("0.625", json);
                StringAssert.Contains(nameof(TimelineFootIKClip.WeightCurve), json);
                StringAssert.Contains(nameof(TimelineFootIKClip.UseWeightCurve), json);
                actor.SetActive(false);
                Assert.IsNull(TlTrack.TargetOf(director, track));
                Object.DestroyImmediate(actor);
                Assert.IsNull(TlTrack.TargetOf(director, track));
                director.ClearGenericBinding(track);
                Assert.AreSame(host, TlTrack.TargetOf(director, track));
            }
            finally
            {
                if (Directory.Exists(folder))
                    Directory.Delete(folder, true);
                if (actor != null)
                    Object.DestroyImmediate(actor);
                Object.DestroyImmediate(host);
                Object.DestroyImmediate(timeline);
            }
        }

        [Test]
        public void TheInspectorOffersLegIKOnlyOnTheBoundRigThatStillNeedsIt()
        {
            using var authoring = new AuthoringScene();
            var timeline = ScriptableObject.CreateInstance<TimelineAsset>();
            var host = new GameObject("Director");
            var actor = new GameObject("Receiver");
            try
            {
                var director = host.AddComponent<PlayableDirector>();
                director.playableAsset = timeline;
                var rig = actor.AddComponent<RigAuthoring>();
                var track = timeline.CreateTrack<TlTrack>(null, "Plant feet");
                track.Template = new SA_Tl_TimelineFootIKClip_TlData();
                track.CreateClip<TlClip>().duration = 1;
                director.SetGenericBinding(track, actor);
                var problem = TlTargetTrackEditor.Problem(director, track, out var missing);
                Assert.That(problem, Does.Contain(actor.name).And.Contain(track.name));
                Assert.AreEqual(typeof(LegIKAuthoring), missing);
                Assert.IsNull(host.GetComponent<LegIKAuthoring>());
                actor.SetActive(false);
                Assert.IsNotNull(TlTargetTrackEditor.Problem(director, track, out var inactive));
                Assert.IsNull(inactive);
                actor.SetActive(true);
                rig.FootIK = true;
                Assert.IsNull(TlTargetTrackEditor.Problem(director, track, out _));
                Assert.IsNull(actor.GetComponent<LegIKAuthoring>());
                rig.FootIK = false;
                Undo.IncrementCurrentGroup();
                var group = Undo.GetCurrentGroup();
                try
                {
                    var existing = (LegIKAuthoring)Undo.AddComponent(actor, missing);
                    existing.StartEnabled = false;
                    existing.Weight = 0.42f;
                    Assert.IsNull(TlTargetTrackEditor.Problem(director, track, out _));
                    Assert.IsFalse(existing.StartEnabled);
                    Assert.AreEqual(0.42f, existing.Weight);
                }
                finally
                {
                    Undo.RevertAllDownToGroup(group);
                }
                Assert.IsNull(actor.GetComponent<LegIKAuthoring>());
                Assert.AreSame(actor, TlTrack.TargetOf(director, track));
                Assert.IsNull(host.GetComponent<LegIKAuthoring>());
            }
            finally
            {
                Object.DestroyImmediate(actor);
                Object.DestroyImmediate(host);
                Object.DestroyImmediate(timeline);
            }
        }

        [TestCase(24u)]
        [TestCase(120u)]
        public void BakedCurveSeeksAreIndependentAndClipExitRestoresEveryActor(uint rate)
        {
            using var world = new World("Timeline Foot IK");
            var manager = world.EntityManager;
            var library = new TlLibrary(LibrarySettings.Default);
            var blobs = new List<BlobAssetReference<TlTimelineBlob>>();
            try
            {
                var baked = new TypedTimeline { Name = "PlantFeet", Duration = 48 };
                var track = new TypedTrack { Type = typeof(TlNoSettings<TimelineFootIKClip>) };
                var curve = new TimelineFootIKClip { Weight = 0.8f, UseWeightCurve = true };
                for (var i = 0; i < TlCurve.Samples; i++)
                    curve.WeightCurve[i] = i / (TlCurve.Samples - 1f);
                var data = new byte[TlClipBytes.SizeOf<TimelineFootIKClip>()];
                TlClipBytes.Write(curve, data, 0);
                track.Clips.Add(new TypedClip { Type = typeof(TimelineFootIKClip), Start = 0, End = 40, Data = data });
                baked.Tracks.Add(track);
                var catalog = LibraryBake.Kinds(new[] { typeof(TimelineFootIKKind).Assembly });
                var manifest = LibraryBake.Manifest(Array.Empty<string>(), Array.Empty<string>(), rate);
                var bytes = LibraryBake.BakeTyped(baked, manifest);
                blobs.Add(TlTimelineBlobs.Create(new Hash128(4, 0, 0, 1), rate, baked.Name, bytes,
                    LibraryBake.KindPayload(baked.Name, bytes, catalog), null, null, null));
                var errors = new List<string>();
                Assert.That(library.Add(blobs, errors), Is.True, string.Join("\n", errors));
                var clock = library.Publish(manager);
                var reach = world.CreateSystem<TlKindReachSystem>();
                var tick = world.CreateSystem<TimelineKindTickSystem>();
                var sample = world.CreateSystem<TlKindSystem<TlAuto_SA_Tl_FootIK_Jobs>>();
                var apply = world.CreateSystem<TimelineFootIKSystem>();

                Entity Actor(float prior)
                {
                    var types = new List<ComponentType>(TimelineFootIKKindKind.Types)
                    {
                        typeof(global::Tl.Unity.Playback), typeof(TimelineRequest), typeof(TimelinePlaying),
                        typeof(TimelineFootIKState), typeof(LegIK)
                    };
                    var actor = manager.CreateEntity(types.ToArray());
                    manager.SetComponentEnabled<TimelinePlaying>(actor, false);
                    TimelineFootIKKindKind.Init(manager, actor);
                    manager.SetComponentData(actor, new LegIK { Weight = prior });
                    return actor;
                }

                void Step()
                {
                    manager.SetComponentData(clock, new TimelineStep { Forward = true });
                    reach.Update(world.Unmanaged);
                    tick.Update(world.Unmanaged);
                    sample.Update(world.Unmanaged);
                    apply.Update(world.Unmanaged);
                    manager.CompleteAllTrackedJobs();
                }

                var a = Actor(0.7f);
                var b = Actor(0.3f);
                var spectator = manager.CreateEntity(typeof(LegIK));
                manager.SetComponentData(spectator, new LegIK { Weight = 0.41f });
                manager.GetBuffer<TimelineRequest>(a).Add(TimelineRequest.Start(0, 1));
                manager.GetBuffer<TimelineRequest>(b).Add(TimelineRequest.Start(0, 1, 10));
                Step();
                Assert.AreEqual(0f, manager.GetComponentData<LegIK>(a).Weight, 1e-5f);
                Assert.AreEqual(0.2f, manager.GetComponentData<LegIK>(b).Weight, 1e-5f);
                foreach (var time in new ushort[] { 30, 5, 30, 30, 5, 20 })
                {
                    manager.GetBuffer<TimelineRequest>(a).Add(TimelineRequest.Seek(0, 1, time));
                    Step();
                    Assert.AreEqual(time * 0.02f, manager.GetComponentData<LegIK>(a).Weight, 1e-5f);
                    Assert.AreEqual(0.41f, manager.GetComponentData<LegIK>(spectator).Weight);
                }
                manager.GetBuffer<TimelineRequest>(a).Add(TimelineRequest.Stop(0, 1));
                Step();
                Assert.AreEqual(0.7f, manager.GetComponentData<LegIK>(a).Weight);
                Assert.Greater(manager.GetComponentData<LegIK>(b).Weight, 0.3f);
                manager.DestroyEntity(a);
                var replacement = manager.CreateEntity(typeof(LegIK));
                manager.SetComponentData(replacement, new LegIK { Weight = 0.57f });
                for (var i = 0; i < 48; i++)
                    Step();
                Assert.AreEqual(0.3f, manager.GetComponentData<LegIK>(b).Weight);
                Assert.AreEqual(0.57f, manager.GetComponentData<LegIK>(replacement).Weight);
            }
            finally
            {
                manager.CompleteAllTrackedJobs();
                foreach (var blob in blobs)
                    if (blob.IsCreated)
                        blob.Dispose();
                library.Dispose();
            }
        }

        [Test]
        public void ActorDisableAndPlayerRemovalReleaseWithoutChangingTheNextOwner()
        {
            using var world = new World("Foot IK target lifetime");
            var manager = world.EntityManager;
            var apply = world.CreateSystem<TimelineFootIKSystem>();
            var actor = manager.CreateEntity(typeof(TimelineFootIKState), typeof(LegIK), typeof(global::Tl.Unity.Playback));
            manager.SetComponentData(actor, new LegIK { Weight = 0.82f });
            var missing = manager.CreateEntity(typeof(TimelineFootIKState), typeof(global::Tl.Unity.Playback));
            var sample = default(TimelineFootIKState);
            TimelineFootIKKind.Apply(0.46f, ref sample);
            manager.SetComponentData(actor, sample);
            manager.SetComponentData(missing, sample);
            apply.Update(world.Unmanaged);
            Assert.AreEqual(0.46f, manager.GetComponentData<LegIK>(actor).Weight);
            Assert.IsFalse(manager.HasComponent<LegIK>(missing));
            manager.AddComponent<Disabled>(actor);
            apply.Update(world.Unmanaged);
            Assert.AreEqual(0.82f, manager.GetComponentData<LegIK>(actor).Weight);
            manager.RemoveComponent<Disabled>(actor);
            apply.Update(world.Unmanaged);
            Assert.AreEqual(0.82f, manager.GetComponentData<LegIK>(actor).Weight);
            sample = manager.GetComponentData<TimelineFootIKState>(actor);
            TimelineFootIKKind.Apply(0.3f, ref sample);
            manager.SetComponentData(actor, sample);
            apply.Update(world.Unmanaged);
            Assert.AreEqual(0.3f, manager.GetComponentData<LegIK>(actor).Weight);
            manager.RemoveComponent<global::Tl.Unity.Playback>(actor);
            apply.Update(world.Unmanaged);
            Assert.AreEqual(0.82f, manager.GetComponentData<LegIK>(actor).Weight);
            manager.DestroyEntity(actor);
            var replacement = manager.CreateEntity(typeof(LegIK));
            manager.SetComponentData(replacement, new LegIK { Weight = 0.56f });
            apply.Update(world.Unmanaged);
            Assert.AreEqual(0.56f, manager.GetComponentData<LegIK>(replacement).Weight);
        }

        [Test]
        public void ZeroWeightReleasesOnlyPlantingAndIdleRespectsAChangedOwner()
        {
            using var world = new World("Foot IK ownership");
            var manager = world.EntityManager;
            var apply = world.CreateSystem<TimelineFootIKSystem>();
            var actor = manager.CreateEntity(typeof(TimelineFootIKState), typeof(LegIK), typeof(global::Tl.Unity.Playback));
            manager.SetComponentData(actor, new LegIK { Weight = 0.7f, GroundMask = 12, BodyScale = 1.5f });
            var state = default(TimelineFootIKState);
            TimelineFootIKKind.Apply(0f, ref state);
            manager.SetComponentData(actor, state);
            apply.Update(world.Unmanaged);
            Assert.AreEqual(0f, manager.GetComponentData<LegIK>(actor).Weight);
            Assert.IsTrue(manager.IsComponentEnabled<LegIK>(actor));
            manager.SetComponentEnabled<LegIK>(actor, false);
            apply.Update(world.Unmanaged);
            Assert.IsFalse(manager.IsComponentEnabled<LegIK>(actor));
            Assert.AreEqual(0.7f, manager.GetComponentData<LegIK>(actor).Weight);
            manager.SetComponentEnabled<LegIK>(actor, true);
            apply.Update(world.Unmanaged);
            Assert.AreEqual(0.7f, manager.GetComponentData<LegIK>(actor).Weight);
            state = manager.GetComponentData<TimelineFootIKState>(actor);
            TimelineFootIKKind.Apply(0.25f, ref state);
            manager.SetComponentData(actor, state);
            apply.Update(world.Unmanaged);
            var leg = manager.GetComponentData<LegIK>(actor);
            leg.Weight = 0.4f;
            manager.SetComponentData(actor, leg);
            state = manager.GetComponentData<TimelineFootIKState>(actor);
            TimelineFootIKKind.Idle(ref state);
            manager.SetComponentData(actor, state);
            apply.Update(world.Unmanaged);
            leg = manager.GetComponentData<LegIK>(actor);
            Assert.AreEqual(0.4f, leg.Weight);
            Assert.AreEqual(12u, leg.GroundMask);
            Assert.AreEqual(1.5f, leg.BodyScale);
        }
    }
}
