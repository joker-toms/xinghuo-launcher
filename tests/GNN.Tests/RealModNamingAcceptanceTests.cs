using System.Security.Cryptography;
using System.Text.Json;
using GNN.App.Services;
using GNN.Core;
using Xunit;

namespace GNN.Tests;

/// <summary>
/// 中文命名真实验收：读真实实例里的 jar 判断依赖关系，再在临时目录副本上验证
/// “改名后内容字节不变、modId 不变”，确保改名不影响模组加载。
/// </summary>
[Trait("Category", "RealAcceptance")]
public sealed class RealModNamingAcceptanceTests
{
    private const string InstanceRoot = @"E:\PCL\.minecraft\versions\1.20.1-Forge_47.4.28";

    [Fact]
    public void ParseRealJarsAndVerifyRenameKeepsContent()
    {
        var projectRoot = FindProjectRoot();
        var evidenceDir = Path.Combine(projectRoot, "docs", "resource-library-2026-12-13");
        Directory.CreateDirectory(evidenceDir);
        var evidence = new Dictionary<string, object?>
        {
            ["startedAt"] = DateTime.Now.ToString("o"),
            ["scope"] = "真实实例 Mod 元数据解析 + 改名后内容/模组 ID 不变性校验（只读副本）。",
            ["permissions"] = new[] { "P-GNN13", "P-GNN14" },
        };

        try
        {
            var modsDir = Path.Combine(InstanceRoot, "mods");
            Assert.True(Directory.Exists(modsDir), "真实实例 mods 目录不存在");
            var jars = Directory.EnumerateFiles(modsDir, "*.jar")
                .OrderBy(path => path, StringComparer.OrdinalIgnoreCase)
                .ToList();
            Assert.NotEmpty(jars);

            var parsed = jars
                .Select(path => (Path: path, Info: ModArchive.Read(path)))
                .Where(item => !string.IsNullOrWhiteSpace(item.Info.ModId))
                .ToList();
            var dependents = ModDependencyMap.DetectDependents(
                parsed.Select(item => (Path.GetFileName(item.Path), item.Info)).ToList());

            evidence["modCount"] = jars.Count;
            evidence["parsedCount"] = parsed.Count;
            evidence["parseRate"] = Math.Round(parsed.Count * 100.0 / jars.Count, 1);
            evidence["prerequisiteCount"] = dependents.Count;
            evidence["prerequisites"] = dependents
                .OrderByDescending(pair => pair.Value.Count)
                .Take(12)
                .Select(pair => new
                {
                    file = pair.Key,
                    dependentCount = pair.Value.Count,
                    dependents = pair.Value.Take(3).ToArray(),
                })
                .ToArray();
            Assert.True(parsed.Count >= jars.Count * 0.9, $"元数据解析率过低：{parsed.Count}/{jars.Count}");
            Assert.NotEmpty(dependents);

            var sample = parsed
                .Where(item => dependents.ContainsKey(Path.GetFileName(item.Path)))
                .Take(3)
                .Concat(parsed.Take(3))
                .DistinctBy(item => item.Path)
                .Take(5)
                .ToList();

            var tempRoot = Path.Combine(Path.GetTempPath(), "gnn-rename-" + Guid.NewGuid().ToString("N"));
            var tempMods = Path.Combine(tempRoot, "mods");
            Directory.CreateDirectory(tempMods);
            var originalHashes = new Dictionary<string, string>();
            try
            {
                foreach (var item in sample)
                {
                    var name = Path.GetFileName(item.Path);
                    var copy = Path.Combine(tempMods, name);
                    File.Copy(item.Path, copy);
                    originalHashes[name] = Sha256(copy);
                }

                var service = new ResourceLibraryService();
                var names = sample.ToDictionary(
                    item => Path.GetFileName(item.Path),
                    item => NameOf(item.Info),
                    StringComparer.OrdinalIgnoreCase);
                var plans = service.PlanModRenames(tempRoot, names);
                var applied = service.ApplyModRenames(tempRoot, plans);

                var checks = new List<object>();
                foreach (var item in sample)
                {
                    var originalName = Path.GetFileName(item.Path);
                    var plan = plans.FirstOrDefault(p => p.OldName == originalName);
                    var finalPath = plan is null ? Path.Combine(tempMods, originalName) : Path.Combine(tempMods, plan.NewName);
                    var exists = File.Exists(finalPath);
                    var hashKept = exists && originalHashes[originalName] == Sha256(finalPath);
                    var idKept = exists && ModArchive.Read(finalPath).ModId == item.Info.ModId;
                    checks.Add(new
                    {
                        originalName,
                        newName = Path.GetFileName(finalPath),
                        prerequisite = plan?.Prerequisite ?? false,
                        exists,
                        hashKept,
                        idKept,
                    });
                }

                evidence["renameSample"] = checks;
                evidence["renamedCount"] = applied;
                Assert.All(checks, check =>
                {
                    var type = check.GetType();
                    Assert.True((bool)type.GetProperty("exists")!.GetValue(check)!, "改名后文件丢失");
                    Assert.True((bool)type.GetProperty("hashKept")!.GetValue(check)!, "改名后内容变化");
                    Assert.True((bool)type.GetProperty("idKept")!.GetValue(check)!, "改名后 modId 变化");
                });
                Assert.True(applied >= 1, "样本未产生任何改名");
                evidence["result"] = "passed";
            }
            finally
            {
                try
                {
                    Directory.Delete(tempRoot, recursive: true);
                }
                catch (IOException)
                {
                    // 临时副本清理失败不影响结论。
                }
            }
        }
        catch (Exception ex)
        {
            evidence["result"] = "failed";
            evidence["error"] = ex.GetType().Name + ": " + ex.Message;
            throw;
        }
        finally
        {
            evidence["finishedAt"] = DateTime.Now.ToString("o");
            File.WriteAllText(
                Path.Combine(evidenceDir, "mod-naming-acceptance.json"),
                JsonSerializer.Serialize(evidence, new JsonSerializerOptions { WriteIndented = true }));
        }
    }

    private static string NameOf(ModArchiveInfo info) =>
        string.IsNullOrWhiteSpace(info.DisplayName) ? info.ModId : info.DisplayName;

    private static string Sha256(string path)
    {
        using var stream = File.OpenRead(path);
        return Convert.ToHexString(SHA256.HashData(stream));
    }

    private static string FindProjectRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "GNN.sln")))
        {
            dir = dir.Parent;
        }

        return dir?.FullName ?? throw new InvalidOperationException("找不到 GNN.sln");
    }
}