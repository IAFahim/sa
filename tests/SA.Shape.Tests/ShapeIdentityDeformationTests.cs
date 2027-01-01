using SA.Animation;
using SA.Motion.Numerics;
using Xunit;
using static SA.Shape.Tests.ShapeFixture;

namespace SA.Shape.Tests;

public sealed class ShapeIdentityDeformationTests
{
    static void Bits(float a, float b) => Assert.Equal(BitConverter.SingleToInt32Bits(a), BitConverter.SingleToInt32Bits(b));

    static void Bits(Float3 a, Float3 b)
    {
        Bits(a.X, b.X); Bits(a.Y, b.Y); Bits(a.Z, b.Z);
    }

    static void Bits(Quaternion a, Quaternion b)
    {
        Bits(a.X, b.X); Bits(a.Y, b.Y); Bits(a.Z, b.Z); Bits(a.W, b.W);
    }

    static void Same(ShapeFixture a, ShapeFixture b)
    {
        Assert.Equal(a.Geometry.Definition, b.Geometry.Definition);
        Assert.Equal(a.Geometry.Revision, b.Geometry.Revision);
        Assert.Equal(a.Geometry.Retarget.Target, b.Geometry.Retarget.Target);
        Bits(a.Geometry.Retarget.HipReference, b.Geometry.Retarget.HipReference);
        Bits(a.Geometry.Retarget.HeightRatio, b.Geometry.Retarget.HeightRatio);
        Bits(a.Geometry.BaseHipHeight, b.Geometry.BaseHipHeight);
        Bits(a.Geometry.HipHeight, b.Geometry.HipHeight);
        Bits(a.Geometry.GroundY, b.Geometry.GroundY);
        Bits(a.Geometry.GroundShift, b.Geometry.GroundShift);
        for (var i = 0; i < a.Rows.Length; i++)
        {
            Bits(a.Offsets[i], b.Offsets[i]);
            Bits(a.Lengths[i], b.Lengths[i]);
            Bits(a.Scales[i], b.Scales[i]);
            Bits(a.SkinScales[i], b.SkinScales[i]);
            Bits(a.Deformations[i].C0, b.Deformations[i].C0);
            Bits(a.Deformations[i].C1, b.Deformations[i].C1);
            Bits(a.Deformations[i].C2, b.Deformations[i].C2);
            Bits(a.Deformations[i].C3, b.Deformations[i].C3);
            Bits(a.Models[i].Position, b.Models[i].Position);
            Bits(a.Models[i].Rotation, b.Models[i].Rotation);
        }
    }

    static SkinFrame[] ExplicitFrames(int count)
    {
        var frames = new SkinFrame[count];
        Array.Fill(frames, SkinFrame.Identity);
        return frames;
    }

    [Theory]
    [InlineData(-1f)]
    [InlineData(-.75f)]
    [InlineData(-.5f)]
    [InlineData(-.25f)]
    [InlineData(0f)]
    [InlineData(.25f)]
    [InlineData(.5f)]
    [InlineData(.75f)]
    [InlineData(1f)]
    public void MixedImplicitFrameMatchesExplicitIdentity(float value)
    {
        var a = new ShapeFixture();
        var b = new ShapeFixture();
        var channels = new ShapeChannel[] { new(1, -1f, 1f, 0f, 0f), new(2, -1f, 1f, 0f, 0f) };
        var values = new float[] { value, -value };
        var offsets = new OffsetEffect[16];
        var skin = new SkinEffect[16];
        for (var i = 1; i < 17; i++)
        {
            var sign = i % 2 == 0 ? 1f : -1f;
            offsets[i - 1] = new OffsetEffect(i % 2, i,
                new Float3(.002f * (i % 3 - 1), .001f * ((i + 1) % 3 - 1), .0015f * (i % 2)),
                i % 2 == 0 ? .02f : -.025f);
            skin[i - 1] = new SkinEffect(i % 2, i, new Float3(.01f * sign, -.015f * sign, .005f * sign));
        }

        var implicitDefinition = new ShapeDefinition(a.Definition.Profile, channels, offsets, skin, []);
        var explicitDefinition = new ShapeDefinition(b.Definition.Profile, channels, offsets, skin, ExplicitFrames(b.Rows.Length));
        Assert.Equal(AnimationError.None, ShapeRig.Evaluate(implicitDefinition, a.Binding, a.Rows, values, 7, a.Workspace, out a.Geometry));
        Assert.Equal(AnimationError.None, ShapeRig.Evaluate(explicitDefinition, b.Binding, b.Rows, values, 7, b.Workspace, out b.Geometry));
        Same(a, b);
        var nonunit = 0;
        foreach (var s in a.SkinScales)
            if (s.X != 1f || s.Y != 1f || s.Z != 1f) nonunit++;
        Assert.Equal(value == 0f ? 0 : 16, nonunit);
    }

