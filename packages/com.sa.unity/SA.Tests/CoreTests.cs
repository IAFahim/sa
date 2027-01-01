using System;
using System.Runtime.InteropServices;
using NUnit.Framework;
using Unity.Burst;
using Unity.Collections;
using Unity.Entities;
using Unity.Mathematics;
using Random = Unity.Mathematics.Random;

namespace SA.Tests
{
    [BurstCompile(CompileSynchronously = true, FloatMode = FloatMode.Strict, FloatPrecision = FloatPrecision.High)]
    public static unsafe class SyncedRateBurstProbe
    {
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
        public delegate void Kernel(float* pairs, int count, float* output, int* native);

        [BurstDiscard]
        static void MarkManaged(ref int native) => native = 0;

        [BurstCompile(CompileSynchronously = true, FloatMode = FloatMode.Strict, FloatPrecision = FloatPrecision.High)]
        [AOT.MonoPInvokeCallback(typeof(Kernel))]
        public static void Execute(float* pairs, int count, float* output, int* native)
        {
            var flag = 1;
            MarkManaged(ref flag);
            var rate = new SA.Animation.SynchronizedRate(true);
            for (var i = 0; i < count; i++)
                rate.Add(pairs[i * 2], pairs[i * 2 + 1]);
            *output = rate.Value();
            *native = flag;
        }
    }

    public class CoreTests
    {
        readonly System.Collections.Generic.List<World> worlds = new System.Collections.Generic.List<World>();
        TestRig rig;

        [SetUp]
        public void SetUp()
        {
            rig = TestRigs.Build();
        }

        [TearDown]
        public void TearDown()
        {
            foreach (var world in worlds)
                world.Dispose();
            worlds.Clear();
            rig.Dispose();
        }

        DynamicBuffer<ClipState> States()
        {
            var world = new World("SA.Tests");
            worlds.Add(world);
            return world.EntityManager.AddBuffer<ClipState>(world.EntityManager.CreateEntity());
        }

        static BonePose RandomPose(ref Random random) => new BonePose
        {
            Position = random.NextFloat3(-2f, 2f),
            Rotation = random.NextQuaternionRotation(),
            Scale = random.NextFloat3(0.5f, 2f)
        };

        [Test]
        public void LerpEndpointsAreItsInputs()
        {
            var random = new Random(7);
            for (var i = 0; i < 100; i++)
            {
                var a = RandomPose(ref random);
                var b = RandomPose(ref random);
                Assert.Less(TestRigs.Distance(PoseAlgebra.Lerp(a, b, 0f), a), 1e-5f);
                Assert.Less(TestRigs.Distance(PoseAlgebra.Lerp(a, b, 1f), b), 1e-5f);
            }
        }

        [Test]
        public void AccumulatingADeltaRecoversThePose()
        {
            var random = new Random(11);
            for (var i = 0; i < 100; i++)
            {
                var reference = RandomPose(ref random);
                var pose = RandomPose(ref random);
                Assert.Less(TestRigs.Distance(PoseAlgebra.Accumulate(reference, PoseAlgebra.Delta(pose, reference), 1f), pose), 1e-4f);
                Assert.Less(TestRigs.Distance(PoseAlgebra.Accumulate(pose, PoseAlgebra.Delta(reference, reference), 0.6f), pose), 1e-5f);
            }
        }

        [Test]
        public void MeanOfOneIsItselfAndIgnoresQuaternionSign()
        {
            var random = new Random(3);
            var pose = RandomPose(ref random);
            var flipped = pose;
            flipped.Rotation = new quaternion(-pose.Rotation.value);
            var sum = PoseAlgebra.Add(PoseAlgebra.Add(default, pose, 0.3f), flipped, 0.7f);
            Assert.Less(TestRigs.Distance(PoseAlgebra.Mean(sum), pose), 1e-5f);
        }

        [Test]
        public void AffineMatchesFloat4x4()
        {
            var random = new Random(5);
            var a = RandomPose(ref random);
            var b = RandomPose(ref random);
            var expected = math.mul(float4x4.TRS(a.Position, a.Rotation, a.Scale), float4x4.TRS(b.Position, b.Rotation, b.Scale));
            var actual = PoseAlgebra.Mul(PoseAlgebra.Affine(a), PoseAlgebra.Affine(b));
            Assert.Less(math.cmax(math.abs(actual.c3 - expected.c3.xyz)), 1e-4f);
            Assert.Less(math.cmax(math.abs(actual.c1 - expected.c1.xyz)), 1e-4f);
        }

