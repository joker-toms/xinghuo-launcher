using GNN.Core;
using Xunit;

namespace GNN.Tests;

public sealed class ModDependencyGraphTests
{
    private static readonly ModRuntimeContext FabricJava21 = new("Fabric", 21);

    [Fact]
    public void ValidGraphOrdersDependenciesBeforeDependents()
    {
        var nodes = new[]
        {
            Node("addon", new[] { Dep("core", ModDependencyKind.Required) }),
            Node("core"),
        };

        var report = ModDependencyGraph.Build(nodes, FabricJava21);

        Assert.True(report.IsValid);
        Assert.Equal(["core", "addon"], report.TopologicalOrder);
        Assert.Empty(report.Issues);
    }

    [Fact]
    public void MissingRequiredDependencyIsReported()
    {
        var nodes = new[] { Node("addon", new[] { Dep("missing", ModDependencyKind.Required) }) };

        var report = ModDependencyGraph.Build(nodes, FabricJava21);

        Assert.False(report.IsValid);
        Assert.Contains(report.Issues, issue => issue.Code == "MissingRequiredDependency" && issue.ModId == "addon");
    }

    [Fact]
    public void EnabledConflictPairIsReported()
    {
        var nodes = new[]
        {
            Node("alpha", new[] { Dep("beta", ModDependencyKind.Conflict) }),
            Node("beta", new[] { Dep("alpha", ModDependencyKind.Conflict) }),
        };

        var report = ModDependencyGraph.Build(nodes, FabricJava21);

        Assert.False(report.IsValid);
        Assert.Contains(report.Issues, issue => issue.Code == "ConflictDetected");
    }

    [Fact]
    public void DependencyCycleIsReported()
    {
        var nodes = new[]
        {
            Node("a", new[] { Dep("b", ModDependencyKind.Required) }),
            Node("b", new[] { Dep("a", ModDependencyKind.Required) }),
        };

        var report = ModDependencyGraph.Build(nodes, FabricJava21);

        Assert.False(report.IsValid);
        Assert.Contains(report.Issues, issue => issue.Code == "DependencyCycle");
        Assert.Empty(report.TopologicalOrder);
    }

    [Fact]
    public void LoaderAndJavaIncompatibilityAreReported()
    {
        var node = new ModNode("bad-mod", "1.0.0", [], ["Forge"], 21);
        var report = ModDependencyGraph.Build([node], new ModRuntimeContext("Fabric", 17));

        Assert.False(report.IsValid);
        Assert.Contains(report.Issues, issue => issue.Code == "LoaderIncompatible" && issue.ModId == "bad-mod");
        Assert.Contains(report.Issues, issue => issue.Code == "JavaIncompatible" && issue.ModId == "bad-mod");
    }

    private static ModNode Node(string id, ModDependency[]? dependencies = null, string? version = "1.0.0") =>
        new(id, version, dependencies ?? [], ["Fabric"], 21);

    private static ModDependency Dep(string id, ModDependencyKind kind) =>
        new(id, null, kind);
}
