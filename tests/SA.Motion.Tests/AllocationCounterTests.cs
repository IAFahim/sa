using Xunit;

namespace SA.Motion.Tests;

public class AllocationCounterTests
{
    [Fact]
    public void ZeroByteChecksRunWithoutBackgroundCollection()
    {
        Assert.True(AppContext.TryGetSwitch("System.GC.Concurrent", out var concurrent));
        Assert.False(concurrent);
    }
}
