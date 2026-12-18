using System.Text.RegularExpressions;
using GNN.Core;
using Xunit;

namespace GNN.Tests;

public sealed class OfflineIdentityTests
{
    [Theory]
    [InlineData(null, "Steve")]
    [InlineData("", "Steve")]
    [InlineData("   Alex   ", "Alex")]
    public void NormalizeNameFallsBackTrimsAndTruncatesToMinecraftNameLength(string? name, string expected)
    {
        Assert.Equal(expected, OfflineIdentity.NormalizeName(name));

        var longName = new string('A', 20);
        Assert.Equal(16, OfflineIdentity.NormalizeName(longName).Length);
    }

    [Fact]
    public void OfflineUuidIsStableLowercaseDashedAndCompactMatchesDashedValue()
    {
        var first = OfflineIdentity.UuidText("Alex");
        var second = OfflineIdentity.UuidText("Alex");
        var compact = OfflineIdentity.UuidCompact("Alex");

        Assert.Equal(first, second);
        Assert.Matches("^[0-9a-f]{8}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{12}$", first);
        Assert.Equal(first.Replace("-", "", StringComparison.Ordinal), compact);
        Assert.DoesNotContain("-", compact);
    }

    [Fact]
    public void DifferentOfflineNamesProduceDifferentUuids()
    {
        Assert.NotEqual(OfflineIdentity.UuidText("Alex"), OfflineIdentity.UuidText("Steve"));
    }
}
