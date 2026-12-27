using NUnit.Framework;
using SA.Animation;
using SA.Editor;
using SA.Inbetween.Clips.Editor;
using SA.Motion.Numerics;
using Unity.Collections;
using Unity.Core;
using Unity.Entities;
using Unity.Transforms;
using UnityEngine;
using Pose = SA.Motion.Numerics.Pose;
using Quaternion = SA.Motion.Numerics.Quaternion;

namespace SA.Inbetween.Clips.Tests
{
    public class SaClipRuntimeTests
    {
        World world;
        Entity entity;
        BlobAssetReference<SharedClipData> seed;
        BlobAssetReference<SharedRetargetData> table;
        BlobAssetReference<RigBlob> rigBlob;

        [SetUp]
        public void SetUp()
        {
            world = new World("SaClipRuntimeTests");
            var manager = world.EntityManager;
            entity = manager.CreateEntity();
            manager.AddBuffer<SharedClipAsset>(entity);
            manager.AddBuffer<SharedContribution>(entity);
        }

        [TearDown]
        public void TearDown()
        {
            if (world.IsCreated) world.Dispose();
            if (rigBlob.IsCreated) rigBlob.Dispose();
            if (table.IsCreated) table.Dispose();
            if (seed.IsCreated) seed.Dispose();
        }

        [Test]
        public void RejectsEmptyBytes()
        {
            Assert.IsFalse(SaClipRuntime.TryAttach(world.EntityManager, entity, new byte[0], true, out var handle, out var error));
            Assert.IsFalse(handle.IsValid);
            StringAssert.Contains("no data", error);
        }

        [Test]
        public void RejectsAnEntityWithoutClipsToTakeTheFamilyFrom()
        {
            Assert.IsFalse(SaClipRuntime.TryAttach(world.EntityManager, entity, new byte[] { 1, 2, 3 }, true, out _, out var error));
            StringAssert.Contains("no clips", error);
        }

        [Test]
        public void RejectsANonCharacterEntity()
        {
            var bare = world.EntityManager.CreateEntity();
            Assert.IsFalse(SaClipRuntime.TryAttach(world.EntityManager, bare, new byte[] { 1 }, true, out _, out var error));
            StringAssert.Contains("not a shared-family character", error);
        }

        [Test]
        public void RejectsGarbageAsAClipWithoutThrowing()
        {
            var builder = new BlobBuilder(Allocator.Temp);
            ref var root = ref builder.ConstructRoot<SharedClipData>();
            root.Family = new AssetId(1, 2, 3, 4);
            seed = builder.CreateBlobAssetReference<SharedClipData>(Allocator.Persistent);
            builder.Dispose();
            world.EntityManager.GetBuffer<SharedClipAsset>(entity).Add(new SharedClipAsset { Value = seed });
            Assert.IsFalse(SaClipRuntime.TryAttach(world.EntityManager, entity, new byte[] { 9, 9, 9, 9 }, true, out var handle, out var error));
            Assert.IsFalse(handle.IsValid);
            StringAssert.Contains("rejected", error);
            Assert.AreEqual(1, world.EntityManager.GetBuffer<SharedClipAsset>(entity).Length);
        }

