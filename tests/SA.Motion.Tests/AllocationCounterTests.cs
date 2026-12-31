using Xunit;

namespace SA.Motion.Tests;

public class AllocationCounterTests
{
    [Fact]
    public void ZeroByteChecksRunWithoutBackgroundCollection()
        => Assert.Equal(false, GC.GetConfigurationVariables()["ConcurrentGC"]);
}