        [Test]
        public void ShapesAreTotalForEveryWrap()
        {
            Assert.AreEqual(0.25f, Sampling.Shape(1.25f, Wrap.Loop), 1e-6f);
            Assert.AreEqual(0.75f, Sampling.Shape(-0.25f, Wrap.Loop), 1e-6f);
            Assert.AreEqual(1f, Sampling.Shape(3f, Wrap.Clamp), 1e-6f);
            Assert.AreEqual(0f, Sampling.Shape(-3f, Wrap.Clamp), 1e-6f);
            Assert.AreEqual(0.5f, Sampling.Shape(1.5f, Wrap.PingPong), 1e-6f);
            Assert.AreEqual(1f, Sampling.Shape(1f, Wrap.PingPong), 1e-6f);
            Assert.AreEqual(0.5f, Sampling.Shape(-0.5f, Wrap.PingPong), 1e-6f);
        }

        [Test]
        public void SamplingWithTangentsHitsFramesAndBendsBetweenThem()
        {
            var bent = TestRigs.Build(3, 1f, true);
            try
            {
                ref var clip = ref bent.Clips[0].Value.Value;
                Assert.Less(TestRigs.Distance(Sampling.At(ref clip, 2, 1, 1f), clip.Samples[3]), 1e-6f);
                var middle = Sampling.At(ref clip, 2, 1, 0.5f);
                var expected = PoseAlgebra.Hermite(clip.Samples[1], clip.Samples[3], clip.Tangents[1], 0.5f);
                Assert.Less(TestRigs.Distance(middle, expected), 1e-6f);
                Assert.Greater(math.distance(middle.Position, PoseAlgebra.Lerp(clip.Samples[1], clip.Samples[3], 0.5f).Position), 0.01f);
                var line = BoneTangent.Secant(clip.Samples[1], clip.Samples[3]);
                Assert.Less(TestRigs.Distance(PoseAlgebra.Hermite(clip.Samples[1], clip.Samples[3], line, 0.3f), PoseAlgebra.Lerp(clip.Samples[1], clip.Samples[3], 0.3f)), 1e-3f);
            }
            finally
            {
                bent.Dispose();
            }
        }

        [Test]
        public void SamplingHitsFramesAndInterpolates()
        {
            ref var clip = ref rig.Clips[0].Value.Value;
            Assert.AreEqual(2f, Sampling.At(ref clip, 2, 1, 1f).Position.x, 1e-5f);
            Assert.AreEqual(1f, Sampling.At(ref clip, 2, 1, 0.5f).Position.x, 1e-5f);
            Assert.AreEqual(4f, Sampling.At(ref clip, 2, 1, 99f).Position.x, 1e-5f);
            Assert.AreEqual(0f, Sampling.At(ref clip, 2, 1, -5f).Position.x, 1e-5f);
        }

        [Test]
        public void EmptyStatesGiveRestPose()
        {
            var states = States();
            Assert.Less(TestRigs.Distance(Evaluation.Bone(ref rig.Value, rig.Clips, rig.Masks, TestRigs.View(states), 1), rig.Value.Bones[1].Rest), 1e-6f);
        }

        [Test]
        public void SingleClipIsItsSampleAndHalfWeightIsHalfway()
        {
            var states = States();
            Playback.Play(ref states, TestRigs.Clip(rig, 0), PlayOptions.Default.WithWrap(Wrap.Clamp));
            var s = states[0];
            s.Phase = 0.5f;
            states[0] = s;
            Assert.AreEqual(2f, Evaluation.Bone(ref rig.Value, rig.Clips, rig.Masks, TestRigs.View(states), 1).Position.x, 1e-5f);
            s.Weight = 0.5f;
            states[0] = s;
            Assert.AreEqual(1f, Evaluation.Bone(ref rig.Value, rig.Clips, rig.Masks, TestRigs.View(states), 1).Position.x, 1e-5f);
        }

        [Test]
        public void OverrideLayerStacksOnTheLayerBelow()
        {
            var states = States();
            Playback.Play(ref states, TestRigs.Clip(rig, 0), PlayOptions.Default);
            Playback.Play(ref states, TestRigs.Clip(rig, 1), PlayOptions.Default.WithLayer(1).WithWrap(Wrap.Clamp));
            var upper = states[1];
            upper.Phase = 1f;
            upper.Weight = 0.8f;
            states[1] = upper;
            Assert.AreEqual(0.8f * 8f, Evaluation.Bone(ref rig.Value, rig.Clips, rig.Masks, TestRigs.View(states), 1).Position.x, 1e-4f);
        }

