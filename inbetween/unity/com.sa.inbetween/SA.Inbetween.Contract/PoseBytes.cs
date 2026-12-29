using System;
using System.Buffers.Binary;
using System.Runtime.InteropServices;
using SA.Inbetween.Soma;

namespace SA.Inbetween.Contract;

internal static class PoseBytes
{
    internal static void Write(Span<byte> destination, ReadOnlySpan<float> values)
    {
        if (BitConverter.IsLittleEndian)
        {
            MemoryMarshal.AsBytes(values).CopyTo(destination);
            return;
        }

        for (var i = 0; i < values.Length; i++)
        {
            WriteFloat(destination, i * sizeof(float), values[i]);
        }
    }

    internal static Result<Pose, Fault> ReadPose(ReadOnlySpan<byte> source) =>
        Poses.ParseOwned(ReadValues(source, Poses.SkeletonFloatCount));

    internal static Result<ModelPose, Fault> ReadModelPose(ReadOnlySpan<byte> source) =>
        Poses.ParseOwnedModel(ReadValues(source, Poses.ModelFloatCount));

    internal static void WriteFloat(Span<byte> destination, int offset, float value) =>
        BinaryPrimitives.WriteInt32LittleEndian(destination.Slice(offset), BitConverter.SingleToInt32Bits(value));

    internal static float ReadFloat(ReadOnlySpan<byte> source, int offset) =>
        BitConverter.Int32BitsToSingle(BinaryPrimitives.ReadInt32LittleEndian(source.Slice(offset)));

    private static float[] ReadValues(ReadOnlySpan<byte> source, int count)
    {
        var values = new float[count];
        ReadValues(source, values);
        return values;
    }

    internal static void ReadValues(ReadOnlySpan<byte> source, Span<float> values)
    {
        if (BitConverter.IsLittleEndian)
        {
            source.Slice(0, values.Length * sizeof(float)).CopyTo(MemoryMarshal.AsBytes(values));
        }
        else
        {
            for (var i = 0; i < values.Length; i++)
            {
                values[i] = ReadFloat(source, i * sizeof(float));
            }
        }
    }
}
