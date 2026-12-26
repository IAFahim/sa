using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using System.Threading.Tasks;
using SA.Inbetween.Cli;
using SA.Inbetween.Contract;
using SA.Inbetween.Soma;
using Xunit;

namespace SA.Inbetween.Cli.Tests;

public class CliSpec : IDisposable
{
    private readonly string dir = Path.Combine(Path.GetTempPath(), "sa-inbetween-cli-" + Guid.NewGuid().ToString("N"));

    public CliSpec()
    {
        Directory.CreateDirectory(dir);
    }

    public void Dispose()
    {
        Directory.Delete(dir, true);
    }

    private static Pose IdentityPose()
    {
        var values = new float[539];
        for (var j = 0; j < 77; j++)
        {
            values[(j * 7) + 6] = 1f;
        }

        Assert.True(Poses.Parse(values).TryGetValue(out var pose));
        return pose;
    }

    private string WriteMotion(int frames)
    {
        var pose = IdentityPose();
        var framePoses = new Pose[frames];
        var contacts = new FootContacts[frames];
        for (var i = 0; i < frames; i++)
        {
            framePoses[i] = pose;
        }

        Assert.True(GenerationResults.Parse(Blocks.Of(framePoses), Blocks.Of(contacts), new Timing(8, 0f, 0f)).TryGetValue(out var result));
        var context = Blocks.Of(pose, pose, pose, pose);
        var target = new TargetSpec(Blocks.Of(pose), 1, 0, 0, 0);
        var request = new GenerationRequest(context, Blocks.Of(target), GenerationConfigs.Default);
        var recipe = new Recipe(Backend.Ported, Precision.Fp32, Sha256s.Of(new byte[] { 1 }), request);
        var file = MotionFiles.From(result, recipe);
        var buffer = new byte[MotionFiles.SizeOf(file)];
        Assert.True(MotionFiles.Write(file, buffer).TryGetValue(out _));
        var path = Path.Combine(dir, "m.saib");
        File.WriteAllBytes(path, buffer);
        return path;
    }

    [Fact]
    public async Task No_arguments_prints_usage_and_fails()
    {
        Assert.Equal(2, await Program.Main(Array.Empty<string>()));
    }

    [Fact]
    public async Task Help_succeeds()
    {
        Assert.Equal(0, await Program.Main(new[] { "--help" }));
    }

    [Fact]
    public async Task Unknown_command_fails()
    {
        Assert.Equal(1, await Program.Main(new[] { "bogus" }));
    }

    [Fact]
    public async Task Missing_file_fails_without_throwing()
    {
        Assert.Equal(1, await Program.Main(new[] { "inspect", Path.Combine(dir, "missing.saib") }));
    }

    [Fact]
    public async Task Garbage_file_is_rejected()
    {
        var path = Path.Combine(dir, "garbage.saib");
        File.WriteAllBytes(path, new byte[] { 1, 2, 3, 4, 5, 6, 7, 8 });
        Assert.Equal(1, await Program.Main(new[] { "inspect", path }));
    }

    [Fact]
    public async Task Valid_motion_inspects()
    {
        Assert.Equal(0, await Program.Main(new[] { "inspect", WriteMotion(18) }));
    }

    [Fact]
    public async Task Pose_extraction_writes_one_pose()
    {
        var motion = WriteMotion(18);
        var output = Path.Combine(dir, "p.pose");
        Assert.Equal(0, await Program.Main(new[] { "pose", motion, "--frame", "3", "--out", output }));
        Assert.Equal(539 * sizeof(float), new FileInfo(output).Length);
    }