        [Test]
        public void MaskZeroLeavesTheLayerBelow()
        {
            var states = States();
            Playback.Play(ref states, TestRigs.Clip(rig, 1), PlayOptions.Default.WithLayer(1).WithMask(TestRigs.Mask(rig, 1)).WithWrap(Wrap.Clamp));
            var s = states[0];
            s.Phase = 1f;
            states[0] = s;
            Assert.Less(TestRigs.Distance(Evaluation.Bone(ref rig.Value, rig.Clips, rig.Masks, TestRigs.View(states), 0), rig.Value.Bones[0].Rest), 1e-6f);
            Assert.AreEqual(8f, Evaluation.Bone(ref rig.Value, rig.Clips, rig.Masks, TestRigs.View(states), 1).Position.x, 1e-4f);
        }

        [Test]
        public void AdditiveAppliesDeltaFromItsReferenceOnNonIdentityRest()
        {
            var states = States();
            Playback.Play(ref states, TestRigs.Clip(rig, 0), PlayOptions.Default.WithLayer(1).WithMode(ClipMode.Additive).WithWrap(Wrap.Clamp));
            var s = states[0];
            s.Phase = 1f;
            states[0] = s;
            ref var clip = ref rig.Clips[0].Value.Value;
            var expected = PoseAlgebra.Accumulate(rig.Value.Bones[1].Rest, PoseAlgebra.Delta(clip.Samples[2 * 2 + 1], clip.Reference[1]), 1f);
            Assert.Less(TestRigs.Distance(Evaluation.Bone(ref rig.Value, rig.Clips, rig.Masks, TestRigs.View(states), 1), expected), 1e-5f);
            var turned = math.mul(rig.Value.Bones[1].Rest.Rotation, quaternion.RotateY(0.6f));
            Assert.Less(1f - math.abs(math.dot(expected.Rotation.value, turned.value)), 1e-5f);
        }

        [Test]
        public void SyncedBlendCycleLastsTheWeightedAverageOfTheClipLengthsLikeAUnityBlendTree()
        {
            var states = States();
            var clips = new[] { TestRigs.Clip(rig, 0), TestRigs.Clip(rig, 1) };
            Playback.Blend(ref states, clips, new[] { 0.5f, 0.5f }, 0f, PlayOptions.Default);
            var cycle = 0.5f * rig.Clips[0].Value.Value.Duration + 0.5f * rig.Clips[1].Value.Value.Duration;
            Assert.Greater(rig.Clips[1].Value.Value.Duration, rig.Clips[0].Value.Value.Duration * 1.5f);
            Playback.Step(ref states, rig.Clips, cycle * 0.25f);
            Assert.AreEqual(2, states.Length);
            foreach (var state in states)
                Assert.AreEqual(0.25f, state.Phase, 1e-5f);
        }

        [TestCase(1f)]
        [TestCase(-1f)]
        public void FiniteWeightScalingKeepsTheUnitySyncedCycleMoving(float speed)
        {
            var ordinary = States();
            var large = States();
            var clips = new[] { TestRigs.Clip(rig, 0), TestRigs.Clip(rig, 1) };
            var options = PlayOptions.Default.WithSpeed(speed);
            Playback.Blend(ref ordinary, clips, new[] { 1f, 1f }, 0f, options);
            Playback.Blend(ref large, clips, new[] { 2e38f, 2e38f }, 0f, options);
            Assert.AreEqual(2, ordinary.Length);
            Assert.AreEqual(2, large.Length);
            foreach (var state in large)
            {
                Assert.IsTrue(state.Synced);
                Assert.AreEqual(1f, state.Fade);
                Assert.AreEqual(2e38f, state.Weight);
            }
            var cycle = .5f * rig.Clips[0].Value.Value.Duration + .5f * rig.Clips[1].Value.Value.Duration;
            Assert.Greater(cycle, 0f);
            var expectedRate = speed / cycle;
            Assert.AreEqual(expectedRate, Playback.SyncedRate(rig.Clips, TestRigs.View(ordinary), 0), 1e-6f);
            Assert.AreEqual(expectedRate, Playback.SyncedRate(rig.Clips, TestRigs.View(large), 0), 1e-6f);
            Playback.Step(ref ordinary, rig.Clips, cycle * .25f);
            Playback.Step(ref large, rig.Clips, cycle * .25f);
            var phase = speed > 0f ? .25f : .75f;
            foreach (var state in ordinary) Assert.AreEqual(phase, state.Phase, 1e-5f);
            foreach (var state in large) Assert.AreEqual(phase, state.Phase, 1e-5f);
        }