        static byte[] EncodeClip(float bend = 0f)
        {
            ulong a, b, c, d;
            Assert.IsTrue(SharedFamilyBake.FamilyId(out a, out b, out c, out d));
            var family = new AssetId(a, b, c, d);
            var parents = new int[CanonicalHumanoid.BoneCount];
            var reference = new Pose[CanonicalHumanoid.BoneCount];
            Assert.AreEqual(AnimationError.None, CanonicalHumanoid.WriteReference(parents, reference));
            const int frames = 4;
            var samples = new Pose[frames * CanonicalHumanoid.BoneCount];
            var spine = reference[3];
            spine.Rotation = Quaternion.Normalize(Quaternion.Multiply(spine.Rotation, Quaternion.AxisAngle(new Float3(0, 1, 0), bend)));
            for (var f = 0; f < frames; f++)
            {
                for (var i = 0; i < CanonicalHumanoid.BoneCount; i++)
                    samples[f * CanonicalHumanoid.BoneCount + i] = reference[i];
                samples[f * CanonicalHumanoid.BoneCount + 3] = spine;
            }
            var root = new SA.Animation.RigidPose[frames];
            for (var f = 0; f < frames; f++)
                root[f] = SA.Animation.RigidPose.Identity;
            var error = SA.Animation.Content.SharedClipEncoder.Encode(family, parents, reference, samples, frames, 0.1, false,
                SA.Animation.Content.RootPolicy.Planar, root, System.ReadOnlySpan<SA.Motion.Numerics.Pose>.Empty, new float[frames * 4],
                new SA.Animation.PoseMarker[0], true, SA.Animation.Content.CompressionLimits.Default, out var bytes, out _);
            Assert.AreEqual(AnimationError.None, error);
            return bytes;
        }

        byte[] InstallSeed()
        {
            var bytes = EncodeClip();
            seed = SharedFamilyBake.MakeClipBlob(bytes, 0.1, 4, true);
            world.EntityManager.GetBuffer<SharedClipAsset>(entity).Add(new SharedClipAsset { Value = seed });
            return bytes;
        }

        [Test]
        public void AcceptsAnEncodedClipAndDetachRestoresTheBuffers()
        {
            var bytes = InstallSeed();
            var manager = world.EntityManager;
            Assert.IsTrue(SaClipRuntime.TryAttach(manager, entity, bytes, true, out var handle, out var error), error);
            Assert.AreEqual(1, handle.Slot);
            var contributions = manager.GetBuffer<SharedContribution>(entity);
            Assert.AreEqual(1, contributions.Length);
            Assert.AreEqual(1f, contributions[0].Weight);
            Assert.AreEqual(1, contributions[0].Clip);
            SaClipRuntime.Detach(manager, entity, handle);
            Assert.AreEqual(1, manager.GetBuffer<SharedClipAsset>(entity).Length);
            Assert.AreEqual(0, manager.GetBuffer<SharedContribution>(entity).Length);
        }

        [Test]
        public void AClipFromAnotherFamilyIsRejected()
        {
            var bytes = EncodeClip();
            var builder = new BlobBuilder(Allocator.Temp);
            ref var root = ref builder.ConstructRoot<SharedClipData>();
            root.Family = new AssetId(7, 7, 7, 7);
            seed = builder.CreateBlobAssetReference<SharedClipData>(Allocator.Persistent);
            builder.Dispose();
            world.EntityManager.GetBuffer<SharedClipAsset>(entity).Add(new SharedClipAsset { Value = seed });
            Assert.IsFalse(SaClipRuntime.TryAttach(world.EntityManager, entity, bytes, true, out _, out var error));
            StringAssert.Contains("rejected", error);
        }

        [Test]
        public void DetachingAnEarlierClipFreesItAndKeepsLaterClipsInPlace()
        {
            var bytes = InstallSeed();
            var manager = world.EntityManager;
            Assert.IsTrue(SaClipRuntime.TryAttach(manager, entity, bytes, true, out var first, out var error), error);
            Assert.IsTrue(SaClipRuntime.TryAttach(manager, entity, bytes, true, out var second, out error), error);
            Assert.AreEqual(1, first.Slot);
            Assert.AreEqual(2, second.Slot);
            var freed = manager.GetBuffer<SharedClipAsset>(entity)[first.Slot].Value;
            SaClipRuntime.Detach(manager, entity, first);
            var clips = manager.GetBuffer<SharedClipAsset>(entity);
            Assert.AreEqual(3, clips.Length);
            Assert.IsFalse(clips[first.Slot].Value.IsCreated);
            Assert.IsTrue(clips[second.Slot].Value.IsCreated);
            Assert.Throws<System.InvalidOperationException>(() => Touch(freed));
            var contributions = manager.GetBuffer<SharedContribution>(entity);
            Assert.AreEqual(1, contributions.Length);
            Assert.AreEqual(second.Slot, contributions[0].Clip);
            Assert.IsTrue(SaClipRuntime.TryAttach(manager, entity, bytes, true, out var reused, out error), error);
            Assert.AreEqual(first.Slot, reused.Slot);
            SaClipRuntime.Detach(manager, entity, second);
            Assert.AreEqual(2, manager.GetBuffer<SharedClipAsset>(entity).Length);
            SaClipRuntime.Detach(manager, entity, reused);
            SaClipRuntime.Detach(manager, entity, reused);
            Assert.AreEqual(1, manager.GetBuffer<SharedClipAsset>(entity).Length);
            Assert.AreEqual(0, manager.GetBuffer<SharedContribution>(entity).Length);
        }

