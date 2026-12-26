using System.Runtime.InteropServices;
using NUnit.Framework;
using SA.Motion.Mechanics;
using SA.Motion.Unity;
using Unity.Burst;
using Unity.Mathematics;

namespace SA.Reactions.Tests
{
    [BurstCompile]
    public static unsafe class PoseDriveParity
    {
        public struct Input
        {
            public DriveBody Parent;
            public DriveBody Child;
            public PoseDrive Drive;
            public float Timestep;
        }

        [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
        public delegate void Kernel(Input* input, int* result);

        [BurstCompile(CompileSynchronously = true)]
        [AOT.MonoPInvokeCallback(typeof(Kernel))]
        public static void Execute(Input* input, int* result) => *result = Compare(*input);

        [BurstDiscard]
        static void MarkManaged(ref int result) => result = 0;

        public static int Compare(in Input input)
        {
            var result = 1;
            MarkManaged(ref result);
            var expected = LegacyImpulse(input, out var expectedSingular);
            var actual = PoseDriveMath.Impulse(input.Parent, input.Child, input.Drive, input.Timestep, out _, out var singular);
            var expectedInertia = LegacyInertia(input.Child);
            var inertia = PoseDriveMath.InverseInertiaWorld(input.Child);
            if (!SameBits(expected, actual) || expectedSingular != singular)
                result |= 2;
            if (!SameBits(expectedInertia.c0, inertia.c0) || !SameBits(expectedInertia.c1, inertia.c1) || !SameBits(expectedInertia.c2, inertia.c2))
                result |= 4;
            return result;
        }

        static bool SameBits(float3 a, float3 b) => math.all(math.asint(a) == math.asint(b));

        static float3x3 LegacyInertia(in DriveBody body)
        {
            var rotation = new float3x3(body.InertiaOrientation);
            return math.mul(math.mul(rotation, float3x3.Scale(body.InverseInertia)), math.transpose(rotation));
        }

        static float3 LegacyImpulse(in Input input, out bool singular)
        {
            var drive = input.Drive;
            var timestep = input.Timestep;
            var error = PoseDriveMath.Error(input.Parent, input.Child, drive);
            var acceleration = Conversions.ToUnity(AngularSpring.Acceleration(Conversions.ToMotion(error),
                Conversions.ToMotion(input.Child.AngularVelocity - input.Parent.AngularVelocity),
                drive.Frequency, drive.DampingRatio, timestep)) * math.saturate(drive.Strength);
            var response = LegacyInertia(input.Parent) + LegacyInertia(input.Child);
            var determinant = math.determinant(response);
            singular = false;
            if (!math.isfinite(determinant) || math.abs(determinant) < 1e-18f)
            {
                singular = math.any(acceleration != 0f);
                return float3.zero;
            }
            var impulse = math.mul(math.inverse(response), acceleration * timestep);
            var cap = math.max(0f, drive.MaxTorque) * timestep;
            var length = math.length(impulse);
            if (!math.isfinite(length))
                return float3.zero;
            return length > cap ? impulse * (cap / length) : impulse;
        }
    }

    public unsafe class PoseDriveParityTests
    {
        [Test]
        public void ManagedImpulseMatchesLegacy()
        {
            for (var i = 0; i < 512; i++)
                Assert.AreEqual(0, PoseDriveParity.Compare(Case(i)), "case " + i);
        }

        [Test]
        public void BurstImpulseMatchesLegacy()
        {
            var pointer = BurstCompiler.CompileFunctionPointer<PoseDriveParity.Kernel>(PoseDriveParity.Execute);
            for (var i = 0; i < 512; i++)
            {
                var input = Case(i);
                int result;
                pointer.Invoke(&input, &result);
                Assert.AreEqual(1, result, "case " + i);
            }
        }

        public static PoseDriveParity.Input Case(int index)
        {
            var random = new Random((uint)index + 1u);
            var parent = Body(ref random);
            var child = Body(ref random);
            var drive = new PoseDrive
            {
                ParentJoint = Rotation(ref random),
                ChildJoint = Rotation(ref random),
                Target = Rotation(ref random),
                Frequency = random.NextFloat(0.1f, 18f),
                DampingRatio = random.NextFloat(0f, 2f),
                Strength = random.NextFloat(-0.1f, 1.1f),
                MaxTorque = index % 2 == 0 ? 0.75f : 5000f
            };
            switch (index % 12)
            {
                case 0:
                    parent = DriveBody.Static(parent.Orientation);
                    child = DriveBody.Static(child.Orientation);
                    break;
                case 1:
                case 2:
                    parent = DriveBody.Static(parent.Orientation);
                    child.InertiaOrientation = quaternion.identity;
                    child.InverseInertia = new float3(1f, 1f, index % 12 == 1 ? 1e-18f : 9e-19f);
                    break;
                case 3:
                    drive.MaxTorque = float.NaN;
                    break;
                case 4:
                    drive.Strength = float.NaN;
                    break;
                case 5:
                    child.InverseInertia.x = float.PositiveInfinity;
                    break;
                case 6:
                    drive.MaxTorque = -0f;
                    break;
                case 7:
                    drive.Strength = -0f;
                    break;
            }
            return new PoseDriveParity.Input { Parent = parent, Child = child, Drive = drive, Timestep = 1f / (60f + index) };
        }

        static quaternion Rotation(ref Random random) => quaternion.Euler(random.NextFloat3(-2f, 2f));

        static DriveBody Body(ref Random random) => new DriveBody
        {
            Orientation = Rotation(ref random),
            InertiaOrientation = Rotation(ref random),
            InverseInertia = random.NextFloat3(0.01f, 20f),
            AngularVelocity = random.NextFloat3(-5f, 5f)
        };
    }
}
