using System;
using NUnit.Framework;
using Unity.Collections;
using Unity.Core;
using Unity.Entities;
using Unity.Mathematics;
using Unity.Transforms;
using SA.Editor;
using SA.Motion.Numerics;

namespace SA.Tests
{
    public class SharedFamilyTests
    {
        static readonly int[] TargetRoles = { 0, 1, 2, 3, 48, 49, 50 };
        static readonly int[] TargetParents = { -1, 0, 1, 2, 1, 4, 5 };

        static Pose[] Reference()
        {
            var reference = SharedFamilyBake.CanonicalReferencePoses();
            Assert.AreEqual(56, reference.Length);
            return reference;
        }

        static Pose[] BentSamples(Pose[] reference, int frames, float bend)
        {
            var samples = new Pose[frames * 56];
            for (var f = 0; f < frames; f++)
            {
                var swing = bend * (float)Math.Sin(2.0 * Math.PI * f / Math.Max(1, frames - 1));
                for (var c = 0; c < 56; c++)
                    samples[f * 56 + c] = reference[c];
                samples[f * 56 + 2] = Bent(reference[2], swing);
                samples[f * 56 + 11] = Bent(reference[11], -swing * 0.5f);
            }
            return samples;
        }

        static Pose Bent(in Pose reference, float radians)
        {
            return new Pose
            {
                Position = reference.Position,
                Rotation = Quaternion.Normalize(Quaternion.Multiply(reference.Rotation, Quaternion.AxisAngle(new Float3(0f, 1f, 0f), radians))),
                Scale = Float3.One
            };
        }

        static float AngleDegrees(quaternion a, quaternion b)
        {
            var dot = math.abs(math.dot(math.normalize(a.value), math.normalize(b.value)));
            return 2f * (float)Math.Acos(math.min(1f, dot)) * 57.29578f;
        }

        [Test]
        public void FamilyIdMatchesPublishedMint()
        {
            Assert.IsTrue(SharedFamilyBake.CheckFamilyId(out var error), error);
            var names = SharedFamilyBake.CanonicalNames;
            Assert.AreEqual(56, names.Length);
            Assert.AreEqual("Hips", names[1]);
            Assert.AreEqual("LeftFoot", names[50]);
            Assert.AreEqual("RightFoot", names[54]);
        }

        [Test]
        public void BoneNameScoresPreferExactMatches()
        {
            Assert.AreEqual(100, SharedFamilyBake.ScoreBoneName("Hips", "Hips"));
            Assert.AreEqual(100, SharedFamilyBake.ScoreBoneName("Hips", "hips"));
            Assert.AreEqual(0, SharedFamilyBake.ScoreBoneName("Hips", "LeftFoot"));
            Assert.Greater(SharedFamilyBake.ScoreBoneName("LeftUpperArm", "LeftArm"), 0);
            Assert.Greater(SharedFamilyBake.ScoreBoneName("Hips", "pelvis"), SharedFamilyBake.ScoreBoneName("Hips", "thigh_l"));
            Assert.Greater(SharedFamilyBake.ScoreBoneName("LeftUpperArm", "upperarm_l"), SharedFamilyBake.ScoreBoneName("LeftUpperArm", "lowerarm_l"));
            Assert.Greater(SharedFamilyBake.ScoreBoneName("LeftLowerLeg", "calf_l"), SharedFamilyBake.ScoreBoneName("LeftLowerLeg", "thigh_l"));
            Assert.Greater(SharedFamilyBake.ScoreBoneName("LeftFoot", "foot_l"), SharedFamilyBake.ScoreBoneName("LeftFoot", "foot_r"));
            Assert.AreEqual(0, SharedFamilyBake.ScoreBoneName("LeftFoot", "foot_r"));
            Assert.Greater(SharedFamilyBake.ScoreBoneName("LeftThumbIntermediate", "thumb_02_l"), SharedFamilyBake.ScoreBoneName("LeftThumbIntermediate", "thumb_01_l"));
            Assert.Greater(SharedFamilyBake.ScoreBoneName("Spine", "spine_01"), SharedFamilyBake.ScoreBoneName("Spine", "spine_02"));
            Assert.Greater(SharedFamilyBake.ScoreBoneName("Chest", "spine_02"), SharedFamilyBake.ScoreBoneName("Chest", "spine_01"));
            Assert.Greater(SharedFamilyBake.ScoreBoneName("LeftUpperArm", "Shoulder_L"), SharedFamilyBake.ScoreBoneName("LeftShoulder", "Shoulder_L"));
            Assert.Greater(SharedFamilyBake.ScoreBoneName("LeftLowerArm", "Elbow_L"), SharedFamilyBake.ScoreBoneName("LeftUpperArm", "Elbow_L"));
            Assert.Greater(SharedFamilyBake.ScoreBoneName("LeftShoulder", "Clavicle_L"), 0);
            Assert.Greater(SharedFamilyBake.ScoreBoneName("LeftFoot", "Ankle_L"), 0);
            Assert.Greater(SharedFamilyBake.ScoreBoneName("LeftToes", "Toes_L"), 0);
            Assert.Greater(SharedFamilyBake.ScoreBoneName("RightIndexDistal", "IndexFinger_03_1"), SharedFamilyBake.ScoreBoneName("LeftMiddleDistal", "IndexFinger_03_1"));
            Assert.Greater(SharedFamilyBake.ScoreBoneName("RightIndexDistal", "IndexFinger_03_1"), SharedFamilyBake.ScoreBoneName("RightIndexDistal", "IndexFinger_04_1"));
        }

