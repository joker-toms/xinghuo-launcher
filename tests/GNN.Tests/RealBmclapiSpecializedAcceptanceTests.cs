using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using GNN.App.Services;
using GNN.Core;
using Xunit;

namespace GNN.Tests;

/// <summary>
/// BMCLAPI 专项真实联网验收：只做 install-only 完整安装、二次安装跳过、部分 .part 续传和清单级官方失败→BMCLAPI 回退取证。
/// 不启动 Minecraft，不执行 Microsoft OAuth，不安装加载器或 Java 运行时。
/// </summary>
[Trait("Category", "RealAcceptance")]
public sealed class RealBmclapiSpecializedAcceptanceTests
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        PropertyNameCaseInsensitive = true,
        Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
    };

    [Fact]
    public async Task BmclapiFullInstallSecondInstallSkipResumeAndManifestFailover()
    {
        var startedAt = DateTime.Now;
        var projectRoot = FindProjectRoot();
        var evidenceDir = Path.Combine(projectRoot, "docs", "acceptance-bmclapi-2026-12-04");
        var instanceDir = Path.Combine(evidenceDir, "instance", "1.21.1");
        var cacheDir = Path.Combine(evidenceDir, "cache");
        var packagedManifest = Path.Combine(projectRoot, "src", "GNN.App", "assets", "versions.json");
        var progress = new List<string>();
        var evidence = new Dictionary<string, object?>
        {
            ["startedAt"] = startedAt.ToString("o"),
            ["evidenceDir"] = evidenceDir,
            ["instanceDir"] = instanceDir,
            ["scope"] = "Install-only real BMCLAPI acceptance. No Minecraft launch, no Microsoft OAuth, no loader install, no Java auto-install.",
            ["permissions"] = new Dictionary<string, string>
            {
                ["P-GNN05"] = "Download public game artifacts, libraries, assets and missing prerequisites to launcher private/test temp directories; official source preferred and BMCLAPI fallback.",
                ["P-GNN06"] = "Not consumed: this test does not install or uninstall a packaged launcher build.",
            },
        };

        try
        {
            // 保留上次中断留下的 instance/cache/.part，使外部取消后的重跑走产品续传与已验证跳过路径。
            Directory.CreateDirectory(evidenceDir);
            Directory.CreateDirectory(instanceDir);
            Directory.CreateDirectory(cacheDir);

            using var cts = new CancellationTokenSource(TimeSpan.FromMinutes(60));
            var ct = cts.Token;

            // 1) 清单级回退：官方清单地址在验收桩中受控失败，BMCLAPI 清单走真实网络。
            var controlledGateway = new ControlledOfficialFailureGateway();
            var manifestService = new VersionManifestService(controlledGateway);
            var manifest = await manifestService.LoadAsync("auto", packagedManifest, cacheDir, ct);
            evidence["manifestFailover"] = new
            {
                requestedSource = manifest.RequestedSource,
                resolvedSource = manifest.Source,
                detail = manifest.Detail,
                officialGatewayBehavior = "controlled HttpRequestException: official manifest failure injected by acceptance harness",
                bmclapiNetwork = "real",
                latestRelease = manifest.Manifest.LatestRelease,
                latestSnapshot = manifest.Manifest.LatestSnapshot,
                versionCount = manifest.Manifest.Versions.Count,
                selectedVersion = manifest.Manifest.Versions.FirstOrDefault(v => v.Id == "1.21.1"),
            };
            Assert.Equal(VersionManifestService.SourceOnlineBmclapi, manifest.Source);
            Assert.True(manifest.Manifest.Versions.Count > 0);

            var request = new InstallRequest(
                "1.21.1",
                instanceDir,
                "GNN BMCLAPI 专项验收",
                "bmclapi",
                "原版",
                "");

            // 2) 第一次完整真实安装。
            var firstReport = await AppServices.Default.Installation.InstallAsync(request, Progress(progress), ct);
            evidence["firstInstall"] = firstReport;
            WriteJson(evidenceDir, "install-report-first.json", firstReport);
            Assert.True(firstReport.VerifiedCount > 0);

            // 3) 第二次安装：已验证文件应跳过，不补下载。
            var secondReport = await AppServices.Default.Installation.InstallAsync(request, Progress(progress), ct);
            evidence["secondInstall"] = secondReport;
            WriteJson(evidenceDir, "install-report-second.json", secondReport);
            Assert.Equal(0, secondReport.DownloadedCount);

            // 4) 续传取证：预选一个库/natives 和一个资源对象，删除目标并只写入远程文件前缀 .part，再由产品安装流程续传完成。
            var chain = await AppServices.Default.VersionChainClient.FetchChainAsync("1.21.1", "bmclapi", ct);
            var leaf = chain[^1];
            var plan = GameInstaller.Plan(leaf, new LaunchEnvironment());
            var library = plan.FirstOrDefault(a =>
                (a.Kind == InstallArtifactKind.Library || a.Kind == InstallArtifactKind.NativeLibrary) &&
                !string.IsNullOrEmpty(a.Sha1) &&
                a.Size is > 4096 and < 1_500_000)
                ?? throw new InvalidOperationException("未找到适合续传探测的库/natives 工件。");

            var indexPath = Path.Combine(instanceDir, "assets", "indexes", leaf.AssetIndex!.Id + ".json");
            var assetIndex = AssetIndexManifest.Parse(await File.ReadAllTextAsync(indexPath, ct));
            var asset = assetIndex.SafeObjects.Values.FirstOrDefault(o => o.Size is > 4096 and < 1_500_000 && !string.IsNullOrEmpty(o.Hash))
                ?? throw new InvalidOperationException("未找到适合续传探测的资源对象。");
            var assetArtifact = new InstallArtifact(
                asset.RelativePath,
                OnlineInstallSource.ResolveAssetObjectUrl("bmclapi", asset.Hash),
                asset.Hash,
                asset.Size,
                InstallArtifactKind.AssetObject);

            var libraryResume = await PreseedPartAsync(library, instanceDir, ct);
            var assetResume = await PreseedPartAsync(assetArtifact, instanceDir, ct);

            var resumeReport = await AppServices.Default.Installation.InstallAsync(request, Progress(progress), ct);
            evidence["resumeInstall"] = resumeReport;
            WriteJson(evidenceDir, "install-report-resume.json", resumeReport);

            Assert.False(File.Exists(libraryResume.PartPath), "库工件续传后不应残留 .part。");
            Assert.False(File.Exists(assetResume.PartPath), "资源对象续传后不应残留 .part。");
            Assert.Equal(library.Sha1, Sha1Hex(libraryResume.TargetPath));
            Assert.Equal(asset.Hash, Sha1Hex(assetResume.TargetPath));
            Assert.True(resumeReport.Libraries.Downloaded + resumeReport.Natives.Downloaded >= 1);
            Assert.True(resumeReport.AssetObjects.Downloaded >= 1);

            evidence["resumeArtifacts"] = new
            {
                library = new
                {
                    library.RelativePath,
                    library.Sha1,
                    library.Size,
                    libraryResume.PartPath,
                    libraryResume.PreseedBytes,
                    libraryResume.RangeStatus,
                    finalHash = Sha1Hex(libraryResume.TargetPath),
                    partLeft = File.Exists(libraryResume.PartPath),
                },
                asset = new
                {
                    assetArtifact.RelativePath,
                    assetArtifact.Sha1,
                    assetArtifact.Size,
                    assetResume.PartPath,
                    assetResume.PreseedBytes,
                    assetResume.RangeStatus,
                    finalHash = Sha1Hex(assetResume.TargetPath),
                    partLeft = File.Exists(assetResume.PartPath),
                },
            };

            var inventory = Inventory(instanceDir);
            evidence["instanceInventory"] = inventory;
            evidence["limitations"] = new[]
            {
                "本次为受控官方清单失败下的 BMCLAPI 清单回退；未在真实网络中触发官方清单/工件宕机。",
                "InstallWorkflowService 按请求镜像创建单一安装源；工件下载失败后当前源码未实现自动切换到另一镜像的工件级回退。",
                "未启动 Minecraft；当前 PC 不验收主菜单启动。",
                "续传证明基于产品 .part + Range 接缝、前缀 .part、最终大小/SHA-1 和无 .part 残留；本次未抓取产品内部 HTTP 响应体以单独区分追加写与覆盖写。",
            };

            evidence["status"] = "closed-with-limitations";
            evidence["finishedAt"] = DateTime.Now.ToString("o");
            WriteJson(evidenceDir, "specialized-acceptance-summary.json", evidence);
            WriteAllLines(Path.Combine(evidenceDir, "install-progress.log"), progress);
        }
        catch (Exception ex)
        {
            evidence["status"] = $"failed: {ex.GetType().Name}: {ex.Message}";
            evidence["errorStackTrace"] = ex.ToString();
            evidence["finishedAt"] = DateTime.Now.ToString("o");
            WriteJson(evidenceDir, "specialized-acceptance-summary.json", evidence);
            WriteAllLines(Path.Combine(evidenceDir, "install-progress.log"), progress);
            throw;
        }
    }

    private static IProgress<(string Message, int Done, int Total)> Progress(List<string> log) =>
        new Progress<(string Message, int Done, int Total)>(report =>
        {
            lock (log)
            {
                log.Add($"{DateTime.Now:HH:mm:ss.fff} {report.Message} {report.Done}/{report.Total}");
            }
        });

    private static async Task<ResumableArtifact> PreseedPartAsync(InstallArtifact artifact, string instanceDir, CancellationToken cancellationToken)
    {
        var targetPath = Path.GetFullPath(Path.Combine(instanceDir, artifact.RelativePath));
        var partPath = targetPath + ".part";
        Directory.CreateDirectory(Path.GetDirectoryName(targetPath)!);
        if (File.Exists(targetPath))
        {
            File.Delete(targetPath);
        }

        var expectedSize = artifact.Size ?? 0;
        var prefixLength = expectedSize <= 4096 ? Math.Max(1, expectedSize / 2) : 2048;
        prefixLength = Math.Min(prefixLength, Math.Max(1, expectedSize - 1));

        using var http = new HttpClient { Timeout = TimeSpan.FromSeconds(30) };
        http.DefaultRequestHeaders.UserAgent.Add(new ProductInfoHeaderValue("GNN", GNNInfo.Version));
        using var request = new HttpRequestMessage(HttpMethod.Get, artifact.Url);
        request.Headers.Range = new RangeHeaderValue(0, prefixLength - 1);
        using var response = await http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, cancellationToken);
        var status = ((int)response.StatusCode).ToString();

        await using var source = await response.Content.ReadAsStreamAsync(cancellationToken);
        await using var part = File.Create(partPath);
        await CopyPrefixAsync(source, part, prefixLength, cancellationToken);
        await part.FlushAsync(cancellationToken);

        return new ResumableArtifact(targetPath, partPath, new FileInfo(partPath).Length, status);
    }

    private static async Task CopyPrefixAsync(Stream source, Stream destination, long prefixLength, CancellationToken cancellationToken)
    {
        var buffer = new byte[81920];
        var remaining = prefixLength;
        while (remaining > 0)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var read = await source.ReadAsync(buffer.AsMemory(0, (int)Math.Min(buffer.Length, remaining)), cancellationToken);
            if (read == 0)
            {
                break;
            }

            await destination.WriteAsync(buffer.AsMemory(0, read), cancellationToken);
            remaining -= read;
        }
    }

    private static string Sha1Hex(string path)
    {
        using var sha1 = SHA1.Create();
        using var stream = File.OpenRead(path);
        return Convert.ToHexString(sha1.ComputeHash(stream)).ToLowerInvariant();
    }

    private static Dictionary<string, object> Inventory(string root)
    {
        var files = Directory.EnumerateFiles(root, "*", SearchOption.AllDirectories).ToArray();
        long bytes = files.Sum(f => new FileInfo(f).Length);
        return new Dictionary<string, object>
        {
            ["fileCount"] = files.Length,
            ["totalBytes"] = bytes,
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

    private static void WriteJson(string evidenceDir, string fileName, object value)
    {
        File.WriteAllText(Path.Combine(evidenceDir, fileName), JsonSerializer.Serialize(value, JsonOptions), Encoding.UTF8);
    }

    private static void WriteAllLines(string path, IEnumerable<string> lines)
    {
        File.WriteAllLines(path, lines, Encoding.UTF8);
    }

    private sealed record ResumableArtifact(string TargetPath, string PartPath, long PreseedBytes, string RangeStatus);

    private sealed class ControlledOfficialFailureGateway : IManifestHttpGateway
    {
        private readonly HttpClient _http = new();

        public Task<string> GetStringAsync(string url, CancellationToken cancellationToken)
        {
            if (url.Contains("launchermeta.mojang.com", StringComparison.OrdinalIgnoreCase))
            {
                throw new HttpRequestException("controlled official manifest failure for BMCLAPI failover acceptance");
            }

            return _http.GetStringAsync(url, cancellationToken);
        }
    }
}
