using System;
using System.IO;
using Newtonsoft.Json.Linq;
using NUnit.Framework;
using SA.Editor;
using Unity.Collections;
using Unity.Entities;
using UnityEditor;
using UnityEngine;
using Object = UnityEngine.Object;

namespace SA.Tests
{
    public class RigExportTests
    {
        GameObject actor;
        AnimationClip clip;
        RigAuthoring rig;
        Shape.Unity.ShapeDefinitionAsset definition;
        TextAsset source;
        string directory;
        Object[] previous;

        [SetUp]
        public void SetUp()
        {
            previous = Selection.objects;
            directory = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(directory);
            actor = new GameObject("Beacon");
            var hips = new GameObject("Hips").transform;
            hips.SetParent(actor.transform, false);
            new GameObject("Tip").transform.SetParent(hips, false);
            rig = actor.AddComponent<RigAuthoring>();
            rig.Engine = Engine.Cpu;
            rig.DiscoverClips = false;
            rig.TimeScale = 4;
            rig.SampleRate = 24;
            rig.Inertialize = true;
            rig.MotionBone = hips;
            clip = new AnimationClip { name = "Synthetic", frameRate = 24 };
            AnimationUtility.SetEditorCurve(clip, EditorCurveBinding.FloatCurve("Hips", typeof(Transform), "m_LocalPosition.y"),
                AnimationCurve.Linear(0, 1, 1, 1.1f));
            rig.Autoplay = clip;
            rig.ClipOptions.Add(new ClipSettings { Clip = clip, Name = "Rise", InPlace = true });
            var motion = actor.AddComponent<SingleMotionAuthoring>();
            motion.Clip = clip;
            motion.Wrap = Wrap.Clamp;
            motion.Playback.Priority = 3;
            motion.Playback.Speed = .5f;
            Selection.activeGameObject = actor;
        }

        [TearDown]
        public void TearDown()
        {
            Selection.objects = previous;
            Object.DestroyImmediate(actor);
            if (definition != null)
                Object.DestroyImmediate(definition);
            if (source != null)
                Object.DestroyImmediate(source);
            Object.DestroyImmediate(clip);
            foreach (var path in Directory.GetFiles(directory))
                File.Delete(path);
            Directory.Delete(directory);
        }

        [Test]
        public void BothActionsMatchThePortablePlaybackFixture()
        {
            Assert.IsTrue(RigJsonExport.CanExport);
            RigJsonExport.Write(directory);
            var path = Path.Combine(directory, "rig.json");
            var first = File.ReadAllText(path);
            var fixture = AssetDatabase.LoadAssetAtPath<TextAsset>("Packages/com.sa.unity/SA.Tests/ThreeBoneRig.json");
            Assert.IsTrue(JToken.DeepEquals(JToken.Parse(fixture.text), JToken.Parse(first)), first);
            RigJsonExport.Save(rig, path, true);
            Assert.AreEqual(first, File.ReadAllText(path));
            Assert.Throws<IOException>(() => RigJsonExport.Write(directory));
            Selection.activeGameObject = null;
            Assert.IsFalse(RigJsonExport.CanExport);
            Assert.Throws<InvalidOperationException>(() => RigJsonExport.Write(directory));
            Assert.AreEqual(first, File.ReadAllText(path));
        }

