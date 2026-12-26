using NUnit.Framework;
using SA.Animation;
using SA.Motion.Numerics;
using Unity.Collections;
using Unity.Entities;
using Unity.Mathematics;
using Unity.Transforms;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;
using Hash128 = Unity.Entities.Hash128;

namespace SA.Tests
{
    public class SkinningShaderTests
    {
        [Test]
        public void SkinningSystemInitializesTheSentinelBeforeAnySkinIsLoaded()
        {
            TestRigs.RequireGpu();
            AssertStartupSentinels();
        }

        static void AssertStartupSentinels()
        {
            using var world = new World("SA.ShaderStartup");
            var system = world.GetOrCreateSystemManaged<SkinningSystem>();
            var matrices = new float4x4[1];
            system.SkinMatrixBuffer.GetData(matrices);
            Assert.AreEqual(float4x4.identity, matrices[0]);
            var influences = new uint4[1];
            system.Registry.InfluenceBuffer.Buffer.GetData(influences);
            Assert.AreEqual(uint4.zero, influences[0]);
        }

        [Test, Explicit("Allocates large influence buffers to exercise the dispatch boundary.")]
        public void AnotherWorldCanGrowTheInfluenceBufferWithoutLosingLiveSkinData()
        {
            TestRigs.RequireGpu();
            const int boundary = 65535 * 64;
            using var rig = TestRigs.Build();
            using var firstSkin = LargeSkin(1, boundary + 4);
            using var nextSkin = LargeSkin(2, 8);
            using var firstWorld = new World("SA.Influences.Live");
            using var nextWorld = new World("SA.Influences.Streaming");
            var skinEntity = AddSkin(firstWorld, rig, firstSkin);
            var firstSystem = firstWorld.GetOrCreateSystemManaged<SkinningSystem>();
            firstSystem.Update();
            var start = (int)firstWorld.EntityManager.GetComponentData<SkinBinding>(skinEntity).InfluenceBase;
            Assert.Greater(start, 0);
            var previous = firstSystem.SharedInfluenceBuffer;
            Assert.Greater(previous.count, boundary);
            AssertInfluences(previous, start, boundary);

            AddSkin(nextWorld, rig, nextSkin);
            nextWorld.GetOrCreateSystemManaged<SkinningSystem>().Update();
            var grown = firstSystem.SharedInfluenceBuffer;
            Assert.AreNotSame(previous, grown);
            AssertInfluences(grown, start, boundary);
            firstSystem.Update();
            Assert.AreEqual((uint)start, firstWorld.EntityManager.GetComponentData<SkinBinding>(skinEntity).InfluenceBase);
            AssertInfluences(grown, start, boundary);
        }

        [Test]
        public void LastWorldRestoresUnskinnedLightingBeforeTheNextEditorUpdate()
        {
            TestRigs.RequireGpu();
            using var rig = TestRigs.Build();
            var offset = float4x4.Translate(new float3(2, 0, 0));
            using var liveSkin = LargeSkin(1, 20, offset);
            using var streamedSkin = LargeSkin(2, 32);
            GraphicsBuffer matrices;
            GraphicsBuffer influences;
            using (var live = new World("SA.Shader.Live"))
            {
                var entity = AddSkin(live, rig, liveSkin);
                var system = live.GetOrCreateSystemManaged<SkinningSystem>();
                system.Update();
                var binding = live.EntityManager.GetComponentData<SkinBinding>(entity);
                Assert.Greater(binding.MatrixBase, 0u);
                Assert.Greater(binding.InfluenceBase, 0u);
                AssertMatrix(system.SkinMatrixBuffer, binding.MatrixBase, offset);
                var original = system.SharedInfluenceBuffer;
                using (var streaming = new World("SA.Shader.Streaming"))
                {
                    AddSkin(streaming, rig, streamedSkin);
                    streaming.GetOrCreateSystemManaged<SkinningSystem>().Update();
                    matrices = system.SkinMatrixBuffer;
                    influences = system.SharedInfluenceBuffer;
                    Assert.AreNotSame(original, influences);
                }
                Assert.IsFalse(original.IsValid());
                Assert.AreSame(matrices, system.SkinMatrixBuffer);
                Assert.AreSame(influences, system.SharedInfluenceBuffer);
                AssertInfluences(influences, (int)binding.InfluenceBase, 16);
                AssertMatrix(matrices, binding.MatrixBase, offset);
                system.Update();
                Assert.AreEqual(binding, live.EntityManager.GetComponentData<SkinBinding>(entity));
                AssertMatrix(matrices, binding.MatrixBase, offset);
            }
            Assert.IsFalse(matrices.IsValid());
            Assert.IsFalse(influences.IsValid());
            AssertExposureParity();
            AssertStartupSentinels();
            AssertExposureParity();
        }

