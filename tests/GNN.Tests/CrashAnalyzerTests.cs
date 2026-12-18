using GNN.Rules;
using Xunit;

namespace GNN.Tests;

public class CrashAnalyzerTests
{
    private static RulePack BuildPack() => new RulePack
    {
        Schema = "gnn.rules/1",
        PackVersion = "test",
        Rules =
        [
            new RuleItem
            {
                Id = "T-01",
                Category = "memory",
                Title = "内存不足",
                Signature = ["OutOfMemoryError", "Java heap space"],
                Confidence = 0.95,
                Advice = "调大最大内存后重试。",
                Evidence = new Evidence { MaxLines = 3 },
            },
            new RuleItem
            {
                Id = "T-02",
                Category = "forge",
                Title = "加载器不完整",
                Signature = ["forge-", "Invalid mod container"],
                Match = "all",
                Confidence = 0.6,
                Advice = "重装加载器。",
            },
        ],
    }.Validate();

    [Fact]
    public void 命中内存判据并带原文行号()
    {
        const string log = """
            [1] Loading Minecraft
            [2] Something normal
            [3] java.lang.OutOfMemoryError: Java heap space
            """;

        var report = new CrashAnalyzer(BuildPack()).Analyze(log, "crash-1.txt");

        var hit = Assert.Single(report.Hits);
        Assert.Equal("T-01", hit.Id);
        Assert.Equal(3, hit.FirstLineNumber);
        Assert.Equal(1, hit.MatchCount);
        Assert.StartsWith("     3 │", hit.EvidenceLines[0]);
        Assert.Equal("crash-1.txt", report.Source);
    }

    [Fact]
    public void 干净日志不产生误判()
    {
        const string log = """
            [main/INFO]: Loading 12 mods
            [main/INFO]: Sound engine started
            """;

        var report = new CrashAnalyzer(BuildPack()).Analyze(log);

        Assert.Empty(report.Hits);
        Assert.False(report.HasHits);
        Assert.Equal("未命中已知判据", report.Verdict);
    }

    [Fact]
    public void MatchAll_要求全部特征出现才命中()
    {
        var analyzer = new CrashAnalyzer(BuildPack());

        var partial = analyzer.Analyze("forge-1.20.1-47.2.0 loading");
        Assert.DoesNotContain(partial.Hits, h => h.Id == "T-02");

        var full = analyzer.Analyze("Invalid mod container for forge-1.20.1");
        Assert.Contains(full.Hits, h => h.Id == "T-02");
    }

    [Fact]
    public void 结果按置信度从高到低排序()
    {
        const string log = """
            Invalid mod container for forge-1.20.1
            java.lang.OutOfMemoryError: Java heap space
            """;

        var report = new CrashAnalyzer(BuildPack()).Analyze(log);

        Assert.Equal(2, report.Hits.Count);
        Assert.Equal("T-01", report.Hits[0].Id);
        Assert.True(report.Hits[0].Confidence >= report.Hits[1].Confidence);
    }
}
