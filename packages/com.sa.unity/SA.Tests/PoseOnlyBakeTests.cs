using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;
using NUnit.Framework;
using Unity.Collections;
using Unity.Entities;
using Unity.Entities.Hybrid.Baking;
using Unity.Mathematics;
using Unity.Rendering;
using Unity.Scenes;
using Unity.Scenes.Editor;
using Unity.Transforms;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;
using SA.Editor;
using Hash128 = Unity.Entities.Hash128;

namespace SA.Tests
{
    internal struct BurningReference : IComponentData
    {
        public Entity Group;
    }

    internal sealed class BurningReferenceBaker : Baker<LinkedEntityGroupAuthoring>
    {
        public override void Bake(LinkedEntityGroupAuthoring authoring)
        {
            if (GetComponent<RigAuthoring>() == null)
                return;
            foreach (var group in GetComponentsInChildren<LinkedEntityGroupAuthoring>())
                if (group.name == "Burning")
                    AddComponent(GetEntity(TransformUsageFlags.Dynamic), new BurningReference { Group = GetEntity(group.gameObject, TransformUsageFlags.Dynamic) });
        }
    }

    internal struct EffectReference : IComponentData
    {
        public Entity Effect;
        public byte Active;
    }

    internal sealed class EffectReferenceBaker : Baker<RigAuthoring>
    {
        public override void Bake(RigAuthoring authoring)
        {
            if (!authoring.name.StartsWith("SaBakedEffect", StringComparison.Ordinal))
                return;
            foreach (var target in GetComponentsInChildren<Transform>())
                if (target.name == "Effect")
                {
                    AddComponent(GetEntity(TransformUsageFlags.Dynamic), new EffectReference
                    {
                        Effect = GetEntity(target.gameObject, TransformUsageFlags.Dynamic),
                        Active = target.gameObject.activeSelf ? (byte)1 : (byte)0
                    });
                    return;
                }
        }
    }

    public class PoseOnlyBakeTests
    {
        const string ProbeKey = "SA.Tests.PoseOnlyBakeTests.Folder";
        static string Folder => SessionState.GetString(ProbeKey, string.Empty);
        static string MeshPath => Folder + "/SaBakeMesh.asset";
        const string WithBones = "SaBakeEntities";
        const string PoseOnly = "SaBakePoseOnly";
        const string VisualsRig = "SaBakeVisuals";
        const string Attached = "SaBakeAttached";
        const string ActiveSceneKey = ProbeKey + ".ActiveScene";
        bool single;

        static void CreateFolder()
        {
            var name = "SA.BakeProbe." + Guid.NewGuid().ToString("N");
            Assert.IsNotEmpty(AssetDatabase.CreateFolder("Assets", name));
            SessionState.SetString(ProbeKey, "Assets/" + name);
        }

        [TearDown]
        public void TearDown()
        {
            if (Application.isPlaying || SceneManager.GetSceneByPath(NestedHost).isLoaded)
                return;
            if (single)
                EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
            single = false;
            var previous = SessionState.GetString(ActiveSceneKey, string.Empty);
            if (!string.IsNullOrEmpty(previous))
            {
                var scene = SceneManager.GetSceneByPath(previous);
                if (scene.isLoaded)
                    Assert.IsTrue(SceneManager.SetActiveScene(scene));
                SessionState.EraseString(ActiveSceneKey);
            }
            if (Folder.StartsWith("Assets/SA.BakeProbe.", StringComparison.Ordinal) && AssetDatabase.IsValidFolder(Folder))
                AssetDatabase.DeleteAsset(Folder);
            SessionState.EraseString(ProbeKey);
        }

        Scene NewScene()
        {
            for (var i = 0; !Application.isBatchMode && i < SceneManager.sceneCount; i++)
                if (SceneManager.GetSceneAt(i).isDirty)
                    Assert.Ignore("An open scene has unsaved changes. This test creates and closes scenes, so in a windowed Editor it will not run over unsaved work.");
            var active = SceneManager.GetActiveScene();
            if (!string.IsNullOrEmpty(active.path) || SceneManager.sceneCount > 1)
            {
                SessionState.SetString(ActiveSceneKey, active.path);
                return EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Additive);
            }
            single = true;
            return EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
        }

        void Close(Scene scene)
        {
            if (single || SceneManager.sceneCount == 1)
            {
                EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
                single = false;
            }
            else
                EditorSceneManager.CloseScene(scene, true);
        }

        static Mesh SkinMesh(Transform holder, Transform[] bones)
        {
            var vertices = new Vector3[bones.Length];
            var weights = new BoneWeight[bones.Length];
            var bindposes = new Matrix4x4[bones.Length];
            for (var i = 0; i < bones.Length; i++)
            {
                vertices[i] = holder.InverseTransformPoint(bones[i].position);
                weights[i] = new BoneWeight { boneIndex0 = i, weight0 = 1f };
                bindposes[i] = bones[i].worldToLocalMatrix * holder.localToWorldMatrix;
            }
            var triangles = new int[(bones.Length - 2) * 3];
            for (var i = 0; i < bones.Length - 2; i++)
            {
                triangles[i * 3] = i;
                triangles[i * 3 + 1] = i + 1;
                triangles[i * 3 + 2] = i + 2;
            }
            var mesh = new Mesh { name = "SaBakeMesh", vertices = vertices, triangles = triangles, boneWeights = weights, bindposes = bindposes };
            mesh.RecalculateBounds();
            return mesh;
        }

        static Mesh SaveSkinMesh(Mesh mesh)
        {
            try
            {
                UnityEditorInternal.InternalEditorUtility.SaveToSerializedFileAndForget(new UnityEngine.Object[] { mesh }, MeshPath, false);
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(mesh);
            }
            AssetDatabase.ImportAsset(MeshPath, ImportAssetOptions.ForceSynchronousImport);
            var saved = AssetDatabase.LoadAssetAtPath<Mesh>(MeshPath);
            Assert.IsTrue(saved != null, MeshPath);
            Assert.AreEqual(MeshPath, AssetDatabase.GetAssetPath(saved));
            return saved;
        }

        static GameObject Character(string name, SharedBones mode, ref Mesh mesh, Material material, ref AnimationClip clip, bool attachment)
        {
            var root = FamilyClipsTests.MixamoRig(out var lookup, name, true);
            var armature = root.transform.Find("Armature");
            var bones = new List<Transform> { armature };
            foreach (var bone in armature.GetComponentsInChildren<Transform>(true))
                if (bone != armature)
                    bones.Add(bone);
            var holder = new GameObject("Skin");
            holder.transform.SetParent(lookup["RightHand"], false);
            holder.transform.localPosition = new Vector3(0.12f, -0.05f, 0.2f);
            holder.transform.localRotation = Quaternion.Euler(20f, 40f, -10f);
            holder.transform.localScale = new Vector3(1f, 0.8f, 1.2f);
            if (mesh == null)
                mesh = SaveSkinMesh(SkinMesh(holder.transform, bones.ToArray()));
            if (clip == null)
            {
                clip = FamilyClipsTests.SyntheticClip(lookup, root.transform);
                AssetDatabase.CreateAsset(clip, Folder + "/Clip.anim");
            }
            var renderer = holder.AddComponent<SkinnedMeshRenderer>();
            renderer.sharedMesh = mesh;
            renderer.bones = bones.ToArray();
            renderer.rootBone = armature;
            renderer.sharedMaterial = material;
            var rig = root.AddComponent<RigAuthoring>();
            rig.DiscoverClips = false;
            rig.Engine = Engine.Cpu;
            Assert.AreEqual(1, SkinnedMeshConversion.Convert(root), "the skinned mesh was not converted");
            var family = root.AddComponent<SharedFamilyAuthoring>();
            family.Rig = rig;
            family.Clips = new List<AnimationClip> { clip };
            family.Autoplay = clip;
            family.Bones = mode;
            if (attachment)
            {
                var prop = GameObject.CreatePrimitive(PrimitiveType.Cube);
                prop.name = "Prop";
                UnityEngine.Object.DestroyImmediate(prop.GetComponent<Collider>());
                prop.transform.SetParent(lookup["RightHand"], false);
            }
            return root;
        }

        static TextAsset ShapeSource(Animation.AssetId target, int channel)
        {
            var bytes = new List<byte>();
            foreach (var part in new[] { target.A, target.B, target.C, target.D })
                bytes.AddRange(BitConverter.GetBytes(part));
            var key = BitConverter.ToString(bytes.ToArray()).Replace("-", "").ToLowerInvariant();
            var text = "{\"schemaVersion\":1,\"targetRigId\":\"" + key + "\",\"units\":\"metres\",\"up\":\"+Y\",\"grounding\":\"Free\","
                + "\"supports\":[{\"bone\":1,\"offset\":[0,0,0]},{\"bone\":2,\"offset\":[0,0,0]}],"
                + "\"channels\":[{\"id\":" + channel + ",\"name\":\"Height\",\"min\":-1,\"max\":1}]}";
            var path = Folder + "/Source" + channel + ".txt";
            File.WriteAllText(path, text);
            AssetDatabase.ImportAsset(path);
            return AssetDatabase.LoadAssetAtPath<TextAsset>(path);
        }

        static IEnumerator AwaitShape(World world, uint channel, List<Animation.AssetId> definitions)
        {
            var timer = Stopwatch.StartNew();
            while (timer.Elapsed.TotalSeconds < LoadSeconds)
            {
                yield return null;
                world.Update();
                world.EntityManager.CompleteAllTrackedJobs();
                var entity = Find(world.EntityManager, "ShapeProbe");
                if (entity == Entity.Null || !world.EntityManager.HasComponent<Shape.Unity.ShapeDefinitionRef>(entity))
                    continue;
                var blob = world.EntityManager.GetComponentData<Shape.Unity.ShapeDefinitionRef>(entity).Value;
                if (blob.Value.Channels.Length == 1 && blob.Value.Channels[0].Id == channel)
                {
                    definitions.Add(blob.Value.Definition);
                    yield break;
                }
            }
            Assert.Fail("Expected baked shape channel " + channel);
        }

