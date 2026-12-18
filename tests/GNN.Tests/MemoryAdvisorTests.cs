using GNN.Core;
using Xunit;

namespace GNN.Tests;

public sealed class MemoryAdvisorTests
{
    [Theory]
    [InlineData(16384, 8192)]
    [InlineData(32768, 8192)]
    [InlineData(6000, 2560)]
    [InlineData(2048, 2048)]
    [InlineData(0, 4096)]
    public void AutoMb_HalvesAndClamps(int totalMb, int expected)
    {
        Assert.Equal(expected, MemoryAdvisor.AutoMb(totalMb));
    }

    [Theory]
    [InlineData(900, 1024)]
    [InlineData(3072, 3072)]
    [InlineData(3300, 3072)]
    [InlineData(40000, 32768)]
    public void ClampCustom_BoundsAndRounds(int input, int expected)
    {
        Assert.Equal(expected, MemoryAdvisor.ClampCustom(input));
    }
}