        [TestCase(false)]
        [TestCase(true)]
        public void StaleHandleCannotChangeOrDetachAReplacement(bool keepLaterSlot)
        {
            var bytes = InstallSeed();
            var manager = world.EntityManager;
            Assert.IsTrue(SaClipRuntime.TryAttach(manager, entity, bytes, true, out var first, out var error), error);
            if (keepLaterSlot)
                Assert.IsTrue(SaClipRuntime.TryAttach(manager, entity, bytes, true, out _, out error), error);
            SaClipRuntime.Detach(manager, entity, first);
            Assert.IsTrue(SaClipRuntime.TryAttach(manager, entity, bytes, true, out var replacement, out error), error);
            Assert.AreEqual(first.Slot, replacement.Slot);
            Assert.AreNotEqual(first.Generation, replacement.Generation);

            var blob = manager.GetBuffer<SharedClipAsset>(entity)[replacement.Slot].Value;
            SaClipRuntime.SetSpeed(manager, entity, first, 3f);
            SaClipRuntime.Detach(manager, entity, first);

            Assert.AreEqual(blob, manager.GetBuffer<SharedClipAsset>(entity)[replacement.Slot].Value);
            Assert.AreEqual(0.1, Touch(blob));
            var contributions = manager.GetBuffer<SharedContribution>(entity);
            var active = contributions[contributions.Length - 1];
            Assert.AreEqual(replacement.Slot, active.Clip);
            Assert.AreEqual(1f, active.Weight);
            Assert.AreEqual(1f, active.Speed);
        }

        [TestCase(false, FrameAction.Transitioned)]
        [TestCase(true, FrameAction.Sought)]
        public void ReusingTheActiveSlotBeforeTheNextTickHonorsTheRequestedStart(bool startExactly, FrameAction action)
        {
            var bytes = InstallSeed();
            AddPlaybackRig();
            var manager = world.EntityManager;
            var system = world.GetOrCreateSystemManaged<SharedFamilySystem>();
            Assert.IsTrue(SaClipRuntime.TryAttach(manager, entity, bytes, true, out var first, out var error), error);
            world.SetTime(new TimeData(1.0 / 60.0, 1f / 60f));
            system.Update();
            Assert.AreEqual(FrameAction.Initialized.ToString(), SharedFamilySystem.LastAction);

            SaClipRuntime.Detach(manager, entity, first);
            Assert.IsTrue(SaClipRuntime.TryAttach(manager, entity, EncodeClip(0.5f), true, startExactly, out var replacement, out error), error);
            Assert.AreEqual(first.Slot, replacement.Slot);
            world.SetTime(new TimeData(2.0 / 60.0, startExactly ? 0f : 1f / 60f));
            system.Update();
            Assert.AreEqual(action.ToString(), SharedFamilySystem.LastAction, SharedFamilySystem.LastWarning);
            if (startExactly)
                Assert.AreEqual(0.0, manager.GetBuffer<SharedContribution>(entity)[0].Sample, 1e-7);
        }

