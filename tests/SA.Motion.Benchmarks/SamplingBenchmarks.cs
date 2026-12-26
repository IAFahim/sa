using System.Diagnostics;
using System.Runtime.InteropServices;
using SA.Animation;
using SA.Animation.Content;
using SA.Motion.Numerics;

static class SamplingBenchmarks
{
    public static void Run()
    {
        Measure("dense packed", 64, 1, true);
        Measure("sparse packed", 128, 3, true);
        Measure("dense raw", 64, 1, false);
    }

    public static void Crowd(bool many)
    {
        CrowdCase("dense packed crowd", 64, 1, true, many);
        CrowdCase("sparse packed crowd", 128, 3, true, many);
        CrowdCase("dense raw crowd", 64, 1, false, many);
    }

    static void CrowdCase(string name, int bones, int animatedEvery, bool packed, bool many)
    {
        const int characters = 1024, frames = 120, rounds = 5;
        const double duration = 2;
        var reference = Reference(bones);
        var clip = Load(bones, animatedEvery, packed, duration, reference, out _, out _);
        var phases = new double[characters];
        var speeds = new double[characters];
        for (var i = 0; i < characters; i++)
        {
            phases[i] = ((i * 26681) & 32767) * duration / 32768;
            speeds[i] = .75 + (i % 7) * .0625;
        }
        var seconds = new double[characters];
        var output = new Pose[characters * bones];
        var expected = new Pose[characters * bones];
        var keys = new Pose[clip.KeyScratchLength];
        var pending = new int[characters];
        var hash = ContentSha256.Hasher.Create();
        for (var frame = 0; frame < frames; frame += 7)
        {
            Times(frame);
            for (var i = 0; i < characters; i++)
                Check(clip.Sample(seconds[i], reference, expected.AsSpan(i * bones, bones)));
            Check(clip.SampleMany(seconds, reference, output, keys, pending));
            if (!MemoryMarshal.AsBytes(output.AsSpan()).SequenceEqual(MemoryMarshal.AsBytes(expected.AsSpan())))
                throw new InvalidOperationException(name + ": SampleMany differs from Sample at frame " + frame);
            hash.Append(MemoryMarshal.AsBytes(output.AsSpan()));
        }
        Span<byte> digest = stackalloc byte[32];
        hash.Finish(digest);
        RunFrames();
        var elapsed = new double[rounds];
        var allocations = new long[rounds];
        float sum = 0;
        for (var round = 0; round < rounds; round++)
        {
            var bytesBefore = GC.GetAllocatedBytesForCurrentThread();
            var start = Stopwatch.GetTimestamp();
            sum += RunFrames();
            elapsed[round] = Stopwatch.GetElapsedTime(start).TotalMicroseconds / ((double)characters * frames);
            allocations[round] = GC.GetAllocatedBytesForCurrentThread() - bytesBefore;
        }
        Array.Sort(elapsed);
        Array.Sort(allocations);
        Console.WriteLine($"{name}: {bones} bones, {characters} characters, {(many ? "SampleMany" : "Sample each")}; {elapsed[rounds / 2]:F3} us/sample, {allocations[rounds / 2]} B/batch; {sum:R}; {Convert.ToHexString(digest)}");

        void Times(int frame)
        {
            for (var i = 0; i < characters; i++)
                seconds[i] = phases[i] + frame / 60.0 * speeds[i];
        }

        float RunFrames()
        {
            float acc = 0;
            for (var frame = 0; frame < frames; frame++)
            {
                Times(frame);
                if (many)
                    Check(clip.SampleMany(seconds, reference, output, keys, pending));
                else
                    for (var i = 0; i < characters; i++)
                        Check(clip.Sample(seconds[i], reference, output.AsSpan(i * bones, bones)));
                acc += output[(frame * 131) % output.Length].Rotation.W;
            }
            return acc;
        }
    }

    static Pose[] Reference(int bones)
    {
        var reference = new Pose[bones];
        reference[0] = Pose.Identity;
        for (var bone = 1; bone < bones; bone++)
        {
            reference[bone] = Pose.Identity;
            reference[bone].Position = new Float3(bone % 2 == 0 ? -.08f : .08f, .1f, 0f);
        }
        return reference;
    }