    [Fact]
    public async Task Pose_extraction_preserves_the_requested_frame_bytes()
    {
        var motion = WriteMotion(Limits.MaxFrames);
        var bytes = File.ReadAllBytes(motion);
        var frame = Limits.MaxFrames - 1;
        var poseSize = Poses.SkeletonFloatCount * sizeof(float);
        var offset = FrameOffset(bytes, frame);
        BinaryPrimitives.WriteInt32LittleEndian(bytes.AsSpan(offset), BitConverter.SingleToInt32Bits(-0f));
        BinaryPrimitives.WriteInt32LittleEndian(bytes.AsSpan(offset + 4), BitConverter.SingleToInt32Bits(14.375f));
        File.WriteAllBytes(motion, bytes);

        var output = Path.Combine(dir, "chosen.pose");
        Assert.Equal(0, await Program.Main(new[] { "pose", motion, "--frame", frame.ToString(System.Globalization.CultureInfo.InvariantCulture), "--out", output }));
        Assert.Equal(bytes.AsSpan(offset, poseSize).ToArray(), File.ReadAllBytes(output));
    }

    [Fact]
    public async Task Pose_extraction_rejects_an_invalid_unselected_frame()
    {
        var motion = WriteMotion(Limits.MaxFrames);
        var bytes = File.ReadAllBytes(motion);
        var badFrame = FrameOffset(bytes, Limits.MaxFrames - 1);
        BinaryPrimitives.WriteInt32LittleEndian(bytes.AsSpan(badFrame), BitConverter.SingleToInt32Bits(float.NaN));
        File.WriteAllBytes(motion, bytes);

        var output = Path.Combine(dir, "invalid.pose");
        Assert.Equal(1, await Program.Main(new[] { "pose", motion, "--frame", "0", "--out", output }));
        Assert.False(File.Exists(output));
    }

    private static Func<List<string>, int, Result<Pose[], Fault>> ContextLoader() =>
        typeof(Program).GetMethod("LoadContext", BindingFlags.NonPublic | BindingFlags.Static)!
            .CreateDelegate<Func<List<string>, int, Result<Pose[], Fault>>>();

    [Fact]
    public void Motion_context_preserves_exact_poses_and_allocates_only_for_the_selected_window()
    {
        var path = WriteMotion(Limits.MaxFrames);
        var bytes = File.ReadAllBytes(path);
        for (var i = 0; i < Limits.MaxFrames; i++)
        {
            var offset = FrameOffset(bytes, i);
            BinaryPrimitives.WriteInt32LittleEndian(bytes.AsSpan(offset), int.MinValue);
            BinaryPrimitives.WriteInt32LittleEndian(bytes.AsSpan(offset + 4), BitConverter.SingleToInt32Bits(i + 0.375f));
        }

        File.WriteAllBytes(path, bytes);
        Assert.True(MotionFiles.Read(bytes).TryGetValue(out var entire));
        var load = ContextLoader();
        var args = new List<string> { path };
        foreach (var end in new[] { 3, 9, Limits.MaxFrames - 1, -1, int.MinValue })
        {
            Assert.True(load(args, end).TryGetValue(out var selected));
            Assert.Equal(4, selected.Length);
            var last = end < 0 ? Limits.MaxFrames - 1 : end;
            for (var i = 0; i < 4; i++)
            {
                Assert.True(Blocks.BitwiseEqual(entire.Frames.Span[last - 3 + i].Values, selected[i].Values));
            }
        }

        var before = GC.GetAllocatedBytesForCurrentThread();
        var result = load(args, -1);
        var allocated = GC.GetAllocatedBytesForCurrentThread() - before;
        Assert.True(result.TryGetValue(out _));
        Assert.InRange(allocated, bytes.Length, bytes.Length + (48 * 1024));
    }

    [Fact]
    public void Motion_context_reports_unselected_pose_errors_before_index_errors()
    {
        var path = WriteMotion(Limits.MaxFrames);
        var bytes = File.ReadAllBytes(path);
        var load = ContextLoader();
        var args = new List<string> { path };
        Assert.True(load(args, int.MaxValue).TryGetFault(out var badIndex));
        Assert.Equal(Faults.Of(FaultCode.ContextPoseCount, 0, int.MaxValue), badIndex);
        BinaryPrimitives.WriteInt32LittleEndian(bytes.AsSpan(FrameOffset(bytes, Limits.MaxFrames - 1)), BitConverter.SingleToInt32Bits(float.NaN));
        File.WriteAllBytes(path, bytes);
        foreach (var end in new[] { 3, -1, int.MaxValue })
        {
            Assert.True(load(args, end).TryGetFault(out var fault));
            Assert.Equal(Faults.Of(FaultCode.PoseValueNotFinite, 0, 0), fault);
        }
    }

