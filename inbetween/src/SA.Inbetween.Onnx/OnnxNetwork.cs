using System;
using System.IO;
using System.Security.Cryptography;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.ML.OnnxRuntime;
using Microsoft.ML.OnnxRuntime.Tensors;
using SA.Inbetween.Contract;
using SA.Inbetween.Engine;
using SA.Inbetween.Soma;

namespace SA.Inbetween.Onnx;

public sealed class OnnxNetwork : INetwork, IDisposable
{
    private const int MotionCount = NetworkShapes.OutputFrames * NetworkShapes.OutputWidth;

    private static readonly string[] InputNames =
    {
        "global_root_values",
        "has_global_root_values",
        "local_root_values",
        "has_local_root_values",
        "local_poses",
        "has_local_poses",
        "allowed_pred_num_tokens",
    };

    private static readonly string[] OutputNames = { "pred_global_motions", "pred_num_tokens" };

    private static readonly long[] GlobalRootShape = { 1, NetworkShapes.Frames, NetworkShapes.GlobalRootWidth };

    private static readonly long[] LocalRootShape = { 1, NetworkShapes.Frames, NetworkShapes.LocalRootWidth };

    private static readonly long[] LocalPoseShape = { 1, NetworkShapes.Frames, NetworkShapes.LocalPoseWidth };

    private static readonly long[] FrameMaskShape = { 1, NetworkShapes.Frames };

    private static readonly long[] TokenSlotShape = { 1, NetworkShapes.TokenSlots };

    private readonly InferenceSession session;

    private bool disposed;

    private OnnxNetwork(InferenceSession session)
    {
        this.session = session;
    }

    public static Result<OnnxNetwork, Fault> Load(string modelPath)
    {
        if (!File.Exists(modelPath))
        {
            return Result.Error<OnnxNetwork, Fault>(Faults.Of(FaultCode.BackendUnavailable, 0, 0));
        }

        byte[] bytes;
        try
        {
            bytes = File.ReadAllBytes(modelPath);
        }
        catch (FileNotFoundException)
        {
            return Result.Error<OnnxNetwork, Fault>(Faults.Of(FaultCode.BackendUnavailable, 0, 0));
        }
        catch (DirectoryNotFoundException)
        {
            return Result.Error<OnnxNetwork, Fault>(Faults.Of(FaultCode.BackendUnavailable, 0, 0));
        }
        catch (IOException)
        {
            return Result.Error<OnnxNetwork, Fault>(Faults.Of(FaultCode.BackendUnavailable, 0, 2));
        }
        catch (UnauthorizedAccessException)
        {
            return Result.Error<OnnxNetwork, Fault>(Faults.Of(FaultCode.BackendUnavailable, 0, 2));
        }
        catch (ArgumentException)
        {
            return Result.Error<OnnxNetwork, Fault>(Faults.Of(FaultCode.BackendUnavailable, 0, 0));
        }
        catch (NotSupportedException)
        {
            return Result.Error<OnnxNetwork, Fault>(Faults.Of(FaultCode.BackendUnavailable, 0, 0));
        }

        if (Convert.ToHexStringLower(SHA256.HashData(bytes)) != ModelPins.SomaFp32OnnxSha256)
        {
            return Result.Error<OnnxNetwork, Fault>(Faults.Of(FaultCode.BackendUnavailable, 0, 1));
        }

        return FromVerifiedBytes(bytes);
    }

    internal static Result<OnnxNetwork, Fault> FromVerifiedBytes(byte[] bytes)
    {
        using var options = new SessionOptions
        {
            GraphOptimizationLevel = GraphOptimizationLevel.ORT_ENABLE_ALL,
            IntraOpNumThreads = 1,
            InterOpNumThreads = 1,
            ExecutionMode = ExecutionMode.ORT_SEQUENTIAL,
        };

        try
        {
            return Result.Ok<OnnxNetwork, Fault>(new OnnxNetwork(new InferenceSession(bytes, options)));
        }
        catch (OnnxRuntimeException)
        {
            return Result.Error<OnnxNetwork, Fault>(Faults.Of(FaultCode.BackendUnavailable, 0, 2));
        }
        catch (ArgumentException)
        {
            return Result.Error<OnnxNetwork, Fault>(Faults.Of(FaultCode.BackendUnavailable, 0, 2));
        }
    }

    public ValueTask<Result<NetworkOutputs, Fault>> RunAsync(NetworkInputs inputs, CancellationToken cancellationToken) =>
        new(Run(inputs, cancellationToken));

    private Result<NetworkOutputs, Fault> Run(NetworkInputs inputs, CancellationToken cancellationToken)
    {
        if (cancellationToken.IsCancellationRequested)
        {
            return Result.Error<NetworkOutputs, Fault>(Faults.Of(FaultCode.Cancelled, 0, 0));
        }

        if (disposed)
        {
            return Result.Error<NetworkOutputs, Fault>(Faults.Of(FaultCode.BackendUnavailable, 0, 2));
        }

        if (NetworkTensors.ParseInputs(inputs).TryGetFault(out var parseFault))
        {
            return Result.Error<NetworkOutputs, Fault>(parseFault);
        }

        try
        {
            return RunPinned(inputs, cancellationToken);
        }
        catch (OnnxRuntimeException)
        {
            return Result.Error<NetworkOutputs, Fault>(cancellationToken.IsCancellationRequested
                ? Faults.Of(FaultCode.Cancelled, 0, 0)
                : Faults.Of(FaultCode.BackendUnavailable, 0, 2));
        }
        catch (OperationCanceledException)
        {
            return Result.Error<NetworkOutputs, Fault>(Faults.Of(FaultCode.Cancelled, 0, 0));
        }
        catch (ArgumentException)
        {
            return Result.Error<NetworkOutputs, Fault>(Faults.Of(FaultCode.BackendUnavailable, 0, 2));
        }
        catch (InvalidOperationException)
        {
            return Result.Error<NetworkOutputs, Fault>(Faults.Of(FaultCode.BackendUnavailable, 0, 2));
        }
    }

