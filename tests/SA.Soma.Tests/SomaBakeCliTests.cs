using System.Buffers.Binary;
using System.Diagnostics;
using System.Text.Json.Nodes;
using SA.Animation;
using SA.Animation.Content;
using SA.Motion.Numerics;
using SA.Soma;

namespace SA.Soma.Tests;

public sealed class SomaBakeCliTests : IDisposable
{
    readonly string directory = Directory.CreateTempSubdirectory("sa-soma-bake-").FullName;
    static string PublishedFamily => Path.Combine(AppContext.BaseDirectory, "humanoid-v1.safamily");

    [Fact]
    public void InvalidFamilyJsonReportsTheMissingField()
    {
        var family = InDirectory("missing.safamily");
        File.WriteAllText(family, "{}");
        var result = Run(family, InDirectory("motion.saib"), InDirectory("out.saclip"));
        Assert.Equal(1, result.Code);
        Assert.Contains("family file: family", result.Error);
    }

    [Fact]
    public void AChangedCanonicalReferenceIsRejectedBeforeReadingMotion()
    {
        var changed = JsonNode.Parse(File.ReadAllText(PublishedFamily))!;
        var position = changed["bones"]![18]!["referenceLocal"]!["position"]!.AsArray();
        position[0] = position[0]!.GetValue<float>() + .01f;
        var family = InDirectory("changed.safamily");
        File.WriteAllText(family, changed.ToJsonString());
        var result = Run(family, InDirectory("motion.saib"), InDirectory("out.saclip"));
        Assert.Equal(1, result.Code);
        Assert.Contains("canonical Humanoid v1", result.Error);
    }

    [Fact]
    public void FractionalPoseExportInterpolatesRootAgainstLastPose()
    {
        var expectedId = Convert.FromHexString("90cb280f14f3f02fbfe0beaeda925711d6886c2aac8e814ac04516f4946cd099");
        var id = new AssetId(BinaryPrimitives.ReadUInt64LittleEndian(expectedId), BinaryPrimitives.ReadUInt64LittleEndian(expectedId.AsSpan(8)),
            BinaryPrimitives.ReadUInt64LittleEndian(expectedId.AsSpan(16)), BinaryPrimitives.ReadUInt64LittleEndian(expectedId.AsSpan(24)));
        var parents = new int[CanonicalHumanoid.BoneCount];
        var reference = new Pose[parents.Length];
        Assert.Equal(AnimationError.None, CanonicalHumanoid.WriteReference(parents, reference));
        var clip = InDirectory("test.saclip");
        Assert.Equal(AnimationError.None, SharedClipEncoder.Encode(id, parents, reference, reference.Concat(reference).ToArray(),
            2, 1, false, RootPolicy.FullRigid, new[] { RigidPose.Identity, new RigidPose(new Float3(0, 0, 1), Quaternion.Identity) },
            [], [], [], true, CompressionLimits.Default, out var bytes, out _));
        File.WriteAllBytes(clip, bytes);
        var rest = InDirectory("rest.pose");
        var restValues = new float[SomaRig.SkeletonJointCount * SomaFrame.FloatsPerJoint];
        for (var i = 6; i < restValues.Length; i += SomaFrame.FloatsPerJoint)
            restValues[i] = 1f;
        var restBytes = new byte[restValues.Length * sizeof(float)];
        Buffer.BlockCopy(restValues, 0, restBytes, 0, restBytes.Length);
        File.WriteAllBytes(rest, restBytes);

        var result = Run("pose", PublishedFamily, clip, "0.25,1", rest, InDirectory("result_{}.pose"), "--root", "last");
        Assert.True(result.Code == 0, result.Error);
        var start = BitConverter.ToSingle(File.ReadAllBytes(InDirectory("result_0.pose")), 2 * sizeof(float));
        var last = BitConverter.ToSingle(File.ReadAllBytes(InDirectory("result_1.pose")), 2 * sizeof(float));
        Assert.Equal(-.75f / SomaFixtures.Retarget().Binding.HeightRatio, start - last, 5);
    }

    string InDirectory(string name) => Path.Combine(directory, name);

    static (int Code, string Error) Run(params string[] arguments)
    {
        var start = new ProcessStartInfo("dotnet") { RedirectStandardError = true, UseShellExecute = false };
        start.ArgumentList.Add("exec");
        start.ArgumentList.Add("--runtimeconfig");
        start.ArgumentList.Add(Path.Combine(AppContext.BaseDirectory, "SA.Soma.Tests.runtimeconfig.json"));
        start.ArgumentList.Add(Path.Combine(AppContext.BaseDirectory, "sa-soma-bake.dll"));
        foreach (var argument in arguments)
            start.ArgumentList.Add(argument);
        using var process = Process.Start(start)!;
        var error = process.StandardError.ReadToEnd();
        process.WaitForExit();
        return (process.ExitCode, error);
    }

    public void Dispose() => Directory.Delete(directory, true);
}
