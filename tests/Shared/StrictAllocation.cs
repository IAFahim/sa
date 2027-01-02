using System.Runtime.ExceptionServices;
using Xunit;

namespace SA.Tests;

internal static class StrictAllocation
{
    internal static long Measure(Action run)
    {
        long before = -1, after = -1;
        Exception? failure = null;
        var thread = new Thread(() =>
        {
            try
            {
                before = GC.GetAllocatedBytesForCurrentThread();
                run();
                after = GC.GetAllocatedBytesForCurrentThread();
            }
            catch (Exception error)
            {
                failure = error;
            }
        });
        thread.UnsafeStart();
        thread.Join();
        if (failure != null) ExceptionDispatchInfo.Throw(failure);
        Assert.Equal(0, before);
        return after - before;
    }
}

public class StrictAllocationTests
{
    [Fact]
    public void SingleRetainedAllocationIsDetected()
    {
        byte[]? retained = null;
        var bytes = StrictAllocation.Measure(() => retained = new byte[1]);
        Assert.True(bytes > 0);
        GC.KeepAlive(retained);
    }
}
