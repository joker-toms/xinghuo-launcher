using GNN.Core;
using GNN.Rules;
using Xunit;

namespace GNN.Tests;

public sealed class LaunchCoreTests
{
    [Fact]
    public void VersionChainKeepsRootToLeafOrderAndChildOverrides()
    {
        using var fixture = new ChainFixture();
        fixture.Write("base", """
        { "id": "base", "mainClass": "net.minecraft.client.main.Main", "assets": "legacy" }
        """);
        fixture.Write("middle", """
        { "id": "middle", "inheritsFrom": "base", "assets": "modern" }
        """);
        fixture.Write("child", """
        { "id": "child", "inheritsFrom": "middle", "mainClass": "cpw.mods.bootstraplauncher.BootstrapLauncher" }
        """);

        var chain = VersionChain.Load(fixture.Root, "child");

        Assert.Equal("base", chain.Root.Id);
        Assert.Equal("child", chain.Leaf.Id);
        Assert.Equal("cpw.mods.bootstraplauncher.BootstrapLauncher", chain.LastText(node => node.MainClass));
        Assert.Equal("modern", chain.LastText(node => node.Assets));
    }

    [Fact]
    public void MavenCoordinateBuildsClassifierPath()
    {
        var coordinate = MavenCoordinate.TryParse("org.lwjgl:lwjgl:3.3.1:natives-windows");

        Assert.NotNull(coordinate);
        Assert.Equal("org.lwjgl", coordinate!.Group);
        Assert.Equal("lwjgl", coordinate.Artifact);
        Assert.Equal("3.3.1", coordinate.Version);
        Assert.Equal("natives-windows", coordinate.Classifier);
        Assert.EndsWith(
            Path.Combine("org", "lwjgl", "lwjgl", "3.3.1", "lwjgl-3.3.1-natives-windows.jar"),
            coordinate.RelativePath);
    }

    [Fact]
    public void RuleGateHonorsOsAndFeatures()
    {
        VersionRule[] rules =
        [
            new VersionRule { Action = "allow", Os = new VersionOs { Name = "windows" } },
            new VersionRule
            {
                Action = "disallow",
                Features = new Dictionary<string, bool> { ["is_demo_user"] = true },
            },
        ];
        var demo = new LaunchEnvironment
        {
            Features = new Dictionary<string, bool> { ["is_demo_user"] = true },
        };
        var normal = new LaunchEnvironment
        {
            Features = new Dictionary<string, bool> { ["is_demo_user"] = false },
        };

        Assert.False(RuleGate.Allows(rules, demo));
        Assert.True(RuleGate.Allows(rules, normal));
    }

    [Fact]
    public void LogLineIndexReportsLineNumbersAndDistinctSignatures()
    {
        var log = LogLineIndex.FromText("first\nMod resolution failed\r\nsecond\nMissing dependency\nthird");

        var scan = log.Scan(["Mod resolution failed", "Missing dependency"]);

        Assert.Equal(5, log.Count);
        Assert.Equal(2, scan.DistinctSignatures);
        Assert.Equal([2, 4], scan.Matches.Select(line => line.Number));
        Assert.Equal("Missing dependency", scan.Matches[1].Text);
    }

    private sealed class ChainFixture : IDisposable
    {
        public string Root { get; } = Path.Combine(
            Path.GetTempPath(),
            "gnn-chain-tests",
            Guid.NewGuid().ToString("N"));

        public ChainFixture()
        {
            Directory.CreateDirectory(Root);
        }

        public void Write(string id, string json)
        {
            var dir = Path.Combine(Root, "versions", id);
            Directory.CreateDirectory(dir);
            File.WriteAllText(Path.Combine(dir, id + ".json"), json);
        }

        public void Dispose()
        {
            try
            {
                Directory.Delete(Root, recursive: true);
            }
            catch
            {
                // 临时目录清理失败不影响测试结论。
            }
        }
    }
}