        void AddPlaybackRig()
        {
            var parents = new[] { -1, 0, 1, 2, 1, 4, 5 };
            var roles = new[] { 0, 1, 2, 3, 48, 49, 50 };
            var canonical = SharedFamilyBake.CanonicalReferencePoses();
            var calibration = System.Array.ConvertAll(roles, role => canonical[role]);
            Assert.IsTrue(SharedFamilyBake.CompileTableBytes(parents, calibration, roles, 1, 1, 1f, out var bytes, out var error), error);
            table = SharedFamilyBake.MakeTableBlob(bytes, parents, calibration, out error);
            Assert.IsTrue(table.IsCreated, error);
            using var builder = new BlobBuilder(Allocator.Temp);
            ref var root = ref builder.ConstructRoot<RigBlob>();
            var bones = builder.Allocate(ref root.Bones, parents.Length);
            for (var i = 0; i < bones.Length; i++)
                bones[i] = new Bone { Parent = parents[i], Rest = BonePose.Identity };
            rigBlob = builder.CreateBlobAssetReference<RigBlob>(Allocator.Persistent);
            var manager = world.EntityManager;
            manager.AddComponentData(entity, new Rig { Value = rigBlob });
            manager.AddComponent<SharedTimeline>(entity);
            manager.AddComponentData(entity, new SharedRetarget { Value = table });
            manager.AddComponentData(entity, new SharedClock { Transition = 0.2f });
            manager.AddBuffer<BoneEntity>(entity);
            for (var i = 0; i < parents.Length; i++)
            {
                var bone = manager.CreateEntity(typeof(LocalTransform));
                manager.SetComponentData(bone, LocalTransform.Identity);
                manager.GetBuffer<BoneEntity>(entity).Add(new BoneEntity { Value = bone });
            }
        }

        [TestCase(0.14f, 2f, 1, 0.08)]
        [TestCase(0.25f, 1f, 2, 0.05)]
        [TestCase(0.25f, 2f, 2, 0.10)]
        public void ChainOverrunSamplesOnlyTheSurvivingPieceAfterTheClockTick(float delta, float speed, int expected, double sample)
        {
            var asset = ScriptableObject.CreateInstance<SaClipAsset>();
            var chain = ScriptableObject.CreateInstance<SaChainAsset>();
            var host = new GameObject("Overrun") { hideFlags = HideFlags.HideAndDontSave };
            using var activeWorld = new World.ActiveWorldScope(world);
            try
            {
                asset.Bytes = InstallSeed();
                AddPlaybackRig();
                var manager = world.EntityManager;
                var system = world.GetOrCreateSystemManaged<SharedFamilySystem>();
                for (var i = 0; i < 3; i++)
                    chain.Pieces.Add(new ChainPiece { Name = "Block " + i, Start = i * 0.1f, Duration = 0.1f, Clip = asset, Speed = speed });
                var player = host.AddComponent<SaChainPlayer>();
                player.Chain = chain;
                player.Playback = ChainPlayback.PieceByPiece;
                player.Loop = false;
                player.Play();
                player.Tick(0f);
                world.SetTime(new TimeData(1.0, 0.016f));
                system.Update();
                player.Tick(delta);
                world.SetTime(new TimeData(1.0 + delta, 0.016f));
                system.Update();
                Assert.AreEqual(expected, player.Piece, player.Status);
                Assert.AreEqual(sample, manager.GetBuffer<SharedContribution>(entity)[0].Sample, 1e-6, SharedFamilySystem.LastWarning);
                player.Tick(0.4f);
                Assert.AreEqual(-1, player.Piece);
                Assert.IsFalse(player.IsPlaying);
                StringAssert.StartsWith("Finished", player.Status);
                Assert.AreEqual(1, manager.GetBuffer<SharedClipAsset>(entity).Length);

                player.Loop = true;
                player.Play();
                player.Tick(0f);
                player.Tick(0.72f);
                world.SetTime(new TimeData(2.0, 0.02f));
                system.Update();
                Assert.AreEqual(1, player.Piece);
                Assert.AreEqual(0.02 * speed, manager.GetBuffer<SharedContribution>(entity)[0].Sample, 1e-6);
                world.SetTime(new TimeData(2.01, 0.01f));
                system.Update();
                Assert.AreEqual(0.03 * speed, manager.GetBuffer<SharedContribution>(entity)[0].Sample, 1e-6);
                player.Stop();
                Assert.AreEqual(0, manager.GetBuffer<SharedContribution>(entity).Length);
            }
            finally
            {
                Object.DestroyImmediate(host);
                Object.DestroyImmediate(chain);
                Object.DestroyImmediate(asset);
            }
        }

