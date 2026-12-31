using System;
using Xunit;

namespace SA.Inbetween.Tests;

public class AllocationCounterSpec
{
    [Fact]
    public void Zero_byte_checks_run_without_background_collection() =>
        Assert.Equal(false, GC.GetConfigurationVariables()["ConcurrentGC"]);
}
