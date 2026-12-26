using System;
using System.Collections.Generic;
using SA.Motion.Legs;
using SA.Motion.Numerics;
using Xunit;

namespace SA.Motion.Tests;

public class HeelStrikeTests
{
    const float Frame = 1f / 60f;
    const float Sole = 0.09f;
    const float StrikePitch = 0.45f;
    const int RollFrames = 6;
    const int LandFrame = 19;
    static readonly Float3 Up = new(0f, 1f, 0f);
    static readonly Float3 Forward = new(0f, 0f, 1f);
    static readonly Float3 HeelLocal = new(0f, -Sole, -0.05f);
    static readonly Float3 BallLocal = new(0f, -Sole, 0.14f);
    static readonly FootShape Shape = new() { Heel = HeelLocal, Ball = BallLocal };

    static Quaternion ToeUp(float pitch) => Quaternion.AxisAngle(new Float3(1f, 0f, 0f), -pitch);

    static Float3 Flat(Float3 v) => new(v.X, 0f, v.Z);

    sealed record Strike(List<Float3> ShownHeels, List<Float3> Contacts, List<byte> Planted, Float3 Landing);

    static Strike Run()
    {
        LegRigState rig = default;
        var states = new LegState[1];
        var poses = new LegPose[1];
        var shapes = new[] { Shape };
        var heels = new List<Float3>();
        var contacts = new List<Float3>();
        var planted = new List<byte>();
        var landing = new Float3(0f, 0f, 0.6f);
        var frames = new List<(Float3 heel, float pitch)>();
        for (var i = 0; i < LandFrame + RollFrames + 30; i++)
        {
            var ahead = Math.Min(1f, i / 12f);
            var down = Math.Min(1f, (float)i / LandFrame);
            var travel = 1f - (1f - ahead) * (1f - ahead);
            var roll = Math.Clamp((i - (LandFrame - RollFrames)) / (2f * RollFrames), 0f, 1f);
            frames.Add((new Float3(0f, 0.12f * (1f - down), landing.Z - 0.3f * (1f - travel)), StrikePitch * (1f - roll)));
        }
        foreach (var (heel, pitch) in frames)
        {
            var foot = ToeUp(pitch);
            var ankle = heel - Quaternion.Rotate(foot, HeelLocal);
            var input = new LegInput
            {
                Hip = ankle + new Float3(0f, 0.8f, -0.1f),
                Knee = ankle + new Float3(0f, 0.4f, 0.05f),
                Ankle = ankle,
                Upper = Quaternion.Identity,
                Lower = Quaternion.Identity,
                Foot = foot,
                Ground = new GroundHit { Hit = 1, Point = new Float3(0f, 0f, heel.Z), Normal = Up }
            };
            LegRig.Step(LegParams.Gentle, 1f, 1f, ref rig, states, new[] { input }, shapes, Float3.Zero, Up, Forward, Frame, poses);
            heels.Add(poses[0].Ankle + Quaternion.Rotate(poses[0].Foot, HeelLocal));
            contacts.Add(poses[0].Contact);
            planted.Add(states[0].Planted);
        }
        return new Strike(heels, contacts, planted, landing);
    }

    [Fact]
    public void TheShownHeelStaysWhereItLandedWhileTheFootRollsFlat()
    {
        var strike = Run();
        var first = strike.Planted.IndexOf(1);
        Assert.InRange(first, 0, 25);
        var touchdown = Flat(strike.ShownHeels[first]);
        var worst = 0f;
        for (var i = first; i < strike.ShownHeels.Count; i++)
            worst = Math.Max(worst, (Flat(strike.ShownHeels[i]) - touchdown).Length);
        Assert.True(worst <= 0.001f, $"shown heel slid {worst * 1000f:F1} mm after touchdown");
        Assert.True((Flat(strike.ShownHeels[^1]) - Flat(strike.Landing)).Length <= 0.001f);
        Assert.InRange(strike.ShownHeels[^1].Y, -0.002f, 0.002f);
    }

    [Fact]
    public void ThePlantedContactIsTheShownFootNotThePin()
    {
        var strike = Run();
        var first = strike.Planted.IndexOf(1);
        var speeds = new List<float>();
        for (var i = first + 1; i < strike.Contacts.Count; i++)
            if (strike.Planted[i] == 1 && strike.Planted[i - 1] == 1)
                speeds.Add((strike.Contacts[i] - strike.Contacts[i - 1]).Length / Frame);
        speeds.Sort();
        Assert.True(speeds[speeds.Count / 2] < 0.02f);
        Assert.True(speeds[^1] < 0.5f, $"planted contact moved {speeds[^1]:F3} m/s");
    }
}
