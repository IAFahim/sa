using System.Runtime.InteropServices;
using SA.Motion.Numerics;

namespace SA.Motion.Mechanics
{
    [StructLayout(LayoutKind.Sequential)]
    public struct Float3x3
    {
        public Float3 C0;
        public Float3 C1;
        public Float3 C2;

        public Float3x3(Float3 c0, Float3 c1, Float3 c2)
        {
            C0 = c0;
            C1 = c1;
            C2 = c2;
        }

        public static Float3x3 Identity => new Float3x3(
            new Float3(1f, 0f, 0f),
            new Float3(0f, 1f, 0f),
            new Float3(0f, 0f, 1f));

        public Float3 Multiply(Float3 v) => C0 * v.X + C1 * v.Y + C2 * v.Z;

        internal Float3x3 MultiplyMatrix(in Float3x3 other) =>
            new Float3x3(Multiply(other.C0), Multiply(other.C1), Multiply(other.C2));

        internal float Determinant()
        {
            var minor0 = C1.Y * C2.Z - C1.Z * C2.Y;
            var minor1 = C0.Y * C2.Z - C0.Z * C2.Y;
            var minor2 = C0.Y * C1.Z - C0.Z * C1.Y;
            return C0.X * minor0 - C1.X * minor1 + C2.X * minor2;
        }

        internal Float3 MultiplyInverse(Float3 value)
        {
            var rows = Transpose();
            var adjugate0 = Float3.Cross(rows.C1, rows.C2);
            var adjugate1 = Float3.Cross(rows.C2, rows.C0);
            var adjugate2 = Float3.Cross(rows.C0, rows.C1);
            var reciprocal = 1f / Float3.Dot(rows.C0, adjugate0);
            return new Float3x3(adjugate0 * reciprocal, adjugate1 * reciprocal, adjugate2 * reciprocal).Multiply(value);
        }

        public Float3x3 Transpose() => new Float3x3(
            new Float3(C0.X, C1.X, C2.X),
            new Float3(C0.Y, C1.Y, C2.Y),
            new Float3(C0.Z, C1.Z, C2.Z));
    }
}
