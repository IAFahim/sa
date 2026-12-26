using System;
using System.Diagnostics;
using Microsoft.ML.OnnxRuntime.Tensors;
using SA.Inbetween.Engine;
using SA.Inbetween.Onnx;
using SA.Inbetween.Soma;

var skeleton = new float[Poses.SkeletonFloatCount];
for (var i = 0; i < skeleton.Length; i += Poses.FloatsPerJoint)
{
    skeleton[i] = i * 0.03125f;
    skeleton[i + 6] = 1f;
}

Poses.Parse(skeleton).TryGetValue(out var reference);
var model = Poses.ToModelPose(reference);
var root = new RigidTransform<SomaModel>(new(2, 3, 4), new(0, 0, 0, 1));
var oldPose = OriginalPose();
var newPose = CandidatePose();
if (!Blocks.BitwiseEqual(oldPose.Values, newPose.Values))
{
    throw new InvalidOperationException("pose parity failed");
}

var local = new float[NetworkShapes.Frames * NetworkShapes.LocalPoseWidth];
for (var i = 0; i < local.Length; i++)
{
    local[i] = i + 0.25f;
}

var input = Blocks.Of(local);
var table = new DenseTensor<float>(new[] { 1, NetworkShapes.OutputFrames, NetworkShapes.OutputWidth });
for (var i = 0; i < table.Length; i++)
{
    table.Buffer.Span[i] = i * 0.5f;
}

if (!OriginalInput().Buffer.Span.SequenceEqual(CandidateInput().Buffer.Span) ||
    !Blocks.BitwiseEqual(OriginalOutput(), OnnxNetwork.CopyMotions(table)))
{
    throw new InvalidOperationException("tensor parity failed");
}

Measure("sidecar pose reconstruction", 50000, () => OriginalPose().Values.Span[0], () => CandidatePose().Values.Span[0]);
Measure("ORT input local-poses [1,8,267]", 2000, () => OriginalInput().Buffer.Span[0], () => CandidateInput().Buffer.Span[0]);
Measure("ORT output motions [1,64,366]", 750, () => OriginalOutput().Span[1], () => OnnxNetwork.CopyMotions(table).Span[1]);

Pose OriginalPose()
{
    var v = Poses.WithModelPose(reference, model).Values.Span.ToArray();
    v[0] = root.Translation.X;
    v[1] = root.Translation.Y;
    v[2] = root.Translation.Z;
    v[3] = root.Rotation.X;
    v[4] = root.Rotation.Y;
    v[5] = root.Rotation.Z;
    v[6] = root.Rotation.W;
    Poses.Parse(v).TryGetValue(out var pose);
    return pose;
}

Pose CandidatePose()
{
    Poses.WithModelPoseAndRoot(reference, model, root).TryGetValue(out var pose);
    return pose;
}

DenseTensor<float> OriginalInput()
{
    var tensor = new DenseTensor<float>(new[] { 1, NetworkShapes.Frames, NetworkShapes.LocalPoseWidth });
    var span = input.Span;
    for (var f = 0; f < NetworkShapes.Frames; f++)
    {
        for (var w = 0; w < NetworkShapes.LocalPoseWidth; w++)
        {
            tensor[0, f, w] = span[(f * NetworkShapes.LocalPoseWidth) + w];
        }
    }

    return tensor;
}

DenseTensor<float> CandidateInput() =>
    OnnxNetwork.InputTensor(input, 1, NetworkShapes.Frames, NetworkShapes.LocalPoseWidth);

Block<float> OriginalOutput()
{
    Tensor<float> tensor = table;
    var result = new float[NetworkShapes.OutputFrames * NetworkShapes.OutputWidth];
    for (var i = 0; i < result.Length; i++)
    {
        result[i] = tensor.GetValue(i);
    }

    return Blocks.Of(result);
}

static void Measure(string name, int count, Func<float> original, Func<float> candidate)
{
    const int Rounds = 9;
    var oldTimes = new double[Rounds];
    var newTimes = new double[Rounds];
    var oldBytes = 0L;
    var newBytes = 0L;
    Sample(Math.Max(8, count / 2), original);
    Sample(Math.Max(8, count / 2), candidate);
    for (var r = 0; r < Rounds; r++)
    {
        if ((r & 1) == 0)
        {
            (oldTimes[r], oldBytes) = Sample(count, original);
            (newTimes[r], newBytes) = Sample(count, candidate);
        }
        else
        {
            (newTimes[r], newBytes) = Sample(count, candidate);
            (oldTimes[r], oldBytes) = Sample(count, original);
        }
    }

    Array.Sort(oldTimes);
    Array.Sort(newTimes);
    Console.WriteLine($"{name}: {oldTimes[Rounds / 2]:F0} -> {newTimes[Rounds / 2]:F0} ns/op; {oldBytes} -> {newBytes} B/op (9 alternating rounds)");
}

static (double, long) Sample(int count, Func<float> op)
{
    var before = GC.GetAllocatedBytesForCurrentThread();
    var start = Stopwatch.GetTimestamp();
    double checksum = 0;
    for (var i = 0; i < count; i++)
    {
        checksum += op();
    }

    var ns = Stopwatch.GetElapsedTime(start).TotalNanoseconds / count;
    var bytes = (GC.GetAllocatedBytesForCurrentThread() - before) / count;
    if (!double.IsFinite(checksum))
    {
        throw new InvalidOperationException("invalid result");
    }

    return (ns, bytes);
}