        [TestCase(1f)]
        [TestCase(-1f)]
        public unsafe void SyncedRateScaledPathRunsAsNativeBurst(float sign)
        {
            var pointer = BurstCompiler.CompileFunctionPointer<SyncedRateBurstProbe.Kernel>(SyncedRateBurstProbe.Execute);
            float* pairs = stackalloc float[6];
            pairs[0] = sign;
            pairs[1] = 1f;
            pairs[2] = sign * .5f;
            pairs[3] = 1f;
            float result;
            int native;
            pointer.Invoke(pairs, 2, &result, &native);
            Assert.AreEqual(1, native, "managed fallback is not a native proof");
            Assert.AreEqual(sign * (2f / 3f), result, 1e-6f);

            pairs[1] = 2e38f;
            pairs[3] = 2e38f;
            pointer.Invoke(pairs, 2, &result, &native);
            Assert.AreEqual(1, native);
            Assert.AreEqual(sign * (2f / 3f), result, 1e-6f);

            pairs[0] = sign * BitConverter.Int32BitsToSingle(0x7f7ffffe);
            pairs[1] = BitConverter.Int32BitsToSingle(0x7f0f6011);
            pairs[2] = sign * BitConverter.Int32BitsToSingle(0x7f7fffff);
            pairs[3] = BitConverter.Int32BitsToSingle(0x7f028026);
            var expected = ((double)pairs[1] + pairs[3]) / ((double)pairs[1] / pairs[0] + (double)pairs[3] / pairs[2]);
            pointer.Invoke(pairs, 2, &result, &native);
            Assert.AreEqual(1, native);
            Assert.IsTrue(math.isfinite(result) && sign * result > 0f);
            Assert.LessOrEqual(Math.Abs(result / expected - 1d), 1e-6d);

            pairs[4] = -sign * float.MaxValue;
            pairs[5] = 2e38f;
            var combined = (((double)pairs[1] + pairs[3]) * expected + (double)pairs[4] * pairs[5])
                / ((double)pairs[1] + pairs[3] + pairs[5]);
            pointer.Invoke(pairs, 3, &result, &native);
            Assert.AreEqual(1, native);
            Assert.IsTrue(math.isfinite(result));
            Assert.LessOrEqual(Math.Abs(result / combined - 1d), 1e-6d);

            pairs[0] = sign * 1e-30f;
            pairs[1] = 2e38f;
            pairs[2] = -sign;
            pairs[3] = 2e38f;
            pointer.Invoke(pairs, 2, &result, &native);
            Assert.AreEqual(1, native);
            Assert.AreEqual(-sign * .5f, result, 1e-6f);
        }

        [TestCase(false)]
        [TestCase(true)]
        public void NativeClipStateProjectionPreservesRuntimeMirror(bool mirrored)
        {
            var states = States();
            Playback.Play(ref states, TestRigs.Clip(rig, 0), PlayOptions.Default.WithLayer(3)
                .WithWrap(Wrap.PingPong).WithSpeed(0.5f).WithMirror(mirrored));
            Playback.Step(ref states, rig.Clips, 0.25f);
            Assert.AreEqual(1, states.Length);
            var native = states[0];
            Assert.AreEqual(mirrored, native.Mirror);
            var access = new ClipStateAccess();
            Assert.AreEqual(mirrored, access.Mirrored(native));
            var projected = access.Read(native);
            var bytes = MemoryMarshal.AsBytes(MemoryMarshal.CreateSpan(ref projected, 1));
            int mirrorOffset = Marshal.OffsetOf<SA.Animation.ClipState>(nameof(SA.Animation.ClipState.FadeRate)).ToInt32()
                + sizeof(float);
            Assert.That(bytes.Length - mirrorOffset, Is.EqualTo(0).Or.EqualTo(sizeof(uint)));
            uint flag = bytes.Length == mirrorOffset
                ? 0u
                : MemoryMarshal.Read<uint>(bytes.Slice(mirrorOffset, sizeof(uint)));
            Assert.AreEqual(mirrored ? 1u : 0u, flag, "Portable mirror flag");
            var restored = default(ClipState);
            access.Write(ref restored, projected, flag != 0u);
            Assert.AreEqual(native, restored);
        }

