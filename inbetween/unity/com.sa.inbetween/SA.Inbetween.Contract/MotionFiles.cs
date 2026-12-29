using System;
using System.Buffers.Binary;
using System.Runtime.InteropServices;
using SA.Inbetween.Soma;
using static SA.Inbetween.Contract.PoseBytes;

namespace SA.Inbetween.Contract;

public enum AxisConvention
{
    SomaModelYUpRightHanded = 0,
}

public enum LengthUnit
{
    Meters = 0,
}

public readonly record struct MotionFile(
    Recipe Recipe,
    Sha256 RecipeHash,
    int FramesPerSecond,
    AxisConvention Axes,
    LengthUnit Units,
    Block<Pose> Frames,
    Block<RigidTransform<SomaModel>> RootWorld,
    Block<FootContacts> Contacts);

public static class MotionFiles
{
    public const uint Magic = 0x42494153;
    public const ushort Version = 1;
    public const int HeaderSize = 48;

    public static MotionFile From(GenerationResult result, Recipe recipe)
    {
        var frames = result.Frames.Span;
        var roots = new RigidTransform<SomaModel>[frames.Length];
        for (var i = 0; i < frames.Length; i++)
        {
            roots[i] = Poses.Joint(frames[i], SkeletonJoints.Root);
        }

        return new MotionFile(
            recipe,
            Recipes.Hash(recipe),
            Limits.FramesPerSecond,
            AxisConvention.SomaModelYUpRightHanded,
            LengthUnit.Meters,
            result.Frames,
            new Block<RigidTransform<SomaModel>>(roots),
            result.Contacts);
    }

    public static Result<MotionFile, Fault> FromChain(Block<GenerationResult> segments, Recipe recipe)
    {
        var parts = segments.Span;
        if (parts.Length == 0)
        {
            return Fail<MotionFile>(FaultCode.FrameCountOutOfRange, 0, 0);
        }

        var total = 0;
        for (var s = 0; s < parts.Length; s++)
        {
            var count = parts[s].Frames.Length;
            if (count < Limits.MinFrames || parts[s].Contacts.Length != count)
            {
                return Fail<MotionFile>(FaultCode.FrameCountOutOfRange, s, count);
            }

            total += count;
            if (total > ushort.MaxValue)
            {
                return Fail<MotionFile>(FaultCode.FrameCountOutOfRange, s, total);
            }
        }

        if (parts.Length == 1)
        {
            return Result.Ok<MotionFile, Fault>(From(parts[0], recipe));
        }

        var frames = new Pose[total];
        var contacts = new FootContacts[total];
        var roots = new RigidTransform<SomaModel>[total];
        var offset = 0;
        for (var s = 0; s < parts.Length; s++)
        {
            parts[s].Frames.Span.CopyTo(frames.AsSpan(offset));
            parts[s].Contacts.Span.CopyTo(contacts.AsSpan(offset));
            offset += parts[s].Frames.Length;
        }

        for (var i = 0; i < total; i++)
        {
            roots[i] = Poses.Joint(frames[i], SkeletonJoints.Root);
        }

        return Result.Ok<MotionFile, Fault>(new MotionFile(
            recipe,
            Recipes.Hash(recipe),
            Limits.FramesPerSecond,
            AxisConvention.SomaModelYUpRightHanded,
            LengthUnit.Meters,
            new Block<Pose>(frames),
            new Block<RigidTransform<SomaModel>>(roots),
            new Block<FootContacts>(contacts)));
    }

    public static int SizeOf(MotionFile file) =>
        HeaderSize + 4 + Recipes.CanonicalSize(file.Recipe)
            + (file.Frames.Length * Poses.SkeletonFloatCount * 4)
            + (file.Frames.Length * 7 * 4)
            + (file.Frames.Length * 4 * 4);

