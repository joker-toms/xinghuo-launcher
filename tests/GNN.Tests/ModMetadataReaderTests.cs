using System.IO.Compression;
using GNN.Core;
using Xunit;

namespace GNN.Tests;

public sealed class ModMetadataReaderTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "gnn-metadata-tests", Guid.NewGuid().ToString("N"));

    [Fact]
    public void ReadsFabricMetadataDependenciesAndJavaMajor()
    {
        const string fabric = """
        {
          "id": "addon",
          "version": "1.0.0",
          "depends": {
            "fabricloader": ">=0.16.0",
            "minecraft": "1.21.1",
            "java": ">=21",
            "core": ">=1.2.0"
          },
          "suggests": { "opt": ">=1.0.0" },
          "conflicts": { "old": "*" }
        }
        """;

        var jar = CreateJar("fabric.mod.json", fabric);
        var metadata = Assert.Single(ModMetadataReader.ReadAllFromJar(jar));

        Assert.Equal("addon", metadata.ModId);
        Assert.Equal("1.0.0", metadata.Version);
        Assert.Equal("Fabric", metadata.Loader);
        Assert.Equal(21, metadata.MinimumJavaMajor);
        Assert.Contains(metadata.Dependencies, dep =>
            dep.ModId == "core" && dep.VersionRange == ">=1.2.0" && dep.Kind == ModDependencyKind.Required);
        Assert.Contains(metadata.Dependencies, dep => dep.ModId == "opt" && dep.Kind == ModDependencyKind.Recommended);
        Assert.Contains(metadata.Dependencies, dep => dep.ModId == "old" && dep.Kind == ModDependencyKind.Conflict);
    }

    [Fact]
    public void GraphAcceptsSatisfyingVersionAndRepairPlansMissingRequiredDependency()
    {
        const string fabric = """
        {
          "id": "addon",
          "version": "1.0.0",
          "depends": { "core": ">=1.2.0" }
        }
        """;
        var jar = CreateJar("fabric.mod.json", fabric);
        var addon = Assert.Single(ModMetadataReader.ReadAllFromJar(jar)).ToNode();
        var runtime = new ModRuntimeContext("Fabric", 21);

        var satisfied = ModDependencyGraph.Build([addon, new ModNode("core", "1.3.0", [], ["Fabric"], 21)], runtime);
        Assert.True(satisfied.IsValid);
        Assert.Empty(ModRepairPlanner.Plan([addon, new ModNode("core", "1.3.0", [], ["Fabric"], 21)], satisfied));

        var outdated = ModDependencyGraph.Build([addon, new ModNode("core", "1.0.0", [], ["Fabric"], 21)], runtime);
        Assert.False(outdated.IsValid);
        Assert.Contains(outdated.Issues, issue => issue.Code == "DependencyVersionMismatch" && issue.ModId == "addon");

        var missing = ModDependencyGraph.Build([addon], runtime);
        Assert.False(missing.IsValid);
        var repair = ModRepairPlanner.Plan([addon], missing);
        var candidate = Assert.Single(repair);
        Assert.Equal("core", candidate.ModId);
        Assert.Equal(">=1.2.0", candidate.VersionRange);
        Assert.Equal("addon", candidate.RequestedBy);
    }

    [Fact]
    public void ReadsForgeTomlMandatoryDependencyAndVersionRange()
    {
        const string toml = """
        [[mods]]
        modId="forgeaddon"
        version="2.0.0"

        [[dependencies.forgeaddon]]
        modId="forgelib"
        mandatory=true
        versionRange="[1.0,)"
        """;

        var jar = CreateJar("META-INF/mods.toml", toml);
        var metadata = Assert.Single(ModMetadataReader.ReadAllFromJar(jar));

        Assert.Equal("forgeaddon", metadata.ModId);
        Assert.Equal("2.0.0", metadata.Version);
        Assert.Equal("Forge", metadata.Loader);
        var dependency = Assert.Single(metadata.Dependencies);
        Assert.Equal("forgelib", dependency.ModId);
        Assert.Equal("[1.0,)", dependency.VersionRange);
        Assert.Equal(ModDependencyKind.Required, dependency.Kind);
    }

    [Theory]
    [InlineData(">=1.2.0", "1.3.0", true)]
    [InlineData(">=1.2.0", "1.0.0", false)]
    [InlineData("[1.0,2.0)", "1.9.0", true)]
    [InlineData("[1.0,2.0)", "2.0.0", false)]
    public void VersionRangeMatchesCommonConstraints(string range, string version, bool expected)
    {
        Assert.Equal(expected, ModVersionRange.IsSatisfied(range, version));
    }

    private string CreateJar(string entryName, string contents)
    {
        Directory.CreateDirectory(_root);
        var path = Path.Combine(_root, Guid.NewGuid().ToString("N") + ".jar");
        using var archive = ZipFile.Open(path, ZipArchiveMode.Create);
        var entry = archive.CreateEntry(entryName);
        using var writer = new StreamWriter(entry.Open());
        writer.Write(contents);
        return path;
    }

    public void Dispose()
    {
        try
        {
            Directory.Delete(_root, recursive: true);
        }
        catch
        {
            // 临时测试目录清理失败不影响断言。
        }
    }
}
