using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using SA.Inbetween.Engine;

namespace SA.Inbetween.Onnx.Tests;

public enum TokenOutput
{
    Int64 = 0,
    Int32 = 1,
    Float = 2,
    Absent = 3,
}

public readonly record struct SyntheticShape(int MotionCount, int TokenOffset, TokenOutput Tokens)
{
    public static SyntheticShape Exact => new(NetworkShapes.OutputFrames * NetworkShapes.OutputWidth, 6, TokenOutput.Int64);
}

public static class SyntheticModel
{
    public const int PackedCount =
        (NetworkShapes.Frames * NetworkShapes.GlobalRootWidth)
        + NetworkShapes.Frames
        + (NetworkShapes.Frames * NetworkShapes.LocalRootWidth)
        + NetworkShapes.Frames
        + (NetworkShapes.Frames * NetworkShapes.LocalPoseWidth)
        + NetworkShapes.Frames
        + NetworkShapes.TokenSlots;

    private const int FloatType = 1;
    private const int Int32Type = 6;
    private const int Int64Type = 7;

    public static byte[] Build(SyntheticShape shape)
    {
        var graph = new Proto();
        var flat = new List<string>();
        AddInput(graph, flat, "global_root_values", FloatType, 1, NetworkShapes.Frames, NetworkShapes.GlobalRootWidth);
        AddInput(graph, flat, "has_global_root_values", Int32Type, 1, NetworkShapes.Frames);
        AddInput(graph, flat, "local_root_values", FloatType, 1, NetworkShapes.Frames, NetworkShapes.LocalRootWidth);
        AddInput(graph, flat, "has_local_root_values", Int32Type, 1, NetworkShapes.Frames);
        AddInput(graph, flat, "local_poses", FloatType, 1, NetworkShapes.Frames, NetworkShapes.LocalPoseWidth);
        AddInput(graph, flat, "has_local_poses", Int32Type, 1, NetworkShapes.Frames);
        AddInput(graph, flat, "allowed_pred_num_tokens", Int32Type, 1, NetworkShapes.TokenSlots);
        graph.Message(5, Int64Tensor("flat_shape", -1));
        graph.Message(5, Int64Tensor("pads", 0, shape.MotionCount - PackedCount));
        var motionDims = MotionDims(shape.MotionCount);
        graph.Message(5, Int64Tensor("motion_shape", motionDims));
        graph.Message(5, Int64Tensor("token_offset", shape.TokenOffset));
        graph.Message(1, Node("Concat", flat.ToArray(), "packed", Attribute.Int("axis", 0)));
        graph.Message(1, Node("Pad", new[] { "packed", "pads" }, "padded"));
        graph.Message(1, Node("Reshape", new[] { "padded", "motion_shape" }, "pred_global_motions"));
        graph.Message(1, Node("ArgMax", new[] { "allowed_pred_num_tokens" }, "slot", Attribute.Int("axis", 1), Attribute.Int("keepdims", 0)));
        var tokenName = shape.Tokens == TokenOutput.Absent ? "other_tokens" : "pred_num_tokens";
        if (shape.Tokens == TokenOutput.Int64)
        {
            graph.Message(1, Node("Add", new[] { "slot", "token_offset" }, tokenName));
        }
        else
        {
            graph.Message(1, Node("Add", new[] { "slot", "token_offset" }, "tokens64"));
            var to = shape.Tokens == TokenOutput.Float ? FloatType : shape.Tokens == TokenOutput.Int32 ? Int32Type : Int64Type;
            graph.Message(1, Node("Cast", new[] { "tokens64" }, tokenName, Attribute.Int("to", to)));
        }

        graph.Message(12, ValueInfo("pred_global_motions", FloatType, motionDims));
        graph.Message(12, ValueInfo(tokenName, shape.Tokens == TokenOutput.Float ? FloatType : shape.Tokens == TokenOutput.Int32 ? Int32Type : Int64Type, 1));
        graph.String(2, "synthetic");

        var opset = new Proto();
        opset.String(1, string.Empty);
        opset.Int(2, 13);
        var model = new Proto();
        model.Int(1, 8);
        model.String(2, "sa-inbetween-tests");
        model.Message(8, opset);
        model.Message(7, graph);
        return model.ToArray();
    }

