using SA.Motion.Legs;
using SA.Motion.Numerics;
using Xunit;

namespace SA.Motion.Tests;

public class PlantFootingTests
{
    const float Frame = 1f / 60f;
    const float Sole = 0.09f;
    const float RockStart = 0.25f;
    const float RockHeight = 0.06f;
    static readonly Float3 Up = new(0f, 1f, 0f);
    static readonly Float3 Forward = new(0f, 0f, 1f);
    static readonly FootShape Shape = new() { Heel = new Float3(0f, -Sole, -0.05f), Ball = new Float3(0f, -Sole, 0.14f) };

    sealed class Foot
    {
        LegRigState rig;
        readonly LegState[] states = new LegState[1];
        readonly LegPose[] poses = new LegPose[1];
        readonly FootShape[] shapes = { Shape };
        public int Releases;

        public LegState State => states[0];
        public LegPose Pose => poses[0];

        public void Step(float z, float ground)
        {
            var ankle = new Float3(0f, Sole, z);
            var input = new LegInput
            {
                Hip = ankle + new Float3(0f, 0.8f, 0f),
                Knee = ankle + new Float3(0f, 0.4f, 0.15f),
                Ankle = ankle,
                Upper = Quaternion.Identity,
                Lower = Quaternion.Identity,
                Foot = Quaternion.Identity,
                Ground = new GroundHit { Hit = 1, Point = new Float3(0f, ground, z), Normal = Up }
            };
            var wasPlanted = states[0].Planted != 0;
            LegRig.Step(LegParams.Gentle, 1f, 1f, ref rig, states, new[] { input }, shapes, Float3.Zero, Up, Forward, Frame, poses);
            if (wasPlanted && states[0].Planted == 0)
                Releases++;
        }
    }

    static float Rock(float z) => z >= RockStart ? RockHeight : 0f;

    static Foot SlideOntoTheRock(float speed)
    {
        var foot = new Foot();
        for (var i = 0; i < 30; i++)
            foot.Step(0f, 0f);
        Assert.Equal(1, foot.State.Planted);
        var z = 0f;
        while (z < 0.7f)
        {
            z += speed * Frame;
            foot.Step(z, Rock(z));
        }
        for (var i = 0; i < 60; i++)
            foot.Step(z, Rock(z));
        return foot;
    }

    [Fact]
    public void AFootDraggedOntoARockStandsOnTheRock()
    {
        var foot = SlideOntoTheRock(1f);
        Assert.Equal(1, foot.State.Planted);
        Assert.InRange(foot.State.Anchor.Y, RockHeight - 0.005f, RockHeight + 0.005f);
        Assert.InRange(foot.Pose.Ankle.Y - Sole, RockHeight - 0.005f, RockHeight + 0.005f);
    }

    [Fact]
    public void AFootDraggedOntoARockLiftsOnceToGetThere()
    {
        Assert.Equal(1, SlideOntoTheRock(1f).Releases);
    }

    [Fact]
    public void AFootDraggedOverFlatGroundStaysPlanted()
    {
        var foot = new Foot();
        for (var i = 0; i < 30; i++)
            foot.Step(0f, 0f);
        var z = 0f;
        for (var i = 0; i < 42; i++)
        {
            z += Frame;
            foot.Step(z, 0f);
            Assert.Equal(1, foot.State.Planted);
        }
        Assert.InRange(foot.State.Anchor.Y, -0.001f, 0.001f);
    }
}
