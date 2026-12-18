using GNN.Core;
using Xunit;

namespace GNN.Tests;

public sealed class ModRepairPlanTests
{
    private static readonly ModRuntimeContext FabricJava21 = new("Fabric", 21);

    [Fact]
    public void MissingRequiredDependencyProducesOrderedRepairStep()
    {
        var nodes = new[]
        {
            Node("addon", new[] { Dep("missing-dep", ModDependencyKind.Required) }),
            Node("core"),
        };
        var report = ModDependencyGraph.Build(nodes, FabricJava21);

        var plan = ModRepairPlanner.CreatePlan(nodes, report);

        Assert.True(plan.CanRepair);
        Assert.Empty(plan.BlockingIssues);
        var step = Assert.Single(plan.Steps);
        Assert.Equal(1, step.Order);
        Assert.Equal("missing-dep", step.Candidate.ModId);
        Assert.Equal("addon", step.Candidate.RequestedBy);
        Assert.Contains("删除本轮新增", step.RollbackAction);
        Assert.Contains("SHA-1", plan.RollbackPolicy);
    }

    [Fact]
    public void RepairOrderFollowsInstalledTopologicalOrder()
    {
        var nodes = new[]
        {
            Node("addon", new[] { Dep("core", ModDependencyKind.Required), Dep("missing-addon", ModDependencyKind.Required) }),
            Node("core", new[] { Dep("missing-base", ModDependencyKind.Required) }),
        };
        var report = ModDependencyGraph.Build(nodes, FabricJava21);

        var plan = ModRepairPlanner.CreatePlan(nodes, report);
        var ordered = plan.Steps.Select(step => step.Candidate.ModId).ToArray();

        Assert.True(plan.CanRepair);
        Assert.Equal(["missing-base", "missing-addon"], ordered);
    }

    [Fact]
    public void ConflictBlocksOnlineRepairWithoutSteps()
    {
        var nodes = new[]
        {
            Node("alpha", new[] { Dep("beta", ModDependencyKind.Conflict) }),
            Node("beta", new[] { Dep("alpha", ModDependencyKind.Conflict) }),
        };
        var report = ModDependencyGraph.Build(nodes, FabricJava21);

        var plan = ModRepairPlanner.CreatePlan(nodes, report);

        Assert.False(plan.CanRepair);
        Assert.Empty(plan.Steps);
        Assert.Contains(plan.BlockingIssues, issue => issue.Code == "ConflictDetected");
        Assert.Contains("阻断项解除前", plan.RollbackPolicy);
    }

    [Fact]
    public void InstalledVersionMismatchBlocksRepair()
    {
        var nodes = new[]
        {
            Node("addon", new[] { Dep("dep", ModDependencyKind.Required, ">=2.0.0") }),
            new ModNode("dep", "1.0.0", [], ["Fabric"], 21),
        };
        var report = ModDependencyGraph.Build(nodes, FabricJava21);

        var plan = ModRepairPlanner.CreatePlan(nodes, report);

        Assert.False(plan.CanRepair);
        Assert.Empty(plan.Steps);
        Assert.Contains(plan.BlockingIssues, issue => issue.Code == "DependencyVersionMismatch");
    }

    private static ModNode Node(string id, ModDependency[]? dependencies = null, string? version = "1.0.0") =>
        new(id, version, dependencies ?? [], ["Fabric"], 21);

    private static ModDependency Dep(string id, ModDependencyKind kind, string? versionRange = null) =>
        new(id, versionRange, kind);
}
