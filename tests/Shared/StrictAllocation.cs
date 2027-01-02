using Xunit;

namespace SA.Tests;

[CollectionDefinition(nameof(StrictAllocation), DisableParallelization = true)]
public sealed class StrictAllocation
{
    internal static long Begin()
    {
        GC.Collect(0, GCCollectionMode.Forced, blocking: true);
        return GC.GetAllocatedBytesForCurrentThread();
    }
}

[Collection(nameof(StrictAllocation))]
public class StrictAllocationTests
{
    [Fact]
    public void SingleRetainedAllocationIsDetected()
    {
        var retained = new byte[1][];
        var before = StrictAllocation.Begin();
        Volatile.Write(ref retained[0], new byte[1]);
        var bytes = GC.GetAllocatedBytesForCurrentThread() - before;
        GC.KeepAlive(retained);
        Assert.True(bytes > 0);
    }
}