    private unsafe Result<NetworkOutputs, Fault> RunPinned(NetworkInputs inputs, CancellationToken cancellationToken)
    {
        fixed (float* globalRoot = inputs.GlobalRootValues.Span)
        fixed (int* hasGlobalRoot = inputs.HasGlobalRootValues.Span)
        fixed (float* localRoot = inputs.LocalRootValues.Span)
        fixed (int* hasLocalRoot = inputs.HasLocalRootValues.Span)
        fixed (float* localPoses = inputs.LocalPoses.Span)
        fixed (int* hasLocalPoses = inputs.HasLocalPoses.Span)
        fixed (int* allowed = inputs.AllowedPredNumTokens.Span)
        {
            using var globalRootValue = Pinned(globalRoot, inputs.GlobalRootValues.Length, GlobalRootShape);
            using var hasGlobalRootValue = Pinned(hasGlobalRoot, inputs.HasGlobalRootValues.Length, FrameMaskShape);
            using var localRootValue = Pinned(localRoot, inputs.LocalRootValues.Length, LocalRootShape);
            using var hasLocalRootValue = Pinned(hasLocalRoot, inputs.HasLocalRootValues.Length, FrameMaskShape);
            using var localPosesValue = Pinned(localPoses, inputs.LocalPoses.Length, LocalPoseShape);
            using var hasLocalPosesValue = Pinned(hasLocalPoses, inputs.HasLocalPoses.Length, FrameMaskShape);
            using var allowedValue = Pinned(allowed, inputs.AllowedPredNumTokens.Length, TokenSlotShape);
            var values = new[]
            {
                globalRootValue,
                hasGlobalRootValue,
                localRootValue,
                hasLocalRootValue,
                localPosesValue,
                hasLocalPosesValue,
                allowedValue,
            };
            using var runOptions = new RunOptions();
            using var registration = cancellationToken.Register(static state => ((RunOptions)state!).Terminate = true, runOptions);
            using var results = session.Run(runOptions, InputNames, values, OutputNames);
            return ReadOutputs(results[0], results[1]);
        }
    }

    private static unsafe OrtValue Pinned(float* data, int length, long[] shape) =>
        OrtValue.CreateTensorValueWithData(OrtMemoryInfo.DefaultInstance, TensorElementType.Float, shape, (IntPtr)data, (long)length * sizeof(float));

    private static unsafe OrtValue Pinned(int* data, int length, long[] shape) =>
        OrtValue.CreateTensorValueWithData(OrtMemoryInfo.DefaultInstance, TensorElementType.Int32, shape, (IntPtr)data, (long)length * sizeof(int));

    private static Result<NetworkOutputs, Fault> ReadOutputs(OrtValue motions, OrtValue tokens)
    {
        if (!motions.IsTensor || motions.GetTensorTypeAndShape().ElementDataType != TensorElementType.Float)
        {
            return Result.Error<NetworkOutputs, Fault>(Faults.Of(FaultCode.BackendUnavailable, 0, 2));
        }

        var copied = CopyMotions(motions.GetTensorDataAsSpan<float>());
        if (copied.TryGetFault(out var shapeFault))
        {
            return Result.Error<NetworkOutputs, Fault>(shapeFault);
        }

        var count = ReadTokenCount(tokens);
        if (count.TryGetFault(out var tokenFault))
        {
            return Result.Error<NetworkOutputs, Fault>(tokenFault);
        }

        copied.TryGetValue(out var block);
        count.TryGetValue(out var tokenCount);
        return NetworkTensors.ParseOutputs(new NetworkOutputs(block, tokenCount));
    }

    internal static Result<Block<float>, Fault> CopyMotions(ReadOnlySpan<float> motions) =>
        motions.Length == MotionCount
            ? Result.Ok<Block<float>, Fault>(Blocks.Copy(motions))
            : Result.Error<Block<float>, Fault>(Faults.Of(FaultCode.NetworkShapeMismatch, 0, motions.Length));

    private static Result<int, Fault> ReadTokenCount(OrtValue tokens)
    {
        if (!tokens.IsTensor)
        {
            return Result.Error<int, Fault>(Faults.Of(FaultCode.BackendUnavailable, 0, 2));
        }

        var type = tokens.GetTensorTypeAndShape().ElementDataType;
        if (type == TensorElementType.Int32)
        {
            var values = tokens.GetTensorDataAsSpan<int>();
            return values.Length == 0
                ? Result.Error<int, Fault>(Faults.Of(FaultCode.NetworkShapeMismatch, 1, 0))
                : Result.Ok<int, Fault>(values[0]);
        }

        if (type == TensorElementType.Int64)
        {
            var values = tokens.GetTensorDataAsSpan<long>();
            return values.Length == 0
                ? Result.Error<int, Fault>(Faults.Of(FaultCode.NetworkShapeMismatch, 1, 0))
                : Result.Ok<int, Fault>((int)Math.Clamp(values[0], int.MinValue, int.MaxValue));
        }

        return Result.Error<int, Fault>(Faults.Of(FaultCode.BackendUnavailable, 0, 2));
    }

    public void Dispose()
    {
        if (!disposed)
        {
            disposed = true;
            session.Dispose();
        }
    }
}
