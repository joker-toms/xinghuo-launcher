using GNN.Core;
using Xunit;

namespace GNN.Tests;

public sealed class ProvisioningGateTests
{
    [Fact]
    public void VanillaInstanceDoesNotRequireLoaderProvisioning()
    {
        var decision = ProvisioningGate.Loader("原版");

        Assert.True(decision.Allowed);
        Assert.Empty(decision.Requirements);
    }

    [Fact]
    public void LoaderInstallationAllowedAfterProjectAuthorizationKeepsAcceptanceRequirements()
    {
        var decision = ProvisioningGate.Loader("Fabric");

        Assert.True(decision.Allowed);
        Assert.Contains("versionJsonMerge", decision.Requirements);
        Assert.Contains("rollback", decision.Requirements);
        Assert.Contains("真实下载", decision.Requirements["realAcceptance"]);
    }

    [Fact]
    public void JavaRuntimeProvisioningAllowedWithDistributionAndChecksumRequirements()
    {
        var decision = ProvisioningGate.JavaRuntime(21);

        Assert.True(decision.Allowed);
        Assert.Contains("distribution", decision.Requirements);
        Assert.Contains("checksum", decision.Requirements);
        Assert.Contains("isolatedDirectory", decision.Requirements);
    }

    [Fact]
    public void OnlineModRepairRemainsBlockedUntilCatalogVerificationAndRollbackAcceptance()
    {
        var decision = ProvisioningGate.OnlineModRepair();

        Assert.False(decision.Allowed);
        Assert.Contains("catalog", decision.Requirements);
        Assert.Contains("artifactVerification", decision.Requirements);
        Assert.Contains("installOrder", decision.Requirements);
    }
}