        [UnityTest]
        public IEnumerator DefinitionSourceChangesMatchCleanShapeBake()
        {
            var scene = NewScene();
            CreateFolder();
            var material = new Material(Shader.Find("SA/Skinned Lit"));
            AssetDatabase.CreateAsset(material, Folder + "/Skin.mat");
            Mesh mesh = null;
            AnimationClip clip = null;
            var root = Character("ShapeProbe", SharedBones.Entities, ref mesh, material, ref clip, false);
            SceneManager.MoveGameObjectToScene(root, scene);
            var family = root.GetComponent<SharedFamilyAuthoring>();
            Assert.IsTrue(ShapeRigContext.Describe(family.Rig, family, out _, out _, out var target, out var error), error);
            var first = ShapeSource(target, 11);
            var second = ShapeSource(target, 22);
            var definition = ScriptableObject.CreateInstance<Shape.Unity.ShapeDefinitionAsset>();
            AssetDatabase.CreateAsset(definition, Folder + "/Shape.asset");
            var shape = root.AddComponent<Shape.Unity.ShapeAuthoring>();
            shape.Family = family;
            shape.Definition = definition;
            var path = Folder + "/Shape.unity";
            Assert.IsTrue(EditorSceneManager.SaveScene(scene, path));
            Close(scene);
            var definitions = new List<Animation.AssetId>();
            var host = NewScene();
            try
            {
                var holder = new GameObject("ShapeSubScene");
                SceneManager.MoveGameObjectToScene(holder, host);
                holder.SetActive(false);
                var subScene = holder.AddComponent<SubScene>();
                LogAssert.Expect(LogType.Error, "SA: shape 'ShapeProbe': no shape definition assigned. Fix: assign a .sashape TextAsset on a ShapeDefinitionAsset, then rebake.");
                subScene.SceneAsset = AssetDatabase.LoadAssetAtPath<SceneAsset>(path);
                holder.SetActive(true);
                SubSceneUtility.EditScene(subScene);
                Assert.IsTrue(subScene.IsLoaded);
                yield return null;
                var world = World.DefaultGameObjectInjectionWorld;
                Assert.IsNotNull(world, "Live baking requires the Editor world.");
                var timer = Stopwatch.StartNew();
                while (Find(world.EntityManager, "ShapeProbe") == Entity.Null)
                {
                    if (timer.Elapsed.TotalSeconds > LoadSeconds)
                        Assert.Fail("The open SubScene did not bake the shared rig.");
                    yield return null;
                    world.Update();
                }
                LogAssert.NoUnexpectedReceived();
                var sources = new[] { first, second };
                for (var i = 0; i < sources.Length; i++)
                {
                    using var serialized = new SerializedObject(definition);
                    serialized.FindProperty("Source").objectReferenceValue = sources[i];
                    Assert.IsTrue(serialized.ApplyModifiedPropertiesWithoutUndo());
                    AssetDatabase.SaveAssetIfDirty(definition);
                    yield return AwaitShape(world, i == 0 ? 11u : 22u, definitions);
                }
            }
            finally
            {
                Close(host);
            }
            mesh = AssetDatabase.LoadAssetAtPath<Mesh>(MeshPath);
            Assert.IsTrue(mesh != null, MeshPath);
            using var clean = Load(path, out var sceneEntity);
            yield return AwaitShape(clean, 22u, definitions);
            GC.KeepAlive(mesh);
            Assert.AreNotEqual(definitions[0], definitions[1]);
            Assert.AreEqual(definitions[1], definitions[2]);
            Assert.IsTrue(SceneSystem.IsSceneLoaded(clean.Unmanaged, sceneEntity));
        }

        const double LoadSeconds = 600.0;

        static World Load(string scenePath, out Entity sceneEntity)
        {
            var world = new World("SA.BakeProbe", WorldFlags.Game);
            var kept = new List<Type> { typeof(TransformSystemGroup) };
            foreach (var type in DefaultWorldInitialization.GetAllSystems(WorldSystemFilterFlags.Default))
            {
                var space = type.Namespace ?? string.Empty;
                if (space.StartsWith("Unity.Entities") || space.StartsWith("Unity.Scenes"))
                    kept.Add(type);
            }
            DefaultWorldInitialization.AddSystemsToRootLevelSystemGroups(world, kept.ToArray());
            var guid = new Hash128(AssetDatabase.AssetPathToGUID(scenePath));
            sceneEntity = SceneSystem.LoadSceneAsync(world.Unmanaged, guid, new SceneSystem.LoadParameters { Flags = SceneLoadFlags.BlockOnImport | SceneLoadFlags.BlockOnStreamIn });
            return world;
        }

        static Entity Find(EntityManager manager, string name)
        {
            var hash = RigBuilder.Hash(name);
            using (var query = manager.CreateEntityQuery(typeof(SharedRig)))
            using (var entities = query.ToEntityArray(Allocator.Temp))
                foreach (var entity in entities)
                    if (manager.GetComponentData<SharedRig>(entity).NameHash == hash)
                        return entity;
            return Entity.Null;
        }

        static Entity SkinOf(EntityManager manager, Entity rig)
        {
            using (var query = manager.CreateEntityQuery(typeof(Skin), typeof(SkinBinding)))
            using (var entities = query.ToEntityArray(Allocator.Temp))
                foreach (var entity in entities)
                    if (manager.GetComponentData<Skin>(entity).Rig == rig)
                        return entity;
            return Entity.Null;
        }

        static int Below(EntityManager manager, Entity rig)
        {
            var count = 0;
            using (var query = manager.CreateEntityQuery(typeof(Parent)))
            using (var entities = query.ToEntityArray(Allocator.Temp))
                foreach (var entity in entities)
                {
                    var at = entity;
                    for (var depth = 0; depth < 64 && manager.HasComponent<Parent>(at); depth++)
                        at = manager.GetComponentData<Parent>(at).Value;
                    if (at == rig)
                        count++;
                }
            return count;
        }

        static float4x4[] Palette(SkinningSystem skinning, EntityManager manager, Entity skin)
        {
            var binding = manager.GetComponentData<SkinBinding>(skin);
            var count = manager.GetComponentData<Skin>(skin).Value.Value.Bones.Length;
            Assert.Greater(binding.MatrixBase, 0u, "the skin has no place in the matrix buffer");
            var matrices = new float4x4[count];
            skinning.SkinMatrixBuffer.GetData(matrices, 0, (int)binding.MatrixBase, count);
            return matrices;
        }

        [TestCase(false)]
        [TestCase(true)]
        public void ALeafSkinHolderJoinsTheSkeletonOnlyWhenRequiredAsABone(bool usedAsBone)
        {
            var root = new GameObject("Rig");
            try
            {
                var joint = new GameObject("Joint").transform;
                joint.SetParent(root.transform, false);
                var socket = new GameObject("Socket").transform;
                socket.SetParent(joint, false);
                var holder = new GameObject("Skin").transform;
                holder.SetParent(joint, false);
                holder.localScale = new Vector3(1f, 0.8f, 1.2f);
                var skin = holder.gameObject.AddComponent<SkinAuthoring>();
                skin.Bones = new[] { usedAsBone ? holder : joint };
                var errors = new List<string>();

                var skeleton = RigBuilder.Skeleton(root.transform, Array.Empty<AnimationClip>(), new[] { skin }, errors);

                Assert.IsEmpty(errors);
                CollectionAssert.AreEqual(usedAsBone ? new[] { joint, holder, socket } : new[] { joint, socket }, skeleton);
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(root);
            }
        }

        [Test]
        public void GameTransformRequestsKeepThePathThatSkinDrawsAloneWouldLose()
        {
            using var world = new World("SA.GameTransform");
            var manager = world.EntityManager;
            var actor = manager.CreateEntity();
            var model = manager.CreateEntity();
            var joint = manager.CreateEntity();
            var mesh = manager.CreateEntity();
            var effect = manager.CreateEntity();
            var unused = manager.CreateEntity();
            manager.AddComponentData(model, new TransformAuthoring { RuntimeParent = actor });
            manager.AddComponentData(joint, new TransformAuthoring { RuntimeParent = model });
            manager.AddComponentData(mesh, new TransformAuthoring { AuthoringParent = joint });
            manager.AddComponentData(effect, new TransformAuthoring { RuntimeParent = model });
            manager.AddComponentData(unused, new TransformAuthoring { AuthoringParent = model });
            manager.AddBuffer<BakedSkin>(actor).Add(new BakedSkin { Renderer = mesh });
            var bones = manager.AddBuffer<BakedBone>(actor);
            foreach (var item in new[] { model, joint, effect, unused })
                bones.Add(new BakedBone { Value = item });

            world.GetOrCreateSystemManaged<BoneBakingSystem>().Update();

            Assert.IsFalse(manager.HasComponent<BakingOnlyEntity>(effect));
            Assert.IsFalse(manager.HasComponent<BakingOnlyEntity>(model));
            Assert.IsTrue(manager.HasComponent<BakingOnlyEntity>(joint));
            Assert.IsTrue(manager.HasComponent<BakingOnlyEntity>(unused));
        }

        [TestCase(false, true)]
        [TestCase(true, true)]
        [TestCase(false, false)]
        [TestCase(true, false)]
        public void ManualOverrideSkinKeepsItsRigRelativePlacementWhenABakedParentIsStripped(bool intermediateParent, bool poseOnly)
        {
            using var world = new World("SA.PoseOnly.ManualOverride");
            var manager = world.EntityManager;
            var rig = manager.CreateEntity();
            if (poseOnly)
                manager.AddComponent<CpuEngine>(rig);
            var bone = manager.CreateEntity();
            manager.AddBuffer<BakedBone>(rig).Add(new BakedBone { Value = bone });
            manager.AddComponentData(bone, new Parent { Value = rig });
            var parent = bone;
            if (intermediateParent)
            {
                parent = manager.CreateEntity();
                manager.AddComponentData(parent, new Parent { Value = bone });
            }
            var renderer = manager.CreateEntity(typeof(MaterialMeshInfo));
            manager.AddComponentData(renderer, new TransformAuthoring { AuthoringParent = parent, RuntimeParent = Entity.Null });
            manager.AddComponentData(renderer, new Parent { Value = parent });
            manager.AddComponentData(renderer, LocalTransform.Identity);
            manager.AddComponentData(renderer, new PostTransformMatrix { Value = float4x4.identity });
            var rigFromMesh = float4x4.TRS(new float3(0.12f, -0.05f, 0.2f), quaternion.Euler(0.2f, 0.4f, -0.1f), new float3(1f, 0.8f, 1.2f));
            var second = manager.CreateEntity(typeof(MaterialMeshInfo));
            manager.AddComponentData(second, new Parent { Value = parent });
            var unrelated = manager.CreateEntity();
            var additional = manager.AddBuffer<AdditionalEntitiesBakingData>(renderer);
            additional.Add(new AdditionalEntitiesBakingData { Value = second });
            additional.Add(new AdditionalEntitiesBakingData { Value = unrelated });
            manager.AddBuffer<BakedSkin>(rig).Add(new BakedSkin { Renderer = renderer, RigFromMesh = rigFromMesh });

            world.GetOrCreateSystemManaged<BoneBakingSystem>().Update();
            world.GetOrCreateSystemManaged<SkinBindingBakingSystem>().Update();

            Assert.IsTrue(manager.HasComponent<BakingOnlyEntity>(bone));
            Assert.IsFalse(manager.HasComponent<Parent>(unrelated));
            Assert.IsFalse(manager.HasComponent<LocalTransform>(unrelated));
            Assert.IsFalse(manager.HasComponent<PostTransformMatrix>(unrelated));
            foreach (var part in new[] { renderer, second })
            {
                Assert.AreEqual(rig, manager.GetComponentData<Parent>(part).Value);
                Assert.AreEqual(rig, manager.GetComponentData<Skin>(part).Rig);
                var local = manager.GetComponentData<LocalTransform>(part).ToMatrix();
                var post = manager.GetComponentData<PostTransformMatrix>(part).Value;
                Assert.AreEqual(rigFromMesh, math.mul(local, post));
            }
        }