    [Theory]
    [InlineData(0f, 0f, 0f, true)]
    [InlineData(88f, -87f, .001f, true)]
    [InlineData(-87.33654022216797f, -87.3365478515625f, 88f, true)]
    [InlineData(-90f, -100f, 88f, true)]
    [InlineData(-104f, 0f, 0f, false)]
    [InlineData(89f, 0f, 0f, false)]
    public void ExtremeScaleIdentityMatchesExplicit(float x, float y, float z, bool valid)
    {
        var a = new ShapeFixture();
        var b = new ShapeFixture();
        a.Values[0] = b.Values[0] = 1f;
        var p = new ShapeProfile(DefinitionId, TargetId, a.LeftSole, a.RightSole,
            ShapeGrounding.Free, minimumSkinScale: float.Epsilon, maximumSkinScale: float.MaxValue);
        var skin = new SkinEffect[] { new(0, 16, new Float3(x, y, z)) };
        var implicitDefinition = new ShapeDefinition(p, a.Channels, [], skin, []);
        var explicitDefinition = new ShapeDefinition(p, b.Channels, [], skin, ExplicitFrames(b.Rows.Length));
        var expected = valid ? AnimationError.None : AnimationError.InvalidFrame;
        Assert.Equal(expected, ShapeRig.Evaluate(explicitDefinition, b.Binding, b.Rows, b.Values, 9, b.Workspace, out b.Geometry));
        Assert.Equal(expected, ShapeRig.Evaluate(implicitDefinition, a.Binding, a.Rows, a.Values, 9, a.Workspace, out a.Geometry));
        if (!valid) return;
        Same(a, b);
        var s = a.SkinScales[16];
        Bits((float)Math.Exp(x), s.X);
        Bits((float)Math.Exp(y), s.Y);
        Bits((float)Math.Exp(z), s.Z);
        var d = a.Deformations[16];
        Bits(new Float3(s.X, 0f, 0f), d.C0);
        Bits(new Float3(0f, s.Y, 0f), d.C1);
        Bits(new Float3(0f, 0f, s.Z), d.C2);
        Bits(Float3.Zero, d.C3);
    }

    [Theory]
    [InlineData(-87.33654022216797f, .001f, 88.72283172607422f, true, 0x00800026, 0x3f8020c9, 0x7f7fff84)]
    [InlineData(88.72283935546875f, 0f, 0f, false, 0x7f800000, 0x3f800000, 0x3f800000)]
    public void AdjacentExpLimitsRetainExpectedIdentityDeformation(float x, float y, float z, bool valid,
        int expectedX, int expectedY, int expectedZ)
    {
        Assert.Equal(expectedX, BitConverter.SingleToInt32Bits((float)Math.Exp(x)));
        Assert.Equal(expectedY, BitConverter.SingleToInt32Bits((float)Math.Exp(y)));
        Assert.Equal(expectedZ, BitConverter.SingleToInt32Bits((float)Math.Exp(z)));
        ExtremeScaleIdentityMatchesExplicit(x, y, z, valid);
    }
}
