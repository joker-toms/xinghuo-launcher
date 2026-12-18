using GNN.Core;
using Xunit;

namespace GNN.Tests;

/// <summary>资源库版本下拉的数据来源：正式版清单解析与兜底顺序。</summary>
public sealed class GameVersionCatalogTests
{
    [Fact]
    public void ParseReleaseVersions_OnlyKeepsRelease()
    {
        const string json = """
        [
          {"version":"1.21.4","version_type":"release","date":"2024-12-03T10:12:57Z"},
          {"version":"25w02a","version_type":"snapshot","date":"2025-01-08T12:00:00Z"},
          {"version":"b1.7.3","version_type":"old_beta","date":"2011-07-08T00:00:00Z"},
          {"version":"1.21.3","version_type":"release","date":"2024-10-23T11:00:00Z"}
        ]
        """;

        var versions = GameVersionCatalog.ParseReleaseVersions(json);

        Assert.Equal(new[] { "1.21.4", "1.21.3" }, versions);
    }

    [Fact]
    public void ParseReleaseVersions_OrdersNewestFirstByDate()
    {
        const string json = """
        [
          {"version":"1.20.1","version_type":"release","date":"2023-06-12T00:00:00Z"},
          {"version":"1.21.1","version_type":"release","date":"2024-08-08T00:00:00Z"},
          {"version":"1.20.4","version_type":"release","date":"2023-12-07T00:00:00Z"}
        ]
        """;

        Assert.Equal(new[] { "1.21.1", "1.20.4", "1.20.1" }, GameVersionCatalog.ParseReleaseVersions(json));
    }

    [Fact]
    public void ParseReleaseVersions_DropsDuplicatesAndBrokenPayload()
    {
        const string duplicated = """
        [
          {"version":"1.20.1","version_type":"release","date":"2023-06-12T00:00:00Z"},
          {"version":"1.20.1","version_type":"release","date":"2023-06-12T00:00:00Z"}
        ]
        """;

        Assert.Single(GameVersionCatalog.ParseReleaseVersions(duplicated));
        Assert.Empty(GameVersionCatalog.ParseReleaseVersions("not-json"));
        Assert.Empty(GameVersionCatalog.ParseReleaseVersions("[]"));
    }

    [Fact]
    public void Fallback_CoversAllReleaseVersionsNewestFirst()
    {
        var versions = GameVersionCatalog.Fallback;

        Assert.True(versions.Count > 80);
        Assert.Contains("1.20.1", versions);
        Assert.Contains("1.12.2", versions);
        Assert.Contains("1.7.10", versions);
        Assert.DoesNotContain(versions, version => version.Contains("w", StringComparison.OrdinalIgnoreCase));
        Assert.DoesNotContain(versions, version => version.StartsWith("b1.", StringComparison.OrdinalIgnoreCase));
        Assert.Equal(versions.Count, versions.Distinct(StringComparer.OrdinalIgnoreCase).Count());
    }
}