        static string NestedPath => Folder + "/Nested.unity";
        static string NestedHost => Folder + "/Host.unity";

        static void SaveNestedScene(Scene scene, Mesh mesh)
        {
            foreach (var root in scene.GetRootGameObjects())
                foreach (var filter in root.GetComponentsInChildren<MeshFilter>(true))
                {
                    Assert.IsTrue(EditorUtility.IsPersistent(filter.sharedMesh), filter.name);
                    if (filter.TryGetComponent<SkinAuthoring>(out _))
                        Assert.AreEqual(mesh, filter.sharedMesh, filter.name);
                }
            Assert.IsTrue(EditorSceneManager.SaveScene(scene, NestedPath));
        }

        static void SaveClosedHost(Scene host)
        {
            SceneManager.SetActiveScene(host);
            var sub = new GameObject("Characters").AddComponent<SubScene>();
            sub.enabled = false;
            sub.SceneAsset = AssetDatabase.LoadAssetAtPath<SceneAsset>(NestedPath);
            Assert.IsNotNull(sub.SceneAsset);
            Assert.IsTrue(EditorSceneManager.SaveScene(host, NestedHost));
        }

        static Mesh PreloadMesh(out SubScene characters)
        {
            if (!EntitiesGraphicsSystem.EntitiesGraphicsEnabled)
            {
                const string disabled = "No SRP present, no compute shader support, or running with -nographics. Mesh Deformation Systems disabled.";
                for (var i = 0; i < 3; i++)
                    LogAssert.Expect(LogType.Log, disabled);
                if (SystemInfo.graphicsDeviceType == UnityEngine.Rendering.GraphicsDeviceType.Null)
                    LogAssert.Expect(LogType.Warning, "Warning: No Graphics Device found. Deformation systems will not run.");
                LogAssert.Expect(LogType.Log, disabled);
                LogAssert.Expect(LogType.Log, "No SRP present, no compute shader support, or running with -nographics. Entities Graphics package disabled");
            }
            var mesh = AssetDatabase.LoadAssetAtPath<Mesh>(MeshPath);
            Assert.IsTrue(mesh != null, MeshPath);
            characters = SceneManager.GetSceneByPath(NestedHost).GetRootGameObjects()[0].GetComponent<SubScene>();
            Assert.IsFalse(characters.enabled);
            return mesh;
        }

        [UnityTearDown]
        public IEnumerator CloseNestedHost()
        {
            if (!SceneManager.GetSceneByPath(NestedHost).isLoaded)
                yield break;
            if (Application.isPlaying)
                yield return new ExitPlayMode();
            var host = SceneManager.GetSceneByPath(NestedHost);
            if (host.isLoaded)
                Close(host);
            TearDown();
        }

        static float4x4 NestedPlacement(int depth)
        {
            var placement = float4x4.identity;
            for (var i = 0; i < depth; i++)
                placement = math.mul(placement, float4x4.TRS(new float3(0.5f, 0.2f, 0.1f), quaternion.RotateY(0.4f), new float3(1.2f, 1f, 0.8f)));
            return math.mul(placement, float4x4.Translate(new float3(0.2f, 0.1f, -0.3f)));
        }

        static GameObject NestedCharacter(int index, Material[] materials, ref Mesh mesh)
        {
            var root = new GameObject("Player" + index);
            root.transform.position = new Vector3(index * 4f, 0f, 2f);
            var rig = root.AddComponent<RigAuthoring>();
            rig.DiscoverClips = false;
            rig.Engine = index == 3 ? Engine.Cpu : Engine.Gpu;
            var model = new GameObject("Model").transform;
            model.SetParent(root.transform, false);
            model.gameObject.AddComponent<Animator>();
            var parent = model;
            for (var i = 0; i < index % 3; i++)
            {
                if (i > 0)
                {
                    parent = new GameObject("Offset").transform;
                    parent.SetParent(model, false);
                }
                parent.localPosition = new Vector3(0.5f, 0.2f, 0.1f);
                parent.localRotation = Quaternion.AngleAxis(0.4f * Mathf.Rad2Deg, Vector3.up);
                parent.localScale = new Vector3(1.2f, 1f, 0.8f);
            }
            var holder = new GameObject("Mesh").transform;
            holder.SetParent(index == 0 ? root.transform : parent, false);
            holder.localPosition = new Vector3(0.2f, 0.1f, -0.3f);
            var bones = new Transform[4];
            for (var i = 0; i < bones.Length; i++)
            {
                bones[i] = new GameObject("Bone" + i).transform;
                bones[i].SetParent(parent, false);
                bones[i].localPosition = new Vector3(i % 2, i / 2, 0f);
            }
            if (mesh == null)
            {
                mesh = SkinMesh(holder, bones);
                mesh.subMeshCount = 2;
                mesh.SetTriangles(new[] { 0, 1, 2 }, 0);
                mesh.SetTriangles(new[] { 2, 1, 3 }, 1);
                mesh = SaveSkinMesh(mesh);
            }
            var renderer = holder.gameObject.AddComponent<SkinnedMeshRenderer>();
            renderer.sharedMesh = mesh;
            renderer.sharedMaterials = materials;
            renderer.bones = bones;
            renderer.rootBone = bones[0];
            Assert.AreEqual(1, SkinnedMeshConversion.Convert(root));
            Assert.AreEqual(MeshPath, AssetDatabase.GetAssetPath(holder.GetComponent<MeshFilter>().sharedMesh));
            var clip = new AnimationClip { name = "Lift" + index };
            var path = AnimationUtility.CalculateTransformPath(bones[3], model);
            clip.SetCurve(path, typeof(Transform), "m_LocalPosition.x", AnimationCurve.Constant(0f, 1f, 1f));
            clip.SetCurve(path, typeof(Transform), "m_LocalPosition.y", AnimationCurve.Constant(0f, 1f, 1.25f));
            clip.SetCurve(path, typeof(Transform), "m_LocalPosition.z", AnimationCurve.Constant(0f, 1f, 0f));
            AssetDatabase.CreateAsset(clip, Folder + "/Lift" + index + ".anim");
            rig.Clips.Add(clip);
            return root;
        }

        static Color EffectTint => new Color(0.125f, 0.5f, 0.75f, 1f);

        static float3 Spot => new float3(5f, 0f, 3f);

        const int EffectDraws = 4;

        const double MoveSeconds = 30.0;

        static void CheckEffectMaterial(Material actual, Material expected)
        {
            Assert.IsTrue(actual != null, "Missing effect material");
            Assert.IsTrue(expected == actual, "The effect must keep the original Unity material.");
            Assert.AreEqual(Folder + "/Effect.mat", AssetDatabase.GetAssetPath(actual));
            Assert.IsTrue(Shader.Find("Universal Render Pipeline/Lit") == actual.shader);
            var color = actual.GetColor("_BaseColor");
            var expectedColor = EffectTint;
            for (var channel = 0; channel < 4; channel++)
                Assert.AreEqual(expectedColor[channel], color[channel], 1e-6f, "Effect _BaseColor channel " + "RGBA"[channel]);
        }

        static GameObject EffectShape(string name, Transform parent, Vector3 position, Material material)
        {
            var shape = GameObject.CreatePrimitive(PrimitiveType.Cube);
            shape.name = name;
            UnityEngine.Object.DestroyImmediate(shape.GetComponent<Collider>());
            shape.transform.SetParent(parent, false);
            shape.transform.localPosition = position;
            shape.GetComponent<MeshRenderer>().sharedMaterial = material;
            return shape;
        }

        static void AddEffect(GameObject root, Material material)
        {
            var path = AssetDatabase.GetAssetPath(material);
            Assert.AreEqual(Folder + "/Effect.mat", path);
            var shader = Shader.Find("Universal Render Pipeline/Lit");
            Assert.IsNotNull(shader);
            material.SetColor("_BaseColor", EffectTint);
            EditorUtility.SetDirty(material);
            AssetDatabase.SaveAssetIfDirty(material);
            root.AddComponent<LinkedEntityGroupAuthoring>();
            var effect = EffectShape("Effect", root.transform, Vector3.zero, material);
            effect.AddComponent<LinkedEntityGroupAuthoring>();
            EffectShape("Spark", effect.transform, Vector3.up, material);
            var part = new GameObject("Part");
            part.transform.SetParent(effect.transform, false);
            for (var i = 0; i < 2; i++)
                EffectShape("Ember" + i, part.transform, Vector3.right * i, material);
            effect.SetActive(false);
            Assert.AreEqual(0, SkinnedMeshConversion.Convert(root));
            var renderers = effect.GetComponentsInChildren<MeshRenderer>(true);
            Assert.AreEqual(EffectDraws, renderers.Length);
            foreach (var renderer in renderers)
            {
                Assert.IsFalse(renderer.TryGetComponent<SkinAuthoring>(out _));
                CheckEffectMaterial(renderer.sharedMaterial, material);
            }
            StringAssert.Contains("Left as separate objects, outside the skeleton: Effect.", CharacterSetup.Describe(root.GetComponent<RigAuthoring>()));
        }

        static Entity EffectOf(EntityManager manager, Entity root)
        {
            foreach (var member in manager.GetBuffer<LinkedEntityGroup>(root))
                if (member.Value != root && manager.HasBuffer<LinkedEntityGroup>(member.Value))
                    return member.Value;
            Assert.Fail("The character lost its effect group.");
            return Entity.Null;
        }