    static SharedClip Load(int bones, int animatedEvery, bool packed, double duration, Pose[] reference, out byte[] file, out CompressionReport report)
    {
        const int frames = 129;
        var parents = new int[bones];
        var samples = new Pose[bones * frames];
        var root = new RigidPose[frames];
        Array.Fill(root, RigidPose.Identity);
        parents[0] = -1;
        for (var bone = 1; bone < bones; bone++)
            parents[bone] = (bone - 1) / 2;
        for (var frame = 0; frame < frames; frame++)
        {
            reference.CopyTo(samples, frame * bones);
            for (var bone = 1; bone < bones; bone++)
            {
                ref var pose = ref samples[frame * bones + bone];
                if (bone % animatedEvery != 0)
                {
                    if (bone % 5 == 0) pose.Position.Y += .015625f;
                    continue;
                }
                var wave = MathF.Sin(frame * .03125f + bone * .0625f);
                pose.Position.X += wave * .02f;
                pose.Rotation = Quaternion.AxisAngle(new Float3(0f, 1f, 0f), wave * .35f);
            }
        }
        var family = new AssetId(1, 2, 3, 4);
        Check(SharedClipEncoder.Encode(family, parents, reference, samples, frames, duration, false,
            RootPolicy.None, root, [], [], [], packed, CompressionLimits.Default, out file, out report));
        Check(SharedClipReader.Load(file, family, reference, out var clip));
        return clip!;
    }

    static void Measure(string name, int bones, int animatedEvery, bool packed)
    {
        const int count = 32768, rounds = 5;
        const double duration = 2;
        var reference = Reference(bones);
        var clip = Load(bones, animatedEvery, packed, duration, reference, out var file, out var report);
        var output = new Pose[bones];
        var times = new double[count];
        for (var i = 0; i < count; i++)
            times[i] = ((i * 26681) & (count - 1)) * duration / count;
        var hash = ContentSha256.Hasher.Create();
        for (var i = 0; i < times.Length; i += 13)
        {
            Check(clip!.Sample(times[i], reference, output));
            hash.Append(MemoryMarshal.AsBytes(output.AsSpan()));
        }
        Span<byte> fileDigest = stackalloc byte[32];
        Span<byte> sampleDigest = stackalloc byte[32];
        ContentSha256.Hash(file, fileDigest);
        hash.Finish(sampleDigest);
        var hashes = Convert.ToHexString(fileDigest) + " " + Convert.ToHexString(sampleDigest);
        RunBatch();
        using var process = Process.GetCurrentProcess();
        var elapsed = new double[rounds];
        var cpu = new double[rounds];
        var allocations = new long[rounds];
        float sum = 0;
        for (var i = 0; i < rounds; i++)
        {
            var cpuBefore = process.TotalProcessorTime;
            var bytesBefore = GC.GetAllocatedBytesForCurrentThread();
            var start = Stopwatch.GetTimestamp();
            sum += RunBatch();
            elapsed[i] = Stopwatch.GetElapsedTime(start).TotalMicroseconds / count;
            allocations[i] = GC.GetAllocatedBytesForCurrentThread() - bytesBefore;
            cpu[i] = (process.TotalProcessorTime - cpuBefore).TotalMicroseconds / count;
        }
        Array.Sort(elapsed);
        Array.Sort(cpu);
        Array.Sort(allocations);
        Console.WriteLine($"{name}: {bones} bones, {report.RawFallbackSegments}/{report.Segments} raw fallbacks; {elapsed[rounds / 2]:F3} us/sample, {cpu[rounds / 2]:F3} process CPU us/sample, {allocations[rounds / 2]} B/batch; {sum:R}; {hashes}");

        float RunBatch()
        {
            float acc = 0;
            for (var i = 0; i < times.Length; i++)
            {
                Check(clip!.Sample(times[i], reference, output));
                acc += output[(i & int.MaxValue) % bones].Rotation.W;
            }
            return acc;
        }
    }

    static void Check(AnimationError error)
    {
        if (error != AnimationError.None) throw new InvalidOperationException(error.ToString());
    }
}
