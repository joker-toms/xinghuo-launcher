using GNN.Core;
using Xunit;

namespace GNN.Tests;

public class JavaRulesTests
{
    [Theory]
    [InlineData("1.16.5", "release", "2021-01-15", 8)]
    [InlineData("1.17.1", "release", "2021-07-06", 16)]
    [InlineData("1.18.2", "release", "2022-02-28", 17)]
    [InlineData("1.20.4", "release", "2023-12-07", 17)]
    [InlineData("1.20.5", "release", "2024-04-23", 21)]
    [InlineData("1.21.1", "release", "2024-08-08", 21)]
    [InlineData("26.3", "release", "2026-09-15", 21)]
    public void Release_MapsToRequiredJava(string id, string type, string date, int expected)
    {
        Assert.Equal(expected, JavaRules.RequiredMajor(id, type, date));
    }

    [Theory]
    [InlineData("2020-11-01", 8)]
    [InlineData("2021-08-01", 16)]
    [InlineData("2022-06-01", 17)]
    [InlineData("2024-06-01", 21)]
    [InlineData("", 21)]
    public void Snapshot_UsesReleaseDateFallback(string date, int expected)
    {
        Assert.Equal(expected, JavaRules.RequiredMajor("21w37a", "snapshot", date));
    }

    [Theory]
    [InlineData("a1.2.6", "old_alpha")]
    [InlineData("b1.7.3", "old_beta")]
    public void OldVersions_NeedJava8(string id, string type)
    {
        Assert.Equal(8, JavaRules.RequiredMajor(id, type, "2011-07-08"));
    }

    [Fact]
    public void Matches_AcceptsNewerJava()
    {
        Assert.True(JavaRules.Matches(16, 17));
        Assert.True(JavaRules.Matches(21, 21));
        Assert.False(JavaRules.Matches(21, 17));
        Assert.Equal("Java 21", JavaRules.Label(21));
    }

    [Fact]
    public void EntryOverload_UsesEntryFields()
    {
        var entry = new GameVersions.Entry("1.17.1", "release", "2021-07-06");
        Assert.Equal(16, JavaRules.RequiredMajor(entry));
    }

    [Fact]
    public void CompatibilityContractKeepsAppSelectionAndCoreWarnOnly()
    {
        var contract = JavaCompatibilityContract.Current;

        Assert.False(contract.CoreHardBlocksOnInstalledMajor);
        Assert.Contains("App", contract.AppResponsibility, StringComparison.Ordinal);
        Assert.Contains("不探测", contract.CoreResponsibility, StringComparison.Ordinal);
        Assert.Contains("尚未实现", contract.AutoInstallStatus, StringComparison.Ordinal);
    }
}