        static string DrawArrays(EntityManager manager)
        {
            manager.GetAllUniqueSharedComponents<RenderMeshArray>(out var arrays, out var indices, Allocator.Temp);
            using (arrays)
            using (indices)
            {
                var report = new StringBuilder();
                for (var i = 0; i < arrays.Length; i++)
                {
                    var array = arrays[i];
                    report.Append($"\nshared={indices[i]} hash={array.GetHash128()} meshes={array.MeshReferences?.Length} materials=");
                    var materials = array.MaterialReferences;
                    if (materials == null)
                        report.Append("null");
                    else
                        for (var j = 0; j < materials.Length; j++)
                            report.Append($" [{j}] {AssetDatabase.GetAssetPath(materials[j].Value)}");
                }
                return report.ToString();
            }
        }

        static int DepthBelow(EntityManager manager, Entity entity, Entity root, Entity effect)
        {
            var depth = 0;
            var insideEffect = false;
            for (var current = entity; current != root; current = manager.GetComponentData<Parent>(current).Value)
            {
                Assert.IsTrue(manager.HasComponent<Parent>(current), "An effect mesh lost its parent chain to the character.");
                Assert.Less(depth, 8, "An effect mesh is not below its character.");
                insideEffect |= current == effect;
                depth++;
            }
            Assert.IsTrue(insideEffect, "An effect mesh left its effect group.");
            return depth;
        }

        static void CheckEffect(EntityManager manager, Entity root, bool enabled, Material material)
        {
            var effect = EffectOf(manager, root);
            Assert.AreEqual(root, manager.GetComponentData<Parent>(effect).Value);
            using var query = manager.CreateEntityQuery(typeof(MaterialMeshInfo), typeof(LocalToWorld), ComponentType.Exclude<DisableRendering>());
            using var active = query.ToEntityArray(Allocator.Temp);
            var draws = 0;
            var depths = 0;
            foreach (var member in manager.GetBuffer<LinkedEntityGroup>(effect))
            {
                Assert.AreEqual(enabled, manager.IsEnabled(member.Value));
                if (!manager.HasComponent<MaterialMeshInfo>(member.Value))
                    continue;
                Assert.IsFalse(manager.HasComponent<Skin>(member.Value));
                Assert.AreEqual(enabled, active.Contains(member.Value), "effect mesh in the active render query");
                Assert.IsTrue(manager.HasComponent<RenderMeshArray>(member.Value), "Missing effect RenderMeshArray");
                var meshes = manager.GetSharedComponent<RenderMeshArray>(member.Value);
                var info = manager.GetComponentData<MaterialMeshInfo>(member.Value);
                if (meshes.MaterialReferences == null)
                    Assert.Fail($"Effect draw {member.Value} lost material array {manager.GetSharedComponentIndex<RenderMeshArray>(member.Value)} on {root}, enabled={enabled}, material={info.Material}, mesh={info.Mesh}, hash={meshes.GetHash128()}{DrawArrays(manager)}");
                CheckEffectMaterial(meshes.GetMaterial(info), material);
                depths |= 1 << DepthBelow(manager, member.Value, root, effect);
                draws++;
            }
            Assert.AreEqual(EffectDraws, draws);
            Assert.AreEqual(0b1110, depths, "Effect meshes one, two and three objects below the character");
        }

        static void CheckPlacement(float4x4 expected, float4x4 actual, string what)
        {
            for (var column = 0; column < 4; column++)
                Assert.Less(math.cmax(math.abs(expected[column] - actual[column])), 1e-4f, what + " column " + column + " expected " + expected + " actual " + actual);
        }

        static bool Near(float3 actual, float3 expected) => math.distance(actual, expected) < 1e-5f;

        static float4x4 FromRoot(EntityManager manager, Entity entity, Entity root)
        {
            var placement = float4x4.identity;
            for (var current = entity; current != root; current = manager.GetComponentData<Parent>(current).Value)
            {
                var local = manager.GetComponentData<LocalTransform>(current).ToMatrix();
                if (manager.HasComponent<PostTransformMatrix>(current))
                    local = math.mul(local, manager.GetComponentData<PostTransformMatrix>(current).Value);
                placement = math.mul(local, placement);
            }
            return placement;
        }

        static void CheckFollows(EntityManager manager, Entity original, Entity copy, float3 spot, int index)
        {
            var from = manager.GetComponentData<LocalToWorld>(original).Value;
            var to = manager.GetComponentData<LocalToWorld>(copy).Value;
            Assert.Less(math.distance(to.c3.xyz, spot), 1e-4f, "The spawned character is not where it was placed.");
            CheckPlacement(math.mul(float4x4.Translate(spot - from.c3.xyz), from), to, "Player" + index + " spawned root");
            var effect = EffectOf(manager, copy);
            var placed = 0;
            foreach (var part in manager.GetBuffer<LinkedEntityGroup>(effect))
            {
                if (!manager.HasComponent<MaterialMeshInfo>(part.Value) || !manager.IsEnabled(part.Value))
                    continue;
                placed++;
                var placement = FromRoot(manager, part.Value, copy);
                var offset = placement.c3.xyz;
                Assert.IsTrue(Near(offset, float3.zero) || Near(offset, new float3(0f, 1f, 0f)) || Near(offset, new float3(1f, 0f, 0f)), "Player" + index + " effect mesh moved from its authored place: " + offset);
                CheckPlacement(math.mul(to, placement), manager.GetComponentData<LocalToWorld>(part.Value).Value, "Player" + index + " effect mesh");
            }
            Assert.AreEqual(manager.IsEnabled(effect) ? EffectDraws : 0, placed, "Player" + index + " shown effect meshes");
            using var query = manager.CreateEntityQuery(typeof(Skin), typeof(LocalToWorld));
            using var skins = query.ToEntityArray(Allocator.Temp);
            var bodies = 0;
            foreach (var skin in skins)
            {
                if (manager.GetComponentData<Skin>(skin).Rig != copy)
                    continue;
                bodies++;
                CheckPlacement(math.mul(to, NestedPlacement(index % 3)), manager.GetComponentData<LocalToWorld>(skin).Value, "Player" + index + " skinned body");
            }
            Assert.Greater(bodies, 0, "The spawned character lost its skinned body.");
        }

        static IEnumerator WaitForPlace(EntityManager manager, Entity root, float3 spot)
        {
            var timer = Stopwatch.StartNew();
            while (math.distance(manager.GetComponentData<LocalToWorld>(root).Position, spot) > 1e-4f)
            {
                Assert.Less(timer.Elapsed.TotalSeconds, MoveSeconds, "waiting for the spawned character to reach " + spot);
                yield return null;
            }
        }

        static Entity BurningOf(EntityManager manager, Entity actor)
        {
            Assert.IsTrue(manager.HasComponent<BurningReference>(actor), "the game baker must store a reference");
            var burning = manager.GetComponentData<BurningReference>(actor).Group;
            Assert.IsTrue(manager.Exists(burning), "Burning was stripped from " + actor);
            Assert.AreEqual(burning, EffectOf(manager, actor));
            var model = manager.GetComponentData<Parent>(burning).Value;
            Assert.AreNotEqual(actor, model);
            Assert.AreEqual(actor, manager.GetComponentData<Parent>(model).Value);
            return burning;
        }

        static void CheckBurning(EntityManager manager, Entity actor, bool visible, Material material)
        {
            var group = BurningOf(manager, actor);
            var shapes = 0;
            foreach (var member in manager.GetBuffer<LinkedEntityGroup>(group))
            {
                Assert.AreEqual(visible, manager.IsEnabled(member.Value));
                if (!manager.HasComponent<MaterialMeshInfo>(member.Value))
                    continue;
                Assert.IsFalse(manager.HasComponent<Skin>(member.Value));
                Assert.AreEqual(4, DepthBelow(manager, member.Value, actor, group));
                var array = manager.GetSharedComponent<RenderMeshArray>(member.Value);
                CheckEffectMaterial(array.GetMaterial(manager.GetComponentData<MaterialMeshInfo>(member.Value)), material);
                shapes++;
            }
            Assert.AreEqual(3, shapes);
        }

