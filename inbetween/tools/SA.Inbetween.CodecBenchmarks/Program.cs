using System;
using System.Diagnostics;
using System.Globalization;
using System.Security.Cryptography;
using SA.Inbetween.Contract;
using SA.Inbetween.Contract.Wire;
using SA.Inbetween.Soma;

var rounds = args.Length == 0 ? 7 : int.Parse(args[0], CultureInfo.InvariantCulture);
RunClip(18);
RunClip(58);
RunSidecar(58);

void RunClip(int frames)
{
    var poses = new Pose[frames];
    var contacts = new FootContacts[frames];
    for (var f = 0; f < frames; f++)
    {
        poses[f] = MakePose(f);
        contacts[f] = Contacts(f);
    }

    var context = Blocks.Of(MakePose(-4), MakePose(-3), MakePose(-2), MakePose(-1));
    var target = new TargetSpec(Blocks.Of(MakePose(100), MakePose(101)), 2, 1, 0, 0);
    var request = new GenerationRequest(context, Blocks.Of(target), GenerationConfigs.Default);
    var recipe = new Recipe(Backend.Ported, Precision.Fp32, Sha256s.Of(new byte[] { 4, 2 }), request);
    var generated = Value(GenerationResults.Parse(Blocks.Of(poses), Blocks.Of(contacts), new Timing((frames + 6) / 4, 0f, 0f)));
    var motion = MotionFiles.From(generated, recipe);
    var buffer = new byte[MotionFiles.SizeOf(motion)];
    Value(MotionFiles.Write(motion, buffer));
    var parsed = Value(MotionFiles.Read(buffer));
    if (!motion.Equals(parsed) || !Blocks.BitwiseEqual(poses[0].Values, parsed.Frames.Span[0].Values))
    {
        throw new InvalidOperationException("Clip did not round-trip");
    }

    Digest($"clip{frames}", buffer);
    Measure($"clip{frames}-write", 400, () => Value(MotionFiles.Write(motion, buffer)));
    Measure($"clip{frames}-read", 400, () => Value(MotionFiles.Read(buffer)).Frames.Length);
}

void RunSidecar(int frames)
{
    var wireFrames = new WireFrame[frames];
    for (var f = 0; f < frames; f++)
    {
        var pose = MakePose(f);
        wireFrames[f] = new WireFrame(Poses.ToModelPose(pose), Poses.Joint(pose, SkeletonJoints.Root), Contacts(f));
    }

    var message = new GenerateResult(0, true, 16, 2.5f, 3.25f, Blocks.Of(wireFrames));
    var buffer = new byte[WireCodec.SizeOf(message)];
    Value(WireCodec.WriteGenerateResult(42, message, buffer));
    var parsed = Value(WireCodec.ReadGenerateResult(buffer.AsSpan(WireFormat.HeaderSize)));
    if (!message.Equals(parsed) || !Blocks.BitwiseEqual(wireFrames[0].Pose.Values, parsed.Frames.Span[0].Pose.Values))
    {
        throw new InvalidOperationException("Sidecar payload did not round-trip");
    }

    Digest($"sidecar{frames}", buffer);
    Measure($"sidecar{frames}-write", 1200, () => Value(WireCodec.WriteGenerateResult(42, message, buffer)));
    Measure($"sidecar{frames}-read", 1000, () => Value(WireCodec.ReadGenerateResult(buffer.AsSpan(WireFormat.HeaderSize))).Frames.Length);
}

void Measure(string name, int count, Func<int> action)
{
    const int Warmup = 768;
    Sample(Warmup, action);
    var times = new double[rounds];
    var bytes = new long[rounds];
    for (var i = 0; i < rounds; i++)
    {
        (times[i], bytes[i]) = Sample(count, action);
    }

    Array.Sort(times);
    Array.Sort(bytes);
    Console.WriteLine(FormattableString.Invariant($"{name},{times[rounds / 2]:F1},{bytes[rounds / 2]}"));
}

static (double, long) Sample(int count, Func<int> action)
{
    var allocated = GC.GetAllocatedBytesForCurrentThread();
    var start = Stopwatch.GetTimestamp();
    var checksum = 0;
    for (var i = 0; i < count; i++)
    {
        checksum += action();
    }

    var elapsed = Stopwatch.GetElapsedTime(start).TotalNanoseconds / count;
    if (checksum == 0)
    {
        throw new InvalidOperationException("Invalid checksum");
    }

    return (elapsed, (GC.GetAllocatedBytesForCurrentThread() - allocated) / count);
}

static void Digest(string name, byte[] bytes) =>
    Console.WriteLine(FormattableString.Invariant($"{name}-sha256,{Convert.ToHexString(SHA256.HashData(bytes))},{bytes.Length}"));

static Pose MakePose(int frame)
{
    var values = new float[Poses.SkeletonFloatCount];
    var yaw = frame * 0.005f;
    for (var i = 0; i < values.Length; i += Poses.FloatsPerJoint)
    {
        values[i] = (frame * 0.0125f) + (i * 0.0005f);
        values[i + 1] = i == 0 ? -0f : i * 0.0025f;
        values[i + 2] = (i * 0.003125f) - (frame * 0.00625f);
        values[i + 4] = MathF.Sin(yaw + (i * 0.0000625f));
        values[i + 6] = MathF.Cos(yaw + (i * 0.0000625f));
    }

    return Value(Poses.Parse(values));
}

static FootContacts Contacts(int frame) =>
    new(frame % 9 / 8f, frame % 5 / 4f, 0.5f, 0.75f);

static T Value<T>(Result<T, Fault> result)
{
    if (result.TryGetValue(out var value))
    {
        return value;
    }

    result.TryGetFault(out var fault);
    throw new InvalidOperationException($"Unexpected fault: {fault}");
}
