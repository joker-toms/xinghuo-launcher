using System.Text.Json;
using GNN.Core;
using Xunit;

namespace GNN.Tests;

/// <summary>
/// MC 百科真实验收：走真实 search.mcmod.cn 搜索页，验证解析结果、页面可达，以及本地已装 Mod 文件名的批量匹配率。
/// 访问限速由 McmodNameIndex 自带（每次请求后 650 ms），只读公开搜索页，不登录、不下载。
/// </summary>
[Trait("Category", "RealAcceptance")]
public sealed class RealMcmodAcceptanceTests
{
    private static readonly string[] Queries = ["sodium", "jei", "fabric api", "create"];

    [Fact]
    public async Task LookupPopularModsAndSampleLocalFileNames()
    {
        var projectRoot = FindProjectRoot();
        var evidenceDir = Path.Combine(projectRoot, "docs", "resource-library-2026-12-13");
        Directory.CreateDirectory(evidenceDir);
        var cacheDir = Path.Combine(Path.GetTempPath(), "gnn-mcmod-real", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(cacheDir);
        var cachePath = Path.Combine(cacheDir, "names.json");

        using var cts = new CancellationTokenSource(TimeSpan.FromMinutes(8));
        using var pageHttp = new HttpClient { Timeout = TimeSpan.FromSeconds(20) };
        pageHttp.DefaultRequestHeaders.UserAgent.ParseAdd(
            "Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/124.0 Safari/537.36");

        var index = new McmodNameIndex(cachePath);
        var evidence = new Dictionary<string, object?>
        {
            ["startedAt"] = DateTime.Now.ToString("o"),
            ["scope"] = "MC 百科中文名匹配：热门 Mod 搜索 + 本地已装 Mod 文件名抽样。",
            ["permissions"] = new[] { "P-GNN14" },
        };

        try
        {
            var queryResults = new List<object>();
            foreach (var query in Queries)
            {
                var entry = await index.LookupAsync(query, cts.Token);
                var pageStatus = 0;
                if (entry is not null)
                {
                    using var page = await pageHttp.GetAsync(entry.PageUrl, cts.Token);
                    pageStatus = (int)page.StatusCode;
                }

                queryResults.Add(new
                {
                    query,
                    matched = entry is not null,
                    pageId = entry?.PageId ?? 0,
                    chineseName = entry?.ChineseName ?? string.Empty,
                    englishName = entry?.EnglishName ?? string.Empty,
                    pageUrl = entry?.PageUrl ?? string.Empty,
                    pageStatus,
                });
            }

            evidence["queries"] = queryResults;
            var matched = queryResults.Count(item => (bool)item.GetType().GetProperty("matched")!.GetValue(item)!);
            Assert.True(matched >= 3, $"热门 Mod 命中数不足：{matched}/{Queries.Length}");

            var localSamples = new List<object>();
            var modsDir = @"E:\PCL\.minecraft\versions\1.20.1-Forge_47.4.28\mods";
            if (Directory.Exists(modsDir))
            {
                var files = Directory.EnumerateFiles(modsDir, "*.jar")
                    .OrderBy(name => name, StringComparer.OrdinalIgnoreCase)
                    .Take(12)
                    .ToList();

                foreach (var file in files)
                {
                    var name = Path.GetFileName(file);
                    var query = McmodCatalog.QueryFromFileName(name);
                    var entry = query.Length >= 2 ? await index.LookupAsync(query, cts.Token) : null;
                    localSamples.Add(new
                    {
                        fileName = name,
                        query,
                        matched = entry is not null,
                        chineseName = entry?.ChineseName ?? string.Empty,
                        pageUrl = entry?.PageUrl ?? string.Empty,
                    });
                }
            }

            evidence["localSamples"] = localSamples;
            evidence["localTotal"] = localSamples.Count;
            evidence["localMatched"] = localSamples.Count(item => (bool)item.GetType().GetProperty("matched")!.GetValue(item)!);
            evidence["cacheCount"] = index.Count;
            evidence["cacheHits"] = index.HitCount;
            index.Save();
            evidence["cacheFileWritten"] = File.Exists(cachePath);
            evidence["result"] = "passed";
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
                Path.Combine(evidenceDir, "mcmod-real-acceptance.json"),
                JsonSerializer.Serialize(evidence, new JsonSerializerOptions { WriteIndented = true }));
            try
            {
                Directory.Delete(cacheDir, recursive: true);
            }
            catch (IOException)
            {
                // 临时缓存目录清理失败不影响验收结论。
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

        return dir?.FullName ?? throw new InvalidOperationException("找不到 GNN.sln 所在目录。");
    }
}