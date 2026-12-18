using System.Net;
using System.Text;
using GNN.Core;
using Xunit;

namespace GNN.Tests;

public sealed class McmodCatalogTests
{
    private const string SampleHtml = """
<div class="search-result-list">
  <div class="result-item">
    <div class="head"><div class="class-category"><ul><li><a class="c_24" href="//www.mcmod.cn/class/category/24-1.html"></a></li></ul></div>
      <a target="_blank" href="https://www.mcmod.cn/class/2785.html">钠 (<em>Sodium</em>)</a></div>
    <div class="body">[h1=📖 概述]<em>Sodium</em> 是适用于 MC 1.16+ 客户端的渲染优化模组。</div>
    <div class="foot">地址：https://www.mcmod.cn/class/2785.html</div>
  </div>
  <div class="result-item">
    <div class="head"><a href="https://www.mcmod.cn/class/1209.html">JEI 物品管理器 (Just Enough Items)</a></div>
    <div class="body">查看物品配方与用途。</div>
    <div class="foot">地址：https://www.mcmod.cn/class/1209.html</div>
  </div>
</div>
""";

    [Fact]
    public void ParseSearchHtmlMapsChineseEnglishAndUrl()
    {
        var entries = McmodCatalog.ParseSearchHtml(SampleHtml);

        Assert.Equal(2, entries.Count);
        Assert.Equal(2785, entries[0].PageId);
        Assert.Equal("钠", entries[0].ChineseName);
        Assert.Equal("Sodium", entries[0].EnglishName);
        Assert.Equal("https://www.mcmod.cn/class/2785.html", entries[0].PageUrl);
        Assert.Contains("渲染优化", entries[0].Summary);

        Assert.Equal(1209, entries[1].PageId);
        Assert.Equal("JEI 物品管理器", entries[1].ChineseName);
        Assert.Equal("Just Enough Items", entries[1].EnglishName);
    }

    [Fact]
    public void ParseSearchHtmlIgnoresDuplicateAndEmptyBlocks()
    {
        var html = SampleHtml + SampleHtml;
        var entries = McmodCatalog.ParseSearchHtml(html);

        Assert.Equal(2, entries.Count);
        Assert.Equal(2785, entries[0].PageId);
        Assert.Equal(1209, entries[1].PageId);
    }

    [Theory]
    [InlineData("sodium-fabric-0.8.15+mc1.21.1.jar", "sodium")]
    [InlineData("alltheleaks-1.1.6-1.20.1-forge.jar", "alltheleaks")]
    [InlineData("jei-1.20.1-forge-15.2.0.27.jar", "jei")]
    [InlineData("BSL_v10.1.8.zip", "BSL")]
    [InlineData("清晰.zip", "清晰")]
    public void QueryFromFileNameDropsVersionAndLoaderTokens(string fileName, string expected)
    {
        Assert.Equal(expected, McmodCatalog.QueryFromFileName(fileName));
    }

    [Fact]
    public void PickBestPrefersExactEnglishThenContainedName()
    {
        var entries = McmodCatalog.ParseSearchHtml(SampleHtml);

        Assert.Equal(2785, McmodCatalog.PickBest(entries, "sodium")!.PageId);
        Assert.Equal(1209, McmodCatalog.PickBest(entries, "Just Enough Items")!.PageId);
        Assert.Null(McmodCatalog.PickBest(entries, "create"));
    }

    [Fact]
    public async Task IndexCachesHitAndMissWithoutSecondRequest()
    {
        var dir = Path.Combine(Path.GetTempPath(), "gnn-mcmod-tests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        var cachePath = Path.Combine(dir, "names.json");
        var handler = new CountingHandler(SampleHtml);
        using var http = new HttpClient(handler);
        var index = new McmodNameIndex(cachePath, http);

        var hit = await index.LookupAsync("sodium");
        Assert.NotNull(hit);
        Assert.Equal(2785, hit!.PageId);
        Assert.Equal(1, handler.Calls);

        var again = await index.LookupAsync("sodium");
        Assert.Equal(2785, again!.PageId);
        Assert.Equal(1, handler.Calls);

        var miss = await index.LookupAsync("zzzznotamod");
        Assert.Null(miss);
        Assert.Equal(2, handler.Calls);

        index.Save();
        var reloaded = new McmodNameIndex(cachePath, http);
        Assert.Equal(2785, reloaded.Cached("sodium")!.PageId);
        Assert.True(reloaded.HasFresh("zzzznotamod"));

        Directory.Delete(dir, recursive: true);
    }

    private sealed class CountingHandler(string html) : HttpMessageHandler
    {
        public int Calls { get; private set; }

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Calls++;
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent(html, Encoding.UTF8, "text/html"),
            });
        }
    }
}