        [Test]
        public void ChainChangesReleaseTheOldClipBeforeRestartOrStop()
        {
            var asset = ScriptableObject.CreateInstance<SaClipAsset>();
            var chain = ScriptableObject.CreateInstance<SaChainAsset>();
            var shorter = ScriptableObject.CreateInstance<SaChainAsset>();
            var host = new GameObject("Chain change") { hideFlags = HideFlags.HideAndDontSave };
            using var activeWorld = new World.ActiveWorldScope(world);
            try
            {
                asset.Bytes = InstallSeed();
                chain.Whole = asset;
                var block = new ChainPiece { Clip = asset, Name = "Block", Duration = 10f, Speed = 1f };
                chain.Pieces.Add(block);
                chain.Pieces.Add(block);
                shorter.Pieces.Add(block);
                var player = host.AddComponent<SaChainPlayer>();
                player.Chain = chain;
                player.Play();
                player.Update();
                var manager = world.EntityManager;
                var whole = manager.GetBuffer<SharedClipAsset>(entity)[1].Value;
                var wholeGeneration = manager.GetBuffer<SaClipSlot>(entity)[1].Generation;
                player.Playback = ChainPlayback.PieceByPiece;
                Assert.IsTrue(player.PrepareTick(0f));
                Assert.IsFalse(player.IsPlaying);
                Assert.AreEqual(1, manager.GetBuffer<SharedClipAsset>(entity).Length);
                Assert.AreEqual(0, manager.GetBuffer<SharedContribution>(entity).Length);
                Assert.IsFalse(manager.GetBuffer<SaClipSlot>(entity)[1].Blob.IsCreated);
                Assert.Throws<System.InvalidOperationException>(() => Touch(whole));
                player.StartWhenReady();
                Assert.AreEqual(wholeGeneration + 1, manager.GetBuffer<SaClipSlot>(entity)[1].Generation);
                Assert.AreEqual(1, manager.GetBuffer<SharedContribution>(entity).Length);
                Assert.AreEqual("Playing Block", player.Status);
                player.Playback = ChainPlayback.Whole;
                player.Update();
                Assert.IsTrue(player.IsPlaying, player.Status);
                Assert.AreEqual(1, manager.GetBuffer<SharedClipAsset>(entity)[1].Value.Value.Loop);
                block.Duration = 0.01f;
                chain.Pieces[0] = block;
                player.Playback = ChainPlayback.PieceByPiece;
                player.Update();
                player.Tick(0.015f);
                Assert.AreEqual(1, player.Piece);
                var second = manager.GetBuffer<SharedClipAsset>(entity)[1].Value;
                var secondGeneration = manager.GetBuffer<SaClipSlot>(entity)[1].Generation;
                player.Chain = shorter;
                Assert.IsTrue(player.PrepareTick(0f));
                Assert.IsFalse(player.IsPlaying);
                Assert.AreEqual(1, manager.GetBuffer<SharedClipAsset>(entity).Length);
                Assert.AreEqual(0, manager.GetBuffer<SharedContribution>(entity).Length);
                Assert.IsFalse(manager.GetBuffer<SaClipSlot>(entity)[1].Blob.IsCreated);
                Assert.Throws<System.InvalidOperationException>(() => Touch(second));
                player.StartWhenReady();
                Assert.AreEqual(secondGeneration + 1, manager.GetBuffer<SaClipSlot>(entity)[1].Generation);
                Assert.AreEqual(1, manager.GetBuffer<SharedContribution>(entity).Length);
                Assert.AreEqual(0, player.Piece);
                Assert.IsTrue(player.IsPlaying, player.Status);
                var removed = manager.GetBuffer<SharedClipAsset>(entity)[1].Value;
                shorter.Pieces.Clear();
                player.Update();
                Assert.Throws<System.InvalidOperationException>(() => Touch(removed));
                Assert.IsFalse(player.IsPlaying);
                Assert.AreEqual(-1, player.Piece);
                StringAssert.Contains("No chain", player.Status);
                player.Chain = chain;
                player.Update();
                Assert.IsTrue(player.IsPlaying, player.Status);
                player.Chain = null;
                player.Update();
                Assert.IsFalse(player.IsPlaying);
                StringAssert.Contains("No chain", player.Status);
                Assert.AreEqual(1, manager.GetBuffer<SharedClipAsset>(entity).Length);
                Assert.AreEqual(0, manager.GetBuffer<SharedContribution>(entity).Length);
            }
            finally
            {
                Object.DestroyImmediate(host);
                Object.DestroyImmediate(shorter);
                Object.DestroyImmediate(chain);
                Object.DestroyImmediate(asset);
            }
        }