        [TestCase(61, true)]
        [TestCase(60, true)]
        [TestCase(59, false)]
        public void BakedClipKeysAgreeWithExportAtUtf8Boundary(int prefixLength, bool collision)
        {
            var second = Object.Instantiate(clip);
            try
            {
                second.name = "Other";
                rig.Clips.Add(clip);
                rig.Clips.Add(second);
                var prefix = new string('A', prefixLength);
                var firstKey = prefix + (prefixLength == 61 ? "X" : "\u00e9");
                var secondKey = prefix + (prefixLength == 61 ? "Y" : "\u00f8");
                rig.ClipOptions.Clear();
                rig.ClipOptions.Add(new ClipSettings { Clip = clip, Name = firstKey });
                rig.ClipOptions.Add(new ClipSettings { Clip = second, Name = secondKey });
                var errors = new System.Collections.Generic.List<string>();
                var hashes = RigBuilder.ClipHashes(rig, AnimationDiscovery.Clips(rig), errors);
                var path = Path.Combine(directory, "rig.json");
                if (collision)
                {
                    Assert.AreEqual(1, errors.Count);
                    StringAssert.Contains(firstKey, errors[0]);
                    StringAssert.Contains(secondKey, errors[0]);
                    StringAssert.Contains("Clip Options", errors[0]);
                    Assert.Throws<InvalidDataException>(() => RigJsonExport.Save(rig, path));
                    Assert.IsFalse(File.Exists(path));
                    return;
                }
                Assert.IsEmpty(errors);
                RigJsonExport.Save(rig, path);
                var clips = JObject.Parse(File.ReadAllText(path))["clips"];
                using var builder = new BlobBuilder(Allocator.Temp);
                builder.ConstructRoot<Clip>();
                using var value = builder.CreateBlobAssetReference<Clip>(Allocator.Persistent);
                var baked = new[] { new ClipAsset { Value = value, NameHash = hashes[0] }, new ClipAsset { Value = value, NameHash = hashes[1] } };
                for (var i = 0; i < baked.Length; i++)
                    Assert.AreEqual(i, Names.Clip(baked, RigBuilder.Hash((string)clips[i]["key"])).Index);
            }
            finally
            {
                Object.DestroyImmediate(second);
            }
        }

        [Test]
        public void DuplicateSourceNamesNeedStableKeysAndKeepTheirOwnOverrides()
        {
            var other = Object.Instantiate(clip);
            try
            {
                other.name = clip.name;
                rig.Clips.Add(clip);
                rig.Clips.Add(other);
                var path = Path.Combine(directory, "rig.json");
                Assert.Throws<InvalidDataException>(() => RigJsonExport.Save(rig, path));
                Assert.IsFalse(File.Exists(path));
                rig.ClipOptions.Add(new ClipSettings { Clip = other, Name = "Fall", Mirror = true, DisableFootIK = true });
                RigJsonExport.Save(rig, path);
                var clips = JObject.Parse(File.ReadAllText(path))["clips"];
                Assert.AreEqual("Rise", (string)clips[0]["key"]);
                Assert.AreEqual("Fall", (string)clips[1]["key"]);
                Assert.IsFalse((bool)clips[0]["mirror"]);
                Assert.IsTrue((bool)clips[1]["mirror"]);
                Assert.IsFalse((bool)clips[1]["useFootIK"]);
            }
            finally
            {
                Object.DestroyImmediate(other);
            }
        }

        [Test]
        public void InvalidAndCancelledExportsLeaveTheDestinationIntact()
        {
            var path = Path.Combine(directory, "rig.json");
            File.WriteAllText(path, "prior");
            rig.TimeScale = float.NaN;
            RigJsonExport.Save(rig, "");
            Assert.Throws<InvalidDataException>(() => RigJsonExport.Save(rig, path, true));
            rig.TimeScale = 1;
            rig.ClipOptions.Add(new ClipSettings { Clip = clip, Name = "Conflict" });
            Assert.Throws<InvalidDataException>(() => RigJsonExport.Save(rig, path, true));
            Assert.AreEqual("prior", File.ReadAllText(path));
        }