    public static Result<int, Fault> Write(MotionFile file, Span<byte> destination)
    {
        var recipeSize = Recipes.CanonicalSize(file.Recipe);
        var frames = file.Frames.Span;
        var total = HeaderSize + 4 + recipeSize
            + (frames.Length * Poses.SkeletonFloatCount * 4)
            + (frames.Length * 7 * 4)
            + (frames.Length * 4 * 4);
        var shape = CheckShape(file);
        if (shape.Code != FaultCode.None)
        {
            return Result.Error<int, Fault>(shape);
        }

        if (destination.Length < total)
        {
            return Fail<int>(FaultCode.WireBufferTooSmall, 0, total);
        }

        BinaryPrimitives.WriteUInt32LittleEndian(destination, Magic);
        BinaryPrimitives.WriteUInt16LittleEndian(destination.Slice(4), Version);
        destination[6] = (byte)file.Axes;
        destination[7] = (byte)file.Units;
        BinaryPrimitives.WriteUInt16LittleEndian(destination.Slice(8), (ushort)file.FramesPerSecond);
        BinaryPrimitives.WriteUInt16LittleEndian(destination.Slice(10), (ushort)frames.Length);
        BinaryPrimitives.WriteUInt16LittleEndian(destination.Slice(12), SkeletonJoints.Count);
        BinaryPrimitives.WriteUInt16LittleEndian(destination.Slice(14), 0);
        file.RecipeHash.Bytes.Span.CopyTo(destination.Slice(16, Sha256s.ByteCount));
        BinaryPrimitives.WriteUInt32LittleEndian(destination.Slice(48), (uint)recipeSize);
        var recipe = Recipes.WriteCanonical(file.Recipe, destination.Slice(52, recipeSize));
        if (recipe.TryGetFault(out var recipeFault))
        {
            return Result.Error<int, Fault>(recipeFault);
        }

        if (!Sha256s.Of(destination.Slice(52, recipeSize)).Bytes.Span.SequenceEqual(file.RecipeHash.Bytes.Span))
        {
            return Fail<int>(FaultCode.RecipeHashMismatch, 16, 0);
        }

        var offset = 52 + recipeSize;
        for (var i = 0; i < frames.Length; i++)
        {
            PoseBytes.Write(destination.Slice(offset), frames[i].Values.Span);
            offset += Poses.SkeletonFloatCount * 4;
        }

        var roots = file.RootWorld.Span;
        for (var i = 0; i < roots.Length; i++)
        {
            WriteTransform(destination, offset, roots[i]);
            offset += 28;
        }

        var contacts = file.Contacts.Span;
        for (var i = 0; i < contacts.Length; i++)
        {
            WriteContacts(destination, offset, contacts[i]);
            offset += 16;
        }

        return Result.Ok<int, Fault>(offset);
    }

    private static Fault CheckShape(MotionFile file)
    {
        if ((uint)file.Axes > (uint)AxisConvention.SomaModelYUpRightHanded)
        {
            return Faults.Of(FaultCode.MotionFileFieldOutOfRange, 6, (int)file.Axes);
        }

        if ((uint)file.Units > (uint)LengthUnit.Meters)
        {
            return Faults.Of(FaultCode.MotionFileFieldOutOfRange, 7, (int)file.Units);
        }

        if ((uint)file.FramesPerSecond > ushort.MaxValue)
        {
            return Faults.Of(FaultCode.MotionFileFieldOutOfRange, 8, file.FramesPerSecond);
        }

        var frames = file.Frames.Span;
        if (frames.Length > ushort.MaxValue)
        {
            return Faults.Of(FaultCode.MotionFileFieldOutOfRange, 10, frames.Length);
        }

        if (file.RootWorld.Length != frames.Length)
        {
            return Faults.Of(FaultCode.MotionFileFieldOutOfRange, 10, file.RootWorld.Length);
        }

        if (file.Contacts.Length != frames.Length)
        {
            return Faults.Of(FaultCode.ContactCountMismatch, 0, file.Contacts.Length);
        }

        for (var i = 0; i < frames.Length; i++)
        {
            if (frames[i].Values.Length != Poses.SkeletonFloatCount)
            {
                return Faults.Of(FaultCode.FramePoseLength, i, frames[i].Values.Length);
            }
        }

        return default;
    }

    private readonly record struct MotionHeader(
        Recipe Recipe, Sha256 Hash, int FramesPerSecond, AxisConvention Axes, LengthUnit Units, int FrameCount, int FrameOffset);