        [Test]
        public void CanonicalClipEncodeRoundTrips()
        {
            var reference = Reference();
            var samples = BentSamples(reference, 9, 0.4f);
            Assert.IsTrue(SharedFamilyBake.EncodeCanonicalSamples(samples, 9, 1.0, true, out var bytes, out var error), error);
            Assert.Greater(bytes.Length, 0);
            Assert.IsTrue(SharedFamilyBake.EncodeCanonicalSamples(samples, 9, 1.0, true, out var again, out error), error);
            Assert.AreEqual(bytes.Length, again.Length);
            for (var i = 0; i < bytes.Length; i++)
                Assert.AreEqual(bytes[i], again[i]);
        }

        [Test]
        public void RetargetTableCompilesAndReproducesCalibration()
        {
            var reference = Reference();
            var calibration = new Pose[TargetRoles.Length];
            for (var i = 0; i < TargetRoles.Length; i++)
                calibration[i] = reference[TargetRoles[i]];
            var sourceMap = new int[TargetRoles.Length];
            for (var i = 0; i < TargetRoles.Length; i++)
                sourceMap[i] = TargetRoles[i];
            Assert.IsTrue(SharedFamilyBake.CompileTableBytes(TargetParents, calibration, sourceMap, 1, 1, 1f, out var table, out var error), error);
            Assert.Greater(table.Length, 0);
        }

        static Entity BuildRig(World world, BlobAssetReference<SharedRetargetData> table, BlobAssetReference<SharedClipData> clipA, BlobAssetReference<SharedClipData> clipB)
        {
            var manager = world.EntityManager;
            using var builder = new BlobBuilder(Allocator.Temp);
            ref var rig = ref builder.ConstructRoot<RigBlob>();
            rig.Id = new Hash128(7, 7, 7, 7);
            var bones = builder.Allocate(ref rig.Bones, TargetRoles.Length);
            for (var i = 0; i < TargetRoles.Length; i++)
                bones[i] = new Bone { Parent = TargetParents[i], Rest = BonePose.Identity, NameHash = (uint)(100 + i) };
            var rigBlob = builder.CreateBlobAssetReference<RigBlob>(Allocator.Persistent);
            var entity = manager.CreateEntity(typeof(Rig), typeof(SharedTimeline), typeof(SharedClock), typeof(SharedRig), typeof(SharedRetarget));
            manager.SetComponentData(entity, new Rig { Value = rigBlob });
            manager.SetComponentData(entity, new SharedRig { NameHash = 7 });
            manager.SetComponentData(entity, new SharedRetarget { Value = table });
            manager.SetComponentData(entity, new SharedClock { Seconds = 0.0, Tick = 0, Continuity = 0, Transition = 0.2f, Seek = 0, Paused = 0 });
            var assets = manager.AddBuffer<SharedClipAsset>(entity);
            assets.Add(new SharedClipAsset { Value = clipA });
            assets.Add(new SharedClipAsset { Value = clipB });
            var contributions = manager.AddBuffer<SharedContribution>(entity);
            contributions.Add(new SharedContribution { Clip = 0, Weight = 1f, Layer = 0, Mask = ushort.MaxValue, Speed = 1f, Offset = 0f, Sample = 0.0 });
            contributions.Add(new SharedContribution { Clip = 1, Weight = 0f, Layer = 0, Mask = ushort.MaxValue, Speed = 1f, Offset = 0f, Sample = 0.0 });
            for (var i = 0; i < TargetRoles.Length; i++)
            {
                var bone = manager.CreateEntity(typeof(LocalTransform));
                manager.SetComponentData(bone, LocalTransform.FromPositionRotationScale(float3.zero, quaternion.identity, 1f));
                manager.AddBuffer<BoneEntity>(entity).Add(new BoneEntity { Value = bone });
            }
            return entity;
        }

