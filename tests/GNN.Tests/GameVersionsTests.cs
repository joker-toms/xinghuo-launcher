using GNN.Core;
using Xunit;

namespace GNN.Tests;

public class GameVersionsTests
{
    private const string Sample = """
        {
          "generated": "2026-11-23",
          "latestRelease": "26.3",
          "latestSnapshot": "26.4-snapshot-1",
          "versions": [
            { "id": "26.3", "type": "release", "date": "2026-09-15" },
            { "id": "26.4-snapshot-1", "type": "snapshot", "date": "2026-11-20" },
            { "id": "1.20.1", "type": "release", "date": "2023-06-12" },
            { "id": "a1.2.6", "type": "old_alpha", "date": "2010-12-03" },
            { "id": "b1.7.3", "type": "old_beta", "date": "2011-07-08" }
          ]
        }
        """;

    [Fact]
    public void Parse_KeepsOrderAndLatestPointers()
    {
        var manifest = GameVersions.Parse(Sample);

        Assert.Equal(5, manifest.Versions.Count);
        Assert.Equal("26.3", manifest.Versions[0].Id);
        Assert.Equal("2026-11-23", manifest.Generated);
        Assert.Equal("26.3", manifest.LatestRelease);
        Assert.Equal("26.4-snapshot-1", manifest.LatestSnapshot);
        Assert.Equal("release", manifest.TypeOf("1.20.1"));
    }

    [Fact]
    public void Parse_GarbageReturnsEmptyWithoutThrowing()
    {
        Assert.Empty(GameVersions.Parse("{ not json").Versions);
        Assert.Empty(GameVersions.Parse("").Versions);
    }

    [Fact]
    public void Filter_ByReleaseTypeOnly()
    {
        var manifest = GameVersions.Parse(Sample);
        var list = GameVersions.Filter(manifest, new[] { "release" }, null);

        Assert.Equal(2, list.Count);
        Assert.All(list, v => Assert.Equal("release", v.Type));
    }

    [Fact]
    public void Filter_OldGroupCoversAlphaAndBeta()
    {
        var manifest = GameVersions.Parse(Sample);
        var list = GameVersions.Filter(manifest, new[] { "old" }, null);

        Assert.Equal(2, list.Count);
        Assert.Contains(list, v => v.Type == "old_alpha");
        Assert.Contains(list, v => v.Type == "old_beta");
    }

    [Fact]
    public void Filter_CombinesTypesAndKeyword()
    {
        var manifest = GameVersions.Parse(Sample);

        var both = GameVersions.Filter(manifest, new[] { "release", "snapshot" }, "26.");
        Assert.Equal(2, both.Count);

        var keyword = GameVersions.Filter(manifest, Array.Empty<string>(), " 26.3 ");
        Assert.Single(keyword);
        Assert.Equal("26.3", keyword[0].Id);
    }

    [Fact]
    public void ParseOnlineManifest_KeepsLatestPointersVersionUrlAndReleaseTime()
    {
        const string online = """
            {
              "latest": { "release": "1.21.11", "snapshot": "26.4-snapshot-1" },
              "versions": [
                {
                  "id": "1.21.11",
                  "type": "release",
                  "url": "https://example.test/version/1.21.11.json",
                  "releaseTime": "2025-12-09T00:00:00Z"
                },
                {
                  "id": "26.4-snapshot-1",
                  "type": "snapshot",
                  "url": "https://example.test/version/26.4.json",
                  "time": "2026-11-20T00:00:00Z"
                }
              ]
            }
            """;

        var manifest = GameVersions.ParseOnlineManifest(online);

        Assert.Equal("1.21.11", manifest.LatestRelease);
        Assert.Equal("26.4-snapshot-1", manifest.LatestSnapshot);
        Assert.Equal(2, manifest.Versions.Count);
        Assert.Equal("https://example.test/version/1.21.11.json", manifest.Versions[0].Url);
        Assert.Equal("2025-12-09T00:00:00Z", manifest.Versions[0].Date);
        Assert.Equal("2026-11-20T00:00:00Z", manifest.Versions[1].Date);
    }

    [Fact]
    public void TypeLabel_MapsEveryTypeToReadableName()
    {
        Assert.Equal("正式版", GameVersions.TypeLabel("release"));
        Assert.Equal("快照", GameVersions.TypeLabel("snapshot"));
        Assert.Equal("远古 Alpha", GameVersions.TypeLabel("old_alpha"));
        Assert.Equal("远古 Beta", GameVersions.TypeLabel("old_beta"));
    }

    [Fact]
    public void GroupOf_UnknownTypeFallsInOtherBucket()
    {
        Assert.Equal("old", GameVersions.GroupOf("old_beta"));
        Assert.Equal("other", GameVersions.GroupOf("weird"));
    }
}