    private static Result<MotionHeader, Fault> ReadHeader(ReadOnlySpan<byte> source)
    {
        if (source.Length < HeaderSize)
        {
            return Fail<MotionHeader>(FaultCode.MotionFileTruncated, 0, source.Length);
        }

        var magic = BinaryPrimitives.ReadUInt32LittleEndian(source);
        if (magic != Magic)
        {
            return Fail<MotionHeader>(FaultCode.MotionFileBadMagic, 0, (int)magic);
        }

        var version = BinaryPrimitives.ReadUInt16LittleEndian(source.Slice(4));
        if (version != Version)
        {
            return Fail<MotionHeader>(FaultCode.MotionFileUnsupportedVersion, 4, version);
        }

        var axes = source[6];
        if (axes > (byte)AxisConvention.SomaModelYUpRightHanded)
        {
            return Fail<MotionHeader>(FaultCode.MotionFileFieldOutOfRange, 6, axes);
        }

        var units = source[7];
        if (units > (byte)LengthUnit.Meters)
        {
            return Fail<MotionHeader>(FaultCode.MotionFileFieldOutOfRange, 7, units);
        }

        var fps = BinaryPrimitives.ReadUInt16LittleEndian(source.Slice(8));
        var frameCount = BinaryPrimitives.ReadUInt16LittleEndian(source.Slice(10));
        var joints = BinaryPrimitives.ReadUInt16LittleEndian(source.Slice(12));
        if (joints != SkeletonJoints.Count)
        {
            return Fail<MotionHeader>(FaultCode.MotionFileFieldOutOfRange, 12, joints);
        }

        if (source.Length < HeaderSize + 4)
        {
            return Fail<MotionHeader>(FaultCode.MotionFileTruncated, 0, source.Length);
        }

        var recipeLength = BinaryPrimitives.ReadUInt32LittleEndian(source.Slice(48));
        var total = (long)HeaderSize + 4 + recipeLength + ((long)frameCount * 2200);
        if ((long)source.Length < total)
        {
            return Fail<MotionHeader>(FaultCode.MotionFileTruncated, 0, source.Length);
        }

        var recipeBytes = source.Slice(52, (int)recipeLength);
        var recipe = Recipes.ReadCanonical(recipeBytes);
        if (recipe.TryGetFault(out var recipeFault))
        {
            return Result.Error<MotionHeader, Fault>(recipeFault);
        }

        recipe.TryGetValue(out var parsedRecipe);
        var stored = Sha256s.FromBytes(source.Slice(16, Sha256s.ByteCount));
        stored.TryGetValue(out var storedHash);
        var computed = Sha256s.Of(recipeBytes);
        if (!computed.Bytes.Span.SequenceEqual(storedHash.Bytes.Span))
        {
            return Fail<MotionHeader>(FaultCode.RecipeHashMismatch, 16, 0);
        }

        return Result.Ok<MotionHeader, Fault>(
            new MotionHeader(parsedRecipe, storedHash, fps, (AxisConvention)axes, (LengthUnit)units, frameCount, 52 + (int)recipeLength));
    }

    public static Result<MotionFile, Fault> Read(ReadOnlySpan<byte> source)
    {
        var parsed = ReadHeader(source);
        if (parsed.TryGetFault(out var fault))
        {
            return Result.Error<MotionFile, Fault>(fault);
        }

        parsed.TryGetValue(out var header);
        var offset = header.FrameOffset;
        var frameCount = header.FrameCount;
        var frames = new Pose[frameCount];
        for (var i = 0; i < frameCount; i++)
        {
            var pose = ReadPose(source.Slice(offset));
            if (pose.TryGetFault(out var poseFault))
            {
                return Result.Error<MotionFile, Fault>(poseFault);
            }

            pose.TryGetValue(out frames[i]);
            offset += Poses.SkeletonFloatCount * 4;
        }

        var roots = new RigidTransform<SomaModel>[frameCount];
        for (var i = 0; i < frameCount; i++)
        {
            roots[i] = ReadTransform(source, offset);
            offset += 28;
        }

        var contacts = new FootContacts[frameCount];
        for (var i = 0; i < frameCount; i++)
        {
            contacts[i] = ReadContacts(source, offset);
            offset += 16;
        }

        return Result.Ok<MotionFile, Fault>(new MotionFile(
            header.Recipe,
            header.Hash,
            header.FramesPerSecond,
            header.Axes,
            header.Units,
            new Block<Pose>(frames),
            new Block<RigidTransform<SomaModel>>(roots),
            new Block<FootContacts>(contacts)));
    }