        [UnityTest]
        [Timeout(900000)]
        public IEnumerator BurningUnderTheModelKeepsItsBakedReferenceOnEachCharacter()
        {
            TestRigs.RequireGpu();
            var scene = NewScene();
            SceneManager.SetActiveScene(scene);
            CreateFolder();
            var skin = new Material(Shader.Find("SA/Skinned Lit"));
            var plain = new Material(Shader.Find("Universal Render Pipeline/Lit"));
            plain.SetColor("_BaseColor", EffectTint);
            AssetDatabase.CreateAsset(skin, Folder + "/Body.mat");
            AssetDatabase.CreateAsset(plain, Folder + "/Effect.mat");
            Mesh mesh = null;
            AnimationClip clip = null;
            for (var index = 0; index < 4; index++)
            {
                var actor = Character("BurningActor" + index, index == 3 ? SharedBones.PoseOnly : SharedBones.Entities, ref mesh, skin, ref clip, false);
                if (index < 2)
                {
                    UnityEngine.Object.DestroyImmediate(actor.GetComponent<SharedFamilyAuthoring>());
                    actor.GetComponent<RigAuthoring>().Engine = index == 0 ? Engine.Gpu : Engine.Cpu;
                }
                actor.AddComponent<LinkedEntityGroupAuthoring>();
                var burning = new GameObject("Burning");
                burning.transform.SetParent(actor.transform.Find("Armature"), false);
                burning.AddComponent<LinkedEntityGroupAuthoring>();
                var part = new GameObject("Part").transform;
                part.SetParent(burning.transform, false);
                var flame = EffectShape("Flame", part, Vector3.up, plain);
                EffectShape("Ember", part, Vector3.left, plain);
                EffectShape("Spark", part, Vector3.right, plain);
                burning.SetActive(false);
                Assert.AreEqual(0, SkinnedMeshConversion.Convert(actor), "Burning is a switchable group");
                Assert.AreEqual(3, burning.GetComponentsInChildren<MeshRenderer>(true).Length);
                Assert.IsFalse(flame.TryGetComponent<SkinAuthoring>(out _));
                CheckEffectMaterial(flame.GetComponent<MeshRenderer>().sharedMaterial, plain);
            }
            SaveNestedScene(scene, mesh);
            Close(scene);
            SaveClosedHost(NewScene());
            yield return new EnterPlayMode();
            skin = AssetDatabase.LoadAssetAtPath<Material>(Folder + "/Body.mat");
            plain = AssetDatabase.LoadAssetAtPath<Material>(Folder + "/Effect.mat");
            mesh = PreloadMesh(out var characters);
            var world = World.DefaultGameObjectInjectionWorld;
            var manager = world.EntityManager;
            var loaded = SceneSystem.LoadSceneAsync(world.Unmanaged, characters.SceneGUID,
                new SceneSystem.LoadParameters { Flags = SceneLoadFlags.BlockOnImport | SceneLoadFlags.BlockOnStreamIn });
            var timer = Stopwatch.StartNew();
            while (!SceneSystem.IsSceneLoaded(world.Unmanaged, loaded))
            {
                Assert.Less(timer.Elapsed.TotalSeconds, LoadSeconds, "waiting for the closed Burning scene");
                yield return null;
            }
            using var query = manager.CreateEntityQuery(typeof(BurningReference), typeof(Rig));
            using var actors = query.ToEntityArray(Allocator.Persistent);
            Assert.AreEqual(4, actors.Length);
            foreach (var actor in actors)
            {
                CheckBurning(manager, actor, false, plain);
                var first = manager.Instantiate(actor);
                var second = manager.Instantiate(actor);
                var group = BurningOf(manager, first);
                Assert.AreNotEqual(group, BurningOf(manager, actor));
                Assert.AreNotEqual(group, BurningOf(manager, second));
                manager.SetEnabled(group, true);
                yield return null;
                CheckBurning(manager, first, true, plain);
                CheckBurning(manager, second, false, plain);
                CheckBurning(manager, actor, false, plain);
                manager.SetEnabled(group, false);
                manager.SetEnabled(BurningOf(manager, actor), true);
                yield return null;
                CheckBurning(manager, first, false, plain);
                CheckBurning(manager, actor, true, plain);
                CheckBurning(manager, second, false, plain);
                manager.DestroyEntity(first);
                manager.DestroyEntity(second);
                yield return null;
                Assert.IsFalse(manager.Exists(group));
                manager.SetEnabled(BurningOf(manager, actor), false);
            }
            GC.KeepAlive(skin);
            GC.KeepAlive(mesh);
            LogAssert.NoUnexpectedReceived();
        }

        static Entity CheckGameEffect(EntityManager manager, Entity actor, bool visible, Material material)
        {
            var target = manager.GetComponentData<EffectReference>(actor).Effect;
            Assert.AreNotEqual(Entity.Null, target, "GetEntity(Effect, Dynamic) returned an empty reference");
            Assert.IsTrue(manager.Exists(target), "The game baker's target was stripped.");
            Assert.AreEqual(visible, manager.IsEnabled(target));
            var model = manager.GetComponentData<Parent>(target).Value;
            Assert.AreNotEqual(actor, model);
            Assert.AreEqual(actor, manager.GetComponentData<Parent>(model).Value);
            var frames = new HashSet<Entity>();
            var draws = 0;
            var body = 0;
            foreach (var member in manager.GetBuffer<LinkedEntityGroup>(actor))
            {
                var entity = member.Value;
                if (!manager.HasComponent<MaterialMeshInfo>(entity))
                    continue;
                if (manager.HasComponent<Skin>(entity))
                {
                    Assert.AreEqual(actor, manager.GetComponentData<Skin>(entity).Rig);
                    body++;
                    continue;
                }
                Assert.AreEqual(4, DepthBelow(manager, entity, actor, target));
                var part = manager.GetComponentData<Parent>(entity).Value;
                frames.Add(part);
                Assert.AreEqual(target, manager.GetComponentData<Parent>(part).Value);
                Assert.AreEqual(visible, manager.IsEnabled(part));
                Assert.AreEqual(visible, manager.IsEnabled(entity));
                Assert.IsTrue(manager.IsComponentEnabled<MaterialMeshInfo>(entity));
                var array = manager.GetSharedComponent<RenderMeshArray>(entity);
                var info = manager.GetComponentData<MaterialMeshInfo>(entity);
                Assert.IsNotNull(array.GetMesh(info));
                CheckEffectMaterial(array.GetMaterial(info), material);
                draws++;
            }
            Assert.AreEqual(1, body);
            Assert.AreEqual(2, frames.Count);
            Assert.AreEqual(4, draws);
            return target;
        }

        [UnityTest]
        [Timeout(900000)]
        public IEnumerator GameBakerKeepsAnInactiveEffectWithoutGroupAuthoring() => ReferencedEffect(false);

        [UnityTest]
        [Timeout(900000)]
        public IEnumerator GameBakerKeepsAnActiveEffectWithoutGroupAuthoring() => ReferencedEffect(true);

        IEnumerator ReferencedEffect(bool active)
        {
            var scene = NewScene();
            if (SceneManager.GetActiveScene() != scene)
                Assert.IsTrue(SceneManager.SetActiveScene(scene));
            CreateFolder();
            var skin = new Material(Shader.Find("SA/Skinned Lit"));
            var plain = new Material(Shader.Find("Universal Render Pipeline/Lit"));
            plain.SetColor("_BaseColor", EffectTint);
            AssetDatabase.CreateAsset(skin, Folder + "/Body.mat");
            AssetDatabase.CreateAsset(plain, Folder + "/Effect.mat");
            Mesh mesh = null;
            AnimationClip clip = null;
            for (var index = 0; index < 4; index++)
            {
                var actor = Character("SaBakedEffect" + index, index == 3 ? SharedBones.PoseOnly : SharedBones.Entities, ref mesh, skin, ref clip, false);
                if (index < 2)
                {
                    UnityEngine.Object.DestroyImmediate(actor.GetComponent<SharedFamilyAuthoring>());
                    actor.GetComponent<RigAuthoring>().Engine = index == 0 ? Engine.Gpu : Engine.Cpu;
                }
                actor.AddComponent<LinkedEntityGroupAuthoring>();
                var effect = new GameObject("Effect");
                effect.transform.SetParent(actor.transform.Find("Armature"), false);
                for (var branch = 0; branch < 2; branch++)
                {
                    var part = new GameObject("Part" + branch).transform;
                    part.SetParent(effect.transform, false);
                    EffectShape("Fire", part, Vector3.up, plain);
                    EffectShape("Smoke", part, Vector3.right, plain);
                }
                effect.SetActive(active);
                Assert.IsNull(effect.GetComponent<LinkedEntityGroupAuthoring>());
                Assert.AreEqual(0, SkinnedMeshConversion.Convert(actor), "Effect meshes need their original renderer after Set Up Character.");
                foreach (var shape in effect.GetComponentsInChildren<MeshRenderer>(true))
                {
                    Assert.IsFalse(shape.TryGetComponent<SkinAuthoring>(out _), shape.name);
                    CheckEffectMaterial(shape.sharedMaterial, plain);
                }
            }
            SaveNestedScene(scene, mesh);
            Close(scene);
            SaveClosedHost(NewScene());
            yield return new EnterPlayMode();
            Assert.IsTrue(Application.isPlaying);
            plain = AssetDatabase.LoadAssetAtPath<Material>(Folder + "/Effect.mat");
            skin = AssetDatabase.LoadAssetAtPath<Material>(Folder + "/Body.mat");
            mesh = PreloadMesh(out var characters);
            var world = World.DefaultGameObjectInjectionWorld;
            var manager = world.EntityManager;
            var loaded = SceneSystem.LoadSceneAsync(world.Unmanaged, characters.SceneGUID,
                new SceneSystem.LoadParameters { Flags = SceneLoadFlags.BlockOnImport | SceneLoadFlags.BlockOnStreamIn });
            var timer = Stopwatch.StartNew();
            while (!SceneSystem.IsSceneLoaded(world.Unmanaged, loaded))
            {
                Assert.Less(timer.Elapsed.TotalSeconds, LoadSeconds, "waiting for the closed effect scene");
                yield return null;
            }
            using var query = manager.CreateEntityQuery(typeof(EffectReference), typeof(Rig));
            using var actors = query.ToEntityArray(Allocator.Persistent);
            Assert.AreEqual(4, actors.Length);
            foreach (var actor in actors)
            {
                var expected = manager.GetComponentData<EffectReference>(actor).Active != 0;
                var original = CheckGameEffect(manager, actor, expected, plain);
                var clone = manager.Instantiate(actor);
                var twin = manager.Instantiate(actor);
                var copy = CheckGameEffect(manager, clone, expected, plain);
                var other = CheckGameEffect(manager, twin, expected, plain);
                Assert.AreNotEqual(original, copy);
                Assert.AreNotEqual(original, other);
                Assert.AreNotEqual(copy, other);
                manager.SetEnabled(copy, !expected);
                yield return null;
                Assert.AreEqual(!expected, manager.IsEnabled(copy));
                CheckGameEffect(manager, actor, expected, plain);
                CheckGameEffect(manager, twin, expected, plain);
                manager.SetEnabled(copy, expected);
                manager.DestroyEntity(clone);
                manager.DestroyEntity(twin);
                yield return null;
                Assert.IsFalse(manager.Exists(copy));
                Assert.IsFalse(manager.Exists(other));
                CheckGameEffect(manager, actor, expected, plain);
            }
            GC.KeepAlive(skin);
            GC.KeepAlive(mesh);
            LogAssert.NoUnexpectedReceived();
        }

