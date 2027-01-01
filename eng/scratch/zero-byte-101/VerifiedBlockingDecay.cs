using System.Runtime;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text.Json;
using SA.Motion.Inertialization;
using Xunit;

namespace SA.Motion.Tests;

internal static class VerifiedBlockingDecay
{
    internal static void Check(string phase)
    {
        var directory = Environment.GetEnvironmentVariable("SA101_RECEIPT_DIR") ??
            throw new InvalidOperationException("SA101_RECEIPT_DIR is required");
        var found = AppContext.TryGetSwitch("System.GC.Concurrent", out var declared);
        var effective = Assert.IsType<bool>(GC.GetConfigurationVariables()["ConcurrentGC"]);
        var test = typeof(PoseDecayTests).Assembly.Location;
        var motion = typeof(PoseDecay).Assembly.Location;
        var assertion = typeof(Assert).Assembly.Location;
        static string Hash(string path) => Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(path))).ToLowerInvariant();

        using (var file = new FileStream(Path.Combine(directory, phase + ".json"), FileMode.CreateNew, FileAccess.Write, FileShare.None))
        {
            JsonSerializer.Serialize(file, new
            {
                phase,
                method = "SA.Motion.Tests.PoseDecayTests.WarmDecayDoesNotAllocate",
                process = Environment.ProcessId,
                thread = Environment.CurrentManagedThreadId,
                runtime = RuntimeInformation.FrameworkDescription,
                serverGC = GCSettings.IsServerGC,
                declaredFound = found,
                declaredConcurrent = declared,
                effectiveConcurrent = effective,
                requested = Environment.GetEnvironmentVariable("DOTNET_gcConcurrent"),
                test, testSHA256 = Hash(test), motion, motionSHA256 = Hash(motion),
                assertion, assertionSHA256 = Hash(assertion)
            });
            file.Flush(true);
        }

        Assert.True(found && !declared, "SA101_DECLARED_CONCURRENT_GC_MUST_BE_FALSE");
        Assert.False(effective, "SA101_EFFECTIVE_CONCURRENT_GC_MUST_BE_FALSE");
    }
}
