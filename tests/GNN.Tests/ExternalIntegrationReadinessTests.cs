using System.Security.Cryptography;
using GNN.Core;
using Xunit;

namespace GNN.Tests;

public sealed class ExternalIntegrationReadinessTests
{
    [Fact]
    public void MicrosoftEmptyConfigReportsConfigAndRealAcceptanceBlockersWithoutNetwork()
    {
        var check = ExternalIntegrationReadiness.Microsoft(new LauncherConfig());

        Assert.False(check.ConfigComplete);
        Assert.False(check.RealAcceptanceCompleted);
        Assert.False(check.ReadyForExternalUse);
        // 分发版把已批准的客户端 ID 内置成默认值，空配置不再缺 approvedClientId；缺的是账户资料本身的几条。
        Assert.DoesNotContain("approvedClientId", check.MissingRequirements);
        Assert.Equal(LauncherConfig.BundledMsClientId, new LauncherConfig().MsClientId);
        Assert.Contains("refreshTokenRecovery", check.MissingRequirements);
        Assert.Contains("entitlementAndProfileSession", check.MissingRequirements);
        Assert.Contains("realAcceptance", check.MissingRequirements);
        Assert.Contains("passwordNotPersistedByConfigModel", check.CompletedChecks);
    }

    [Fact]
    public void MicrosoftCompleteLocalConfigStillRequiresRealExternalAcceptance()
    {
        var config = new LauncherConfig
        {
            AccountType = "microsoft",
            MsClientId = "11111111-1111-1111-1111-111111111111",
            MsRefreshToken = "refresh-token",
            MsUsername = "ProfileName",
            MsUuid = "00000000000000000000000000000000",
            MsAccessToken = "minecraft-access-token",
            MsProfileExpiresAt = DateTimeOffset.UtcNow.AddMinutes(30).ToString("o"),
        };

        var check = ExternalIntegrationReadiness.Microsoft(config, realAcceptanceCompleted: false);

        Assert.True(check.ConfigComplete);
        Assert.False(check.ReadyForExternalUse);
        Assert.Contains("realAcceptance", check.MissingRequirements);
    }

    [Fact]
    public void ExternalAuthRejectsNonHttpsServerMissingTokensAndMissingInjectorArtifact()
    {
        var check = ExternalIntegrationReadiness.ExternalAuth(new LauncherConfig(), null);

        Assert.False(check.ConfigComplete);
        Assert.False(check.ReadyForExternalUse);
        Assert.Contains("authServerHttps", check.MissingRequirements);
        Assert.Contains("externalTokenProfileFields", check.MissingRequirements);
        Assert.Contains("authlibInjectorArtifact", check.MissingRequirements);
        Assert.Contains("jvmAgentInstallOrderVerified", check.MissingRequirements);
    }

    [Fact]
    public void ExternalAuthCompleteLocalDocumentStillRequiresRealLoginAndServerAcceptance()
    {
        var artifact = new ExternalAuthArtifact(
            "https://example.test/authlib-injector.jar",
            ArchiveSize: 1,
            ArchiveSha256: new string('0', 64),
            PrivateDirectory: "gnncfg/authlib");
        var config = new LauncherConfig
        {
            AccountType = "external",
            ExternalAuthServer = "https://auth.example.test/api/yggdrasil",
            ExternalUsername = "ExternalName",
            ExternalUuid = "11111111111111111111111111111111",
            ExternalAccessToken = "external-access-token",
            ExternalClientToken = "external-client-token",
            ExternalProfileExpiresAt = DateTimeOffset.UtcNow.AddMinutes(30).ToString("o"),
        };

        var check = ExternalIntegrationReadiness.ExternalAuth(config, artifact, realAcceptanceCompleted: false);

        Assert.True(check.ConfigComplete);
        Assert.False(check.ReadyForExternalUse);
        Assert.Contains("realAcceptance", check.MissingRequirements);
        Assert.Contains("jvmAgentInstallOrderVerified", check.MissingRequirements);
    }

    [Fact]
    public void ReleaseChannelReuseOfflineHashSignatureCheckAndGatesExternalReleaseOnRealAcceptance()
    {
        using var fixture = new ReleaseFixture();
        var bytes = new byte[] { 1, 2, 3 };
        File.WriteAllBytes(fixture.PackagePath, bytes);
        var manifest = new UpdateReleaseManifest(
            AppVersion: "0.0.7",
            PackageFileName: "GNN.exe",
            PackageSize: bytes.Length,
            PackageSha256: Convert.ToHexString(SHA256.HashData(bytes)).ToLowerInvariant(),
            UpdateServerUrl: "https://update.example.test/gnn/manifest.json",
            SignatureFormat: "CMS",
            Signature: "detached-signature",
            PublisherCertificateThumbprint: "AB:CD:EF",
            RollbackInstruction: "保留上一版本包、配置与实例清单；失败时还原程序文件，不删除用户实例。",
            ReleaseNotesUrl: "https://update.example.test/gnn/release-notes",
            PackageDownloadUrl: "https://update.example.test/gnn/GNN-update.zip");

        var check = ExternalIntegrationReadiness.ReleaseChannel(
            manifest,
            fixture.PackagePath,
            new[] { "AB:CD:EF" },
            realAcceptanceCompleted: false);

        Assert.False(check.Channel.ReadyForAutoUpdate);
        Assert.False(check.Channel.CodeSigningTrustReady);
        Assert.False(check.RealAcceptanceCompleted);
        Assert.False(check.ReadyForExternalRelease);
        Assert.Contains("realAcceptance", check.ExternalMissing);
        Assert.Contains("trustVerificationObservationMissing", check.Channel.BlockingIssues);
        Assert.Contains("packageSignatureNotVerified", check.Channel.BlockingIssues);
        Assert.Contains("revocationNotCheckedOrClean", check.Channel.BlockingIssues);
        Assert.Contains("backupRollbackObservationMissing", check.Channel.BlockingIssues);
        Assert.False(check.Channel.BackupRollback.BackupRollbackReady);
        Assert.Contains("replacementRestartObservationMissing", check.Channel.BlockingIssues);
        Assert.False(check.Channel.ReplacementRestart.ReplacementRestartReady);
    }

    private sealed class ReleaseFixture : IDisposable
    {
        public string Root { get; } = Path.Combine(
            Path.GetTempPath(),
            "gnn-release-integration-tests",
            Guid.NewGuid().ToString("N"));

        public string PackagePath => Path.Combine(Root, "GNN.exe");

        public ReleaseFixture() => Directory.CreateDirectory(Root);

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
