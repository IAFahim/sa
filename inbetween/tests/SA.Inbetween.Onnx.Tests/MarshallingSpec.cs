using System;
using System.Threading;
using System.Threading.Tasks;
using SA.Inbetween.Contract;
using SA.Inbetween.Engine;
using SA.Inbetween.Onnx;
using SA.Inbetween.Soma;
using Xunit;

namespace SA.Inbetween.Onnx.Tests;

public static class SyntheticInputs
{
    public static NetworkInputs Create(int seed, int tokenSlot)
    {
        var random = new Random(seed);
        var allowed = new int[NetworkShapes.TokenSlots];
        allowed[tokenSlot] = 1;
        return new NetworkInputs(
            Blocks.Of(Floats(random, NetworkShapes.Frames * NetworkShapes.GlobalRootWidth)),
            Blocks.Of(Ints(random, NetworkShapes.Frames)),
            Blocks.Of(Floats(random, NetworkShapes.Frames * NetworkShapes.LocalRootWidth)),
            Blocks.Of(Ints(random, NetworkShapes.Frames)),
            Blocks.Of(Floats(random, NetworkShapes.Frames * NetworkShapes.LocalPoseWidth)),
            Blocks.Of(Ints(random, NetworkShapes.Frames)),
            Blocks.Of(allowed));
    }

    private static float[] Floats(Random random, int count)
    {
        var values = new float[count];
        for (var i = 0; i < count; i++)
        {
            values[i] = BitConverter.Int32BitsToSingle(random.Next(0, 0x7F000000) | (random.Next(2) << 31));
        }

        return values;
    }

    private static int[] Ints(Random random, int count)
    {
        var values = new int[count];
        for (var i = 0; i < count; i++)
        {
            values[i] = random.Next(-3, 4);
        }

        return values;
    }
}

public static class SyntheticNetworks
{
    public static OnnxNetwork Load(SyntheticShape shape)
    {
        var load = OnnxNetwork.FromVerifiedBytes(SyntheticModel.Build(shape));
        Assert.True(load.IsOk, load.Match(_ => string.Empty, f => f.ToString()));
        load.TryGetValue(out var network);
        return network;
    }

    public static async Task<Fault> Fails(OnnxNetwork network, NetworkInputs inputs, CancellationToken token)
    {
        var result = await network.RunAsync(inputs, token);
        Assert.False(result.IsOk);
        result.TryGetFault(out var fault);
        return fault;
    }
}

public sealed class MarshallingSpec
{
    private const int MotionCount = NetworkShapes.OutputFrames * NetworkShapes.OutputWidth;

    [Theory]
    [InlineData(1, 0)]
    [InlineData(2, 4)]
    [InlineData(3, 10)]
    public async Task Every_input_value_reaches_the_network_and_every_output_bit_comes_back(int seed, int tokenSlot)
    {
        using var network = SyntheticNetworks.Load(SyntheticShape.Exact);
        var inputs = SyntheticInputs.Create(seed, tokenSlot);
        var result = await network.RunAsync(inputs, CancellationToken.None);
        Assert.True(result.IsOk, result.Match(_ => string.Empty, f => f.ToString()));
        result.TryGetValue(out var outputs);
        Assert.Equal(Limits.MinTokenCount + tokenSlot, outputs.PredNumTokens);
        var expected = SyntheticModel.Expected(inputs, MotionCount);
        var actual = outputs.PredGlobalMotions.Span;
        Assert.Equal(expected.Length, actual.Length);
        for (var i = 0; i < expected.Length; i++)
        {
            Assert.Equal(BitConverter.SingleToInt32Bits(expected[i]), BitConverter.SingleToInt32Bits(actual[i]));
        }
    }