        static void AssertMatrix(GraphicsBuffer matrices, uint index, float4x4 expected)
        {
            var palette = new float4x4[1];
            matrices.GetData(palette, 0, (int)index, 1);
            Assert.AreEqual(expected, palette[0]);
        }

        static BlobAssetReference<SkinBlob> LargeSkin(uint id, int count, float4x4? meshFromRig = null)
        {
            using var builder = new BlobBuilder(Allocator.Temp);
            ref var skin = ref builder.ConstructRoot<SkinBlob>();
            skin.Id = new Hash128(id, 1, 2, 3);
            skin.MeshFromRig = PoseAlgebra.Affine(meshFromRig ?? GpuFrame.Identity);
            builder.Allocate(ref skin.Bones, 1)[0] = 0;
            builder.Allocate(ref skin.Bindposes, 1)[0] = PoseAlgebra.Affine(GpuFrame.Identity);
            var influences = builder.Allocate(ref skin.Influences, count);
            for (var i = 0; i < count; i++)
                influences[i] = new uint4(0, 0, (uint)(i % 65535 + 1), 0);
            return builder.CreateBlobAssetReference<SkinBlob>(Allocator.Persistent);
        }

        static Entity AddSkin(World world, TestRig rig, BlobAssetReference<SkinBlob> skin)
        {
            var manager = world.EntityManager;
            var root = manager.CreateEntity(typeof(Rig), typeof(PoseSlot), typeof(LocalToWorld), typeof(ClipState));
            manager.SetComponentData(root, new Rig { Value = rig.Skeleton });
            rig.Attach(manager, root);
            var entity = manager.CreateEntity(typeof(Skin), typeof(SkinBinding));
            manager.SetComponentData(entity, new Skin { Rig = root, Value = skin });
            return entity;
        }

        static void AssertInfluences(GraphicsBuffer buffer, int start, int boundary)
        {
            var actual = new uint4[1];
            foreach (var sample in new[] { 0, boundary - start - 1, boundary - start, boundary + 3 })
            {
                buffer.GetData(actual, 0, start + sample, 1);
                Assert.AreEqual(new uint4(0, 0, (uint)(sample % 65535 + 1), 0), actual[0]);
            }
        }

        static float4[] Dispatch(float4x4[] palette, uint4 packed, float3 position, float3 normal, float3 tangent, uint matrixBase = 1)
        {
            TestRigs.RequireGpu();
            var shader = AssetDatabase.LoadAssetAtPath<ComputeShader>("Packages/com.sa.unity/Tests/Editor/SkinningProof.compute");
            Assert.IsNotNull(shader);
            var kernel = shader.FindKernel("CheckVertex");
            using var matrices = new GraphicsBuffer(GraphicsBuffer.Target.Structured, palette.Length, 64);
            using var influences = new GraphicsBuffer(GraphicsBuffer.Target.Structured, 1, 16);
            using var output = new GraphicsBuffer(GraphicsBuffer.Target.Structured, 3, 16);
            matrices.SetData(palette);
            influences.SetData(new[] { packed });
            shader.SetBuffer(kernel, "_SaSkinMatrices", matrices);
            shader.SetBuffer(kernel, "_SaInfluences", influences);
            shader.SetBuffer(kernel, "_TestOutput", output);
            shader.SetVector("_TestPosition", new Vector4(position.x, position.y, position.z, 1));
            shader.SetVector("_TestNormal", new Vector4(normal.x, normal.y, normal.z, 0));
            shader.SetVector("_TestTangent", new Vector4(tangent.x, tangent.y, tangent.z, 0));
            shader.SetVector("_TestSkin", new Vector4(math.asfloat(matrixBase), 0, 0, 0));
            shader.Dispatch(kernel, 1, 1, 1);
            var values = new float4[3];
            output.GetData(values);
            return values;
        }