    private static int FrameOffset(byte[] bytes, int frame) =>
        MotionFiles.HeaderSize + sizeof(int)
        + BinaryPrimitives.ReadInt32LittleEndian(bytes.AsSpan(MotionFiles.HeaderSize))
        + (frame * Poses.SkeletonFloatCount * sizeof(float));

    [Fact]
    public async Task Pose_frame_out_of_range_fails()
    {
        var motion = WriteMotion(18);
        Assert.Equal(1, await Program.Main(new[] { "pose", motion, "--frame", "18", "--out", Path.Combine(dir, "p.pose") }));
    }

    [Fact]
    public async Task Generate_without_required_options_fails()
    {
        Assert.Equal(1, await Program.Main(new[] { "generate" }));
    }

    [Fact]
    public async Task Generate_rejects_a_model_that_does_not_match_the_pin()
    {
        var motion = WriteMotion(18);
        var pose = Path.Combine(dir, "a.pose");
        Assert.Equal(0, await Program.Main(new[] { "pose", motion, "--frame", "0", "--out", pose }));
        var model = Path.Combine(dir, "fake.onnx");
        File.WriteAllBytes(model, new byte[] { 0, 1, 2 });
        var exit = await Program.Main(new[] { "generate", "--model", model, "--context", pose, "--context", pose, "--context", pose, "--context", pose, "--target", pose, "--out", Path.Combine(dir, "o.saib") });
        Assert.Equal(1, exit);
        Assert.False(File.Exists(Path.Combine(dir, "o.saib")));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task A_model_that_does_not_match_the_pin_is_named_with_its_hash_and_no_false_override(bool skipVerify)
    {
        var motion = WriteMotion(18);
        var pose = Path.Combine(dir, "a.pose");
        Assert.Equal(0, await Program.Main(new[] { "pose", motion, "--frame", "0", "--out", pose }));
        var model = Path.Combine(dir, "fake.onnx");
        File.WriteAllBytes(model, new byte[] { 0, 1, 2 });
        var args = new List<string> { "generate", "--model", model, "--context", pose, "--context", pose, "--context", pose, "--context", pose, "--target", pose, "--out", Path.Combine(dir, "o.saib") };
        if (skipVerify)
        {
            args.Add("--skip-verify");
        }

        var (exit, error) = await RunCapturingErrors(args.ToArray());
        Assert.Equal(1, exit);
        Assert.Contains("model sha256 " + Sha256s.ToHex(Sha256s.Of(new byte[] { 0, 1, 2 })) + " does not match the pin " + ModelPins.SomaFp32OnnxSha256, error, StringComparison.Ordinal);
        Assert.DoesNotContain("--skip-verify", error, StringComparison.Ordinal);
        Assert.False(File.Exists(Path.Combine(dir, "o.saib")));
    }

    [Fact]
    public async Task A_missing_model_is_reported_by_path()
    {
        var motion = WriteMotion(18);
        var pose = Path.Combine(dir, "a.pose");
        Assert.Equal(0, await Program.Main(new[] { "pose", motion, "--frame", "0", "--out", pose }));
        var model = Path.Combine(dir, "absent.onnx");
        var (exit, error) = await RunCapturingErrors(new[] { "generate", "--model", model, "--context", pose, "--context", pose, "--context", pose, "--context", pose, "--target", pose, "--out", Path.Combine(dir, "o.saib") });
        Assert.Equal(1, exit);
        Assert.Contains("model file not found: " + model, error, StringComparison.Ordinal);
    }

    private static async Task<(int Exit, string Error)> RunCapturingErrors(string[] args)
    {
        var original = Console.Error;
        using var writer = new StringWriter();
        Console.SetError(writer);
        try
        {
            var exit = await Program.Main(args);
            return (exit, writer.ToString());
        }
        finally
        {
            Console.SetError(original);
        }
    }
}