        [Test]
        public void SharedClipOnlyBoneRequiresMatchingBakedSkeletons()
        {
            var holder = new GameObject("Skin");
            holder.transform.SetParent(actor.transform, false);
            var skin = holder.AddComponent<SkinAuthoring>();
            skin.Rig = rig;
            skin.Bones = new[] { rig.MotionBone };
            var tool = new GameObject("Tool").transform;
            tool.SetParent(actor.transform, false);
            var family = actor.AddComponent<SharedFamilyAuthoring>();
            family.Rig = rig;
            var action = new AnimationClip { name = "Equip" };
            try
            {
                AnimationUtility.SetEditorCurve(action, EditorCurveBinding.FloatCurve("Tool", typeof(Transform), "m_LocalPosition.x"),
                    AnimationCurve.Linear(0, 0, 1, 1));
                family.Clips.Add(action);
                var errors = new System.Collections.Generic.List<string>();
                var expected = RigBuilder.Skeleton(actor.transform, family.Clips, new[] { skin }, errors, rig.ExtraBones);
                Assert.IsEmpty(errors);
                CollectionAssert.Contains(expected, tool);
                var path = Path.Combine(directory, "rig.json");
                var error = Assert.Throws<InvalidDataException>(() => RigJsonExport.Save(rig, path));
                StringAssert.Contains("Tool", error.Message);
                StringAssert.Contains("Extra Bones", error.Message);
                Assert.IsFalse(File.Exists(path));
                rig.ExtraBones.Add(tool);
                RigJsonExport.Save(rig, path);
                var json = JObject.Parse(File.ReadAllText(path));
                CollectionAssert.AreEqual(expected.ConvertAll(bone => AnimationUtility.CalculateTransformPath(bone, actor.transform)),
                    json["bones"].ToObject<string[]>());
                Assert.AreEqual(1, (int)json["rigClipCount"]);
                Assert.AreEqual("Equip", (string)json["clips"][1]["key"]);
            }
            finally
            {
                Object.DestroyImmediate(action);
            }
        }

        [TestCase(false)]
        [TestCase(true)]
        public void UnassignedFamilySkinRequiresMatchingBakedSkeletons(bool explicitClip)
        {
            var body = new GameObject("Body").AddComponent<SkinAuthoring>();
            body.transform.SetParent(actor.transform, false);
            body.Rig = rig;
            body.Bones = new[] { rig.MotionBone };
            var gear = new GameObject("Gear").AddComponent<SkinAuthoring>();
            gear.transform.SetParent(rig.MotionBone, false);
            gear.Bones = new[] { rig.MotionBone };
            var family = actor.AddComponent<SharedFamilyAuthoring>();
            family.Rig = rig;
            if (explicitClip)
                family.Clips.Add(clip);

            var path = Path.Combine(directory, "rig.json");
            var error = Assert.Throws<InvalidDataException>(() => RigJsonExport.Write(directory));
            StringAssert.Contains("Hips/Gear", error.Message);
            StringAssert.Contains("Extra Bones", error.Message);
            Assert.IsFalse(File.Exists(path));
            rig.ExtraBones.Add(gear.transform);
            RigJsonExport.Write(directory);
            var json = JObject.Parse(File.ReadAllText(path));
            CollectionAssert.AreEqual(new[] { "Hips", "Hips/Gear", "Hips/Tip" }, json["bones"].ToObject<string[]>());
            Assert.AreEqual(1, (int)json["rigClipCount"]);
        }

        [Test]
        public void SharedAndShapeControlsRetainOrderedRequestsWithoutTheirSourceText()
        {
            var family = actor.AddComponent<SharedFamilyAuthoring>();
            family.Rig = rig;
            family.Clips.Add(clip);
            family.TransitionSeconds = .6f;
            var shape = actor.AddComponent<Shape.Unity.ShapeAuthoring>();
            shape.Family = family;
            definition = ScriptableObject.CreateInstance<Shape.Unity.ShapeDefinitionAsset>();
            definition.name = "Build";
            source = new TextAsset("synthetic body data") { name = "Proportions" };
            definition.Source = source;
            shape.Definition = definition;
            shape.Requests.Add(new Shape.Unity.ShapeRequest { Id = 8, Name = "Height", Value = .4f });
            shape.Requests.Add(new Shape.Unity.ShapeRequest { Id = 3, Name = "Reach", Value = .7f });
            var path = Path.Combine(directory, "rig.json");
            RigJsonExport.Save(rig, path);
            var json = File.ReadAllText(path);
            StringAssert.DoesNotContain(source.text, json);
            var controls = JObject.Parse(json)["controls"];
            Assert.AreEqual("text:Proportions", (string)controls[2]["settings"]["Definition"]["settings"]["Source"]);
            Assert.AreEqual("Rise", (string)controls[1]["settings"]["Clips"][0]);
            Assert.AreEqual(.6f, (float)controls[1]["settings"]["TransitionSeconds"]);
            var requests = controls[2]["settings"]["Requests"];
            Assert.AreEqual(8, (int)requests[0]["Id"]);
            Assert.AreEqual(.7f, (float)requests[1]["Value"]);
        }
    }
}