        [Test]
        public void NonuniformBlendedShaderMatchesPositionNormalAndTangentReference()
        {
            TestRigs.RequireGpu();
            var a = float4x4.TRS(new float3(.1f, -.3f, .2f), quaternion.EulerXYZ(.2f, -.3f, .4f), new float3(2f, .5f, 1.2f));
            var b = float4x4.TRS(new float3(-.4f, .1f, .3f), quaternion.EulerXYZ(-.1f, .4f, -.2f), new float3(.7f, 1.8f, .4f));
            var palette = new[] { float4x4.identity, a, b };
            var weightA = 16384f / 65535f;
            var weightB = 49151f / 65535f;
            var packed = new uint4(1u << 16, 0, 16384u | 49151u << 16, 0);
            var position = new float3(.3f, -.2f, .5f);
            var normal = math.normalize(new float3(1, 2, 3));
            var tangent = math.normalize(math.cross(normal, new float3(0, 1, 0)));
            var actual = Dispatch(palette, packed, position, normal, tangent);
            Assert.AreEqual(AnimationError.None, SA.Shape.ShapeSkinPalette.Blend(new[] { AffineOf(a), AffineOf(b) }, new[] { 0, 1 }, new[] { weightA, weightB }, out var matrix, out var normals));
            var expectedPosition = Point(matrix, position);
            var expectedNormal = math.normalize(Unity(normals.Multiply(Motion(normal))));
            var expectedTangent = Vector(matrix, tangent);
            expectedTangent = math.normalize(expectedTangent - expectedNormal * math.dot(expectedNormal, expectedTangent));
            Near(actual[0].xyz, expectedPosition);
            Near(actual[1].xyz, expectedNormal);
            Near(actual[2].xyz, expectedTangent);
            Assert.Less(math.abs(math.dot(actual[1].xyz, actual[2].xyz)), 1e-5f);
            Assert.IsTrue(SA.Shape.Unity.ShapeSkinUpload.FinishTangent(matrix, Motion(tangent), -1, Motion(expectedNormal), out var cpuTangent, out var handedness));
            Near(Unity(cpuTangent), expectedTangent);
            Assert.AreEqual(-1, handedness);
        }

        [Test]
        public void SingularPaletteKeepsFiniteUnitNormalAndTangent()
        {
            TestRigs.RequireGpu();
            var singular = float4x4.Scale(new float3(0, 0, 1));
            var actual = Dispatch(new[] { float4x4.identity, singular }, new uint4(0, 0, 65535, 0),
                new float3(1, 2, 3), new float3(0, 1, 0), new float3(1, 0, 0));
            foreach (var value in actual) Assert.IsTrue(math.all(math.isfinite(value)));
            Assert.AreEqual(1f, math.length(actual[1].xyz), 1e-5f);
            Assert.AreEqual(1f, math.length(actual[2].xyz), 1e-5f);
        }

        [Test]
        public void ZeroBindingLeavesAnUnskinnedVertexUnchanged()
        {
            TestRigs.RequireGpu();
            var position = new float3(.3f, -.2f, .5f);
            var actual = Dispatch(new[] { float4x4.identity }, default, position, new float3(0, 1, 0), new float3(1, 0, 0), 0);
            Near(actual[0].xyz, position);
            Near(actual[1].xyz, new float3(0, 1, 0));
            Near(actual[2].xyz, new float3(1, 0, 0));
        }

