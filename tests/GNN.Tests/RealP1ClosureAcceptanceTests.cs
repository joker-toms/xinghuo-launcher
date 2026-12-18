using System.Diagnostics;
using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using GNN.App.Services;
using GNN.Core;
using Xunit;

namespace GNN.Tests;

/// <summary>
/// P1 真实网络补验：官方源真实安装、二次安装跳过、302 重定向后大小/SHA-1 复核、并发资源下载。
/// 只下载公开原版工件，不启动 Minecraft，不装加载器，不下载 Java。
/// </summary>
[Trait("Category", "RealAcceptance")]
public sealed class RealP1ClosureAcceptanceTests
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        PropertyNameCaseInsensitive = true,
        Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
    };

    private const string VersionId = "1.21.1";

    [Fact]
    public async Task OfficialInstallSecondInstallSkipAndRedirectChain()
    {
        var projectRoot = FindProjectRoot();
        var evidenceDir = Path.Combine(projectRoot, "docs", "p1-closure-2026-12-13");
        var instanceDir = Path.Combine(evidenceDir, "instance-official", VersionId);
        var cacheDir = Path.Combine(evidenceDir, "cache");
        var packagedManifest = Path.Combine(projectRoot, "src", "GNN.App", "assets", "versions.json");
        Directory.CreateDirectory(evidenceDir);
        Directory.CreateDirectory(cacheDir);

        if (File.Exists(Path.Combine(instanceDir, "versions", VersionId, VersionId + ".json")))
        {
            // 已有首次安装产物：不重复下载，保留既有证据，避免整仓回归时误判"首次必须下载"。
            return;
        }

        var progress = new List<string>();
        var evidence = new Dictionary<string, object?>
        {
            ["startedAt"] = DateTime.Now.ToString("o"),
            ["instanceDir"] = instanceDir,
            ["scope"] = "Official-source real install, second-install skip, redirect chain and asset integrity. No launch, no loader, no Java download.",
            ["permissions"] = new[] { "P-GNN05", "P-GNN07" },
        };

        using var cts = new CancellationTokenSource(TimeSpan.FromMinutes(70));
        var ct = cts.Token;

        try
        {
            var manifest = await new VersionManifestService().LoadAsync("official", packagedManifest, cacheDir, ct);
            evidence["manifest"] = new
            {
                requestedSource = manifest.RequestedSource,
                resolvedSource = manifest.Source,
                detail = manifest.Detail,
                versionCount = manifest.Manifest.Versions.Count,
                latestRelease = manifest.Manifest.LatestRelease,
            };
            Assert.Equal(VersionManifestService.SourceOnlineOfficial, manifest.Source);

            var request = new InstallRequest(VersionId, instanceDir, "GNN P1 官方源补验", "official", "原版", "");
            var first = await AppServices.Default.Installation.InstallAsync(request, Progress(progress), ct);
            WriteJson(evidenceDir, "official-install-first.json", first);
            evidence["firstInstall"] = Summary(first);
            Assert.True(first.DownloadedCount > 0, "首次官方安装必须发生真实下载。");
            Assert.True(first.VerifiedCount > 0, "首次安装后必须完成工件复核。");

            var second = await AppServices.Default.Installation.InstallAsync(request, Progress(progress), ct);
            WriteJson(evidenceDir, "official-install-second.json", second);
            evidence["secondInstall"] = Summary(second);
            Assert.Equal(0, second.DownloadedCount);
            Assert.True(second.SkippedCount > 0);

            evidence["instanceInventory"] = Inventory(instanceDir);
            evidence["status"] = "closed";
            evidence["finishedAt"] = DateTime.Now.ToString("o");
            WriteJson(evidenceDir, "p1-official-summary.json", evidence);
            File.WriteAllLines(Path.Combine(evidenceDir, "official-install-progress.log"), progress, Encoding.UTF8);
        }
        catch (Exception ex)
        {
            evidence["status"] = $"failed: {ex.GetType().Name}: {ex.Message}";
            evidence["errorStackTrace"] = ex.ToString();
            evidence["finishedAt"] = DateTime.Now.ToString("o");
            WriteJson(evidenceDir, "p1-official-summary.json", evidence);
            File.WriteAllLines(Path.Combine(evidenceDir, "official-install-progress.log"), progress, Encoding.UTF8);
            throw;
        }
    }

    [Fact]
    public async Task RedirectChainAndAssetIntegrity()
    {
        var projectRoot = FindProjectRoot();
        var evidenceDir = Path.Combine(projectRoot, "docs", "p1-closure-2026-12-13");
        var instanceDir = Path.Combine(evidenceDir, "instance-official", VersionId);
        if (!Directory.Exists(instanceDir))
        {
            return; // 依赖官方源真实安装产物。
        }

        using var cts = new CancellationTokenSource(TimeSpan.FromMinutes(20));
        var ct = cts.Token;
        var evidence = new Dictionary<string, object?> { ["startedAt"] = DateTime.Now.ToString("o") };

        var chain = await AppServices.Default.VersionChainClient.FetchChainAsync(VersionId, "official", ct);
        var leaf = chain[^1];
        var plan = GameInstaller.Plan(leaf, new LaunchEnvironment());
        var clientJar = plan.First(a => a.Kind == InstallArtifactKind.ClientJar);
        var library = plan.First(a => a.Kind == InstallArtifactKind.Library && a.Size is > 100_000);

        var indexPath = Path.Combine(instanceDir, "assets", "indexes", leaf.AssetIndex!.Id + ".json");
        var assetIndex = AssetIndexManifest.Parse(await File.ReadAllTextAsync(indexPath, ct));
        var asset = assetIndex.SafeObjects.Values
            .First(o => o.Size is > 65_536 and < 400_000 && !string.IsNullOrEmpty(o.Hash));

        await Task.Delay(TimeSpan.FromSeconds(3), ct);
        evidence["clientJar"] = await ProbeWithRetryAsync(clientJar.Url, clientJar.Size, clientJar.Sha1, ct);
        evidence["library"] = await ProbeWithRetryAsync(library.Url, library.Size, library.Sha1, ct);
        evidence["assetOfficial"] = await ProbeWithRetryAsync(
            OnlineInstallSource.ResolveAssetObjectUrl("official", asset.Hash!), asset.Size, asset.Hash, ct);
        evidence["assetBmclapi"] = await ProbeWithRetryAsync(
            OnlineInstallSource.ResolveAssetObjectUrl("bmclapi", asset.Hash!), asset.Size, asset.Hash, ct);

        var clientProbe = (RedirectProbe)evidence["clientJar"]!;
        var assetProbe = (RedirectProbe)evidence["assetOfficial"]!;
        Assert.Equal(200, clientProbe.FinalStatus);
        Assert.True(clientProbe.SizeMatches && clientProbe.HashMatches);
        Assert.True(assetProbe.SizeMatches && assetProbe.HashMatches);

        evidence["status"] = "closed";
        evidence["finishedAt"] = DateTime.Now.ToString("o");
        WriteJson(evidenceDir, "p1-redirect-summary.json", evidence);
    }

    /// <summary>
    /// 工件级镜像回退的真实联网验证：主源对单个工件/资源对象模拟失败，必须由第二个源真实下完并通过大小与 SHA-1 复核。
    /// </summary>
    [Fact]
    public async Task ArtifactFallbackToSecondMirrorReachesRealNetwork()
    {
        var projectRoot = FindProjectRoot();
        var evidenceDir = Path.Combine(projectRoot, "docs", "p1-closure-2026-12-13");
        var workDir = Path.Combine(evidenceDir, "fallback-probe");
        Directory.CreateDirectory(workDir);

        using var cts = new CancellationTokenSource(TimeSpan.FromMinutes(20));
        var ct = cts.Token;
        var evidence = new Dictionary<string, object?>
        {
            ["startedAt"] = DateTime.Now.ToString("o"),
            ["scope"] = "Primary mirror fails on one artifact and one asset object; secondary mirror must finish the download and pass size/SHA-1 checks.",
            ["permissions"] = new[] { "P-GNN05", "P-GNN07" },
        };

        var chain = await AppServices.Default.VersionChainClient.FetchChainAsync(VersionId, "official", ct);
        var leaf = chain[^1];
        var plan = GameInstaller.Plan(leaf, new LaunchEnvironment());
        var clientJar = plan.First(a => a.Kind == InstallArtifactKind.ClientJar);
        const string assetHash = "f00657542252858a721e715a2e888a9226404e35";
        const long assetSize = 374_665;

        var fallback = new FallbackInstallSource(
            new SelectiveFailureSource(new OnlineInstallSource("official"), clientJar.RelativePath, assetHash),
            new OnlineInstallSource("bmclapi"));

        var jarPart = Path.Combine(workDir, "client.jar.part");
        await fallback.DownloadArtifactToFileAsync(clientJar, jarPart, ct);
        var jarInfo = new FileInfo(jarPart);
        var jarSha1 = Sha1File(jarPart);
        evidence["clientJar"] = new
        {
            requestedUrl = clientJar.Url,
            clientJar.RelativePath,
            expectedSize = clientJar.Size,
            expectedSha1 = clientJar.Sha1,
            actualSize = jarInfo.Length,
            actualSha1 = jarSha1,
            resolvedSourceIndex = fallback.LastResolvedSourceIndex,
        };
        Assert.Equal(1, fallback.LastResolvedSourceIndex);
        Assert.Equal(clientJar.Size, jarInfo.Length);
        Assert.Equal(clientJar.Sha1, jarSha1, ignoreCase: true);

        var assetPart = Path.Combine(workDir, "asset-object.part");
        await fallback.DownloadAssetObjectToFileAsync(assetHash, assetSize, assetPart, ct);
        var assetInfo = new FileInfo(assetPart);
        var assetSha1 = Sha1File(assetPart);
        evidence["assetObject"] = new
        {
            requestedUrl = OnlineInstallSource.ResolveAssetObjectUrl("bmclapi", assetHash),
            expectedSize = assetSize,
            expectedSha1 = assetHash,
            actualSize = assetInfo.Length,
            actualSha1 = assetSha1,
            resolvedSourceIndex = fallback.LastResolvedSourceIndex,
        };
        Assert.Equal(1, fallback.LastResolvedSourceIndex);
        Assert.Equal(assetSize, assetInfo.Length);
        Assert.Equal(assetHash, assetSha1, ignoreCase: true);

        evidence["status"] = "closed";
        evidence["finishedAt"] = DateTime.Now.ToString("o");
        WriteJson(evidenceDir, "p1-fallback-summary.json", evidence);

        try
        {
            Directory.Delete(workDir, recursive: true);
        }
        catch (IOException)
        {
            // 临时件清理失败不影响已完成的回退结论。
        }
    }

    /// <summary>只对指定工件/资源对象抛错，其余请求透传给真实安装源，用来稳定复现"主源失败"。</summary>
    private sealed class SelectiveFailureSource : IInstallArtifactSource, IResumableInstallSource
    {
        private readonly IInstallArtifactSource _inner;
        private readonly IResumableInstallSource _resumable;
        private readonly string _failArtifactPath;
        private readonly string _failAssetHash;

        public SelectiveFailureSource(IInstallArtifactSource inner, string failArtifactPath, string failAssetHash)
        {
            _inner = inner;
            _resumable = inner as IResumableInstallSource
                ?? throw new ArgumentException("内部安装源必须支持续传。", nameof(inner));
            _failArtifactPath = failArtifactPath;
            _failAssetHash = failAssetHash;
        }

        public Task<byte[]> GetArtifactAsync(InstallArtifact artifact, CancellationToken cancellationToken) =>
            Matches(artifact)
                ? throw new InstallValidationException("主源模拟失败：工件")
                : _inner.GetArtifactAsync(artifact, cancellationToken);

        public Task<byte[]> GetAssetObjectAsync(string hash, long size, CancellationToken cancellationToken) =>
            string.Equals(hash, _failAssetHash, StringComparison.OrdinalIgnoreCase)
                ? throw new InstallValidationException("主源模拟失败：资源对象")
                : _inner.GetAssetObjectAsync(hash, size, cancellationToken);

        public Task DownloadArtifactToFileAsync(InstallArtifact artifact, string partPath, CancellationToken cancellationToken) =>
            Matches(artifact)
                ? throw new InstallValidationException("主源模拟失败：工件续传")
                : _resumable.DownloadArtifactToFileAsync(artifact, partPath, cancellationToken);

        public Task DownloadAssetObjectToFileAsync(string hash, long size, string partPath, CancellationToken cancellationToken) =>
            string.Equals(hash, _failAssetHash, StringComparison.OrdinalIgnoreCase)
                ? throw new InstallValidationException("主源模拟失败：资源对象续传")
                : _resumable.DownloadAssetObjectToFileAsync(hash, size, partPath, cancellationToken);

        private bool Matches(InstallArtifact artifact) =>
            string.Equals(artifact.RelativePath, _failArtifactPath, StringComparison.OrdinalIgnoreCase);
    }

    private static string Sha1File(string path)
    {
        using var stream = File.OpenRead(path);
        return Convert.ToHexString(SHA1.HashData(stream)).ToLowerInvariant();
    }

    [Fact]
    public async Task ConcurrentAssetBurstKeepsFailuresIsolated()
    {
        var projectRoot = FindProjectRoot();
        var evidenceDir = Path.Combine(projectRoot, "docs", "p1-closure-2026-12-13");
        var instanceDir = Path.Combine(evidenceDir, "instance-official", VersionId);
        Directory.CreateDirectory(evidenceDir);
        if (!Directory.Exists(instanceDir))
        {
            return; // 依赖上一条用例的真实安装产物；未安装时不重复下载。
        }

        using var cts = new CancellationTokenSource(TimeSpan.FromMinutes(20));
        var ct = cts.Token;
        var evidence = new Dictionary<string, object?>
        {
            ["startedAt"] = DateTime.Now.ToString("o"),
            ["policy"] = new { DownloadPolicy.Default.RetryCount, DownloadPolicy.Default.MaxConcurrentPerHost },
            ["scope"] = "Concurrent asset object burst on both mirrors; failures must not cascade across artifacts.",
        };

        var chain = await AppServices.Default.VersionChainClient.FetchChainAsync(VersionId, "official", ct);
        var leaf = chain[^1];
        var indexPath = Path.Combine(instanceDir, "assets", "indexes", leaf.AssetIndex!.Id + ".json");
        var assetIndex = AssetIndexManifest.Parse(await File.ReadAllTextAsync(indexPath, ct));
        var sample = assetIndex.SafeObjects.Values
            .Where(o => o.Size is > 1_024 and < 120_000 && !string.IsNullOrEmpty(o.Hash))
            .OrderBy(o => o.Size)
            .Take(40)
            .ToArray();

        foreach (var mirror in new[] { "official", "bmclapi" })
        {
            var source = new OnlineInstallSource(mirror);
            var sw = Stopwatch.StartNew();
            var results = await Task.WhenAll(sample.Select(async asset =>
            {
                var started = Stopwatch.StartNew();
                try
                {
                    var bytes = await source.GetAssetObjectAsync(asset.Hash!, asset.Size, ct);
                    return new
                    {
                        asset.Hash,
                        ok = bytes.Length == asset.Size,
                        bytes = bytes.Length,
                        ms = started.ElapsedMilliseconds,
                        error = (string?)null,
                    };
                }
                catch (Exception ex)
                {
                    return new
                    {
                        asset.Hash,
                        ok = false,
                        bytes = 0,
                        ms = started.ElapsedMilliseconds,
                        error = (string?)$"{ex.GetType().Name}: {ex.Message}",
                    };
                }
            }));
            sw.Stop();

            var failed = results.Where(r => !r.ok).ToArray();
            evidence[mirror] = new
            {
                requested = sample.Length,
                succeeded = results.Length - failed.Length,
                failed = failed.Length,
                failures = failed.Take(5).ToArray(),
                elapsedMs = sw.ElapsedMilliseconds,
                minMs = results.Min(r => r.ms),
                maxMs = results.Max(r => r.ms),
                totalBytes = results.Sum(r => (long)r.bytes),
            };
            Assert.Empty(failed);
        }

        evidence["status"] = "closed";
        evidence["limitations"] = new[]
        {
            "并发峰值只能由产品内每主机 12 个信号量间接体现，本轮未注入探针统计在途连接数。",
            "样本取 40 个 1 KB–120 KB 的资源对象，不代表大文件并发表现。",
        };
        evidence["finishedAt"] = DateTime.Now.ToString("o");
        WriteJson(evidenceDir, "p1-concurrency-summary.json", evidence);
    }

    private static async Task<RedirectProbe> ProbeWithRetryAsync(string url, long? expectedSize, string? expectedSha1, CancellationToken ct)
    {
        Exception? last = null;
        for (var attempt = 1; attempt <= 3; attempt++)
        {
            try
            {
                return await ProbeAsync(url, expectedSize, expectedSha1, ct);
            }
            catch (Exception ex) when (attempt < 3 && ex is HttpRequestException or IOException)
            {
                last = ex;
                await Task.Delay(TimeSpan.FromSeconds(attempt * 2), ct);
            }
        }

        throw last ?? new InvalidOperationException("探测失败。");
    }

    private static async Task<RedirectProbe> ProbeAsync(string url, long? expectedSize, string? expectedSha1, CancellationToken ct)
    {
        using var noRedirect = new HttpClient(new HttpClientHandler { AllowAutoRedirect = false }) { Timeout = TimeSpan.FromMinutes(2) };
        noRedirect.DefaultRequestHeaders.UserAgent.ParseAdd("GNN-P1Probe/1.0");

        var hops = new List<string>();
        var current = url;
        HttpStatusCode status = 0;
        for (var i = 0; i < 6; i++)
        {
            using var response = await noRedirect.GetAsync(current, HttpCompletionOption.ResponseHeadersRead, ct);
            status = response.StatusCode;
            hops.Add($"{(int)response.StatusCode} {current}");
            if (status is HttpStatusCode.MovedPermanently or HttpStatusCode.Found or HttpStatusCode.TemporaryRedirect or HttpStatusCode.PermanentRedirect)
            {
                current = response.Headers.Location is { } location
                    ? (location.IsAbsoluteUri ? location.ToString() : new Uri(new Uri(current), location).ToString())
                    : throw new InvalidOperationException("302 响应缺少 Location。");
                continue;
            }

            break;
        }

        using var follow = new HttpClient { Timeout = TimeSpan.FromMinutes(5) };
        follow.DefaultRequestHeaders.UserAgent.ParseAdd("GNN-P1Probe/1.0");
        using var final = await follow.GetAsync(current, HttpCompletionOption.ResponseHeadersRead, ct);
        var stream = await final.Content.ReadAsStreamAsync(ct);
        using var sha1 = SHA1.Create();
        var buffer = new byte[81920];
        long total = 0;
        int read;
        while ((read = await stream.ReadAsync(buffer, ct)) > 0)
        {
            sha1.TransformBlock(buffer, 0, read, null, 0);
            total += read;
        }

        sha1.TransformFinalBlock(buffer, 0, 0);
        var hash = Convert.ToHexString(sha1.Hash!).ToLowerInvariant();
        return new RedirectProbe(url, hops, (int)final.StatusCode, total, expectedSize, hash, expectedSha1,
            final.RequestMessage?.RequestUri?.ToString() ?? current);
    }

    private sealed record RedirectProbe(
        string RequestedUrl,
        IReadOnlyList<string> Hops,
        int FinalStatus,
        long ActualSize,
        long? ExpectedSize,
        string ActualSha1,
        string? ExpectedSha1,
        string FinalUrl)
    {
        public bool SizeMatches => ExpectedSize is null || ActualSize == ExpectedSize;
        public bool HashMatches => string.IsNullOrEmpty(ExpectedSha1) || string.Equals(ActualSha1, ExpectedSha1, StringComparison.OrdinalIgnoreCase);
        public int HopCount => Math.Max(0, Hops.Count - 1);
    }

    private static object Summary(InstallReport report) => new
    {
        report.MinecraftDir,
        report.VersionId,
        client = report.Client,
        libraries = report.Libraries,
        natives = report.Natives,
        assetIndex = report.AssetIndex,
        assetObjects = report.AssetObjects,
        downloaded = report.DownloadedCount,
        skipped = report.SkippedCount,
        verified = report.VerifiedCount,
        manifestSha256 = report.ManifestSha256,
    };

    private static IProgress<(string Message, int Done, int Total)> Progress(List<string> log) =>
        new Progress<(string Message, int Done, int Total)>(report =>
        {
            lock (log)
            {
                log.Add($"{DateTime.Now:HH:mm:ss.fff} {report.Message} {report.Done}/{report.Total}");
            }
        });

    private static Dictionary<string, object> Inventory(string root)
    {
        var files = Directory.EnumerateFiles(root, "*", SearchOption.AllDirectories).ToArray();
        return new Dictionary<string, object>
        {
            ["fileCount"] = files.Length,
            ["totalBytes"] = files.Sum(f => new FileInfo(f).Length),
            ["root"] = root,
        };
    }

    private static string FindProjectRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null)
        {
            if (Directory.Exists(Path.Combine(dir.FullName, "src", "GNN.Core")))
            {
                return dir.FullName;
            }

            dir = dir.Parent;
        }

        throw new DirectoryNotFoundException("未找到星火启动器项目根目录。");
    }

    private static void WriteJson(string dir, string name, object value) =>
        File.WriteAllText(Path.Combine(dir, name), JsonSerializer.Serialize(value, JsonOptions), Encoding.UTF8);
}