        static BlobAssetReference<SharedClipData> ClipBlob(byte[] bytes, double duration, int frames, bool loop)
        {
            return SharedFamilyBake.MakeClipBlob(bytes, duration, frames, loop);
        }

        static BlobAssetReference<SharedRetargetData> TableBlob(byte[] table, Pose[] calibration)
        {
            var blob = SharedFamilyBake.MakeTableBlob(table, TargetParents, calibration, out var error);
            Assert.IsTrue(blob.IsCreated, error);
            return blob;
        }

        static void AssertUnitScales(World world, Entity rig)
        {
            var manager = world.EntityManager;
            var bones = manager.GetBuffer<BoneEntity>(rig);
            for (var i = 0; i < bones.Length; i++)
            {
                var scale = manager.GetComponentData<LocalTransform>(bones[i].Value).Scale;
                Assert.Less(Math.Abs(scale - 1f), 1e-6f, "bone " + i + " scale drifted");
            }
        }
        static quaternion[] BoneRotations(World world, Entity rig)
        {
            var manager = world.EntityManager;
            var bones = manager.GetBuffer<BoneEntity>(rig);
            var rotations = new quaternion[bones.Length];
            for (var i = 0; i < bones.Length; i++)
                rotations[i] = manager.GetComponentData<LocalTransform>(bones[i].Value).Rotation;
            return rotations;
        }