        [Test]
        public void BlendGrowthKeepsMirroredIdentityAndStableRemovalPastThePortableLimit()
        {
            var states = States();
            const int limit = SA.Animation.Playback.MaxStates;
            for (var i = 0; i < limit; i++)
                states.Add(new ClipState { Clip = new ClipId((ushort)i), Layer = 3, Synced = true, Phase = 0.75f, Fade = 1f });
            var unrelated = new ClipState { Clip = new ClipId(31), Layer = 1, Fade = 1f };
            states.Insert(1, unrelated);
            var clips = new[] { new ClipId(0), ClipId.None, new ClipId(0), new ClipId(limit) };
            var weights = new[] { 0.25f, 1f, 0.75f, 0.5f };
            var options = PlayOptions.Default.WithLayer(3).WithMirror(true);

            Playback.Blend(ref states, clips, weights, 0.5f, options);
            Assert.AreEqual(limit + 3, states.Length);
            Assert.IsFalse(states[0].Mirror);
            Assert.AreEqual(-2f, states[0].FadeRate);
            Assert.AreEqual(1f, states[limit + 1].Weight);
            Assert.IsTrue(states[limit + 1].Mirror);
            var warmedCapacity = states.Capacity;
            Playback.Blend(ref states, clips, weights, 0.5f, options);
            Assert.AreEqual(warmedCapacity, states.Capacity);
            Assert.AreEqual(limit + 3, states.Length);
            Playback.Step(ref states, default, 0.5f);

            Assert.AreEqual(3, states.Length);
            Assert.AreEqual(unrelated, states[0]);
            Assert.AreEqual(0, states[1].Clip.Index);
            Assert.AreEqual(limit, states[2].Clip.Index);
            Assert.AreEqual(0.75f, states[1].Phase);
            Assert.AreEqual(0.75f, states[2].Phase);
            Assert.AreEqual(1f, states[1].Weight);
            Assert.AreEqual(0.5f, states[2].Weight);
        }

        [Test]
        public void EvaluationIgnoresStateOrder()
        {
            var a = States();
            Playback.Play(ref a, TestRigs.Clip(rig, 0), PlayOptions.Default.WithLayer(2).WithMode(ClipMode.Additive));
            Playback.Blend(ref a, new[] { TestRigs.Clip(rig, 0), TestRigs.Clip(rig, 1) }, new[] { 0.3f, 0.7f }, 0f, PlayOptions.Default);
            Playback.Step(ref a, rig.Clips, 0.37f);
            var b = States();
            for (var i = a.Length - 1; i >= 0; i--)
                b.Add(a[i]);
            for (var bone = 0; bone < 2; bone++)
                Assert.Less(TestRigs.Distance(Evaluation.Bone(ref rig.Value, rig.Clips, rig.Masks, TestRigs.View(a), bone), Evaluation.Bone(ref rig.Value, rig.Clips, rig.Masks, TestRigs.View(b), bone)), 1e-5f);
        }

        [Test]
        public void CommandsAreIdempotent()
        {
            var once = States();
            var twice = States();
            var clips = new[] { TestRigs.Clip(rig, 0), TestRigs.Clip(rig, 1) };
            var weights = new[] { 0.25f, 0.75f };
            Playback.Play(ref once, clips[0], PlayOptions.Default);
            Playback.Play(ref twice, clips[0], PlayOptions.Default);
            Playback.Step(ref once, rig.Clips, 0.2f);
            Playback.Step(ref twice, rig.Clips, 0.2f);
            Playback.CrossFade(ref once, clips[1], 0.3f, PlayOptions.Default);
            Playback.CrossFade(ref twice, clips[1], 0.3f, PlayOptions.Default);
            Playback.CrossFade(ref twice, clips[1], 0.3f, PlayOptions.Default);
            Playback.Blend(ref once, clips, weights, 0.2f, PlayOptions.Default.WithLayer(1));
            Playback.Blend(ref twice, clips, weights, 0.2f, PlayOptions.Default.WithLayer(1));
            Playback.Blend(ref twice, clips, weights, 0.2f, PlayOptions.Default.WithLayer(1));
            Playback.Stop(ref once, 3, 0.1f);
            Playback.Stop(ref twice, 3, 0.1f);
            Assert.AreEqual(once.Length, twice.Length);
            for (var i = 0; i < once.Length; i++)
                Assert.AreEqual(once[i], twice[i]);
        }

        [Test]
        public void CrossFadeEveryFrameStillAdvancesAndConverges()
        {
            var states = States();
            Playback.Play(ref states, TestRigs.Clip(rig, 0), PlayOptions.Default);
            for (var frame = 0; frame < 60; frame++)
            {
                Playback.CrossFade(ref states, TestRigs.Clip(rig, 1), 0.25f, PlayOptions.Default);
                Playback.Step(ref states, rig.Clips, 1f / 60f);
            }
            Assert.AreEqual(1, states.Length);
            Assert.AreEqual(1f, states[0].Fade, 1e-6f);
            Assert.Greater(states[0].Phase, 0.4f);
        }