        [UnityTest]
        [Timeout(900000)]
        public IEnumerator DisabledEffectCanBeSwitchedOnEachSpawnedCharacter()
        {
            TestRigs.RequireGpu();
            var scene = NewScene();
            SceneManager.SetActiveScene(scene);
            CreateFolder();
            var skin = new Material(Shader.Find("SA/Skinned Lit"));
            var plain = new Material(Shader.Find("Universal Render Pipeline/Lit"));
            AssetDatabase.CreateAsset(skin, Folder + "/Body.mat");
            AssetDatabase.CreateAsset(plain, Folder + "/Effect.mat");
            Mesh mesh = null;
            var second = new Material(skin);
            AssetDatabase.CreateAsset(second, Folder + "/Second.mat");
            for (var i = 2; i <= 3; i++)
                AddEffect(NestedCharacter(i, new[] { skin, second }, ref mesh), plain);
            SaveNestedScene(scene, mesh);
            Close(scene);
            SaveClosedHost(NewScene());
            yield return new EnterPlayMode();
            skin = AssetDatabase.LoadAssetAtPath<Material>(Folder + "/Body.mat");
            second = AssetDatabase.LoadAssetAtPath<Material>(Folder + "/Second.mat");
            Assert.IsTrue(skin != null && second != null, "Missing body materials before streaming");
            plain = AssetDatabase.LoadAssetAtPath<Material>(Folder + "/Effect.mat");
            Assert.IsTrue(plain != null, "Missing original effect material before streaming");
            mesh = PreloadMesh(out var characters);
            var world = World.DefaultGameObjectInjectionWorld;
            var manager = world.EntityManager;
            var loadedScene = SceneSystem.LoadSceneAsync(world.Unmanaged, characters.SceneGUID,
                new SceneSystem.LoadParameters { Flags = SceneLoadFlags.BlockOnImport | SceneLoadFlags.BlockOnStreamIn });
            var timer = Stopwatch.StartNew();
            var players = Players(manager, 0f);
            while (players[2] == Entity.Null || players[3] == Entity.Null || !SceneSystem.IsSceneLoaded(world.Unmanaged, loadedScene))
            {
                Assert.Less(timer.Elapsed.TotalSeconds, LoadSeconds, "waiting for the CPU and GPU characters in the closed SubScene");
                yield return null;
                players = Players(manager, 0f);
            }
            for (var i = 2; i <= 3; i++)
            {
                var original = players[i];
                var home = manager.GetComponentData<LocalTransform>(original).Position;
                CheckEffect(manager, original, false, plain);
                var clone = manager.Instantiate(original);
                var neighbor = manager.Instantiate(original);
                var effect = EffectOf(manager, clone);
                Assert.AreNotEqual(EffectOf(manager, original), effect);
                Assert.AreNotEqual(EffectOf(manager, neighbor), effect);
                var placed = manager.GetComponentData<LocalTransform>(clone);
                placed.Position = Spot;
                manager.SetComponentData(clone, placed);
                manager.SetEnabled(effect, true);
                yield return null;
                yield return WaitForPlace(manager, clone, Spot);
                CheckEffect(manager, clone, true, plain);
                CheckEffect(manager, original, false, plain);
                CheckEffect(manager, neighbor, false, plain);
                CheckFollows(manager, original, clone, Spot, i);
                CheckFollows(manager, original, neighbor, home, i);
                manager.SetEnabled(effect, false);
                CheckEffect(manager, clone, false, plain);
                manager.DestroyEntity(clone);
                yield return null;
                Assert.IsFalse(manager.Exists(effect));
                manager.SetEnabled(EffectOf(manager, neighbor), true);
                yield return null;
                CheckEffect(manager, neighbor, true, plain);
                CheckEffect(manager, original, false, plain);
                CheckFollows(manager, original, neighbor, home, i);
                manager.DestroyEntity(neighbor);
            }
            GC.KeepAlive(skin);
            GC.KeepAlive(second);
            GC.KeepAlive(mesh);
            LogAssert.NoUnexpectedReceived();
        }

        static Entity[] Players(EntityManager manager, float height)
        {
            var players = new Entity[4];
            using var query = manager.CreateEntityQuery(typeof(Skin), typeof(SkinBinding), typeof(LocalToWorld));
            using var skins = query.ToEntityArray(Allocator.Temp);
            foreach (var skin in skins)
            {
                var rig = manager.GetComponentData<Skin>(skin).Rig;
                if (!manager.HasComponent<LocalTransform>(rig) || manager.GetComponentData<SkinBinding>(skin).MatrixBase == 0)
                    continue;
                var position = manager.GetComponentData<LocalTransform>(rig).Position;
                var index = (int)math.round(position.x / 4f);
                if (index >= 0 && index < players.Length && math.distance(position, new float3(index * 4f, height, 2f)) < 0.001f)
                    players[index] = rig;
            }
            return players;
        }

        static void CheckSkinnedPlayers(World world, Entity[] players, float4x4[] roots, bool moved)
        {
            var manager = world.EntityManager;
            var skinning = world.GetExistingSystemManaged<SkinningSystem>();
            using var query = manager.CreateEntityQuery(typeof(Skin), typeof(SkinBinding));
            using var skins = query.ToEntityArray(Allocator.Temp);
            for (var i = 0; i < players.Length; i++)
            {
                var rig = players[i];
                Assert.AreEqual(i == 3, manager.HasComponent<CpuEngine>(rig));
                var count = 0;
                foreach (var skin in skins)
                {
                    if (manager.GetComponentData<Skin>(skin).Rig != rig)
                        continue;
                    count++;
                    var actual = manager.GetComponentData<LocalToWorld>(skin).Value;
                    var expected = math.mul(roots[i], NestedPlacement(i % 3));
                    for (var column = 0; column < 4; column++)
                        Assert.Less(math.cmax(math.abs(expected[column] - actual[column])), 1e-4f, "Player" + i + " column " + column);
                    var matrices = Palette(skinning, manager, skin);
                    Assert.AreEqual(4, matrices.Length);
                    for (var b = 0; b < matrices.Length; b++)
                    {
                        var vertex = new float3(b % 2, b / 2, 0f) - new float3(0.2f, 0.1f, -0.3f);
                        var skinned = math.transform(actual, math.transform(matrices[b], vertex));
                        if (moved && i != 0 && b == 3)
                            vertex.y += 0.25f;
                        var target = math.transform(expected, vertex);
                        Assert.Less(math.distance(target, skinned), 1e-4f, $"Player{i} vertex {b} moved={moved} expected={target} actual={skinned} palette={matrices[b]}");
                    }
                }
                Assert.Greater(count, 0, "Player" + i + " lost its skin");
            }
        }

        static IEnumerator WaitForSkinning(World world)
        {
            var skinning = world.GetExistingSystemManaged<SkinningSystem>();
            var version = skinning.LastSystemVersion;
            var timer = Stopwatch.StartNew();
            while (skinning.LastSystemVersion == version)
            {
                Assert.Less(timer.Elapsed.TotalSeconds, LoadSeconds, "waiting for the updated skin palette");
                yield return null;
            }
        }

        static IEnumerator MoveNestedPlayers(float height, GameObject retire = null)
        {
            var world = World.DefaultGameObjectInjectionWorld;
            var manager = world.EntityManager;
            var timer = Stopwatch.StartNew();
            var players = Players(manager, height);
            while (Array.IndexOf(players, Entity.Null) >= 0)
            {
                Assert.Less(timer.Elapsed.TotalSeconds, LoadSeconds, "waiting for four bound skins");
                yield return null;
                players = Players(manager, height);
            }
            var roots = new float4x4[players.Length];
            for (var i = 0; i < players.Length; i++)
                roots[i] = float4x4.Translate(new float3(i * 4f, height, 2f));
            CheckSkinnedPlayers(world, players, roots, false);
            for (var i = 1; i < players.Length; i++)
            {
                var local = manager.GetComponentData<LocalTransform>(players[i]);
                local.Position.z += 3f;
                local.Scale = 1f + 0.25f * i;
                local.Rotation = quaternion.RotateY(0.3f * i);
                manager.SetComponentData(players[i], local);
                roots[i] = local.ToMatrix();
                var states = manager.GetBuffer<ClipState>(players[i]);
                var clips = manager.GetBuffer<ClipAsset>(players[i]);
                Playback.Play(ref states, Names.ClipAt(clips.AsNativeArray().AsReadOnlySpan(), 0), PlayOptions.Default.WithWrap(Wrap.Loop));
            }
            for (var i = 1; i < players.Length; i++)
            {
                while (manager.GetBuffer<ClipState>(players[i], true)[0].Phase == 0f)
                {
                    Assert.Less(timer.Elapsed.TotalSeconds, LoadSeconds, "waiting for Lift playback on Player" + i);
                    yield return null;
                }
            }
            yield return WaitForSkinning(world);
            CheckSkinnedPlayers(world, players, roots, true);
            if (retire == null)
                yield break;
            retire.SetActive(false);
            EditorUtility.SetDirty(retire);
            while (manager.Exists(players[2]) && !manager.HasComponent<Disabled>(players[2]))
            {
                Assert.Less(timer.Elapsed.TotalSeconds, LoadSeconds, "waiting for the edited player to leave");
                yield return null;
            }
            yield return WaitForSkinning(world);
            Array.Resize(ref players, 2);
            CheckSkinnedPlayers(world, players, roots, true);
        }

        [UnityTest]
        [Timeout(900000)]
        public IEnumerator NestedSkinsFollowTheirOwnRigInClosedAndOpenSubScenes()
        {
            TestRigs.RequireGpu();
            var scene = NewScene();
            SceneManager.SetActiveScene(scene);
            CreateFolder();
            var materials = new Material[2];
            for (var i = 0; i < materials.Length; i++)
            {
                materials[i] = new Material(Shader.Find("SA/Skinned Lit"));
                AssetDatabase.CreateAsset(materials[i], Folder + "/Part" + i + ".mat");
            }
            Mesh mesh = null;
            for (var i = 0; i < 4; i++)
                NestedCharacter(i, materials, ref mesh);
            SaveNestedScene(scene, mesh);
            Close(scene);
            SaveClosedHost(NewScene());
            yield return new EnterPlayMode();
            mesh = PreloadMesh(out var characters);
            characters.enabled = true;
            Assert.IsFalse(characters.IsLoaded);
            yield return MoveNestedPlayers(0f);
            GC.KeepAlive(mesh);
            Unity.Scenes.Editor.SubSceneUtility.EditScene(characters);
            yield return null;
            Assert.IsTrue(characters.IsLoaded);
            GameObject retire = null;
            foreach (var player in characters.EditingScene.GetRootGameObjects())
            {
                var filter = player.GetComponentInChildren<SkinAuthoring>().GetComponent<MeshFilter>();
                Assert.AreEqual(MeshPath, AssetDatabase.GetAssetPath(filter.sharedMesh));
                player.transform.position += Vector3.up;
                EditorUtility.SetDirty(player.transform);
                if (player.name == "Player2")
                    retire = player;
            }
            Assert.IsNotNull(retire);
            yield return MoveNestedPlayers(1f, retire);
            var editingScene = characters.EditingScene;
            yield return SceneManager.UnloadSceneAsync(editingScene);
            Assert.IsFalse(editingScene.isLoaded);
            LogAssert.NoUnexpectedReceived();
        }

