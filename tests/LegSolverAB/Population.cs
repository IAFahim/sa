using System;
using System.Diagnostics;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using SA.Motion.Legs;
using SA.Motion.Numerics;

public sealed class Population : Probe
{
    static readonly Float3 Up = new(0, 1, 0), Side = new(1, 0, 0), Forward = new(0, 0, 1);
    static readonly LegParams Parameters = LegParams.Standard;
    readonly LegRigState[] rigs;
    readonly LegState[] states;
    readonly LegInput[] inputs;
    readonly FootShape[] shapes;
    readonly LegPose[] poses;
    readonly int legs, terrain;

    public Population(int count, int legs, int terrain)
    {
        this.legs = legs;
        this.terrain = terrain;
        rigs = new LegRigState[count];
        states = new LegState[count * legs];
        inputs = new LegInput[states.Length];
        shapes = new FootShape[states.Length];
        poses = new LegPose[states.Length];
        Array.Fill(shapes, new FootShape { Heel = new(0, -.09f, -.05f), Ball = new(0, -.09f, .14f) });
    }

    public void Drive(int frame)
    {
        for (int i = 0; i < inputs.Length; ++i)
        {
            int leg = i % legs;
            double cycle = frame * 1.1 / 60 + (i / legs) * .6180339887 + leg / (double)legs;
            float phase = (float)((cycle - Math.Floor(cycle)) * (2 * Math.PI));
            float side = (leg & 1) == 0 ? -.1f : .1f;
            float origin = legs == 2 ? 0 : (leg / 2 * .32f - .16f);
            float slope = terrain == 0 ? 0 : terrain == 1 || (leg & 1) == 0 ? .21f : -.16f;
            Float3 normal = new(0, 1, -slope); normal /= normal.Length;
            Float3 forward = new(0, -normal.Z, normal.Y);
            Float3 ground = new(side, slope * origin, origin);
            Float3 hip = ground + normal * .95f;
            Float3 ankle = ground + normal * (.09f + .1f * MathF.Max(0, MathF.Cos(phase))) + forward * (.2f * MathF.Sin(phase));
            Float3 axis = ankle - hip;
            float along = axis.Length * .5f;
            axis /= axis.Length;
            Float3 bend = forward - axis * Float3.Dot(forward, axis); bend /= bend.Length;
            Float3 knee = hip + axis * along + bend * MathF.Sqrt(.4464f * .4464f - along * along);
            if (!(along > 0f && along < .4464f) || !knee.IsFinite) throw new InvalidOperationException("Invalid generated leg.");
            inputs[i] = new LegInput
            {
                Hip = hip, Ankle = ankle,
                Knee = knee,
                Upper = Quaternion.AxisAngle(Side, .4f * MathF.Sin(phase)),
                Lower = Quaternion.AxisAngle(Side, -.6f * MathF.Cos(phase)),
                Foot = Quaternion.Multiply(Quaternion.AxisAngle(Up, .15f * MathF.Sin(phase * .5f)), Quaternion.AxisAngle(Side, -.35f * MathF.Sin(phase))),
                Ground = new GroundHit { Hit = 1, Point = new(side, slope * ankle.Z, ankle.Z), Normal = normal }
            };
        }
    }

    [MethodImpl(MethodImplOptions.AggressiveOptimization)]
    public long Solve()
    {
        long start = Stopwatch.GetTimestamp();
        for (int i = 0; i < rigs.Length; ++i)
        {
            int j = i * legs;
            LegRig.Step(Parameters, 1, 1, ref rigs[i], states.AsSpan(j, legs), inputs.AsSpan(j, legs),
                shapes.AsSpan(j, legs), Float3.Zero, Up, Forward, 1f / 60f, poses.AsSpan(j, legs));
        }
        return Stopwatch.GetTimestamp() - start;
    }

    public void AuditPelvis(IncrementalHash hash)
    {
        for (int i = 0; i < rigs.Length; ++i)
        {
            int j = i * legs;
            var shift = LegRig.Step(Parameters, 1, 1, ref rigs[i], states.AsSpan(j, legs), inputs.AsSpan(j, legs),
                shapes.AsSpan(j, legs), Float3.Zero, Up, Forward, 1f / 60f, poses.AsSpan(j, legs));
            if (!shift.IsFinite) throw new InvalidOperationException($"Invalid pelvis shift for rig {i}.");
            hash.AppendData(MemoryMarshal.AsBytes(new ReadOnlySpan<Float3>(in shift)));
        }
    }

    public void AssertSolved()
    {
        for (int i = 0; i < poses.Length; i++)
        {
            ref readonly var p = ref poses[i];
            if (p.Solved != 1 || !p.Ankle.IsFinite || !p.Contact.IsFinite || !Scalar.IsFinite(p.Stretch) ||
                !p.Upper.IsValidRotation || !p.Lower.IsValidRotation || !p.Foot.IsValidRotation)
                throw new InvalidOperationException($"Invalid or unsolved pose {i}.");
        }
    }

    public void FlipContact() => poses[0].Planted ^= 1;

    public double Planted()
    {
        int n = 0;
        foreach (ref readonly var state in states.AsSpan()) n += state.Planted;
        return n / (double)states.Length;
    }

    public void Hash(IncrementalHash h)
    {
        if (Unsafe.SizeOf<LegRigState>() != 20 || Unsafe.SizeOf<LegState>() != 268 || Unsafe.SizeOf<LegPose>() != 80 ||
            Advance(ref rigs[0], ref rigs[0].Weight) != 4 || Advance(ref poses[0], ref poses[0].Solved) != 77)
            throw new InvalidOperationException("Leg receipt layout changed.");

        Span<byte> zeros = stackalloc byte[3];
        zeros.Clear();
        var rigBytes = MemoryMarshal.AsBytes(rigs.AsSpan());
        for (int i = 0; i < rigBytes.Length; i += 20)
        {
            h.AppendData(rigBytes.Slice(i, 1));
            h.AppendData(zeros);
            h.AppendData(rigBytes.Slice(i + 4, 16));
        }
        h.AppendData(MemoryMarshal.AsBytes(states.AsSpan()));
        var poseBytes = MemoryMarshal.AsBytes(poses.AsSpan());
        for (int i = 0; i < poseBytes.Length; i += 80)
        {
            h.AppendData(poseBytes.Slice(i, 78));
            h.AppendData(zeros[..2]);
        }
    }

    static nint Advance<T, U>(ref T value, ref U field) where T : unmanaged where U : unmanaged =>
        Unsafe.ByteOffset(ref Unsafe.As<T, byte>(ref value), ref Unsafe.As<U, byte>(ref field));
}
