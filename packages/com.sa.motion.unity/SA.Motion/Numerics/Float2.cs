using System;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;

namespace SA.Motion.Numerics
{
    [StructLayout(LayoutKind.Sequential)]
    public struct Float2
    {
        public float X;
        public float Y;

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public Float2(float x, float y) { X = x; Y = y; }
        public static Float2 Zero => default;
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static Float2 operator +(Float2 a, Float2 b) => new Float2(a.X + b.X, a.Y + b.Y);
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static Float2 operator -(Float2 a, Float2 b) => new Float2(a.X - b.X, a.Y - b.Y);
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static Float2 operator *(Float2 a, float b) => new Float2(a.X * b, a.Y * b);
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static float Dot(Float2 a, Float2 b) => a.X * b.X + a.Y * b.Y;
        public float LengthSquared
        {
            [MethodImpl(MethodImplOptions.AggressiveInlining)]
            get => Dot(this, this);
        }
        public float Length
        {
            [MethodImpl(MethodImplOptions.AggressiveInlining)]
            get => (float)Math.Sqrt(LengthSquared);
        }
        public bool IsFinite
        {
            [MethodImpl(MethodImplOptions.AggressiveInlining)]
            get => Scalar.IsFinite(X) && Scalar.IsFinite(Y);
        }
    }
}