        [UnityTest]
        [Timeout(900000)]
        public IEnumerator ACharacterBakedWithoutBoneEntitiesPlaysLikeOneBakedWithThem()
        {
            TestRigs.RequireGpu();
            var scene = NewScene();
            CreateFolder();
            var shader = Shader.Find("SA/Skinned Lit");
            Assert.IsNotNull(shader, "the SA skinned shader was not found");
            var material = new Material(shader);
            AssetDatabase.CreateAsset(material, Folder + "/Skin.mat");
            Mesh mesh = null;
            AnimationClip clip = null;
            SceneManager.MoveGameObjectToScene(Character(WithBones, SharedBones.Entities, ref mesh, material, ref clip, false), scene);
            var poseOnly = Character(PoseOnly, SharedBones.PoseOnly, ref mesh, material, ref clip, false);
            poseOnly.GetComponent<RigAuthoring>().SampleRate = 0f;
            var renderTransform = poseOnly.GetComponentInChildren<SkinAuthoring>().transform;
            float4x4 rigFromMesh = poseOnly.transform.worldToLocalMatrix * renderTransform.localToWorldMatrix;
            SceneManager.MoveGameObjectToScene(poseOnly, scene);
            var visualsRig = Character(VisualsRig, SharedBones.PoseOnly, ref mesh, material, ref clip, false);
            var visuals = new GameObject("Visuals");
            visuals.transform.SetParent(visualsRig.transform, false);
            visuals.AddComponent<MeshFilter>().sharedMesh = mesh;
            visuals.AddComponent<MeshRenderer>().sharedMaterial = material;
            visualsRig.GetComponentInChildren<SkinAuthoring>().transform.SetParent(visuals.transform, true);
            SceneManager.MoveGameObjectToScene(visualsRig, scene);
            SceneManager.MoveGameObjectToScene(Character(Attached, SharedBones.PoseOnly, ref mesh, material, ref clip, true), scene);
            var path = Folder + "/Sub.unity";
            Assert.IsTrue(EditorSceneManager.SaveScene(scene, path), "the sub scene was not saved");
            Close(scene);
            AssetDatabase.Refresh();
            mesh = AssetDatabase.LoadAssetAtPath<Mesh>(MeshPath);
            Assert.IsTrue(mesh != null, "the saved skin mesh did not load");
            const string rejection = "SA: " + Attached + ": Bones is PoseOnly, but renderer 'Prop' sits under bone 'Prop' and needs that bone entity to carry it. Set Bones to Entities on SharedFamilyAuthoring, or skin the renderer.";
            LogAssert.Expect(LogType.Error, new Regex(@"\A(?:" + WorkerPrefix + ")?" + Regex.Escape(rejection) + @"\z"));
            var world = Load(path, out var sceneEntity);
            try
            {
                var waited = Stopwatch.StartNew();
                while (!SceneSystem.IsSceneLoaded(world.Unmanaged, sceneEntity))
                {
                    if (waited.Elapsed.TotalSeconds > LoadSeconds)
                        Assert.Fail("the baked sub scene did not load within " + LoadSeconds + " s; the Editor's import of it stalled");
                    world.Update();
                    yield return null;
                }
                world.Update();
                world.EntityManager.CompleteAllTrackedJobs();
                Check(world, rigFromMesh);
                CheckVisuals(world);
                GC.KeepAlive(mesh);
                LogAssert.NoUnexpectedReceived();
            }
            finally
            {
                world.Dispose();
            }
        }


        [UnityTest]
        [Timeout(900000)]
        public IEnumerator AMeshOutsideTheSkeletonKeepsItsParentWhenBaked()
        {
            var scene = NewScene();
            CreateFolder();
            var root = new GameObject("Character");
            var hips = new GameObject("Hips").transform;
            hips.SetParent(root.transform, false);
            var spine = new GameObject("Spine").transform;
            spine.SetParent(hips, false);
            spine.localPosition = Vector3.up;
            var head = new GameObject("Head").transform;
            head.SetParent(spine, false);
            head.localPosition = Vector3.right;
            var holder = new GameObject("Body");
            holder.transform.SetParent(root.transform, false);
            var bones = new[] { hips, spine, head };
            var mesh = SkinMesh(holder.transform, bones);
            AssetDatabase.CreateAsset(mesh, MeshPath);
            var body = holder.AddComponent<SkinnedMeshRenderer>();
            body.sharedMesh = mesh;
            body.bones = bones;
            body.sharedMaterial = new Material(Shader.Find("SA/Skinned Lit"));
            AssetDatabase.CreateAsset(body.sharedMaterial, Folder + "/Skin.mat");
            var burning = new GameObject("Burning");
            burning.transform.SetParent(root.transform, false);
            var flame = GameObject.CreatePrimitive(PrimitiveType.Cube);
            flame.name = "Flame";
            UnityEngine.Object.DestroyImmediate(flame.GetComponent<Collider>());
            flame.transform.SetParent(burning.transform, false);
            var rigAuthoring = root.AddComponent<RigAuthoring>();
            rigAuthoring.DiscoverClips = false;
            SkinnedMeshConversion.Convert(root);
            SceneManager.MoveGameObjectToScene(root, scene);
            var path = Folder + "/Sub.unity";
            Assert.IsTrue(EditorSceneManager.SaveScene(scene, path), "the sub scene was not saved");
            Close(scene);
            AssetDatabase.Refresh();
            mesh = AssetDatabase.LoadAssetAtPath<Mesh>(MeshPath);
            var world = Load(path, out var sceneEntity);
            try
            {
                var waited = Stopwatch.StartNew();
                while (!SceneSystem.IsSceneLoaded(world.Unmanaged, sceneEntity))
                {
                    if (waited.Elapsed.TotalSeconds > LoadSeconds)
                        Assert.Fail("the baked sub scene did not load within " + LoadSeconds + " s; the Editor's import of it stalled");
                    world.Update();
                    yield return null;
                }
                world.Update();
                var manager = world.EntityManager;
                manager.CompleteAllTrackedJobs();
                using var rigs = manager.CreateEntityQuery(typeof(Rig));
                var rig = rigs.GetSingletonEntity();
                Assert.AreEqual(1, MeshesOnAChildOf(manager, rig), "the mesh lost its parent when the character was baked");
                GC.KeepAlive(mesh);
                LogAssert.NoUnexpectedReceived();
            }
            finally
            {
                world.Dispose();
            }
        }

        static int MeshesOnAChildOf(EntityManager manager, Entity rig)
        {
            var count = 0;
            using (var query = manager.CreateEntityQuery(ComponentType.ReadOnly<MaterialMeshInfo>(), ComponentType.ReadOnly<Parent>()))
            using (var entities = query.ToEntityArray(Allocator.Temp))
                foreach (var entity in entities)
                {
                    var parent = manager.GetComponentData<Parent>(entity).Value;
                    if (manager.HasComponent<Parent>(parent) && manager.GetComponentData<Parent>(parent).Value == rig)
                        count++;
                }
            return count;
        }

        const string BudgetPrefix = "SA: Budget rig: clip 'Long clip'";
        const string BudgetMismatch = "SA bake probe: the fresh SubScene baker diagnostic differed.";
        const string BudgetMissing = "SA bake probe: no fresh diagnostic from the SubScene baker.";
        const string WorkerPrefix = @"\[Worker[0-9]{1,3}\] ";
        const int MaxFreshLogBytes = 256 * 1024;

        static readonly Regex WorkerBudget = new Regex(@"\A(?<worker>" + WorkerPrefix + ")(?<body>" +
            Regex.Escape(BudgetPrefix) + @"[^\r\n]*)\z", RegexOptions.CultureInvariant);

        static bool HasBakerOrigin(string stack)
        {
            return HasFrame(stack, "SA.Editor.RigBaker", "ReportBakeError") &&
                HasFrame(stack, "SA.Editor.RigBaker", "Bake") &&
                HasFrame(stack, "Unity.Scenes.Editor.SubSceneImporter", "OnImportAsset");
        }

        static bool HasFrame(string stack, string type, string method)
        {
            return Regex.IsMatch(stack, @"^[ \t]*(?:" + WorkerPrefix + @")?(?:at[ \t]+)?" +
                Regex.Escape(type) + "[.:]" + method + @"[ \t]*\(", RegexOptions.Multiline | RegexOptions.CultureInvariant);
        }

        static bool ReadBudgetDiagnostics(FileStream log, long start, string expected)
        {
            var size = log.Length - start;
            Assert.IsTrue(size >= 0 && size <= MaxFreshLogBytes, "SA bake probe: the fresh Editor log range was invalid.");
            var bytes = new byte[(int)size];
            log.Position = start;
            for (var read = 0; read < bytes.Length;)
            {
                var count = log.Read(bytes, read, bytes.Length - read);
                Assert.Greater(count, 0, "SA bake probe: the Editor log changed during capture.");
                read += count;
            }
            var lines = Encoding.UTF8.GetString(bytes).Split('\n');
            var found = false;
            for (var i = 0; i < lines.Length - 1; i++)
            {
                var hit = WorkerBudget.Match(lines[i].TrimEnd('\r'));
                if (!hit.Success)
                    continue;
                var worker = hit.Groups["worker"].Value;
                var stack = new StringBuilder();
                for (var j = i + 1; j < lines.Length - 1 && j <= i + 40; j++)
                {
                    var line = lines[j].TrimEnd('\r');
                    if (line.StartsWith("[Worker", StringComparison.Ordinal) &&
                        !line.StartsWith(worker, StringComparison.Ordinal))
                        break;
                    var body = line.StartsWith(worker, StringComparison.Ordinal) ? line.Substring(worker.Length) : line;
                    if (body.Length == 0 || body.StartsWith("SA:", StringComparison.Ordinal))
                        break;
                    stack.AppendLine(body);
                }
                if (!HasBakerOrigin(stack.ToString()))
                    continue;
                Assert.IsTrue(string.Equals(expected, hit.Groups["body"].Value, StringComparison.Ordinal), BudgetMismatch);
                found = true;
            }
            return found;
        }

