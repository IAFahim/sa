using System;
using System.Security.Cryptography;
using SA.Motion.Legs;
using SA.Motion.Mechanics;
using SA.Motion.Numerics;
using Xunit;

namespace SA.Motion.Tests;

public class HostExactTests
{
    const int Cases = 4096;
    const float Frame = 1f / 60f;
    static readonly Float3 Up = new(0f, 1f, 0f);
    static readonly Float3 Forward = new(0f, 0f, 1f);
    static readonly FootShape Shape = new() { Heel = new Float3(0f, -0.09f, -0.05f), Ball = new Float3(0f, -0.09f, 0.14f) };

    sealed class Bits : IDisposable
    {
        readonly IncrementalHash hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        readonly byte[] word = new byte[4];

        public void Add(int value)
        {
            word[0] = (byte)value;
            word[1] = (byte)(value >> 8);
            word[2] = (byte)(value >> 16);
            word[3] = (byte)(value >> 24);
            hash.AppendData(word);
        }

        public void Add(float value) => Add(BitConverter.SingleToInt32Bits(value));
        public void Add(bool value) => Add(value ? 1 : 0);
        public void Add(Float3 value) { Add(value.X); Add(value.Y); Add(value.Z); }
        public void Add(Quaternion value) { Add(value.X); Add(value.Y); Add(value.Z); Add(value.W); }
        public string Hex() => Convert.ToHexString(hash.GetHashAndReset());
        public void Dispose() => hash.Dispose();
    }

    static float Sine(float radians) => (float)Math.Sin(radians);

    struct Sequence
    {
        uint state;

        public Sequence(uint seed) => state = seed;

        public float Unit()
        {
            state ^= state << 13;
            state ^= state >> 17;
            state ^= state << 5;
            return (state >> 8) * (1f / 16777216f);
        }

        public float Range(float low, float high) => low + (high - low) * Unit();

        public Quaternion Rotation(float maxAngle)
        {
            var axis = new Float3(Range(-1f, 1f), Range(-1f, 1f), Range(-1f, 1f));
            var length = axis.Length;
            axis = length > 1e-3f ? axis / length : Forward;
            return Quaternion.AxisAngle(axis, Range(-maxAngle, maxAngle));
        }
    }

    [Fact]
    public void CriticalSpringStepsGiveThePinnedBits()
    {
        var random = new Sequence(0x2545F491u);
        using var bits = new Bits();
        for (var i = 0; i < Cases; i++)
        {
            var state = new SpringState { Value = random.Range(-2f, 2f), Velocity = random.Range(-5f, 5f) };
            var next = CriticalSpring.Step(state, random.Range(-2f, 2f), random.Range(0.01f, 1f), random.Range(Frame, 0.1f));
            bits.Add(next.Value);
            bits.Add(next.Velocity);
        }
        Assert.Equal("9F0A1D2F7551BD1089BE35AF499E7E11A2CC22920962AF1FB696A63D93E0F710", bits.Hex());
    }

    [Fact]
    public void FootPivotAndSlopeAlignmentGiveThePinnedBits()
    {
        var random = new Sequence(0x9E3779B9u);
        using var bits = new Bits();
        for (var i = 0; i < Cases; i++)
        {
            var foot = random.Rotation(1.2f);
            var normal = Quaternion.Rotate(random.Rotation(0.7f), Up);
            var anchor = new Float3(random.Range(-1f, 1f), random.Range(-0.2f, 0.2f), random.Range(-1f, 1f));
            bits.Add(Fulcrum.Pitch(Shape, foot, normal));
            bits.Add(Fulcrum.Ankle(Shape, anchor, normal, foot, random.Unit(), random.Unit(), random.Unit(), random.Range(0f, 0.5f)));
            bits.Add(Fulcrum.AlignToSlope(foot, Up, normal, random.Unit(), random.Range(0f, 1.2f)));
        }
        Assert.Equal("E315276A0DAE828C95EEA1F707F8605AD426E5419130311A450415B1EB53013E", bits.Hex());
    }