        [Test]
        public void SkinnedLitShaderExistsAndCompilesCleanly()
        {
            var shader = UnityEditor.AssetDatabase.LoadAssetAtPath<Shader>("Packages/com.sa.unity/Runtime/Shaders/Skinned Lit.shader");
            Assert.IsNotNull(shader);
            Assert.IsTrue(shader.isSupported);
            Assert.IsFalse(UnityEditor.ShaderUtil.ShaderHasError(shader));
        }

        [Test]
        public void SkinnedLitIsAsBrightAsUrpLitUnderTheProjectExposure()
        {
            AssertExposureParity();
        }

        static void AssertExposureParity()
        {
            if (SystemInfo.graphicsDeviceType == GraphicsDeviceType.Null)
                Assert.Ignore("no graphics device (-nographics): cameras do not render");
            if (GraphicsSettings.currentRenderPipeline == null)
                Assert.Ignore("no render pipeline asset in this project");
            const int layer = 31;
            var expected = new Material(Shader.Find("Universal Render Pipeline/Lit"));
            var skinned = new Material(AssetDatabase.LoadAssetAtPath<Shader>("Packages/com.sa.unity/Runtime/Shaders/Skinned Lit.shader"));
            var ball = GameObject.CreatePrimitive(PrimitiveType.Sphere);
            var sun = new GameObject("Sun").AddComponent<Light>();
            var camera = new GameObject("Camera").AddComponent<Camera>();
            var target = new RenderTexture(64, 64, 24);
            try
            {
                foreach (var material in new[] { expected, skinned })
                {
                    material.SetColor("_BaseColor", new Color(.2f, .2f, .2f));
                    material.SetFloat("_Smoothness", 0);
                }
                ball.layer = layer;
                sun.type = LightType.Directional;
                sun.cullingMask = 1 << layer;
                camera.cullingMask = 1 << layer;
                camera.clearFlags = CameraClearFlags.SolidColor;
                camera.backgroundColor = Color.black;
                camera.transform.position = new Vector3(0, 0, -1.2f);
                camera.targetTexture = target;
                var urp = CentreColor(camera, ball.GetComponent<MeshRenderer>(), expected);
                var sa = CentreColor(camera, ball.GetComponent<MeshRenderer>(), skinned);
                Assert.Greater(urp.maxColorComponent, .02f);
                Assert.AreEqual(urp.r, sa.r, .02f);
                Assert.AreEqual(urp.g, sa.g, .02f);
                Assert.AreEqual(urp.b, sa.b, .02f);
            }
            finally
            {
                camera.targetTexture = null;
                foreach (var made in new Object[] { target, camera.gameObject, sun.gameObject, ball, skinned, expected })
                    Object.DestroyImmediate(made);
            }
        }

        static Color CentreColor(Camera camera, MeshRenderer renderer, Material material)
        {
            renderer.sharedMaterial = material;
            for (var i = 0; i < 4; i++)
                camera.Render();
            var image = new Texture2D(1, 1, TextureFormat.RGBA32, false);
            var previous = RenderTexture.active;
            RenderTexture.active = camera.targetTexture;
            image.ReadPixels(new Rect(32, 32, 1, 1), 0, 0);
            RenderTexture.active = previous;
            var color = image.GetPixel(0, 0);
            Object.DestroyImmediate(image);
            return color;
        }

        static Affine AffineOf(float4x4 matrix) => new Affine(Motion(matrix.c0.xyz), Motion(matrix.c1.xyz), Motion(matrix.c2.xyz), Motion(matrix.c3.xyz));
        static Float3 Motion(float3 value) => new Float3(value.x, value.y, value.z);
        static float3 Unity(Float3 value) => new float3(value.X, value.Y, value.Z);
        static float3 Vector(Affine matrix, float3 value) => Unity(matrix.C0) * value.x + Unity(matrix.C1) * value.y + Unity(matrix.C2) * value.z;
        static float3 Point(Affine matrix, float3 value) => Vector(matrix, value) + Unity(matrix.C3);
        static void Near(float3 actual, float3 expected) => Assert.Less(math.distance(actual, expected), 3e-5f);
    }
}
