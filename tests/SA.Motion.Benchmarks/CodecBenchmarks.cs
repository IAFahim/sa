using System.Diagnostics;
using System.Runtime.InteropServices;
using SA.Animation;
using SA.Animation.Content;
using SA.Motion.Numerics;

static class CodecBenchmarks
{
    public static void Run()
    {
        const int bones = 64, frames = 257;
        var input = new byte[1024 * 1024];
        new Random(904).NextBytes(input);
        var parents = new int[bones];
        var reference = new Pose[bones];
        var root = new RigidPose[frames];
        var samples = new Pose[frames * bones];
        Array.Fill(root, RigidPose.Identity);
        parents[0] = -1;
        reference[0] = Pose.Identity;
        for (var bone = 1; bone < bones; bone++)
        {
            parents[bone] = (bone - 1) / 2;
            reference[bone] = Pose.Identity;
            reference[bone].Position = new Float3(0f, .125f, 0f);
        }
        for (var frame = 0; frame < frames; frame++)
        {
            reference.CopyTo(samples, frame * bones);
            for (var bone = 1; bone < bones; bone++)
            {
                ref var pose = ref samples[frame * bones + bone];
                pose.Position.X = MathF.Sin(frame * .03125f + bone * .0625f) * .125f;
                pose.Rotation = Quaternion.AxisAngle(new Float3(0f, 1f, 0f), pose.Position.X);
            }
        }

        var rootPolicy = RootPolicy.None;
        byte[] Encode(bool packed)
        {
            var error = SharedClipEncoder.Encode(new AssetId(1, 2, 3, 4), parents, reference, samples, frames, 4, false,
                rootPolicy, root, [], [], [], packed, CompressionLimits.Default, out var bytes, out _);
            if (error != AnimationError.None)
                throw new InvalidOperationException(error.ToString());
            return bytes;
        }

        Console.WriteLine($"runtime: {RuntimeInformation.FrameworkDescription}");
        Console.WriteLine($"clip: {bones} bones x {frames} frames, 16 segments");
        Measure("CRC-32 per MiB", 8, () => AnimationCrc32.Of(input));
        Measure("packed clip", 2, () => Encode(true).Length);
        Measure("raw clip", 2, () => Encode(false).Length);
        Console.WriteLine($"packed SHA-256: {Sha256Hex(Encode(true))}");
        Console.WriteLine($"raw SHA-256:    {Sha256Hex(Encode(false))}");
        rootPolicy = RootPolicy.Planar;
        for (var frame = 0; frame < frames; frame++)
        {
            reference.CopyTo(samples, frame * bones);
            samples[frame * bones + bones - 1].Position.Z = .5f;
            root[frame] = new RigidPose(new Float3(0f, 0f, frame * .125f), Quaternion.Identity);
        }
        Measure("root-motion-only clip", 2, () => Encode(true).Length);
        Console.WriteLine($"root-motion-only SHA-256: {Sha256Hex(Encode(true))}");
    }

    static string Sha256Hex(ReadOnlySpan<byte> data)
    {
        Span<byte> digest = stackalloc byte[32];
        ContentSha256.Hash(data, digest);
        return Convert.ToHexString(digest);
    }

    static void Measure(string name, int iterations, Func<long> operation)
    {
        const int rounds = 7;
        long checksum = 0;
        for (var i = 0; i < rounds * iterations; i++)
            checksum += operation();

        var times = new double[rounds];
        var allocations = new long[rounds];
        for (var round = 0; round < rounds; round++)
        {
            var allocated = GC.GetAllocatedBytesForCurrentThread();
            var start = Stopwatch.GetTimestamp();
            for (var i = 0; i < iterations; i++)
                checksum += operation();
            times[round] = Stopwatch.GetElapsedTime(start).TotalMilliseconds / iterations;
            allocations[round] = (GC.GetAllocatedBytesForCurrentThread() - allocated) / iterations;
        }
        Array.Sort(times);
        Array.Sort(allocations);
        Console.WriteLine($"{name}: {times[rounds / 2]:F3} ms, {allocations[rounds / 2]:N0} B allocated per operation, checksum {checksum}");
    }
}
