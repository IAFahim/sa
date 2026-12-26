using System.Runtime.InteropServices;
using SA.Motion.Numerics;

namespace SA.Motion.Mechanics
{
    [StructLayout(LayoutKind.Sequential)]
    public readonly struct AngularBodySnapshot
    {
        public readonly Float3x3 WorldFromInertia;
        public readonly Float3 InverseInertia;
        public readonly Float3 WorldAngularVelocity;

        public AngularBodySnapshot(in Float3x3 worldFromInertia, Float3 inverseInertia, Float3 worldAngularVelocity)
        {
            WorldFromInertia = worldFromInertia;
            InverseInertia = inverseInertia;
            WorldAngularVelocity = worldAngularVelocity;
        }
    }

    public static class PoseDriveImpulse
    {
        public static Float3x3 InverseInertiaWorld(in AngularBodySnapshot body)
        {
            var inverse = body.InverseInertia;
            var diagonal = new Float3x3(
                new Float3(inverse.X, 0f, 0f),
                new Float3(0f, inverse.Y, 0f),
                new Float3(0f, 0f, inverse.Z));
            var basis = body.WorldFromInertia;
            return basis.MultiplyMatrix(diagonal).MultiplyMatrix(basis.Transpose());
        }

        public static Float3 Compute(in AngularBodySnapshot parent, in AngularBodySnapshot child, Float3 worldError,
            float frequency, float dampingRatio, float strength, float maxTorque, float timestep, out bool singular)
        {
            var acceleration = AngularSpring.Acceleration(worldError, child.WorldAngularVelocity - parent.WorldAngularVelocity,
                frequency, dampingRatio, timestep) * Maximum(0f, Minimum(1f, strength));
            var parentResponse = InverseInertiaWorld(parent);
            var childResponse = InverseInertiaWorld(child);
            var response = new Float3x3(parentResponse.C0 + childResponse.C0, parentResponse.C1 + childResponse.C1,
                parentResponse.C2 + childResponse.C2);
            var determinant = response.Determinant();
            if (!Scalar.IsFinite(determinant) || Scalar.Abs(determinant) < 1e-18f)
            {
                singular = acceleration.X != 0f || acceleration.Y != 0f || acceleration.Z != 0f;
                return Float3.Zero;
            }
            singular = false;
            var impulse = response.MultiplyInverse(acceleration * timestep);
            var cap = Maximum(0f, maxTorque) * timestep;
            var length = impulse.Length;
            if (!Scalar.IsFinite(length))
                return Float3.Zero;
            return length > cap ? impulse * (cap / length) : impulse;
        }

        static float Minimum(float a, float b) => float.IsNaN(b) || a < b ? a : b;

        static float Maximum(float a, float b) => float.IsNaN(b) || a > b ? a : b;
    }
}