        [UnityTest]
        [Timeout(120000)]
        public IEnumerator RealBakerReportsTheOverBudgetClip()
        {
            var folderName = "SA.ClipBudget." + Guid.NewGuid().ToString("N");
            var folder = "Assets/" + folderName;
            Scene scene = default;
            try
            {
                scene = NewScene();
                Assert.IsNotEmpty(AssetDatabase.CreateFolder("Assets", folderName));
                var root = new GameObject("Budget rig");
                SceneManager.MoveGameObjectToScene(root, scene);
                for (var i = 0; i < 69; i++)
                {
                    var bone = new GameObject("Bone" + i);
                    bone.transform.SetParent(root.transform, false);
                }
                const string clipName = "Long clip";
                var clipPath = folder + "/" + clipName + ".anim";
                var clip = new AnimationClip { name = clipName, frameRate = 30f };
                clip.SetCurve("Bone0", typeof(Transform), "m_LocalPosition.x", AnimationCurve.Linear(0f, 0f, 85f, 1f));
                AssetDatabase.CreateAsset(clip, clipPath);
                clip = AssetDatabase.LoadAssetAtPath<AnimationClip>(clipPath);
                Assert.IsTrue(clip != null, "The persisted budget clip could not be loaded.");
                Assert.IsTrue(clip.name == clipName, "The persisted budget clip name changed.");
                Assert.IsTrue(clip.length == 85f, "The persisted budget clip duration changed.");
                var rig = root.AddComponent<RigAuthoring>();
                rig.Engine = Engine.Cpu;
                rig.DiscoverClips = false;
                rig.SampleRate = 120f;
                rig.Clips.Add(clip);
                const string diagnostic = "SA: Budget rig: clip 'Long clip' (85 s) exceeds the sampling memory limit at 120 Hz: 69 bones, 10201 frames, 703869 samples, estimated 270285696 bytes requested, 268435456 bytes allowed. Lower Sample Rate on Rig Authoring or split the clip.";
                var path = folder + "/Budget.unity";
                Assert.IsTrue(EditorSceneManager.SaveScene(scene, path));
                Close(scene);
                scene = default;
                AssetDatabase.Refresh(ImportAssetOptions.ForceSynchronousImport);

                var logPath = Application.consoleLogPath;
                Assert.IsFalse(string.IsNullOrEmpty(logPath), "SA bake probe: the Editor has no console log path.");
                using var log = new FileStream(logPath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
                var start = log.Length;
                var messages = new List<(string Message, string Body)>();
                void Capture(string message, string stack, LogType type)
                {
                    if (type != LogType.Error || !HasBakerOrigin(stack))
                        return;
                    var hit = WorkerBudget.Match(message);
                    var body = hit.Success ? hit.Groups["body"].Value : message;
                    if (body.StartsWith(BudgetPrefix, StringComparison.Ordinal))
                        lock (messages)
                            messages.Add((message, body));
                }

                EntitySceneImporterDeterminismChecker.Result import;
                Application.logMessageReceivedThreaded += Capture;
                try
                {
                    import = EntitySceneImporterDeterminismChecker.Check(path);
                }
                finally
                {
                    Application.logMessageReceivedThreaded -= Capture;
                }
                bool found;
                lock (messages)
                {
                    foreach (var message in messages)
                        LogAssert.Expect(LogType.Error, message.Message);
                    foreach (var message in messages)
                        Assert.IsTrue(string.Equals(diagnostic, message.Body, StringComparison.Ordinal), BudgetMismatch);
                    found = messages.Count != 0;
                }
                Assert.IsTrue(import.Success, "SA bake probe: the synchronous SubScene import did not finish successfully.");

                var waited = Stopwatch.StartNew();
                while (!found && !(found = ReadBudgetDiagnostics(log, start, diagnostic)) && waited.Elapsed.TotalSeconds < 5)
                    yield return null;
                Assert.IsTrue(found, BudgetMissing);
                LogAssert.NoUnexpectedReceived();
            }
            finally
            {
                if (scene.IsValid() && scene.isLoaded)
                    Close(scene);
                if (AssetDatabase.IsValidFolder(folder))
                    AssetDatabase.DeleteAsset(folder);
            }
        }

        static void CheckVisuals(World world)
        {
            var manager = world.EntityManager;
            var rig = Find(manager, VisualsRig);
            Assert.AreNotEqual(Entity.Null, rig);
            Assert.IsFalse(manager.HasBuffer<BoneEntity>(rig));
            var skin = SkinOf(manager, rig);
            Assert.AreNotEqual(Entity.Null, skin);
            var visuals = manager.GetComponentData<Parent>(skin).Value;
            Assert.AreNotEqual(rig, visuals);
            Assert.AreEqual(rig, manager.GetComponentData<Parent>(visuals).Value);

            var transforms = world.GetOrCreateSystemManaged<TransformSystemGroup>();
            transforms.AddSystemToUpdateList(world.GetOrCreateSystem<ParentSystem>());
            transforms.AddSystemToUpdateList(world.GetOrCreateSystem<LocalToWorldSystem>());
            transforms.SortSystems();
            transforms.Update();
            var before = manager.GetComponentData<LocalToWorld>(skin).Position;
            var translation = new float3(0.5f, -0.75f, 1.25f);
            var local = manager.GetComponentData<LocalTransform>(visuals);
            local.Position += translation;
            manager.SetComponentData(visuals, local);
            transforms.Update();
            var after = manager.GetComponentData<LocalToWorld>(skin).Position;
            Assert.Less(math.distance(before + translation, after), 1e-6f);
        }

        static void Check(World world, float4x4 rigFromMesh)
        {
            {
                var manager = world.EntityManager;
                var withBones = Find(manager, WithBones);
                var poseOnly = Find(manager, PoseOnly);
                var attached = Find(manager, Attached);
                Assert.AreNotEqual(Entity.Null, withBones, "the character with bone entities was not baked");
                Assert.AreNotEqual(Entity.Null, poseOnly, "the character without bone entities was not baked");
                Assert.IsTrue(manager.HasComponent<Rig>(withBones) && manager.HasComponent<Rig>(poseOnly));
                Assert.IsTrue(attached == Entity.Null || !manager.HasComponent<Rig>(attached), "a renderer under a bone must stop a PoseOnly rig from baking");
                var boneCount = manager.GetComponentData<Rig>(withBones).Value.Value.Bones.Length;
                Assert.AreEqual(boneCount, manager.GetComponentData<Rig>(poseOnly).Value.Value.Bones.Length);
                Assert.IsTrue(manager.HasBuffer<BoneEntity>(withBones));
                Assert.AreEqual(boneCount, manager.GetBuffer<BoneEntity>(withBones).Length);
                Assert.IsFalse(manager.HasBuffer<BoneEntity>(poseOnly), "a PoseOnly rig must not carry bone entities");
                Assert.IsTrue(manager.HasComponent<CpuEngine>(poseOnly) && manager.HasComponent<SharedTimeline>(poseOnly));
                Assert.IsTrue(manager.HasComponent<SharedCulled>(poseOnly) && !SharedFamilyControl.IsCulled(manager, poseOnly), "a baked rig carries the culling switch, turned off");
                using (var driven = manager.CreateEntityQuery(typeof(PoseDriven)))
                    Assert.AreEqual(boneCount, driven.CalculateEntityCount(), "only the character with bone entities may keep its bones");
                var belowWithBones = Below(manager, withBones);
                var belowPoseOnly = Below(manager, poseOnly);
                TestContext.WriteLine("PoseOnlyBakeEntities below the rig: " + belowWithBones + " with bone entities, " + belowPoseOnly + " without");
                Assert.GreaterOrEqual(belowWithBones, boneCount, "the character with bone entities lost its bones");
                Assert.Less(belowPoseOnly, 4, "the PoseOnly character still carries bone entities");
                var skinWithBones = SkinOf(manager, withBones);
                var skinPoseOnly = SkinOf(manager, poseOnly);
                Assert.AreNotEqual(Entity.Null, skinWithBones, "the skin of the character with bone entities was not baked");
                Assert.AreNotEqual(Entity.Null, skinPoseOnly, "the skin of the character without bone entities was not baked");
                Assert.AreEqual(poseOnly, manager.GetComponentData<Parent>(skinPoseOnly).Value);
                var skinLocal = manager.GetComponentData<LocalTransform>(skinPoseOnly).ToMatrix();
                var skinPost = manager.GetComponentData<PostTransformMatrix>(skinPoseOnly).Value;
                var actual = math.mul(skinLocal, skinPost);
                for (var column = 0; column < 4; column++)
                    Assert.Less(math.cmax(math.abs(rigFromMesh[column] - actual[column])), 1e-6f);
                var pose = world.GetOrCreateSystemManaged<SharedFamilySystem>();
                var skinning = world.GetOrCreateSystemManaged<SkinningSystem>();
                var palette = world.GetOrCreateSystemManaged<SharedFamilyPaletteSystem>();
                var elapsed = 0.0;
                float4x4[] first = null;
                var moved = 0f;
                for (var step = 0; step < 12; step++)
                {
                    var seconds = step == 0 ? 0f : 1f / 60f;
                    elapsed += seconds;
                    world.SetTime(new Unity.Core.TimeData(elapsed, seconds));
                    pose.Update();
                    manager.CompleteAllTrackedJobs();
                    skinning.Update();
                    palette.Update();
                    manager.CompleteAllTrackedJobs();
                    var a = Palette(skinning, manager, skinWithBones);
                    var b = Palette(skinning, manager, skinPoseOnly);
                    Assert.AreEqual(a.Length, b.Length);
                    for (var k = 0; k < a.Length; k++)
                        Assert.IsTrue(a[k].Equals(b[k]), "step " + step + " palette bone " + k + " differs between the two characters");
                    if (first == null)
                        first = a;
                    for (var k = 0; k < a.Length; k++)
                        moved = math.max(moved, math.cmax(math.abs(a[k].c3 - first[k].c3)));
                }
                Assert.Greater(moved, 0.001f, "the baked clip did not move the skin");
                Assert.AreEqual(1, manager.GetComponentData<SharedPoseState>(poseOnly).Native, "the rig job fell back to managed code");
                var local = new NativeArray<BonePose>(boneCount, Allocator.Temp);
                Assert.IsTrue(SharedFamilyPose.TryCopyLocal(manager, poseOnly, local));
                var entities = manager.GetBuffer<BoneEntity>(withBones).ToNativeArray(Allocator.Temp);
                for (var b = 0; b < boneCount; b++)
                {
                    var transform = manager.GetComponentData<LocalTransform>(entities[b].Value);
                    Assert.IsTrue(transform.Position.Equals(local[b].Position) && transform.Rotation.value.Equals(local[b].Rotation.value),
                        "bone " + b + " of the PoseOnly character is not where the bone entity of the other character is");
                }
                Assert.AreEqual(boneCount, skinning.CpuPoseCount, "only the character with bone entities sends bone matrices to the GPU");
                TestContext.WriteLine("PoseOnlyBake bones " + boneCount + " moved " + moved.ToString("R", System.Globalization.CultureInfo.InvariantCulture));
            }
        }
    }
}