        [TestCase(false)]
        [TestCase(true)]
        public void UnloadingTheCharacterReleasesTheBlobAndStopsThePlayer(bool chainPlayback)
        {
            var asset = ScriptableObject.CreateInstance<SaClipAsset>();
            var chain = ScriptableObject.CreateInstance<SaChainAsset>();
            var playerObject = new GameObject("Unload test") { hideFlags = HideFlags.HideAndDontSave };
            using var activeWorld = new World.ActiveWorldScope(world);
            try
            {
                asset.Bytes = InstallSeed();
                System.Action update;
                System.Func<bool> isPlaying;
                System.Func<string> status;
                if (chainPlayback)
                {
                    var chainPlayer = playerObject.AddComponent<SaChainPlayer>();
                    chain.Whole = asset;
                    chainPlayer.Chain = chain;
                    chainPlayer.Play();
                    update = chainPlayer.Update;
                    isPlaying = () => chainPlayer.IsPlaying;
                    status = () => chainPlayer.Status;
                }
                else
                {
                    var clipPlayer = playerObject.AddComponent<SaClipPlayer>();
                    clipPlayer.Clip = asset;
                    clipPlayer.Play();
                    update = clipPlayer.Update;
                    isPlaying = () => clipPlayer.IsPlaying;
                    status = () => clipPlayer.Status;
                }

                update();
                Assert.IsTrue(isPlaying(), status());
                var manager = world.EntityManager;
                var attached = manager.GetBuffer<SharedClipAsset>(entity)[1].Value;
                manager.DestroyEntity(entity);
                Assert.IsFalse(isPlaying());

                update();
                Assert.IsFalse(isPlaying());
                StringAssert.Contains("no longer available", status());
                Assert.Throws<System.InvalidOperationException>(() => Touch(attached));
                Assert.AreEqual(0.1, Touch(seed));
            }
            finally
            {
                Object.DestroyImmediate(playerObject);
                Object.DestroyImmediate(chain);
                Object.DestroyImmediate(asset);
            }
        }

        [TestCase(false)]
        [TestCase(true)]
        public void RuntimeOwnsTheBlobThroughEntityAndWorldTeardown(bool destroyEntity)
        {
            var bytes = InstallSeed();
            var manager = world.EntityManager;
            Assert.IsTrue(SaClipRuntime.TryAttach(manager, entity, bytes, true, out var handle, out var error), error);
            var attached = manager.GetBuffer<SharedClipAsset>(entity)[handle.Slot].Value;
            if (destroyEntity)
            {
                manager.DestroyEntity(entity);
                world.GetOrCreateSystem<SaClipCleanupSystem>().Update(world.Unmanaged);
                Assert.IsFalse(manager.Exists(entity));
            }
            else
                world.Dispose();

            Assert.Throws<System.InvalidOperationException>(() => Touch(attached));
            Assert.AreEqual(0.1, Touch(seed));
        }

