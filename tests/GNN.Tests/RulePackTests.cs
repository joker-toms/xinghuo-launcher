using GNN.Rules;
using Xunit;

namespace GNN.Tests;

public sealed class RulePackTests
{
    private static string RulesPath => Path.Combine(AppContext.BaseDirectory, "rules", "crash-rules.json");

    [Fact]
    public void 内置规则包可加载且不低于十条()
    {
        var pack = RulePack.Load(RulesPath);
        Assert.Equal("gnn.rules/1", pack.Schema);
        Assert.True(pack.Rules.Count >= 10, $"规则仅 {pack.Rules.Count} 条");
    }

    [Fact]
    public void 每条规则都必须有证据字段与建议()
    {
        var pack = RulePack.Load(RulesPath);
        foreach (var rule in pack.Rules)
        {
            Assert.False(string.IsNullOrWhiteSpace(rule.Advice));
            Assert.NotEmpty(rule.Signature);
            Assert.InRange(rule.Confidence, 0, 1);
        }
    }

    [Fact]
    public void 重复编号会被拒绝()
    {
        var bad = """
        {
          "schema": "gnn.rules/1",
          "rules": [
            { "id": "GNN-R-X", "category": "c", "title": "t", "signature": ["a"], "confidence": 0.5, "advice": "x" },
            { "id": "GNN-R-X", "category": "c", "title": "t2", "signature": ["b"], "confidence": 0.5, "advice": "y" }
          ]
        }
        """;
        var temp = Path.Combine(Path.GetTempPath(), $"gnn-bad-{Guid.NewGuid():N}.json");
        File.WriteAllText(temp, bad);
        try
        {
            Assert.Throws<InvalidDataException>((Action)(() => RulePack.Load(temp)));
        }
        finally
        {
            File.Delete(temp);
        }
    }
}
