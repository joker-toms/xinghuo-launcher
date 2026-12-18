using GNN.Core;
using Xunit;

namespace GNN.Tests;

public sealed class DeliveryReadinessTests
{
    [Fact]
    public void ExpectedSingleFilePlanKeepsPortableConfigAndRulesProtected()
    {
        var plan = DeliveryReadiness.SelfContainedSingleFile;

        Assert.True(plan.SelfContained);
        Assert.True(plan.SingleFile);
        Assert.False(plan.Installer);
        Assert.Equal("GNN.exe", plan.ExecutableName);
        Assert.All(plan.ProtectedRelativePaths, path => Assert.True(DeliveryReadiness.IsProtectedRelativePath(path)));
    }

    [Theory]
    [InlineData("gnncfg/config.json", true)]
    [InlineData("gnncfg/logs/launcher.log", true)]
    [InlineData("rules/minecraft.json", true)]
    [InlineData("GNN.exe", false)]
    [InlineData("data/GNN.Core.dll", false)]
    [InlineData("../gnncfg/config.json", false)]
    [InlineData("C:/Users/evil/gnncfg/config.json", false)]
    public void ProtectedPathPolicyAllowsOnlyRelativeConfigRulesAndRejectsEscape(string relativePath, bool expected)
    {
        Assert.Equal(expected, DeliveryReadiness.IsProtectedRelativePath(relativePath));
    }

    [Fact]
    public void PackageLayoutVerificationAcceptsExecutableAndDocumentsProtectedConfig()
    {
        using var fixture = new DeliveryFixture();
        File.WriteAllBytes(Path.Combine(fixture.Root, DeliveryReadiness.ExecutableName), [1, 2, 3]);
        Directory.CreateDirectory(Path.Combine(fixture.Root, "rules"));

        var verification = DeliveryReadiness.VerifyPackageLayout(fixture.Root, DeliveryReadiness.SelfContainedSingleFile);

        Assert.True(verification.ExecutablePresent);
        Assert.True(verification.ExecutableNonEmpty);
        Assert.True(verification.ProtectedPathsDocumented);
        Assert.Empty(verification.Issues);
    }

    [Fact]
    public void PackageLayoutVerificationReportsMissingOrEmptyExecutable()
    {
        using var fixture = new DeliveryFixture();

        var missing = DeliveryReadiness.VerifyPackageLayout(fixture.Root, DeliveryReadiness.PortableFolder);
        Assert.False(missing.ExecutablePresent);
        Assert.Contains("executableMissing", missing.Issues);

        File.WriteAllBytes(Path.Combine(fixture.Root, DeliveryReadiness.ExecutableName), []);
        var empty = DeliveryReadiness.VerifyPackageLayout(fixture.Root, DeliveryReadiness.PortableFolder);
        Assert.False(empty.ExecutableNonEmpty);
        Assert.Contains("executableEmpty", empty.Issues);
    }

    [Fact]
    public void InstallerAndSelfUpdateRemainBlockedUntilRealExternalAcceptance()
    {
        var installer = DeliveryReadiness.Installer();
        var selfUpdate = DeliveryReadiness.SelfUpdate();

        Assert.False(installer.Allowed);
        Assert.False(selfUpdate.Allowed);
        Assert.Contains(installer.Requirements, pair => pair.Key == "signedInstaller");
        Assert.Contains(installer.Requirements, pair => pair.Key == "cleanMachineAcceptance");
        Assert.Contains(selfUpdate.Requirements, pair => pair.Key == "httpsUpdateServer");
        Assert.Contains(selfUpdate.Requirements, pair => pair.Key == "rollbackPolicy");
        Assert.Contains(selfUpdate.Requirements, pair => pair.Key == "realAcceptance");
    }

    private sealed class DeliveryFixture : IDisposable
    {
        public string Root { get; } = Path.Combine(
            Path.GetTempPath(),
            "gnn-delivery-tests",
            Guid.NewGuid().ToString("N"));

        public DeliveryFixture() => Directory.CreateDirectory(Root);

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
