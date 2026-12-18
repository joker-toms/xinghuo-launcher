using GNN.Core;
using Xunit;

namespace GNN.Tests;

public sealed class CodeSigningTrustReadinessTests
{
    [Fact]
    public void MissingTrustObservationReportsUnverifiedChainTimestampRevocationAndManifestSignature()
    {
        var readiness = CodeSigningTrustEvaluator.Evaluate(CreateManifest(), ["AB:CD:EF"], null);

        Assert.True(readiness.SignatureConfigured);
        Assert.True(readiness.PublisherThumbprintAllowed);
        Assert.False(readiness.PackageSignatureVerified);
        Assert.False(readiness.TrustChainRootedToTrustedRoot);
        Assert.False(readiness.CodeSigningEkuConfirmed);
        Assert.False(readiness.TimestampValid);
        Assert.False(readiness.RevocationCheckedAndClean);
        Assert.False(readiness.ManifestSignatureVerified);
        Assert.False(readiness.RealTrustAcceptanceCompleted);
        Assert.False(readiness.TrustReadyForSignedArtifactAcceptance);
        Assert.Contains("trustVerificationObservationMissing", readiness.BlockingIssues);
        Assert.Contains("trustChainNotRootedToTrustedRoot", readiness.BlockingIssues);
        Assert.Contains("timestampNotValid", readiness.BlockingIssues);
        Assert.Contains("revocationNotCheckedOrClean", readiness.BlockingIssues);
        Assert.Contains("manifestSignatureNotVerified", readiness.BlockingIssues);
    }

    [Fact]
    public void VerifiedObservationCompletesTrustReadinessWhenPublisherThumbprintIsAllowed()
    {
        var observation = CreateObservation();

        var readiness = CodeSigningTrustEvaluator.Evaluate(CreateManifest(), ["AB:CD:EF"], observation);

        Assert.True(readiness.PackageSignatureVerified);
        Assert.True(readiness.TrustChainRootedToTrustedRoot);
        Assert.True(readiness.CodeSigningEkuConfirmed);
        Assert.True(readiness.TimestampValid);
        Assert.True(readiness.RevocationCheckedAndClean);
        Assert.True(readiness.ManifestSignatureVerified);
        Assert.True(readiness.RealTrustAcceptanceCompleted);
        Assert.True(readiness.TrustReadyForSignedArtifactAcceptance);
        Assert.Empty(readiness.BlockingIssues);
        Assert.Contains("trustChainRootedToTrustedRoot", readiness.CompletedChecks);
        Assert.Contains("timestampValid", readiness.CompletedChecks);
        Assert.Contains("revocationCheckedAndClean", readiness.CompletedChecks);
    }

    [Fact]
    public void VerifiedObservationDoesNotBypassPublisherThumbprintAllowlist()
    {
        var readiness = CodeSigningTrustEvaluator.Evaluate(CreateManifest(), ["ZZ:ZZ:ZZ"], CreateObservation());

        Assert.True(readiness.TrustChainRootedToTrustedRoot);
        Assert.False(readiness.PublisherThumbprintAllowed);
        Assert.False(readiness.TrustReadyForSignedArtifactAcceptance);
        Assert.Contains("publisherThumbprintNotAllowed", readiness.BlockingIssues);
    }

    [Fact]
    public void RevocationCheckedButStatusUncleanBlocksTrustAcceptance()
    {
        var observation = CreateObservation(RevocationStatusClean: false);

        var readiness = CodeSigningTrustEvaluator.Evaluate(CreateManifest(), ["AB:CD:EF"], observation);

        Assert.True(readiness.RealTrustAcceptanceCompleted);
        Assert.False(readiness.RevocationCheckedAndClean);
        Assert.False(readiness.TrustReadyForSignedArtifactAcceptance);
        Assert.Contains("revocationNotCheckedOrClean", readiness.BlockingIssues);
    }

    [Fact]
    public void MissingManifestSignatureVerificationBlocksTrustAcceptance()
    {
        var observation = CreateObservation(ManifestSignatureVerified: false);

        var readiness = CodeSigningTrustEvaluator.Evaluate(CreateManifest(), ["AB:CD:EF"], observation);

        Assert.False(readiness.ManifestSignatureVerified);
        Assert.False(readiness.TrustReadyForSignedArtifactAcceptance);
        Assert.Contains("manifestSignatureNotVerified", readiness.BlockingIssues);
    }

    private static UpdateReleaseManifest CreateManifest()
    {
        return new UpdateReleaseManifest(
            AppVersion: "0.1.0",
            PackageFileName: "GNN-update.zip",
            PackageSize: 1,
            PackageSha256: new string('a', 64),
            UpdateServerUrl: "https://update.example.test/release.json",
            SignatureFormat: "Authenticode",
            Signature: "fixture-package-signature",
            PublisherCertificateThumbprint: "AB:CD:EF",
            RollbackInstruction: "保留备份；失败时还原程序文件、配置备份和实例清单。",
            ReleaseNotesUrl: "https://example.test/release-notes",
            PackageDownloadUrl: "https://update.example.test/GNN-update.zip",
            ManifestSignature: "fixture-manifest-signature");
    }

    private static CodeSigningTrustObservation CreateObservation(
        bool ManifestSignatureVerified = true,
        bool RevocationStatusClean = true)
    {
        return new CodeSigningTrustObservation(
            PackageSignatureVerified: true,
            TrustChainRootedToTrustedRoot: true,
            CodeSigningEkuConfirmed: true,
            TimestampValid: true,
            RevocationChecked: true,
            RevocationStatusClean: RevocationStatusClean,
            ManifestSignatureVerified: ManifestSignatureVerified,
            RealTrustAcceptanceCompleted: true,
            EvidenceNotes: ["离线夹具观察结果；不代表已在本机调用操作系统可信链或吊销检查。"]);
    }
}
