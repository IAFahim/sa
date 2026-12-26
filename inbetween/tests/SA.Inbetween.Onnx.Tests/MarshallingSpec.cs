using System;
using Microsoft.ML.OnnxRuntime.Tensors;
using SA.Inbetween.Engine;
using SA.Inbetween.Onnx;
using SA.Inbetween.Soma;
using Xunit;

namespace SA.Inbetween.Onnx.Tests;

public sealed class MarshallingSpec
{
    [Fact]
    public void Input_tensor_is_row_major_and_owns_its_data()
    {
        var input = Blocks.Of(7, 1, 8, 2, 9, 3);
        var tensor = OnnxNetwork.InputTensor(input, 1, 2, 3);
        Assert.Equal(7, tensor[0, 0, 0]);
        Assert.Equal(8, tensor[0, 0, 2]);
        Assert.Equal(2, tensor[0, 1, 0]);
        Assert.Equal(3, tensor[0, 1, 2]);
        tensor.Buffer.Span[0] = 0;
        Assert.Equal(7, input.Span[0]);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Output_preserves_every_bit_and_never_aliases_the_native_owner(bool reverse)
    {
        var tensor = new DenseTensor<float>(new[] { 1, NetworkShapes.OutputFrames, NetworkShapes.OutputWidth }, reverse);
        for (var i = 0; i < tensor.Length; i++)
        {
            tensor.Buffer.Span[i] = BitConverter.Int32BitsToSingle(unchecked(i * 1013904223));
        }

        var block = OnnxNetwork.CopyMotions(tensor);
        Assert.Equal(tensor.Length, (long)block.Length);
        for (var i = 0; i < block.Length; i++)
        {
            Assert.Equal(BitConverter.SingleToInt32Bits(tensor.GetValue(i)), BitConverter.SingleToInt32Bits(block.Span[i]));
        }

        tensor.Buffer.Span[0] = 42f;
        Assert.Equal(0f, block.Span[0]);
    }
}