        [Test]
        public void CrossFadeBackRevivesInsteadOfDuplicating()
        {
            var states = States();
            Playback.Play(ref states, TestRigs.Clip(rig, 0), PlayOptions.Default);
            Playback.CrossFade(ref states, TestRigs.Clip(rig, 1), 1f, PlayOptions.Default);
            Playback.Step(ref states, rig.Clips, 0.3f);
            Playback.CrossFade(ref states, TestRigs.Clip(rig, 0), 1f, PlayOptions.Default);
            Assert.AreEqual(2, states.Length);
            Assert.IsTrue(Playback.IsPlaying(states, 0, TestRigs.Clip(rig, 0)));
            Assert.IsFalse(Playback.IsPlaying(states, 0, TestRigs.Clip(rig, 1)));
        }

        [Test]
        public void RestartCreatesAFreshState()
        {
            var states = States();
            Playback.Play(ref states, TestRigs.Clip(rig, 0), PlayOptions.Default);
            Playback.Step(ref states, rig.Clips, 0.4f);
            Playback.CrossFade(ref states, TestRigs.Clip(rig, 0), 0.2f, PlayOptions.Default.WithRestart(true));
            Assert.AreEqual(2, states.Length);
            Assert.AreEqual(0f, states[1].Phase);
        }

        [Test]
        public void StopRemovesAfterTheFadeAndZeroSpeedPauses()
        {
            var states = States();
            Playback.Play(ref states, TestRigs.Clip(rig, 0), PlayOptions.Default.WithSpeed(0f));
            Playback.Step(ref states, rig.Clips, 0.5f);
            Assert.AreEqual(0f, states[0].Phase);
            Playback.Stop(ref states, 0, 0.5f);
            Playback.Step(ref states, rig.Clips, 0.25f);
            Assert.AreEqual(1, states.Length);
            Playback.Step(ref states, rig.Clips, 0.25f);
            Assert.AreEqual(0, states.Length);
            Playback.Play(ref states, ClipId.None, PlayOptions.Default);
            Assert.AreEqual(0, states.Length);
        }

        [Test]
        public void SyncedStatesShareOnePhaseUnderRandomCommands()
        {
            var states = States();
            var random = new Random(42);
            var clips = new[] { TestRigs.Clip(rig, 0), TestRigs.Clip(rig, 1) };
            for (var step = 0; step < 1000; step++)
            {
                var w = random.NextFloat();
                if (random.NextInt(4) == 0)
                    Playback.CrossFade(ref states, clips[random.NextInt(2)], random.NextFloat(0.3f), PlayOptions.Default);
                else
                    Playback.Blend(ref states, clips, new[] { w, 1f - w }, random.NextFloat(0.3f), PlayOptions.Default);
                Playback.Step(ref states, rig.Clips, random.NextFloat(0.05f));
                var phase = float.NaN;
                for (var i = 0; i < states.Length; i++)
                {
                    if (!states[i].Synced)
                        continue;
                    if (float.IsNaN(phase))
                        phase = states[i].Phase;
                    Assert.AreEqual(phase, states[i].Phase);
                }
            }
        }

        [Test]
        public void SameSequenceIsBitIdentical()
        {
            DynamicBuffer<ClipState> Run()
            {
                var states = States();
                var random = new Random(9);
                for (var i = 0; i < 300; i++)
                {
                    Playback.CrossFade(ref states, TestRigs.Clip(rig, random.NextInt(2)), random.NextFloat(0.5f), PlayOptions.Default.WithLayer((byte)random.NextInt(2)));
                    Playback.Step(ref states, rig.Clips, random.NextFloat(0.1f));
                }
                return states;
            }
            var a = Run();
            var b = Run();
            Assert.AreEqual(a.Length, b.Length);
            for (var i = 0; i < a.Length; i++)
                Assert.AreEqual(a[i], b[i]);
        }

        [Test]
        public void BlendSpaceWeightsPartitionUnity()
        {
            Span<float> weights = stackalloc float[3];
            BlendSpace.Linear(new[] { 0f, 2f, 5f }, 3.5f, weights);
            Assert.AreEqual(0.5f, weights[1], 1e-6f);
            Assert.AreEqual(0.5f, weights[2], 1e-6f);
            BlendSpace.Linear(new[] { 5f, 0f, 2f }, -1f, weights);
            Assert.AreEqual(1f, weights[1]);
            var points = new[] { new float2(0f, 0f), new float2(1f, 0f), new float2(0f, 1f), new float2(-1f, 0f) };
            Span<float> planar = stackalloc float[4];
            var random = new Random(1);
            for (var i = 0; i < 100; i++)
            {
                var value = random.NextFloat2(-1.5f, 1.5f);
                BlendSpace.Cartesian(points, value, planar);
                Assert.AreEqual(1f, planar[0] + planar[1] + planar[2] + planar[3], 1e-5f);
                BlendSpace.Directional(points, value, planar);
                Assert.AreEqual(1f, planar[0] + planar[1] + planar[2] + planar[3], 1e-5f);
                for (var k = 0; k < 4; k++)
                    Assert.GreaterOrEqual(planar[k], 0f);
            }
            BlendSpace.Cartesian(points, points[2], planar);
            Assert.AreEqual(1f, planar[2], 1e-6f);
        }