    public static float[] Expected(NetworkInputs inputs, int motionCount)
    {
        var packed = new float[motionCount];
        var offset = 0;
        offset = Append(packed, offset, inputs.GlobalRootValues.Span);
        offset = Append(packed, offset, inputs.HasGlobalRootValues.Span);
        offset = Append(packed, offset, inputs.LocalRootValues.Span);
        offset = Append(packed, offset, inputs.HasLocalRootValues.Span);
        offset = Append(packed, offset, inputs.LocalPoses.Span);
        offset = Append(packed, offset, inputs.HasLocalPoses.Span);
        Append(packed, offset, inputs.AllowedPredNumTokens.Span);
        return packed;
    }

    private static long[] MotionDims(int count) =>
        count == NetworkShapes.OutputFrames * NetworkShapes.OutputWidth
            ? new long[] { 1, NetworkShapes.OutputFrames, NetworkShapes.OutputWidth }
            : new long[] { 1, count };

    private static int Append(float[] packed, int offset, ReadOnlySpan<float> values)
    {
        values.CopyTo(packed.AsSpan(offset));
        return offset + values.Length;
    }

    private static int Append(float[] packed, int offset, ReadOnlySpan<int> values)
    {
        for (var i = 0; i < values.Length; i++)
        {
            packed[offset + i] = values[i];
        }

        return offset + values.Length;
    }

    private static void AddInput(Proto graph, List<string> flat, string name, int type, params long[] dims)
    {
        graph.Message(11, ValueInfo(name, type, dims));
        var reshaped = name + "_flat";
        graph.Message(1, Node("Reshape", new[] { name, "flat_shape" }, type == FloatType ? reshaped : name + "_ints"));
        if (type != FloatType)
        {
            graph.Message(1, Node("Cast", new[] { name + "_ints" }, reshaped, Attribute.Int("to", FloatType)));
        }

        flat.Add(reshaped);
    }

    private static Proto Int64Tensor(string name, params long[] values)
    {
        var tensor = new Proto();
        tensor.Int(1, values.Length);
        tensor.Int(2, Int64Type);
        tensor.String(8, name);
        var raw = new byte[values.Length * 8];
        for (var i = 0; i < values.Length; i++)
        {
            BitConverter.TryWriteBytes(raw.AsSpan(i * 8), values[i]);
        }

        tensor.Bytes(9, raw);
        return tensor;
    }

    private static Proto ValueInfo(string name, int type, params long[] dims)
    {
        var shape = new Proto();
        foreach (var dim in dims)
        {
            var d = new Proto();
            d.Int(1, dim);
            shape.Message(1, d);
        }

        var tensor = new Proto();
        tensor.Int(1, type);
        tensor.Message(2, shape);
        var typeProto = new Proto();
        typeProto.Message(1, tensor);
        var info = new Proto();
        info.String(1, name);
        info.Message(2, typeProto);
        return info;
    }

    private static Proto Node(string op, string[] inputs, string output, params Proto[] attributes)
    {
        var node = new Proto();
        foreach (var input in inputs)
        {
            node.String(1, input);
        }

        node.String(2, output);
        node.String(3, output + "_node");
        node.String(4, op);
        foreach (var attribute in attributes)
        {
            node.Message(5, attribute);
        }

        return node;
    }

    private static class Attribute
    {
        public static Proto Int(string name, long value)
        {
            var attribute = new Proto();
            attribute.String(1, name);
            attribute.Int(3, value);
            attribute.Int(20, 2);
            return attribute;
        }
    }

    private sealed class Proto
    {
        private readonly MemoryStream stream = new();

        public void Int(int field, long value)
        {
            Varint(((ulong)field << 3) | 0);
            Varint(unchecked((ulong)value));
        }

        public void String(int field, string value) => Bytes(field, Encoding.UTF8.GetBytes(value));

        public void Message(int field, Proto value) => Bytes(field, value.ToArray());

        public void Bytes(int field, byte[] value)
        {
            Varint(((ulong)field << 3) | 2);
            Varint((ulong)value.Length);
            stream.Write(value, 0, value.Length);
        }

        public byte[] ToArray() => stream.ToArray();

        private void Varint(ulong value)
        {
            while (value >= 0x80)
            {
                stream.WriteByte((byte)(value | 0x80));
                value >>= 7;
            }

            stream.WriteByte((byte)value);
        }
    }
}