    internal static Result<Pose, Fault> ReadFrame(ReadOnlySpan<byte> source, int frameIndex)
    {
        var parsed = ReadHeader(source);
        if (parsed.TryGetFault(out var headerFault))
        {
            return Result.Error<Pose, Fault>(headerFault);
        }

        parsed.TryGetValue(out var header);
        Pose selected = default;
        var valid = (uint)frameIndex < (uint)header.FrameCount;
        var fault = ReadFrameWindow(source, header, valid ? frameIndex : header.FrameCount, MemoryMarshal.CreateSpan(ref selected, 1));
        if (fault.Code != FaultCode.None)
        {
            return Result.Error<Pose, Fault>(fault);
        }

        return valid
            ? Result.Ok<Pose, Fault>(selected)
            : Fail<Pose>(FaultCode.TargetPoseCount, 0, frameIndex);
    }

    internal static Result<Pose[], Fault> ReadContext(ReadOnlySpan<byte> source, int contextEnd)
    {
        var parsed = ReadHeader(source);
        if (parsed.TryGetFault(out var headerFault))
        {
            return Result.Error<Pose[], Fault>(headerFault);
        }

        parsed.TryGetValue(out var header);
        var end = contextEnd < 0 ? header.FrameCount - 1 : contextEnd;
        var valid = end >= 3 && end < header.FrameCount;
        var selected = valid ? new Pose[4] : Array.Empty<Pose>();
        var fault = ReadFrameWindow(source, header, valid ? end - 3 : header.FrameCount, selected);
        if (fault.Code != FaultCode.None)
        {
            return Result.Error<Pose[], Fault>(fault);
        }

        return valid
            ? Result.Ok<Pose[], Fault>(selected)
            : Fail<Pose[]>(FaultCode.ContextPoseCount, 0, end);
    }

    private static Fault ReadFrameWindow(ReadOnlySpan<byte> source, MotionHeader header, int start, Span<Pose> selected)
    {
        Span<float> scratch = stackalloc float[Poses.SkeletonFloatCount];
        var offset = header.FrameOffset;
        for (var i = 0; i < header.FrameCount; i++)
        {
            ReadValues(source.Slice(offset), scratch);
            var fault = Poses.Validate(scratch, Poses.SkeletonFloatCount);
            if (fault.Code != FaultCode.None)
            {
                return fault;
            }

            var slot = i - start;
            if ((uint)slot < (uint)selected.Length)
            {
                selected[slot] = new Pose(Blocks.Copy<float>(scratch));
            }

            offset += Poses.SkeletonFloatCount * sizeof(float);
        }

        return default;
    }

    private static void WriteTransform(Span<byte> destination, int offset, RigidTransform<SomaModel> transform)
    {
        WriteFloat(destination, offset, transform.Translation.X);
        WriteFloat(destination, offset + 4, transform.Translation.Y);
        WriteFloat(destination, offset + 8, transform.Translation.Z);
        WriteFloat(destination, offset + 12, transform.Rotation.X);
        WriteFloat(destination, offset + 16, transform.Rotation.Y);
        WriteFloat(destination, offset + 20, transform.Rotation.Z);
        WriteFloat(destination, offset + 24, transform.Rotation.W);
    }

    private static RigidTransform<SomaModel> ReadTransform(ReadOnlySpan<byte> source, int offset) =>
        new(
            new Vector3<SomaModel>(ReadFloat(source, offset), ReadFloat(source, offset + 4), ReadFloat(source, offset + 8)),
            new Quaternion<SomaModel>(
                ReadFloat(source, offset + 12),
                ReadFloat(source, offset + 16),
                ReadFloat(source, offset + 20),
                ReadFloat(source, offset + 24)));

    private static void WriteContacts(Span<byte> destination, int offset, FootContacts contacts)
    {
        WriteFloat(destination, offset, contacts.LeftHeel);
        WriteFloat(destination, offset + 4, contacts.LeftToe);
        WriteFloat(destination, offset + 8, contacts.RightHeel);
        WriteFloat(destination, offset + 12, contacts.RightToe);
    }

    private static FootContacts ReadContacts(ReadOnlySpan<byte> source, int offset) =>
        new(
            ReadFloat(source, offset),
            ReadFloat(source, offset + 4),
            ReadFloat(source, offset + 8),
            ReadFloat(source, offset + 12));

    private static Result<T, Fault> Fail<T>(FaultCode code, int index, int value) =>
        Result.Error<T, Fault>(Faults.Of(code, index, value));
}