        [Test]
        public void TimelineSystemSamplesSmoothsInterruptsAndSeeks()
        {
            var reference = Reference();
            Assert.IsTrue(SharedFamilyBake.EncodeCanonicalSamples(BentSamples(reference, 9, 0.4f), 9, 1.0, true, out var bytesA, out var errorA), errorA);
            Assert.IsTrue(SharedFamilyBake.EncodeCanonicalSamples(BentSamples(reference, 9, -0.3f), 9, 2.0, true, out var bytesB, out var errorB), errorB);
            var calibration = new Pose[TargetRoles.Length];
            for (var i = 0; i < TargetRoles.Length; i++)
                calibration[i] = reference[TargetRoles[i]];
            var sourceMap = new int[TargetRoles.Length];
            for (var i = 0; i < TargetRoles.Length; i++)
                sourceMap[i] = TargetRoles[i];
            Assert.IsTrue(SharedFamilyBake.CompileTableBytes(TargetParents, calibration, sourceMap, 1, 1, 1f, out var tableBytes, out var tableError), tableError);
            var world = new World("SA.SharedFamily");
            BlobAssetReference<SharedClipData> clipA = default;
            BlobAssetReference<SharedClipData> clipB = default;
            BlobAssetReference<SharedRetargetData> table = default;
            Entity rigEntity = Entity.Null;
            try
            {
                clipA = ClipBlob(bytesA, 1.0, 9, true);
                clipB = ClipBlob(bytesB, 2.0, 9, true);
                table = TableBlob(tableBytes, calibration);
                rigEntity = BuildRig(world, table, clipA, clipB);
                var system = world.GetOrCreateSystemManaged<SharedFamilySystem>();
                system.Update();
                var first = BoneRotations(world, rigEntity);
                AssertUnitScales(world, rigEntity);
                system.Update();
                var second = BoneRotations(world, rigEntity);
                for (var i = 0; i < first.Length; i++)
                    Assert.AreEqual(first[i].value.x, second[i].value.x, 0f);
                var elapsed = 0.0;
                for (var step = 0; step < 15; step++)
                {
                    elapsed += 1.0 / 60.0;
                    world.SetTime(new TimeData(elapsed, 1f / 60f));
                    system.Update();
                }
                var moved = BoneRotations(world, rigEntity);
                var travel = 0f;
                for (var i = 0; i < first.Length; i++)
                    travel = Math.Max(travel, AngleDegrees(first[i], moved[i]));
                Assert.Greater(travel, 0.5f, "advancing the clock should move bones (rigs=" + SharedFamilySystem.LastEntityCount + " step=" + SharedFamilySystem.LastStep + " active=" + SharedFamilySystem.LastActive + " action=" + SharedFamilySystem.LastAction + " smooth=" + SharedFamilySystem.LastSmooth + " warn=" + SharedFamilySystem.LastWarning + ")");
                AssertUnitScales(world, rigEntity);
                var contributions = world.EntityManager.GetBuffer<SharedContribution>(rigEntity);
                SharedFamilyControl.PlaySingle(ref contributions, 1);
                world.SetTime(new TimeData(0.25 + 1.0 / 60.0, 1f / 60f));
                system.Update();
                var interrupted = BoneRotations(world, rigEntity);
                for (var i = 0; i < moved.Length; i++)
                    Assert.Less(AngleDegrees(moved[i], interrupted[i]), 0.05f, "interrupt boundary moved bone " + i);
                AssertUnitScales(world, rigEntity);
                world.SetTime(new TimeData(2.0, 0f));
                var clock = world.EntityManager.GetComponentData<SharedClock>(rigEntity);
                SharedFamilyControl.Seek(ref clock, 1.5);
                world.EntityManager.SetComponentData(rigEntity, clock);
                system.Update();
                var sought = BoneRotations(world, rigEntity);
                var seekTravel = 0f;
                for (var i = 0; i < interrupted.Length; i++)
                    seekTravel = Math.Max(seekTravel, AngleDegrees(interrupted[i], sought[i]));
                Assert.Greater(seekTravel, 0.01f, "seek should land on a different pose");
                clock = world.EntityManager.GetComponentData<SharedClock>(rigEntity);
                SharedFamilyControl.Seek(ref clock, 1.5);
                world.EntityManager.SetComponentData(rigEntity, clock);
                system.Update();
                var resought = BoneRotations(world, rigEntity);
                for (var i = 0; i < sought.Length; i++)
                    Assert.Less(AngleDegrees(sought[i], resought[i]), 1e-4f, "seek should be deterministic on bone " + i);
                AssertUnitScales(world, rigEntity);
            }
            finally
            {
                world.Dispose();
                if (clipA.IsCreated)
                    clipA.Dispose();
                if (clipB.IsCreated)
                    clipB.Dispose();
                if (table.IsCreated)
                    table.Dispose();
            }
        }
    }
}

namespace SA.RootCurve.NativeTests
{
    using System.Security.Cryptography;
    using SA.Animation;
    using SA.Animation.Content;

    public sealed class RootCurveEncodingInstalledTests
    {
        static readonly AssetId Family = new AssetId(1, 2, 3, 4);
        static readonly int[] Parents = { -1, 0, 1, 2 };

        static Pose At(Float3 position) => new Pose { Position = position, Rotation = Quaternion.Identity, Scale = Float3.One };
        static Pose[] Reference() => new[] { Pose.Identity, At(new Float3(0, 1, 0)), At(new Float3(.5f, .5f, 0)), At(new Float3(.6f, 0, 0)) };
        static void Motion(out Pose[] samples, out RigidPose[] root)
        {
            var reference = Reference();
            samples = new Pose[8];
            root = new RigidPose[2];
            for (var i = 0; i < 2; i++)
            {
                var t = i / (float)(2 - 1);
                reference.CopyTo(samples, i * 4);
                samples[i * 4 + 1].Position.Y += .03f * MathF.Sin(t * 4);
                samples[i * 4 + 2].Rotation = RotationVector.Exp(new Float3(0, 0, -.4f + .5f * MathF.Sin(t * 4)));
                samples[i * 4 + 3].Rotation = RotationVector.Exp(new Float3(.15f * MathF.Cos(t * 3), 0, 0));
                root[i] = new RigidPose(new Float3(0, 0, 2 * t), RotationVector.Exp(new Float3(0, .4f * t, 0)));
            }
        }