    [Fact]
    public async Task Repeated_runs_give_identical_independent_results()
    {
        using var network = SyntheticNetworks.Load(SyntheticShape.Exact);
        var first = await network.RunAsync(SyntheticInputs.Create(7, 3), CancellationToken.None);
        var other = await network.RunAsync(SyntheticInputs.Create(8, 5), CancellationToken.None);
        var again = await network.RunAsync(SyntheticInputs.Create(7, 3), CancellationToken.None);
        first.TryGetValue(out var a);
        other.TryGetValue(out var b);
        again.TryGetValue(out var c);
        Assert.True(Blocks.BitwiseEqual(a.PredGlobalMotions, c.PredGlobalMotions));
        Assert.False(Blocks.BitwiseEqual(a.PredGlobalMotions, b.PredGlobalMotions));
        Assert.Equal(a.PredNumTokens, c.PredNumTokens);
    }

    [Fact]
    public async Task Int32_token_count_is_accepted()
    {
        using var network = SyntheticNetworks.Load(SyntheticShape.Exact with { Tokens = TokenOutput.Int32 });
        var result = await network.RunAsync(SyntheticInputs.Create(4, 2), CancellationToken.None);
        Assert.True(result.IsOk);
        result.TryGetValue(out var outputs);
        Assert.Equal(Limits.MinTokenCount + 2, outputs.PredNumTokens);
    }

    [Fact]
    public async Task Float_token_count_gives_BackendUnavailable_0_2()
    {
        using var network = SyntheticNetworks.Load(SyntheticShape.Exact with { Tokens = TokenOutput.Float });
        var fault = await SyntheticNetworks.Fails(network, SyntheticInputs.Create(4, 2), CancellationToken.None);
        Assert.Equal(Faults.Of(FaultCode.BackendUnavailable, 0, 2), fault);
    }

    [Fact]
    public async Task Missing_token_output_gives_BackendUnavailable_0_2()
    {
        using var network = SyntheticNetworks.Load(SyntheticShape.Exact with { Tokens = TokenOutput.Absent });
        var fault = await SyntheticNetworks.Fails(network, SyntheticInputs.Create(4, 2), CancellationToken.None);
        Assert.Equal(Faults.Of(FaultCode.BackendUnavailable, 0, 2), fault);
    }

    [Theory]
    [InlineData(MotionCount - 1)]
    [InlineData(MotionCount + 1)]
    [InlineData(MotionCount * 2)]
    public async Task Motion_output_of_the_wrong_size_gives_NetworkShapeMismatch_0_count(int count)
    {
        using var network = SyntheticNetworks.Load(SyntheticShape.Exact with { MotionCount = count });
        var fault = await SyntheticNetworks.Fails(network, SyntheticInputs.Create(5, 1), CancellationToken.None);
        Assert.Equal(Faults.Of(FaultCode.NetworkShapeMismatch, 0, count), fault);
    }

    [Theory]
    [InlineData(-1, 0)]
    [InlineData(100, 3)]
    public async Task Token_count_out_of_range_gives_NetworkShapeMismatch_1_tokens(int offset, int slot)
    {
        using var network = SyntheticNetworks.Load(SyntheticShape.Exact with { TokenOffset = offset });
        var fault = await SyntheticNetworks.Fails(network, SyntheticInputs.Create(6, slot), CancellationToken.None);
        Assert.Equal(Faults.Of(FaultCode.NetworkShapeMismatch, 1, offset + slot), fault);
    }

    [Fact]
    public async Task Token_count_beyond_int_range_is_never_truncated_into_range()
    {
        using var network = SyntheticNetworks.Load(SyntheticShape.Exact with { TokenOffset = int.MaxValue });
        var fault = await SyntheticNetworks.Fails(network, SyntheticInputs.Create(6, 10), CancellationToken.None);
        Assert.Equal(Faults.Of(FaultCode.NetworkShapeMismatch, 1, int.MaxValue), fault);
    }