    [Fact]
    public void SoftReachAndSlopeLimitsGiveThePinnedBits()
    {
        var random = new Sequence(0x85EBCA6Bu);
        using var bits = new Bits();
        for (var i = 0; i < Cases; i++)
        {
            var length = random.Range(0.5f, 1f);
            bits.Add(SoftReach.Distance(random.Range(0f, 1.3f) * length, length, random.Range(0f, 0.3f), random.Range(0.4f, 1f) * length));
            var slope = random.Range(0f, 1.5f);
            var cosine = (float)Math.Cos(slope);
            for (var step = -2; step <= 2; step++)
            {
                var y = BitConverter.Int32BitsToSingle(BitConverter.SingleToInt32Bits(cosine) + step);
                var ground = new GroundHit { Hit = 1, Point = Float3.Zero, Normal = new Float3(0f, y, MathF.Sqrt(MathF.Max(0f, 1f - y * y))) };
                bits.Add(Planting.Walkable(ground, Up, slope));
            }
        }
        Assert.Equal("04FDC9E13B5370E6B6A3419865E94FD1EB255B86AB2CCF0BD3EB921B9098B729", bits.Hex());
    }

    [Fact]
    public void TwoLegsWalkingOverRollingSlopesGiveThePinnedBits()
    {
        var parameters = LegParams.Gentle;
        var rig = new LegRigState();
        var states = new LegState[2];
        var poses = new LegPose[2];
        var inputs = new LegInput[2];
        var shapes = new[] { Shape, Shape };
        var anchors = new[] { new Float3(-0.1f, 0f, 0f), new Float3(0.1f, 0f, 0.35f) };
        using var bits = new Bits();
        for (var frame = 0; frame < 900; frame++)
        {
            var time = frame * Frame;
            var pitch = 0.22f * Sine(time * 0.7f);
            var roll = 0.12f * Sine(time * 0.43f + 1f);
            var normal = Quaternion.Rotate(Quaternion.Multiply(Quaternion.AxisAngle(new Float3(1f, 0f, 0f), pitch), Quaternion.AxisAngle(Forward, roll)), Up);
            var bodyZ = 1.1f * time;
            var rise = frame >= 600 && frame < 700 ? (frame - 600) * 0.0025f : 0f;
            for (var leg = 0; leg < 2; leg++)
            {
                var phase = time * 1.6f + leg * 0.5f;
                var swing = phase - MathF.Floor(phase) >= 0.6f;
                var side = leg == 0 ? -0.1f : 0.1f;
                if (swing)
                    anchors[leg] = new Float3(side, 0f, bodyZ + 0.35f);
                var groundHeight = -(normal.X * anchors[leg].X + normal.Z * anchors[leg].Z) / normal.Y;
                var lift = swing ? 0.08f * Sine((phase - MathF.Floor(phase) - 0.6f) / 0.4f * MathF.PI) : 0f;
                var ankle = new Float3(side, groundHeight + 0.09f + lift, anchors[leg].Z);
                var hip = new Float3(side, 0.92f + rise + 0.02f * Sine(phase * 2f * MathF.PI), bodyZ);
                var span = hip - ankle;
                var half = span.Length * 0.5f;
                var along = span / span.Length;
                var segment = 0.43f;
                var bend = new Float3(0f, -along.Z, along.Y) * MathF.Sign(along.Y);
                var knee = ankle + along * half + bend * MathF.Sqrt(MathF.Max(0f, segment * segment - half * half));
                inputs[leg] = new LegInput
                {
                    Hip = hip,
                    Knee = knee,
                    Ankle = ankle,
                    Upper = Quaternion.Identity,
                    Lower = Quaternion.Identity,
                    Foot = Quaternion.AxisAngle(new Float3(1f, 0f, 0f), swing ? -0.3f * lift / 0.08f : 0f),
                    Ground = new GroundHit { Hit = 1, Point = new Float3(side, groundHeight, anchors[leg].Z), Normal = normal }
                };
            }
            var pelvis = LegRig.Step(parameters, 1.1f, 0.5f + 0.5f * MathF.Min(1f, time), ref rig, states, inputs, shapes, Float3.Zero, Up, Forward, Frame, poses);
            bits.Add(pelvis);
            bits.Add(rig.Weight.Value);
            bits.Add(rig.Pelvis.Value);
            for (var leg = 0; leg < 2; leg++)
            {
                bits.Add(poses[leg].Upper);
                bits.Add(poses[leg].Lower);
                bits.Add(poses[leg].Foot);
                bits.Add(poses[leg].Ankle);
                bits.Add(poses[leg].Contact);
                bits.Add(poses[leg].Stretch);
                bits.Add(poses[leg].Planted);
                bits.Add(states[leg].Planted);
                bits.Add(states[leg].ToeOff);
                bits.Add(states[leg].Airborne);
                bits.Add(states[leg].Terrain.Value);
                bits.Add(states[leg].Anchor);
            }
        }
        Assert.Equal("212070CCB9747FAB38DFFC8877C28345690193565FCDD0A5A7163C1A4099416E", bits.Hex());
    }
}