        static double Touch(BlobAssetReference<SharedClipData> blob) => blob.Value.Duration;

        Entity Character(string name)
        {
            var manager = world.EntityManager;
            var character = manager.CreateEntity();
            manager.AddBuffer<SharedClipAsset>(character);
            manager.AddBuffer<SharedContribution>(character);
            var text = new FixedString64Bytes();
            text.CopyFromTruncated(name);
            manager.AddComponentData(character, new SharedRig { NameHash = SA.Names.Hash(text) });
            return character;
        }

        [Test]
        public void OneCharacterIsFoundWithoutAName()
        {
            Assert.IsTrue(SaCharacterPick.TryFind(world.EntityManager, "", out var found, out var status), status);
            Assert.AreEqual(entity, found);
        }

        [Test]
        public void SeveralCharactersAreToldApartByName()
        {
            var hero = Character("Hero");
            var guard = Character("Guard");
            var manager = world.EntityManager;
            Assert.IsFalse(SaCharacterPick.TryFind(manager, "", out var none, out var status));
            Assert.AreEqual(Entity.Null, none);
            StringAssert.Contains("3 SA characters", status);
            StringAssert.Contains("Character", status);
            Assert.IsTrue(SaCharacterPick.TryFind(manager, "Guard", out var found, out status), status);
            Assert.AreEqual(guard, found);
            Assert.IsTrue(SaCharacterPick.TryFind(manager, "Hero", out found, out status), status);
            Assert.AreEqual(hero, found);
            Assert.IsFalse(SaCharacterPick.TryFind(manager, "Nobody", out found, out status));
            Assert.AreEqual(Entity.Null, found);
            StringAssert.Contains("No SA character named 'Nobody'", status);
            Character("Guard");
            Assert.IsFalse(SaCharacterPick.TryFind(manager, "Guard", out found, out status));
            Assert.AreEqual(Entity.Null, found);
            StringAssert.Contains("2 SA characters named 'Guard'", status);
        }

        [Test]
        public void NoCharacterYetSaysItIsWaiting()
        {
            using var empty = new World("SaClipRuntimeTests.Empty");
            Assert.IsFalse(SaCharacterPick.TryFind(empty.EntityManager, "Hero", out _, out var status));
            StringAssert.Contains("Waiting", status);
        }

        [TestCase(false)]
        [TestCase(true)]
        public void TooLongANameIsRejectedBeforeMatchingItsTruncatedHash(bool twoMatchingHashes)
        {
            var prefix = new string('é', 30) + "a";
            var first = prefix + "Scout";
            var second = prefix + "Guard";
            Character(first);
            if (twoMatchingHashes) Character(second);
            Assert.IsFalse(SaCharacterPick.TryFind(world.EntityManager, second, out var found, out var status));
            Assert.AreEqual(Entity.Null, found);
            StringAssert.Contains("61 UTF-8 bytes", status);
        }

        [Test]
        public void ANameOfExactlySixtyOneUtf8BytesStillMatches()
        {
            var name = new string('é', 30) + "a";
            var character = Character(name);
            Assert.IsTrue(SaCharacterPick.TryFind(world.EntityManager, name, out var found, out var status), status);
            Assert.AreEqual(character, found);
        }

        [TestCase(0f, FamilyClips.DefaultSampleRate)]
        [TestCase(60f, 60f)]
        public void SharedCharacterSetupInitializesTheSampleRateAndPreservesAnAuthoredRate(float authoredRate, float expected)
        {
            var instance = new GameObject("Fresh SA character") { hideFlags = HideFlags.HideAndDontSave };
            try
            {
                instance.AddComponent<Animator>();
                if (authoredRate > 0f) instance.AddComponent<RigAuthoring>().SampleRate = authoredRate;
                Assert.AreEqual(expected, SaCharacterSetup.ConfigureRig(instance).SampleRate);
            }
            finally
            {
                Object.DestroyImmediate(instance);
            }
        }
    }
}
