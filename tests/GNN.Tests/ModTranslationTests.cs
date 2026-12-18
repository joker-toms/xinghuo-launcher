using System.IO.Compression;
using System.Net;
using System.Text;
using System.Text.Json;
using GNN.App.Services;
using GNN.Core;
using Xunit;

namespace GNN.Tests;

/// <summary>自动翻译 mod：语言文件读取、资源包写出与翻译服务的离线用例。</summary>
public sealed class ModTranslationTests
{
    [Fact]
    public void ReadSkipsKeysAlreadyPresentInZhCn()
    {
        var jar = CreateJar(("assets/demo/lang/en_us.json", """{"a":"Alpha","b":"Beta"}"""),
            ("assets/demo/lang/zh_cn.json", """{"a":"阿尔法","b":"  "}"""));

        try
        {
            var bundle = ModLanguage.Read(jar);
            Assert.Equal(2, bundle.Total);
            Assert.Equal(1, bundle.AlreadyTranslated);
            var pending = Assert.Single(bundle.Pending);
            Assert.Equal("demo", pending.Namespace);
            Assert.Equal("b", pending.Key);
            Assert.Equal("Beta", pending.Value);
            Assert.Equal(new[] { "demo" }, bundle.Namespaces);
        }
        finally
        {
            File.Delete(jar);
        }
    }

    [Fact]
    public void WriteResourcePackCreatesMetaAndNamespacedLang()
    {
        var root = Path.Combine(Path.GetTempPath(), "gnn-trans-test-" + Guid.NewGuid().ToString("N"));
        try
        {
            var packDir = ModLanguage.WriteResourcePack(root, "GNN-ZH-demo", new[]
            {
                ("demo", "item.alpha", "阿尔法剑"),
                ("other", "block.beta", "贝塔方块"),
            });

            Assert.True(File.Exists(Path.Combine(packDir, "pack.mcmeta")));
            var meta = File.ReadAllText(Path.Combine(packDir, "pack.mcmeta"));
            Assert.Contains("\"pack_format\": 15", meta);
            Assert.Contains("GNN-ZH-demo", meta);

            var demo = ReadLang(Path.Combine(packDir, "assets", "demo", "lang", "zh_cn.json"));
            Assert.Equal("阿尔法剑", demo["item.alpha"]);
            var other = ReadLang(Path.Combine(packDir, "assets", "other", "lang", "zh_cn.json"));
            Assert.Equal("贝塔方块", other["block.beta"]);

            // 中文不应被转义成 \uXXXX，方便直接查看。
            Assert.Contains("阿尔法剑", File.ReadAllText(Path.Combine(packDir, "assets", "demo", "lang", "zh_cn.json")));
        }
        finally
        {
            if (Directory.Exists(root))
            {
                Directory.Delete(root, recursive: true);
            }
        }
    }

    [Fact]
    public void PlaceholdersSurviveMaskAndRestore()
    {
        var masked = TranslationText.MaskPlaceholders("Mine %s and %1$d blocks", out var tokens);
        Assert.Equal("Mine [[0]] and [[1]] blocks", masked);
        Assert.Equal(new[] { "%s", "%1$d" }, tokens);

        var restored = TranslationText.RestorePlaceholders("挖掘 [[0]] 和 [[1]] 个方块", tokens);
        Assert.Equal("挖掘 %s 和 %1$d 个方块", restored);
    }

    [Fact]
    public void NeedsTranslationIgnoresPureSymbols()
    {
        Assert.False(TranslationText.NeedsTranslation(""));
        Assert.False(TranslationText.NeedsTranslation("   "));
        Assert.False(TranslationText.NeedsTranslation("§a%%%"));
        Assert.True(TranslationText.NeedsTranslation("Diamond Sword"));
    }

    [Fact]
    public async Task TranslateAsyncBatchesOnceAndReusesCache()
    {
        var handler = new RecordingHandler();
        var cachePath = Path.Combine(Path.GetTempPath(), "gnn-trans-cache-" + Guid.NewGuid().ToString("N") + ".json");
        try
        {
            var service = new ModTranslationService(new HttpClient(handler), cachePath);
            var entries = new[]
            {
                new ModLangEntry("demo", "item.a", "Diamond Sword"),
                new ModLangEntry("demo", "item.b", "Iron Pickaxe"),
                new ModLangEntry("demo", "item.c", "Diamond Sword"),
            };

            var outcome = await service.TranslateAsync(entries);

            Assert.Equal(1, handler.Calls);
            Assert.Equal(3, outcome.Values.Count);
            Assert.Equal("译：Diamond Sword", outcome.Values["demo\u0001item.a"]);
            Assert.Equal("译：Iron Pickaxe", outcome.Values["demo\u0001item.b"]);
            Assert.Equal("译：Diamond Sword", outcome.Values["demo\u0001item.c"]);
            Assert.Equal(0, outcome.Failed);

            var second = await service.TranslateAsync(entries);
            Assert.Equal(1, handler.Calls);
            Assert.Equal(3, second.Values.Count);
            Assert.True(second.Reused >= 1);
            Assert.True(File.Exists(cachePath));
        }
        finally
        {
            if (File.Exists(cachePath))
            {
                File.Delete(cachePath);
            }
        }
    }

