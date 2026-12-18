using GNN.Core;
using Xunit;

namespace GNN.Tests;

public sealed class VersionManifestServiceTests
{
    private const string OnlineManifest = """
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

    private const string PackagedSnapshot = """
        {
          "generated": "2026-11-23",
          "latestRelease": "26.3",
          "latestSnapshot": "26.4-snapshot-1",
          "versions": [
            { "id": "26.3", "type": "release", "date": "2026-09-15" }
          ]
        }
        """;

    [Fact]
    public async Task OnlineOfficialManifestIsParsedAndCached()
    {
        var (root, packagedPath, cacheDir) = CreatePaths();
        var gateway = new StubManifestGateway();
        gateway.Results[VersionManifestService.OfficialManifestUrl] = OnlineManifest;
        var service = new VersionManifestService(gateway);

        var result = await service.LoadAsync("official", packagedPath, cacheDir);

        Assert.Equal(VersionManifestService.SourceOnlineOfficial, result.Source);
        Assert.Equal("official", result.RequestedSource);
        Assert.Equal(2, result.Manifest.Versions.Count);
        Assert.Equal("https://example.test/version/1.21.11.json", result.Manifest.Versions[0].Url);
        var cachePath = Path.Combine(cacheDir, "manifest-official.json");
        Assert.True(File.Exists(cachePath));
        Assert.Contains("version/1.21.11.json", File.ReadAllText(cachePath));
    }

    [Fact]
    public async Task AutoModeTriesOfficialThenBmclapiWhenOfficialFails()
    {
        var (_, packagedPath, cacheDir) = CreatePaths();
        var gateway = new StubManifestGateway();
        gateway.Errors[VersionManifestService.OfficialManifestUrl] = new HttpRequestException("official offline");
        gateway.Results[VersionManifestService.BmclapiManifestUrl] = OnlineManifest;
        var service = new VersionManifestService(gateway);

        var result = await service.LoadAsync("auto", packagedPath, cacheDir);

        Assert.Equal(VersionManifestService.SourceOnlineBmclapi, result.Source);
        Assert.Equal("auto", result.RequestedSource);
        Assert.Equal(2, gateway.Urls.Count);
        Assert.Equal(VersionManifestService.OfficialManifestUrl, gateway.Urls[0]);
        Assert.Equal(VersionManifestService.BmclapiManifestUrl, gateway.Urls[1]);
    }

    [Fact]
    public async Task OnlineFailureFallsBackToCachedSnapshot()
    {
        var (_, packagedPath, cacheDir) = CreatePaths();
        Directory.CreateDirectory(cacheDir);
        var cached = GameVersions.Parse(PackagedSnapshot);
        File.WriteAllText(Path.Combine(cacheDir, "manifest-official.json"), GameVersions.ToSnapshotJson(cached));
        var gateway = new StubManifestGateway();
        gateway.Errors[VersionManifestService.OfficialManifestUrl] = new HttpRequestException("official offline");
        var service = new VersionManifestService(gateway);

        var result = await service.LoadAsync("official", packagedPath, cacheDir);

        Assert.Equal(VersionManifestService.SourceCacheOfficial, result.Source);
        Assert.Equal("official", result.RequestedSource);
        Assert.Single(result.Manifest.Versions);
        Assert.Equal("26.3", result.Manifest.Versions[0].Id);
    }

    [Fact]
    public async Task OnlineAndCacheFailureFallsBackToPackagedSnapshot()
    {
        var (_, packagedPath, cacheDir) = CreatePaths();
        File.WriteAllText(packagedPath, PackagedSnapshot);
        var gateway = new StubManifestGateway();
        gateway.Errors[VersionManifestService.OfficialManifestUrl] = new HttpRequestException("official offline");
        var service = new VersionManifestService(gateway);

        var result = await service.LoadAsync("official", packagedPath, cacheDir);

        Assert.Equal(VersionManifestService.SourceLocalSnapshot, result.Source);
        Assert.Equal("official", result.RequestedSource);
        Assert.Single(result.Manifest.Versions);
        Assert.Contains("内置快照", result.Detail, StringComparison.OrdinalIgnoreCase);
    }

    private static (string Root, string PackagedPath, string CacheDir) CreatePaths()
    {
        var root = Path.Combine(Path.GetTempPath(), "gnn-manifest-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        return (root, Path.Combine(root, "versions.json"), Path.Combine(root, "cache"));
    }

    private sealed class StubManifestGateway : IManifestHttpGateway
    {
        public Dictionary<string, string> Results { get; } = new(StringComparer.OrdinalIgnoreCase);

        public Dictionary<string, Exception> Errors { get; } = new(StringComparer.OrdinalIgnoreCase);

        public List<string> Urls { get; } = new();

        public Task<string> GetStringAsync(string url, CancellationToken cancellationToken)
        {
            Urls.Add(url);
            if (Errors.TryGetValue(url, out var error))
            {
                throw error;
            }

            return Task.FromResult(Results[url]);
        }
    }
}
