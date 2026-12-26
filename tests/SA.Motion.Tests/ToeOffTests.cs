using System;
using System.Collections.Generic;
using SA.Motion.Legs;
using SA.Motion.Numerics;
using Xunit;

namespace SA.Motion.Tests;

public class ToeOffTests
{
    const float Frame = 1f / 60f;
    const float Segment = 0.43f;
    const float RisePerFrame = 0.002f;
    static readonly Float3 Up = new(0f, 1f, 0f);
    static readonly Float3 Forward = new(0f, 0f, 1f);
    static readonly Float3 RestAnkle = new(0f, 0.09f, 0f);
    static readonly FootShape Shape = new() { Heel = new Float3(0f, -0.09f, -0.05f), Ball = new Float3(0f, -0.09f, 0.14f) };

    static LegParams ReachOnly()
    {
        var p = LegParams.Gentle;
        p.ReleaseHeight = 0.5f;
        p.ReleaseRise = 10f;
        p.PinRadius = 1f;
        p.ReleaseDistance = 2f;
        p.PelvisWeight = 0f;
        return p;
    }

    static LegInput Body(float hipAhead, float rise)
    {
        var lift = new Float3(0f, rise, 0f);
        var ankle = RestAnkle + lift;
        var hip = RestAnkle + new Float3(0f, 0.74f, hipAhead) + lift;
        var span = hip - ankle;
        var half = span.Length * 0.5f;
        var along = span / span.Length;
        var bend = new Float3(0f, -along.Z, along.Y) * MathF.Sign(along.Y);
        return new LegInput
        {
            Hip = hip,
            Knee = ankle + along * half + bend * MathF.Sqrt(Segment * Segment - half * half),
            Ankle = ankle,
            Upper = Quaternion.Identity,
            Lower = Quaternion.Identity,
            Foot = Quaternion.Identity,
            Ground = new GroundHit { Hit = 1, Point = new Float3(0f, 0f, 0f), Normal = Up }
        };
    }

    sealed class Leg
    {
        public readonly LegParams Params = ReachOnly();
        LegRigState rig;
        public readonly LegState[] States = new LegState[1];
        public readonly LegPose[] Poses = new LegPose[1];
        readonly FootShape[] shapes = { Shape };

        public bool Planted => States[0].Planted != 0;
        public Float3 Ball => Poses[0].Ankle + Quaternion.Rotate(Poses[0].Foot, Shape.Ball);
        public Float3 Heel => Poses[0].Ankle + Quaternion.Rotate(Poses[0].Foot, Shape.Heel);

        public void Step(float hipAhead, float rise) =>
            LegRig.Step(Params, 1f, 1f, ref rig, States, new[] { Body(hipAhead, rise) }, shapes, Float3.Zero, Up, Forward, Frame, Poses);
    }

    static Leg Planted(float hipAhead)
    {
        var leg = new Leg();
        for (var i = 0; i < 30; i++)
            leg.Step(hipAhead, 0f);
        Assert.True(leg.Planted);
        return leg;
    }

    static float TurnDegrees(Quaternion a, Quaternion b) =>
        2f * MathF.Acos(MathF.Min(1f, MathF.Abs(Quaternion.Dot(Quaternion.Normalize(a), Quaternion.Normalize(b))))) * 180f / MathF.PI;

    [Fact]
    public void ATrailingFootTheBodyRisesAwayFromRollsOntoItsStillBallThenLetsGo()
    {
        var leg = Planted(0.3f);
        var ball = leg.Ball;
        var rise = 0f;
        var slid = 0f;
        var heelLift = 0f;
        while (leg.Planted && rise < 0.3f)
        {
            rise += RisePerFrame;
            leg.Step(0.3f, rise);
            if (!leg.Planted)
                break;
            slid = MathF.Max(slid, (leg.Ball - ball).Length);
            heelLift = MathF.Max(heelLift, leg.Heel.Y);
        }
        Assert.False(leg.Planted);
        Assert.Equal(1, leg.States[0].ToeOff);
        Assert.InRange(rise, 0.05f, 0.2f);
        Assert.True(slid <= 0.001f, $"the planted ball moved {slid * 1000f:F2} mm");
        Assert.True(heelLift >= 0.1f, $"the heel lifted only {heelLift * 1000f:F0} mm");
    }

    [Fact]
    public void AFootThatLetGoOutOfReachWaitsForItsReleaseBlendBeforePlantingAgain()
    {
        var leg = Planted(0.3f);
        var rise = 0f;
        while (leg.Planted && rise < 0.3f)
        {
            rise += RisePerFrame;
            leg.Step(0.3f, rise);
        }
        Assert.False(leg.Planted);
        var blendFrames = (int)MathF.Ceiling(leg.Params.BlendSeconds / Frame);
        var plantedAt = -1;
        for (var i = 1; i <= blendFrames + 5 && plantedAt < 0; i++)
        {
            leg.Step(0.3f, 0f);
            if (leg.Planted)
                plantedAt = i;
        }
        Assert.InRange(plantedAt, blendFrames - 1, blendFrames + 2);
        Assert.Equal(0, leg.States[0].ToeOff);
    }

    [Fact]
    public void ALeadingFootOutOfReachKeepsItsPlantAndItsAnimatedPitch()
    {
        var leg = Planted(-0.3f);
        var turned = 0f;
        for (var rise = RisePerFrame; rise <= 0.15f; rise += RisePerFrame)
        {
            leg.Step(-0.3f, rise);
            Assert.True(leg.Planted);
            turned = MathF.Max(turned, TurnDegrees(leg.Poses[0].Foot, Quaternion.Identity));
        }
        Assert.Equal(0, leg.States[0].ToeOff);
        Assert.True(turned < 0.1f, $"the leading foot turned {turned:F2} degrees");
    }

    [Fact]
    public void ATrailingFootBackInReachReturnsToItsAnimatedPitch()
    {
        var leg = Planted(0.3f);
        var pitches = new List<float>();
        foreach (var rise in new[] { 0.04f, 0.07f, 0.1f, 0.07f, 0.04f, 0f, 0f })
        {
            leg.Step(0.3f, rise);
            Assert.True(leg.Planted);
            pitches.Add(TurnDegrees(leg.Poses[0].Foot, Quaternion.Identity));
        }
        Assert.True(pitches[2] > pitches[0] && pitches[0] > 0f);
        Assert.True(pitches[^1] < 0.1f, $"still rolled {pitches[^1]:F2} degrees back in reach");
    }
}