    [Fact]
    public void GlossaryProtectAndRestoreRoundTrip()
    {
        var guarded = ModGlossary.Protect("Redstone lamp and Netherite Ingot".Replace("Netherite Ingot", "netherite"), out var slots);

        Assert.Equal("[[0]] lamp and [[1]]", guarded);
        Assert.Equal(new[] { "红石", "下界合金" }, slots);
        Assert.Equal("红石 lamp and 下界合金", ModGlossary.Restore(guarded, slots));
        Assert.Equal("[[7]] 灯", ModGlossary.Restore("[[7]] 灯", slots));
        Assert.True(ModGlossary.Count > 100);
    }

    [Fact]
    public async Task GlossaryWholeTermSkipsNetwork()
    {
        var handler = new RecordingHandler();
        var cachePath = Path.Combine(Path.GetTempPath(), "gnn-trans-cache-" + Guid.NewGuid().ToString("N") + ".json");
        try
        {
            var service = new ModTranslationService(new HttpClient(handler), cachePath);
            var entries = new[]
            {
                new ModLangEntry("demo", "item.a", "Redstone"),
                new ModLangEntry("demo", "item.b", "Netherite."),
            };

            var outcome = await service.TranslateAsync(entries);

            Assert.Equal(0, handler.Calls);
            Assert.Equal("红石", outcome.Values["demo\u0001item.a"]);
            Assert.Equal("下界合金", outcome.Values["demo\u0001item.b"]);
        }
        finally
        {
            if (File.Exists(cachePath))
            {
                File.Delete(cachePath);
            }
        }
    }

    [Fact]
    public async Task GlossaryKeepsTermsStableInsideSentence()
    {
        var handler = new RecordingHandler();
        var cachePath = Path.Combine(Path.GetTempPath(), "gnn-trans-cache-" + Guid.NewGuid().ToString("N") + ".json");
        try
        {
            var service = new ModTranslationService(new HttpClient(handler), cachePath);
            var entries = new[] { new ModLangEntry("demo", "item.a", "A heavy redstone door") };

            var outcome = await service.TranslateAsync(entries);

            Assert.Equal(1, handler.Calls);
            Assert.Equal("译：A heavy 红石 door", outcome.Values["demo\u0001item.a"]);
        }
        finally
        {
            if (File.Exists(cachePath))
            {
                File.Delete(cachePath);
            }
        }
    }

    private static string CreateJar(params (string Path, string Content)[] files)
    {
        var jar = Path.Combine(Path.GetTempPath(), "gnn-mod-" + Guid.NewGuid().ToString("N") + ".jar");
        using var zip = ZipFile.Open(jar, ZipArchiveMode.Create);
        foreach (var file in files)
        {
            var entry = zip.CreateEntry(file.Path);
            using var stream = entry.Open();
            var bytes = Encoding.UTF8.GetBytes(file.Content);
            stream.Write(bytes, 0, bytes.Length);
        }

        return jar;
    }

    private static Dictionary<string, string> ReadLang(string path)
    {
        using var doc = JsonDocument.Parse(File.ReadAllText(path));
        return doc.RootElement.EnumerateObject().ToDictionary(p => p.Name, p => p.Value.GetString() ?? string.Empty);
    }

    /// <summary>假翻译端点：按换行拆行回「译：原文」，并记录调用次数。</summary>
    private sealed class RecordingHandler : HttpMessageHandler
    {
        public int Calls { get; private set; }

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Calls++;
            var query = request.RequestUri!.Query;
            var marker = "q=";
            var start = query.IndexOf(marker, StringComparison.Ordinal) + marker.Length;
            var end = query.IndexOf("&langpair=", start, StringComparison.Ordinal);
            var text = Uri.UnescapeDataString(query[start..end]);
            var translated = string.Join("\n", text.Split('\n').Select(line => "译：" + line));
            var body = JsonSerializer.Serialize(new
            {
                responseData = new { translatedText = translated },
                responseStatus = 200,
            });
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent(body, Encoding.UTF8, "application/json"),
            });
        }
    }
}