        [Test]
        public void NamesFindClipsAndFallBackTotally()
        {
            Assert.IsTrue(ClipId.None.Is(Names.Clip(rig.Clips, 12345u)));
            Assert.AreEqual(1, Names.Clip(rig.Clips, 11u).Index);
            Assert.IsTrue(ClipId.None.Is(Names.ClipAt(rig.Clips, 9)));
            Assert.AreEqual(Names.Hash("Run"), Names.Hash("Run"));
        }

        [Test]
        public void NamesNeverReturnAClipIdOutsideTheIdRange()
        {
            var clips = new ClipAsset[ushort.MaxValue + 2];
            for (var i = 0; i < clips.Length; i++)
                clips[i] = new ClipAsset { Value = rig.Clips[0].Value, NameHash = 1u };
            clips[clips.Length - 1].NameHash = 2u;
            Assert.IsTrue(ClipId.None.Is(Names.Clip(clips, 2u)));
            clips[ushort.MaxValue].NameHash = 3u;
            Assert.IsTrue(ClipId.None.Is(Names.Clip(clips, 3u)));
            clips[ushort.MaxValue - 1].NameHash = 4u;
            Assert.AreEqual(ushort.MaxValue - 1, Names.Clip(clips, 4u).Index);
        }
    }
}

namespace SA.Tests
{
    using AnimationError = global::SA.Animation.AnimationError;
    using SampleLocator = global::SA.Animation.SampleLocator;
    using SampleWindow = global::SA.Animation.SampleWindow;
    using global::Unity.Jobs;

    [BurstCompile]
    public unsafe class SampleLocatorNativeTests
    {
        const int Samples = 61;
        const ulong NegativeEpsilonBits = 0x8000000000000001UL;
        const ulong NegativeZeroBits = 0x8000000000000000UL;
        const ulong PositiveEpsilonBits = 0x0000000000000001UL;

        [StructLayout(LayoutKind.Sequential)]
        public struct LocatorInput
        {
            public double Duration;
            public ulong TimeBits;
            public int Loop;
        }

        [StructLayout(LayoutKind.Sequential)]
        public struct LocatorOutput
        {
            public AnimationError Error;
            public SampleWindow Window;
            public ulong ObservedTimeBits;
            public int NativeExecution;
        }

        [BurstCompile(CompileSynchronously = true, FloatMode = FloatMode.Strict, FloatPrecision = FloatPrecision.High)]
        public static class LocatorProbe
        {
            [BurstDiscard]
            static void MarkManaged(ref int native) { native = 0; }

            public static LocatorOutput Evaluate(in LocatorInput input)
            {
                ulong bits = input.TimeBits;
                double seconds = *(double*)&bits;
                var error = SampleLocator.Locate(input.Duration, Samples, seconds, input.Loop != 0, out var window);
                int native = 1;
                MarkManaged(ref native);
                return new LocatorOutput
                {
                    Error = error, Window = window, ObservedTimeBits = *(ulong*)&seconds, NativeExecution = native
                };
            }

            [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
            public delegate void Kernel(LocatorInput* input, LocatorOutput* output);

            [BurstCompile(CompileSynchronously = true, FloatMode = FloatMode.Strict, FloatPrecision = FloatPrecision.High)]
            [AOT.MonoPInvokeCallback(typeof(Kernel))]
            public static void Execute(LocatorInput* input, LocatorOutput* output)
            {
                *output = Evaluate(*input);
            }
        }

        [BurstCompile(CompileSynchronously = true, FloatMode = FloatMode.Strict, FloatPrecision = FloatPrecision.High)]
        public struct LocatorJob : IJob
        {
            [ReadOnly] public NativeArray<LocatorInput> Inputs;
            public NativeArray<LocatorOutput> Outputs;
            public void Execute()
            {
                for (int i = 0; i < Inputs.Length; i++) Outputs[i] = LocatorProbe.Evaluate(Inputs[i]);
            }
        }

