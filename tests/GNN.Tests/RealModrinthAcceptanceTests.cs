using System.Security.Cryptography;
using System.Text.Json;
using GNN.App.Services;
using GNN.Core;
using Xunit;

namespace GNN.Tests;

/// <summary>
/// 资源库在线目录真实验收：Modrinth 搜索 → 版本解析 → 小体积工件下载 → SHA 复核 → 落盘 → 清理。
/// 只下载单个小体积 Mod（&lt;10 MB），不装加载器、不启动游戏、不下载 Java。
/// </summary>
[Trait("Category", "RealAcceptance")]
public sealed class RealModrinthAcceptanceTests
{
    [Fact]
    public async Task SearchResolveInstallSmallModWithHashVerification()
    {
        var projectRoot = FindProjectRoot();
        var evidenceDir = Path.Combine(projectRoot, "docs", "resource-library-2026-12-13");
        var instanceDir = Path.Combine(evidenceDir, "instance-online");
        var evidencePath = Path.Combine(evidenceDir, "modrinth-real-acceptance.json");
        Directory.CreateDirectory(evidenceDir);

        using var cts = new CancellationTokenSource(TimeSpan.FromMinutes(10));
        var service = new ResourceLibraryService();
        var evidence = new Dictionary<string, object?>
        {
            ["startedAt"] = DateTime.Now.ToString("o"),
            ["scope"] = "Modrinth search, version resolve, artifact download, SHA verification, install into mods, cleanup.",
            ["permissions"] = new[] { "P-GNN13" },
        };

        try
        {
            var page = await service.SearchAsync(ResourceKind.Mod, "sodium", ["1.21.1"], ["fabric"], 0, 5, "relevance", cts.Token);
            Assert.NotEmpty(page.Result.Projects);
            var project = page.Result.Projects.First(item => item.Slug.Contains("sodium", StringComparison.OrdinalIgnoreCase));
            evidence["search"] = new
            {
                totalHits = page.Result.TotalHits,
                projectId = project.Id,
                slug = project.Slug,
                title = project.Title,
                pageUrl = project.PageUrl,
            };

            var version = await service.ResolveInstallableVersionAsync(project.Id, "1.21.1", ["fabric"], cts.Token);
            var file = version.Files.FirstOrDefault(candidate => candidate.Primary) ?? version.Files[0];
            evidence["version"] = new
            {
                versionNumber = version.VersionNumber,
                versionType = version.VersionType,
                fileName = file.FileName,
                sizeBytes = file.SizeBytes,
                sha1 = file.Sha1,
                sha512 = file.Sha512,
            };
            Assert.True(file.SizeBytes <= 10L * 1024 * 1024, "真实验收只允许小体积工件。");

            Directory.CreateDirectory(instanceDir);

            var progressValues = new List<double>();
            var result = await service.InstallAsync(
                version, ResourceKind.Mod, instanceDir, null,
                new Progress<double>(value => progressValues.Add(value)), cts.Token);

            Assert.True(File.Exists(result.FilePath));
            Assert.StartsWith(Path.Combine(instanceDir, "mods"), result.FilePath, StringComparison.OrdinalIgnoreCase);
            Assert.Equal(file.SizeBytes, result.SizeBytes);

            var actual = await File.ReadAllBytesAsync(result.FilePath, cts.Token);
            var sha1 = Convert.ToHexString(SHA1.HashData(actual)).ToLowerInvariant();
            var sha512 = Convert.ToHexString(SHA512.HashData(actual)).ToLowerInvariant();
            if (file.Sha512 is not null)
            {
                Assert.Equal(file.Sha512, sha512);
            }
            else
            {
                Assert.Equal(file.Sha1, sha1);
            }

            var snapshot = service.Scan(instanceDir);
            var installed = Assert.Single(snapshot.Items, item => item.Kind == ResourceKind.Mod);
            Assert.True(installed.Enabled);
            Assert.Equal(Path.GetFileName(result.FilePath), installed.FileName);

            evidence["install"] = new
            {
                filePath = result.FilePath,
                sizeBytes = result.SizeBytes,
                verifiedAlgorithm = result.VerifiedAlgorithm,
                verifiedHash = result.VerifiedHash,
                sha1Actual = sha1,
                sha512Actual = sha512,
                progressSamples = progressValues.Count,
                scannedItems = snapshot.Items.Count,
            };
            evidence["result"] = "passed";
        }
        catch (Exception ex)
        {
            evidence["result"] = "failed";
            evidence["error"] = ex.ToString();
            throw;
        }
        finally
        {
            evidence["finishedAt"] = DateTime.Now.ToString("o");
            await File.WriteAllTextAsync(
                evidencePath,
                JsonSerializer.Serialize(evidence, new JsonSerializerOptions { WriteIndented = true }));
            if (Directory.Exists(instanceDir))
            {
                Directory.Delete(instanceDir, recursive: true);
            }
        }
    }

    private static string FindProjectRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "GNN.sln")))
        {
            dir = dir.Parent;
        }

        return dir?.FullName ?? throw new InvalidOperationException("找不到解决方案根目录。");
    }
}