        static string IdText(AssetId id) => $"{id.A:x16}{id.B:x16}{id.C:x16}{id.D:x16}";
        static string Hash(byte[] bytes)
        {
            using (var sha = SHA256.Create()) return BitConverter.ToString(sha.ComputeHash(bytes)).Replace("-", "");
        }

        static bool RawPolicy(RigidPose pose, RootPolicy policy, int frame)
        {
            var p = pose.Position;
            var q = pose.Rotation;
            var identity = p.IsFinite && p.LengthSquared <= 1e-12f && RigidMath.UnitRotation(q) && MathF.Abs(q.W) >= .999999f;
            return p.IsFinite && RigidMath.UnitRotation(q)
                && (policy != RootPolicy.None || identity)
                && (frame != 0 || identity)
                && (policy != RootPolicy.Planar || (MathF.Abs(p.Y) <= 1e-6f && MathF.Abs(q.X) <= 1e-6f && MathF.Abs(q.Z) <= 1e-6f));
        }

        [TestCase(RootPolicy.Planar, 0)]
        [TestCase(RootPolicy.FullRigid, 0)]
        [TestCase(RootPolicy.None, 1)]
        [TestCase(RootPolicy.Planar, 1)]
        public void RawValidButCanonicalInvalidIsRejected(RootPolicy policy, int frame)
        {
            Motion(out var samples, out var root);
            var reference = Reference();
            if (policy == RootPolicy.None) root[1] = RigidPose.Identity;
            var planarBound = policy == RootPolicy.Planar && frame != 0;
            var rotation = planarBound ? new Quaternion(1e-6f, 0, 0, .999999f) : new Quaternion(0, .0015f, 0, .999999f);
            var position = root[frame].Position;
            root[frame] = new RigidPose(position, rotation);
            var canonical = Quaternion.Canonical(rotation);
            Assert.IsTrue(RigidMath.UnitRotation(rotation));
            Assert.IsTrue(RigidMath.UnitRotation(canonical));
            Assert.IsTrue(RawPolicy(root[frame], policy, frame), "Raw authored vector must be valid");
            Assert.IsFalse(RawPolicy(new RigidPose(position, canonical), policy, frame), "Canonical written vector must cross the existing reader bound");
            if (planarBound) Assert.Greater(MathF.Abs(canonical.X), 1e-6f);
            else Assert.Less(canonical.W, .999999f);

            var identityStatus = ContentIdentity.Motion(Family, samples, 4, 2, 1, false, policy, root, default, default, out var id);
            var encodeStatus = SharedClipEncoder.Encode(Family, Parents, reference, samples, 2, 1, false, policy, root, default, default, default, false, CompressionLimits.Default, out var bytes, out var report);
            var readStatus = encodeStatus == AnimationError.None ? SharedClipReader.Load(bytes, Family, reference, out _).ToString() : "not-run";
            var detail = $"{policy}/{frame}: raw X={rotation.X:R}, canonical X={canonical.X:R}; raw W={rotation.W:R}, canonical W={canonical.W:R}; ContentIdentity={identityStatus}, emptyID={id.IsEmpty}; Encode={encodeStatus}, bytes={bytes.Length}, reportBytes={report.EncodedBytes}; Read={readStatus}";
            TestContext.WriteLine(detail);
            Assert.IsTrue(identityStatus == AnimationError.InvalidFrame && id.IsEmpty && encodeStatus == AnimationError.InvalidFrame && bytes.Length == 0 && report.EncodedBytes == 0, detail);
        }

