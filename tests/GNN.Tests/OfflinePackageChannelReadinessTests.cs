using System.Security.Cryptography;
using System.Text;
using GNN.Core;
using Xunit;

namespace GNN.Tests;

public sealed class OfflinePackageChannelReadinessTests
{
    [Fact]
    public void OfflineChannelDoesNotRequireHttpsServerAndReportsMissingLocalInputs()
    {
        var ready = ReleaseClosureReadiness.EvaluateOfflinePackageChannel(null, null, null, []);

        Assert.False(ready.LocalManifestPresent);
        Assert.False(ready.LocalPackagePresent);
        Assert.False(ready.PackageHashReady);
        Assert.False(ready.SignatureConfigured);
        Assert.False(ready.TrustedPublisherConfigured);
        Assert.False(ready.RollbackConfigured);
        Assert.False(ready.ReadyForOfflineInspection);
        Assert.False(ready.ReadyForProgramReplacement);
        Assert.Contains("updateManifestMissing", ready.BlockingIssues);
        Assert.Contains("localManifestPathMissing", ready.BlockingIssues);
        Assert.Contains("packageFileMissing", ready.BlockingIssues);
        Assert.Contains("signatureNotConfigured", ready.BlockingIssues);
        Assert.Contains("trustedPublisherNotConfigured", ready.BlockingIssues);
        Assert.Contains("rollbackPolicyMissing", ready.BlockingIssues);
        Assert.DoesNotContain("updateServerUrlNotHttps", ready.BlockingIssues);
        Assert.Contains("programReplacementBlockedByDesign", ready.BlockingIssues);
    }

    [Fact]
    public void OfflinePackageChannelAcceptsLocalHashSignaturePublisherAndRollbackDocumentButBlocksReplacement()
    {
        using var fixture = new OfflineChannelFixture();
        var bytes = Encoding.UTF8.GetBytes("offline-package");
        File.WriteAllBytes(fixture.PackagePath, bytes);
        File.WriteAllText(fixture.ManifestPath, "{\"appVersion\":\"0.0.7\"}");
        var manifest = new UpdateReleaseManifest(
            AppVersion: "0.0.7",
            PackageFileName: "GNN.exe",
            PackageSize: bytes.Length,
            PackageSha256: Convert.ToHexString(SHA256.HashData(bytes)).ToLowerInvariant(),
            UpdateServerUrl: "",
            SignatureFormat: "CMS",
            Signature: "offline-detached-signature",
            PublisherCertificateThumbprint: "AB:CD:EF",
            RollbackInstruction: "保留上一版本包、配置与实例清单；失败时还原程序文件，不删除用户实例。",
            ReleaseNotesUrl: "");

        var ready = ReleaseClosureReadiness.EvaluateOfflinePackageChannel(
            manifest,
            fixture.ManifestPath,
            fixture.PackagePath,
            ["AB:CD:EF"],
            realAcceptanceCompleted: false);

        Assert.True(ready.LocalManifestPresent);
        Assert.True(ready.LocalPackagePresent);
        Assert.True(ready.PackageHashReady);
        Assert.True(ready.SignatureConfigured);
        Assert.True(ready.TrustedPublisherConfigured);
        Assert.True(ready.RollbackConfigured);
        Assert.True(ready.ReadyForOfflineInspection);
        Assert.False(ready.ReadyForProgramReplacement);
        Assert.Contains("realAcceptance", ready.BlockingIssues);
        Assert.Contains("programReplacementBlockedByDesign", ready.BlockingIssues);
        Assert.DoesNotContain("updateServerUrlNotHttps", ready.BlockingIssues);
        Assert.Contains("packageSizeAndSha256VerifiedLocally", ready.CompletedChecks);
        Assert.Contains("offlineEvaluationHasNoNetworkDownloadOrInstallSideEffect", ready.CompletedChecks);
    }

    [Fact]
    public void OfflinePackageChannelRejectsPackageSha256Mismatch()
    {
        using var fixture = new OfflineChannelFixture();
        var bytes = Encoding.UTF8.GetBytes("offline-package");
        File.WriteAllBytes(fixture.PackagePath, bytes);
        File.WriteAllText(fixture.ManifestPath, "{\"appVersion\":\"0.0.7\"}");
        var manifest = new UpdateReleaseManifest(
            AppVersion: "0.0.7",
            PackageFileName: "GNN.exe",
            PackageSize: bytes.Length,
            PackageSha256: new string('0', 64),
            UpdateServerUrl: "",
            SignatureFormat: "CMS",
            Signature: "offline-detached-signature",
            PublisherCertificateThumbprint: "AB:CD:EF",
            RollbackInstruction: "保留上一版本包、配置与实例清单；失败时还原程序文件，不删除用户实例。",
            ReleaseNotesUrl: "");

        var ready = ReleaseClosureReadiness.EvaluateOfflinePackageChannel(
            manifest,
            fixture.ManifestPath,
            fixture.PackagePath,
            ["AB:CD:EF"]);

        Assert.True(ready.LocalPackagePresent);
        Assert.False(ready.PackageHashReady);
        Assert.False(ready.ReadyForOfflineInspection);
        Assert.False(ready.ReadyForProgramReplacement);
        Assert.Contains("packageSha256Mismatch", ready.BlockingIssues);
    }

    [Fact]
    public void OfflinePackageChannelRejectsUntrustedPublisherThumbprint()
    {
        using var fixture = new OfflineChannelFixture();
        var bytes = Encoding.UTF8.GetBytes("offline-package");
        File.WriteAllBytes(fixture.PackagePath, bytes);
        File.WriteAllText(fixture.ManifestPath, "{\"appVersion\":\"0.0.7\"}");
        var manifest = new UpdateReleaseManifest(
            AppVersion: "0.0.7",
            PackageFileName: "GNN.exe",
            PackageSize: bytes.Length,
            PackageSha256: Convert.ToHexString(SHA256.HashData(bytes)).ToLowerInvariant(),
            UpdateServerUrl: "",
            SignatureFormat: "CMS",
            Signature: "offline-detached-signature",
            PublisherCertificateThumbprint: "AB:CD:EF",
            RollbackInstruction: "保留上一版本包、配置与实例清单；失败时还原程序文件，不删除用户实例。",
            ReleaseNotesUrl: "");

        var ready = ReleaseClosureReadiness.EvaluateOfflinePackageChannel(
            manifest,
            fixture.ManifestPath,
            fixture.PackagePath,
            ["ZZ:ZZ:ZZ"]);

        Assert.True(ready.PackageHashReady);
        Assert.False(ready.TrustedPublisherConfigured);
        Assert.False(ready.ReadyForOfflineInspection);
        Assert.False(ready.ReadyForProgramReplacement);
        Assert.Contains("trustedPublisherNotConfigured", ready.BlockingIssues);
    }

    private sealed class OfflineChannelFixture : IDisposable
    {
        public string Root { get; } = Path.Combine(
            Path.GetTempPath(),
            "gnn-offline-package-channel-tests",
            Guid.NewGuid().ToString("N"));

        public string ManifestPath => Path.Combine(Root, "update-manifest.json");
        public string PackagePath => Path.Combine(Root, "GNN.exe");

        public OfflineChannelFixture() => Directory.CreateDirectory(Root);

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
