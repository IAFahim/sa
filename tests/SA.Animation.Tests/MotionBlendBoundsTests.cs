using System;
using SA.Animation;
using Xunit;

namespace SA.Animation.Tests;

public sealed class MotionBlendBoundsTests
{
    static void Equal(float expected,float actual)
        => Assert.Equal(BitConverter.SingleToInt32Bits(expected),BitConverter.SingleToInt32Bits(actual));

    [Fact]
    public void FullFiniteRangeProducesFiniteWeightsAndKeepsTheClipBlendAlive()
    {
        float[] thresholds={float.MaxValue,-float.MaxValue};
        float[] inputs={-float.MaxValue,-float.MaxValue*.75f,0f,float.MaxValue*.75f,MathF.BitDecrement(float.MaxValue),float.MaxValue};
        float[] weights=new float[4];
        ClipIndex[] clips={new ClipIndex(0),new ClipIndex(1)};
        foreach(float input in inputs)
        {
            Array.Fill(weights,-17f);
            MotionBlend.Linear(thresholds,input,weights);
            float above=(float)(((double)input-thresholds[1])/((double)thresholds[0]-thresholds[1]));
            if(input==thresholds[0])above=1f;
            if(input==thresholds[1])above=0f;
            Equal(above,weights[0]);Equal(1f-above,weights[1]);
            Assert.All(weights,w=>Assert.True(float.IsFinite(w)&&w>=0f&&w<=1f));
            Equal(0f,weights[2]);Equal(0f,weights[3]);
            Equal(1f,weights[0]+weights[1]);

            var states=new ClipState[2];int count=0;
            Playback.Blend(states,ref count,clips,weights.AsSpan(0,2),0f,PlayOptions.Default);
            Assert.Equal(2,count);
            Equal(weights[0],states[0].Weight);Equal(weights[1],states[1].Weight);
            Equal(1f,states[0].Weight+states[1].Weight);
        }
    }

    [Fact]
    public void OverflowBracketsAgreeWithDoubleReferenceInEitherOrder()
    {
        var random=new Random(27052);
        Span<float> thresholds=stackalloc float[2];Span<float> weights=stackalloc float[3];
        int checkedCases=0;
        for(int i=0;i<12000;i++)
        {
            float low=(float)(-float.MaxValue*(.5+random.NextDouble()*.5));
            float high=(float)(float.MaxValue*(.5+random.NextDouble()*.5));
            if(!float.IsPositiveInfinity(high-low))continue;
            float input=(float)(low+((double)high-low)*random.NextDouble());
            if(!(input>low&&input<high))continue;
            thresholds[0]=i%2==0?low:high;thresholds[1]=i%2==0?high:low;
            weights.Fill(float.NaN);
            MotionBlend.Linear(thresholds,input,weights);
            float upper=(float)(((double)input-low)/((double)high-low));
            Equal(i%2==0?1f-upper:upper,weights[0]);Equal(i%2==0?upper:1f-upper,weights[1]);
            Equal(1f,weights[0]+weights[1]);Equal(0f,weights[2]);
            checkedCases++;
        }
        Assert.True(checkedCases>11000);
    }

    static float Finite(float value)=>float.IsFinite(value)?value:0f;

    static void OriginalLinear(ReadOnlySpan<float> thresholds,float value,Span<float> weights)
    {
        int count=Math.Min(thresholds.Length,weights.Length);weights.Clear();
        float input=Finite(value);int below=-1,above=-1;
        for(int i=0;i<count;i++)
        {
            float threshold=thresholds[i];
            if(!float.IsFinite(threshold))continue;
            if(threshold<=input&&(below<0||threshold>thresholds[below]))below=i;
            if(threshold>=input&&(above<0||threshold<thresholds[above]))above=i;
        }
        if(below<0&&above<0)return;
        if(below<0||above<0||below==above){weights[below<0?above:below]=1f;return;}
        float span=thresholds[above]-thresholds[below];
        if(span<=SA.Motion.Numerics.Scalar.MagnitudeEpsilon){weights[below]=1f;return;}
        float toward=(input-thresholds[below])/span;weights[below]=1f-toward;weights[above]=toward;
    }

    [Fact]
    public void AllOrdinaryInputsKeepOriginalBitsIncludingUnsortedDuplicatesAndShortBuffers()
    {
        var random=new Random(84319);
        Span<float> thresholds=stackalloc float[9];Span<float> actual=stackalloc float[11];Span<float> expected=stackalloc float[11];
        for(int i=0;i<10000;i++)
        {
            int n=random.Next(10),output=random.Next(12);
            for(int k=0;k<n;k++)
                thresholds[k]=random.Next(7) switch {0=>float.NaN,1=>float.PositiveInfinity,2=>0f,3=>-0f,_=>(float)(random.NextDouble()*2e6-1e6)};
            if(n>1&&i%3==0)thresholds[1]=thresholds[0];
            float input=i%11==0?float.NaN:i%17==0?float.NegativeInfinity:(float)(random.NextDouble()*2e6-1e6);
            actual.Fill(-123.25f);expected.Fill(-123.25f);
            MotionBlend.Linear(thresholds.Slice(0,n),input,actual.Slice(0,output));
            OriginalLinear(thresholds.Slice(0,n),input,expected.Slice(0,output));
            for(int k=0;k<actual.Length;k++)Equal(expected[k],actual[k]);
        }
    }
}