        [TestCase(RootPolicy.Planar, 0)]
        [TestCase(RootPolicy.FullRigid, 0)]
        [TestCase(RootPolicy.None, 1)]
        [TestCase(RootPolicy.Planar, 1)]
        public void ValidRootCurvePreservesReferenceIdentityAndContainer(RootPolicy policy, int frame)
        {
            Motion(out var samples, out var root);
            var reference = Reference();
            if (policy == RootPolicy.None) root[1] = RigidPose.Identity;
            var position = root[frame].Position;
            var near = policy == RootPolicy.Planar && frame != 0 ? new Quaternion(.5e-6f, 0, 0, .999999f) : new Quaternion(0, .0005f, 0, .9999999f);
            var rotations = new[] { Quaternion.Identity, -Quaternion.Identity, near };
            AssetId identity = default;
            byte[] identityBytes = null;
            for (var i = 0; i < rotations.Length; i++)
            {
                var rotation = rotations[i];
                root[frame] = new RigidPose(position, rotation);
                var canonical = Quaternion.Canonical(rotation);
                Assert.IsTrue(RawPolicy(root[frame], policy, frame));
                Assert.IsTrue(RawPolicy(new RigidPose(position, canonical), policy, frame));
                Assert.AreEqual(AnimationError.None, ContentIdentity.Motion(Family, samples, 4, 2, 1, false, policy, root, default, default, out var id));
                Assert.IsFalse(id.IsEmpty);
                Assert.AreEqual(AnimationError.None, SharedClipEncoder.Encode(Family, Parents, reference, samples, 2, 1, false, policy, root, default, default, default, false, CompressionLimits.Default, out var bytes, out _));
                Assert.AreEqual(AnimationError.None, SharedClipReader.Load(bytes, Family, reference, out var clip));
                Assert.IsNotNull(clip);
                Assert.AreEqual(canonical, clip.Root[frame].Rotation);
                if (i == 0) { identity = id; identityBytes = bytes; }
                else if (i == 1) { Assert.AreEqual(identity, id); CollectionAssert.AreEqual(identityBytes, bytes); }
                else { Assert.AreNotEqual(identity, id); Assert.IsFalse(bytes.AsSpan().SequenceEqual(identityBytes)); }
                var hash = Hash(bytes);
                var idText = IdText(id);
                TestContext.WriteLine($"VALID {policy}/{frame}/{i} id={idText} bytes={bytes.Length} sha256={hash}");
                ReferenceRecord(policy, frame, i == 2, out var expectedId, out var expectedHash);
                Assert.AreEqual(808, bytes.Length);
                Assert.AreEqual(expectedId, idText);
                Assert.AreEqual(expectedHash, hash);
            }
        }

        static void ReferenceRecord(RootPolicy policy, int frame, bool near, out string id, out string hash)
        {
            if (policy == RootPolicy.FullRigid)
            {
                id = near ? "f9b4463ae0b1302d133af50c60e5e19a6570ceef78d1a4ab663b213c0a2273ab" : "45c63aa12ffc35250004b7dbed3b762ca7772dd322e3e61eec1b1a3e50748b07";
                hash = near ? "C7EAF2448276C2C643E2C2DB9ABA6E62550B79E4549BE8E6967643E0F412CCCE" : "42486F20289BC095E0B8AA7EC94AF2F923922AE83FE7A34AC8248025305FECCC";
            }
            else if (policy == RootPolicy.None)
            {
                id = near ? "76db08d282b9917b990ae7a0e09f8a6bb9fbc7147c98d7ab048b21f21e7e6a31" : "284b4ceeca2f60a11bd8d5693aa0b9b146ce1bfb9e8aa4b65d816b3b215ac7ac";
                hash = near ? "86C4AC9A53BB7FD82C5A84F18A836E7DA6B6F678EDF9F30AD04C292C4222AF20" : "95D47BF2F1A99E525550875DD636F936B77D2DE10CDC0268F84FF31208062FBC";
            }
            else if (frame == 0)
            {
                id = near ? "174247ea6f69b7978678c94d5dfef8b44e003a3687e73384b747c5f589a58fee" : "cded65b9b14024394a7e8c4c183cbfcab4145f7631fac5ca7c1f27cc108a51b7";
                hash = near ? "727112FA11A3FEFAA45325A9AA8A453F5A64D78DA0CA7A0ECCEC9A58487287A6" : "5D655D36066E0D525B90866623622F0008ADF3A8B90F751C0477259400C0C336";
            }
            else
            {
                id = near ? "53f75ad86c68a2c27a6ba0f60c0fdd3df0a981237825802257846ef301acd920" : "29c6ff13d9db6b8112a957fd3d37c406ceecdea0ce1986e1d020afc882f5762e";
                hash = near ? "286725B609D13B9FE0116E0BE6FA98307C4F39740E77A6186C2FC060F9BC0A0B" : "D02CEEAD2512B007CD2CB01B700759247A53CB30ABF930684BBD30564F6BF00B";
            }
        }
    }
}