        readonly struct ExpectedCase
        {
            public readonly string Name;
            public readonly LocatorInput Input;
            public readonly long Cycle;
            public readonly int First, Second, Segment;
            public ExpectedCase(string name, double duration, ulong timeBits, bool loop, long cycle, int first, int second, int segment)
            {
                Name = name;
                Input = new LocatorInput { Duration = duration, TimeBits = timeBits, Loop = loop ? 1 : 0 };
                Cycle = cycle; First = first; Second = second; Segment = segment;
            }
        }

        static ulong Bits(double value) => unchecked((ulong)BitConverter.DoubleToInt64Bits(value));
        static ExpectedCase NegativeCase(double duration) => new ExpectedCase(
            $"negative subnormal / {duration}", duration, NegativeEpsilonBits, true, -1, Samples - 1, Samples - 1, SampleLocator.SegmentCount(Samples) - 1);

        static ExpectedCase[] Controls() => new[]
        {
            new ExpectedCase("negative zero",20,NegativeZeroBits,true,0,0,1,0),
            new ExpectedCase("positive zero",20,0UL,true,0,0,1,0),
            new ExpectedCase("positive subnormal",20,PositiveEpsilonBits,true,0,0,1,0),
            new ExpectedCase("negative non-loop clamp",20,NegativeEpsilonBits,false,0,0,1,0),
            new ExpectedCase("exact previous cycle",20,Bits(-20),true,-1,0,1,0),
            new ExpectedCase("ordinary negative quarter",20,Bits(-5),true,-1,45,46,2),
            new ExpectedCase("exact next cycle",20,Bits(20),true,1,0,1,0)
        };

        static ExpectedCase[] AllCases()
        {
            var controls = Controls();
            var cases = new ExpectedCase[5 + controls.Length];
            double[] durations = { 2, 3, 20, 60, 3600 };
            for (int i = 0; i < durations.Length; i++) cases[i] = NegativeCase(durations[i]);
            Array.Copy(controls, 0, cases, 5, controls.Length);
            return cases;
        }

        static void Check(ExpectedCase expected, LocatorOutput actual, int nativeExecution)
        {
            string name = expected.Name;
            Assert.AreEqual(nativeExecution, actual.NativeExecution, $"{name}: execution backend");
            Assert.AreEqual(expected.Input.TimeBits, actual.ObservedTimeBits, $"{name}: runtime input bit pattern");
            Assert.AreEqual(AnimationError.None, actual.Error, $"{name}: error");
            Assert.AreEqual(expected.Cycle, actual.Window.Cycle, $"{name}: cycle");
            Assert.AreEqual(expected.First, actual.Window.First, $"{name}: first");
            Assert.AreEqual(expected.Second, actual.Window.Second, $"{name}: second");
            Assert.AreEqual(expected.Segment, actual.Window.Segment, $"{name}: segment");
            Assert.AreEqual(0f, actual.Window.Alpha, $"{name}: alpha");
        }

        [TestCase(2d)]
        [TestCase(3d)]
        [TestCase(20d)]
        [TestCase(60d)]
        [TestCase(3600d)]
        public void NegativeSubnormalRetainsPreviousCycle(double duration)
        {
            var expected = NegativeCase(duration);
            Check(expected, LocatorProbe.Evaluate(expected.Input), nativeExecution: 0);
        }

        [Test]
        public void SignedZeroAndOrdinaryLoopControlsRemainUnchanged()
        {
            foreach (var expected in Controls()) Check(expected, LocatorProbe.Evaluate(expected.Input), nativeExecution: 0);
        }

        [Test]
        public void ScheduledStrictBurstJobRetainsCycles()
        {
            Assert.IsTrue(BurstCompiler.IsEnabled, "This acceptance gate requires actual Burst execution.");
            var cases = AllCases();
            using var inputs = new NativeArray<LocatorInput>(cases.Length, Allocator.TempJob);
            using var outputs = new NativeArray<LocatorOutput>(cases.Length, Allocator.TempJob);
            for (int i = 0; i < cases.Length; i++) inputs.AsSpan()[i] = cases[i].Input;
            new LocatorJob { Inputs = inputs, Outputs = outputs }.Schedule().Complete();
            for (int i = 0; i < cases.Length; i++) Check(cases[i], outputs[i], nativeExecution: 1);
        }

        [Test]
        public void StrictBurstFunctionPointerRetainsCycles()
        {
            Assert.IsTrue(BurstCompiler.IsEnabled, "This acceptance gate requires actual Burst execution.");
            var pointer = BurstCompiler.CompileFunctionPointer<LocatorProbe.Kernel>(LocatorProbe.Execute);
            foreach (var expected in AllCases())
            {
                var input = expected.Input;
                var output = default(LocatorOutput);
                pointer.Invoke(&input, &output);
                Check(expected, output, nativeExecution: 1);
            }
        }
    }
}