    [Fact]
    public async Task Wrong_input_length_gives_NetworkShapeMismatch_before_running()
    {
        using var network = SyntheticNetworks.Load(SyntheticShape.Exact);
        var inputs = SyntheticInputs.Create(9, 0) with { LocalPoses = Blocks.Of(1f, 2f) };
        var fault = await SyntheticNetworks.Fails(network, inputs, CancellationToken.None);
        Assert.Equal(Faults.Of(FaultCode.NetworkShapeMismatch, 4, 2), fault);
    }

    [Fact]
    public async Task Cancelled_token_gives_Cancelled_without_the_real_model()
    {
        using var network = SyntheticNetworks.Load(SyntheticShape.Exact);
        using var source = new CancellationTokenSource();
        await source.CancelAsync();
        var fault = await SyntheticNetworks.Fails(network, SyntheticInputs.Create(1, 0), source.Token);
        Assert.Equal(Faults.Of(FaultCode.Cancelled, 0, 0), fault);
    }

    [Fact]
    public async Task Disposed_network_gives_BackendUnavailable_0_2()
    {
        var network = SyntheticNetworks.Load(SyntheticShape.Exact);
        network.Dispose();
        network.Dispose();
        var fault = await SyntheticNetworks.Fails(network, SyntheticInputs.Create(1, 0), CancellationToken.None);
        Assert.Equal(Faults.Of(FaultCode.BackendUnavailable, 0, 2), fault);
    }

    [Fact]
    public void Bytes_that_are_not_a_model_give_BackendUnavailable_0_2()
    {
        var result = OnnxNetwork.FromVerifiedBytes(new byte[] { 1, 2, 3, 4 });
        Assert.False(result.IsOk);
        result.TryGetFault(out var fault);
        Assert.Equal(Faults.Of(FaultCode.BackendUnavailable, 0, 2), fault);
    }

    [Fact]
    public async Task A_warm_run_allocates_only_the_owned_motion_copy_and_fixed_bookkeeping()
    {
        using var network = SyntheticNetworks.Load(SyntheticShape.Exact);
        var inputs = SyntheticInputs.Create(11, 2);
        for (var i = 0; i < 4; i++)
        {
            await network.RunAsync(inputs, CancellationToken.None);
        }

        var before = GC.GetAllocatedBytesForCurrentThread();
        var result = network.RunAsync(inputs, CancellationToken.None);
        var allocated = GC.GetAllocatedBytesForCurrentThread() - before;
        Assert.True(result.IsCompletedSuccessfully);
        Assert.True((await result).IsOk);
        Assert.InRange(allocated, (long)MotionCount * sizeof(float), ((long)MotionCount * sizeof(float)) + 4096);
    }

    [Theory]
    [InlineData(MotionCount - 1)]
    [InlineData(MotionCount + 1)]
    [InlineData(0)]
    public void Motion_copy_rejects_every_length_but_the_exact_one(int length)
    {
        var result = OnnxNetwork.CopyMotions(new float[length]);
        Assert.False(result.IsOk);
        result.TryGetFault(out var fault);
        Assert.Equal(Faults.Of(FaultCode.NetworkShapeMismatch, 0, length), fault);
    }

    [Fact]
    public void Motion_copy_preserves_every_bit_and_owns_its_storage()
    {
        var source = new float[MotionCount];
        for (var i = 0; i < source.Length; i++)
        {
            source[i] = BitConverter.Int32BitsToSingle(unchecked(i * 1013904223));
        }

        var result = OnnxNetwork.CopyMotions(source);
        Assert.True(result.IsOk);
        result.TryGetValue(out var block);
        for (var i = 0; i < source.Length; i++)
        {
            Assert.Equal(BitConverter.SingleToInt32Bits(source[i]), BitConverter.SingleToInt32Bits(block.Span[i]));
        }

        var first = BitConverter.SingleToInt32Bits(block.Span[0]);
        source[0] = 42f;
        Assert.Equal(first, BitConverter.SingleToInt32Bits(block.Span[0]));
    }
}
