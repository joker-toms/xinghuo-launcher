using System.Security.Cryptography;
using GNN.Core;
using Xunit;

namespace GNN.Tests;

public sealed class ReleaseClosureReadinessTests
{
    [Fact]
    public void PrivateJavaProvisioningStaysBlockedWithoutApprovedArtifactOrRealAcceptance()
    {
        var readiness = ReleaseClosureReadiness.EvaluateJavaRuntime(null, 17, realAcceptanceCompleted: false);

        Assert.False(readiness.ReadyForProvisioning);
        Assert.Contains("distribution", readiness.MissingRequirements);
        Assert.Contains("license", readiness.MissingRequirements);
        Assert.Contains("checksum", readiness.MissingRequirements);
        Assert.Contains("realAcceptance", readiness.MissingRequirements);
    }

    [Fact]
    public void DocumentedJavaArtifactStillBlocksProvisioningUntilRealInstallAndLaunchAcceptance()
    {
        var artifact = new ApprovedJavaRuntimeArtifact(
            RequiredMajor: 17,
            Vendor: "FixtureVendor",
            Distribution: "FixtureOpenJDK",
            LicenseName: "Fixture License",
            LicenseUrl: "https://license.example.test/jdk",
            ArchiveUrl: "https://java.example.test/jdk.zip",
            ArchiveSize: 1024,
            ArchiveSha256: new string('a', 64),
            Architecture: "x64",
            PrivateDirectory: "runtime/java");

        var readiness = ReleaseClosureReadiness.EvaluateJavaRuntime(artifact, 17, realAcceptanceCompleted: false);

        Assert.True(readiness.ArtifactDocumented);
        Assert.True(readiness.LicenseDocumented);
        Assert.True(readiness.ChecksumDocumented);
        Assert.True(readiness.IsolatedDirectoryDocumented);
        Assert.True(readiness.MajorMatch);
        Assert.False(readiness.RealAcceptanceCompleted);
        Assert.False(readiness.ReadyForProvisioning);
        Assert.Contains("realAcceptance", readiness.MissingRequirements);
    }

    [Fact]
    public void LoaderAndModRollbackPlanDeletesOnlyJournaledNewFilesAndRestoresBackups()
    {
        using var fixture = new RollbackFixture();
        WriteFile(fixture.Root, "libraries/loader-lib.jar", "loader");
        WriteFile(fixture.Root, "mods/prereq-mod.jar", "mod");
        WriteFile(fixture.Root, "backups/existing-lib.jar", "backup");

        var journal = new ProvisioningRollbackJournal(
            InstallId: "install-fixture",
            Component: "loader-and-prerequisite-mod",
            StartedAt: DateTimeOffset.UtcNow,
            Entries:
            [
                new("libraries/loader-lib.jar", "loader", "AddedFile", false, null, null, "本轮新增"),
                new("mods/prereq-mod.jar", "prerequisite-mod", "AddedFile", false, null, null, "本轮新增"),
                new("libs/existing-lib.jar", "loader", "ReplacedFile", true, "backups/existing-lib.jar", null, "替换前备份"),
                new("saves/world/level.dat", "user-data", "AddedFile", false, null, null, "受保护路径"),
                new("mods/existing-mod.jar", "existing-mod", "AddedFile", true, null, null, "安装前已存在"),
            ],
            ProtectionPolicy: "不删除 saves、config、资源包、日志、崩溃报告或安装前已存在的文件。");

        var plan = ReleaseClosureReadiness.PlanRollback(journal, fixture.Root);

        Assert.False(plan.CanRollback);
        Assert.Equal(["libraries/loader-lib.jar", "mods/prereq-mod.jar"], plan.DeletableRelativePaths);
        Assert.Equal(["backups/existing-lib.jar"], plan.RestoreBackupRelativePaths);
        Assert.Contains("saves/world/level.dat", plan.ProtectedRelativePaths);
        Assert.Contains("mods/existing-mod.jar", plan.ProtectedRelativePaths);
        Assert.Equal(2, plan.Issues.Count);
    }

    [Fact]
    public void RollbackPlanRejectsPathEscape()
    {
        using var fixture = new RollbackFixture();
        var journal = new ProvisioningRollbackJournal(
            "install-fixture",
            "loader",
            DateTimeOffset.UtcNow,
            [new("../../Windows/System32/evil.dll", "loader", "AddedFile", false, null, null, "escape")],
            "保护实例目录");

        Assert.Throws<InvalidOperationException>(() => ReleaseClosureReadiness.PlanRollback(journal, fixture.Root));
    }

    [Fact]
    public void StaticSignatureConfigurationAloneDoesNotCompleteCodeSigningTrustChain()
    {
        using var fixture = new RollbackFixture();
        var packagePath = Path.Combine(fixture.Root, "GNN-update.zip");
        var bytes = System.Text.Encoding.UTF8.GetBytes("package");
        File.WriteAllBytes(packagePath, bytes);
        var hash = Convert.ToHexString(SHA256.HashData(bytes)).ToLowerInvariant();
        var manifest = new UpdateReleaseManifest(
            AppVersion: "0.1.0",
            PackageFileName: "GNN-update.zip",
            PackageSize: bytes.Length,
            PackageSha256: hash,
            UpdateServerUrl: "https://update.example.test/release.json",
            SignatureFormat: "authenticode",
            Signature: "configured-not-cryptographically-verified-by-this-test",
            PublisherCertificateThumbprint: "ABC123",
            RollbackInstruction: "保留上一版本包；更新失败时还原包、配置备份和实例清单。",
            ReleaseNotesUrl: "https://example.test/release-notes",
            PackageDownloadUrl: "https://update.example.test/GNN-update.zip",
            ManifestSignature: "configured-manifest-signature-not-verified-by-this-test");

        var ready = ReleaseClosureReadiness.EvaluateUpdateChannel(manifest, packagePath, ["ABC123"]);

        Assert.True(ready.PackageHashReady);
        Assert.True(ready.SignatureConfigured);
        Assert.True(ready.TrustedPublisherConfigured);
        Assert.True(ready.UpdateServerReady);
        Assert.True(ready.PackageDownloadUrlReady);
        Assert.True(ready.RollbackConfigured);
        Assert.False(ready.PackageSignatureVerified);
        Assert.False(ready.TrustChainRootedToTrustedRoot);
        Assert.False(ready.CodeSigningEkuConfirmed);
        Assert.False(ready.TimestampValid);
        Assert.False(ready.RevocationCheckedAndClean);
        Assert.False(ready.ManifestSignatureVerified);
        Assert.False(ready.RealTrustAcceptanceCompleted);
        Assert.False(ready.CodeSigningTrustReady);
        Assert.False(ready.ReadyForAutoUpdate);
        Assert.Contains("trustVerificationObservationMissing", ready.BlockingIssues);
        Assert.Contains("packageSignatureNotVerified", ready.BlockingIssues);
        Assert.Contains("trustChainNotRootedToTrustedRoot", ready.BlockingIssues);
        Assert.Contains("codeSigningEkuNotConfirmed", ready.BlockingIssues);
        Assert.Contains("timestampNotValid", ready.BlockingIssues);
        Assert.Contains("revocationNotCheckedOrClean", ready.BlockingIssues);
        Assert.Contains("manifestSignatureNotVerified", ready.BlockingIssues);
        Assert.Contains("realTrustAcceptanceMissing", ready.BlockingIssues);
    }

    [Fact]
    public void UpdateChannelAcceptsSuppliedTrustObservationButDoesNotInvokeRealOsVerification()
    {
        using var fixture = new RollbackFixture();
        var packagePath = Path.Combine(fixture.Root, "GNN-update.zip");
        var bytes = System.Text.Encoding.UTF8.GetBytes("package");
        File.WriteAllBytes(packagePath, bytes);
        var hash = Convert.ToHexString(SHA256.HashData(bytes)).ToLowerInvariant();
        var manifest = new UpdateReleaseManifest(
            AppVersion: "0.1.0",
            PackageFileName: "GNN-update.zip",
            PackageSize: bytes.Length,
            PackageSha256: hash,
            UpdateServerUrl: "https://update.example.test/release.json",
            SignatureFormat: "authenticode",
            Signature: "fixture-supplied-signature-observation",
            PublisherCertificateThumbprint: "ABC123",
            RollbackInstruction: "保留上一版本包；更新失败时还原包、配置备份和实例清单。",
            ReleaseNotesUrl: "https://example.test/release-notes",
            PackageDownloadUrl: "https://update.example.test/GNN-update.zip",
            ManifestSignature: "fixture-supplied-manifest-signature-observation",
            ReplacementRestartInstruction: "退出当前实例后，由受信外部更新流程替换程序文件并重启新实例；当前离线合同不执行退出、替换或重启。");
        var observation = new CodeSigningTrustObservation(
            PackageSignatureVerified: true,
            TrustChainRootedToTrustedRoot: true,
            CodeSigningEkuConfirmed: true,
            TimestampValid: true,
            RevocationChecked: true,
            RevocationStatusClean: true,
            ManifestSignatureVerified: true,
            RealTrustAcceptanceCompleted: true,
            EvidenceNotes: ["离线夹具观察结果；本测试不调用 WinVerifyTrust、X509Chain、OCSP/CRL 或时间戳机构。"]);

        var rollbackObservation = new UpdateBackupRollbackObservation(
            PreviousVersionPackageBackedUp: true,
            LauncherConfigurationBackedUp: true,
            InstanceManifestBackedUp: true,
            BackupInventoryRecorded: true,
            BackupChecksumsRecorded: true,
            RollbackJournalRecorded: true,
            RollbackPlanRestorable: true,
            ProtectedUserDataPreserved: true,
            RealRollbackAcceptanceCompleted: true,
            EvidenceNotes: ["离线夹具观察结果；本测试不复制备份、还原程序、退出实例、替换 GNN.exe 或重启。"]);
        var replacementRestartObservation = GreenReplacementRestartObservation();

        var ready = ReleaseClosureReadiness.EvaluateUpdateChannel(manifest, packagePath, ["ABC123"], observation, rollbackObservation, replacementRestartObservation);

        Assert.True(ready.PackageHashReady);
        Assert.True(ready.CodeSigningTrustReady);
        Assert.True(ready.BackupRollback.BackupRollbackReady);
        Assert.True(ready.ReplacementRestart.ReplacementRestartReady);
        Assert.True(ready.ReadyForAutoUpdate);
        Assert.Empty(ready.BlockingIssues);
    }

    [Fact]
    public void BackupRollbackObservationMissingBlocksAutoUpdateEvenWhenTrustObservationIsGreen()
    {
        using var fixture = new RollbackFixture();
        var packagePath = Path.Combine(fixture.Root, "GNN-update.zip");
        var bytes = System.Text.Encoding.UTF8.GetBytes("package");
        File.WriteAllBytes(packagePath, bytes);
        var hash = Convert.ToHexString(SHA256.HashData(bytes)).ToLowerInvariant();
        var manifest = new UpdateReleaseManifest(
            AppVersion: "0.1.0",
            PackageFileName: "GNN-update.zip",
            PackageSize: bytes.Length,
            PackageSha256: hash,
            UpdateServerUrl: "https://update.example.test/release.json",
            SignatureFormat: "authenticode",
            Signature: "fixture-supplied-signature-observation",
            PublisherCertificateThumbprint: "ABC123",
            RollbackInstruction: "保留上一版本包、配置与实例清单；失败时还原程序文件，不删除用户实例。",
            ReleaseNotesUrl: "https://example.test/release-notes",
            PackageDownloadUrl: "https://update.example.test/GNN-update.zip",
            ManifestSignature: "fixture-supplied-manifest-signature-observation");
        var trustObservation = new CodeSigningTrustObservation(
            PackageSignatureVerified: true,
            TrustChainRootedToTrustedRoot: true,
            CodeSigningEkuConfirmed: true,
            TimestampValid: true,
            RevocationChecked: true,
            RevocationStatusClean: true,
            ManifestSignatureVerified: true,
            RealTrustAcceptanceCompleted: true,
            EvidenceNotes: ["可信链观察结果；备份/回滚观察结果未提供。"]);

        var ready = ReleaseClosureReadiness.EvaluateUpdateChannel(manifest, packagePath, ["ABC123"], trustObservation);

        Assert.True(ready.CodeSigningTrustReady);
        Assert.True(ready.BackupRollback.RollbackPolicyConfigured);
        Assert.False(ready.BackupRollback.BackupRollbackReady);
        Assert.False(ready.ReadyForAutoUpdate);
        Assert.Contains("backupRollbackObservationMissing", ready.BlockingIssues);
        Assert.Contains("previousVersionPackageBackupMissing", ready.BlockingIssues);
        Assert.Contains("launcherConfigurationBackupMissing", ready.BlockingIssues);
        Assert.Contains("instanceManifestBackupMissing", ready.BlockingIssues);
        Assert.Contains("realRollbackAcceptanceMissing", ready.BlockingIssues);
    }

    [Fact]
    public void BackupRollbackReadinessRequiresConfigurationBackupAndRestorablePlanEvenWhenOtherBackupFieldsAreGreen()
    {
        using var fixture = new RollbackFixture();
        var packagePath = Path.Combine(fixture.Root, "GNN-update.zip");
        var bytes = System.Text.Encoding.UTF8.GetBytes("package");
        File.WriteAllBytes(packagePath, bytes);
        var hash = Convert.ToHexString(SHA256.HashData(bytes)).ToLowerInvariant();
        var manifest = new UpdateReleaseManifest(
            AppVersion: "0.1.0",
            PackageFileName: "GNN-update.zip",
            PackageSize: bytes.Length,
            PackageSha256: hash,
            UpdateServerUrl: "https://update.example.test/release.json",
            SignatureFormat: "authenticode",
            Signature: "fixture-supplied-signature-observation",
            PublisherCertificateThumbprint: "ABC123",
            RollbackInstruction: "保留上一版本包、配置与实例清单；失败时还原程序文件，不删除用户实例。",
            ReleaseNotesUrl: "https://example.test/release-notes",
            PackageDownloadUrl: "https://update.example.test/GNN-update.zip",
            ManifestSignature: "fixture-supplied-manifest-signature-observation");
        var trustObservation = GreenTrustObservation();
        var rollbackObservation = new UpdateBackupRollbackObservation(
            PreviousVersionPackageBackedUp: true,
            LauncherConfigurationBackedUp: false,
            InstanceManifestBackedUp: true,
            BackupInventoryRecorded: true,
            BackupChecksumsRecorded: true,
            RollbackJournalRecorded: true,
            RollbackPlanRestorable: false,
            ProtectedUserDataPreserved: true,
            RealRollbackAcceptanceCompleted: true,
            EvidenceNotes: ["离线夹具：配置备份与可恢复计划未完成。"]);

        var ready = ReleaseClosureReadiness.EvaluateUpdateChannel(manifest, packagePath, ["ABC123"], trustObservation, rollbackObservation);

        Assert.False(ready.BackupRollback.BackupRollbackReady);
        Assert.False(ready.ReadyForAutoUpdate);
        Assert.Contains("launcherConfigurationBackupMissing", ready.BlockingIssues);
        Assert.Contains("rollbackPlanNotRestorable", ready.BlockingIssues);
        Assert.DoesNotContain("previousVersionPackageBackupMissing", ready.BlockingIssues);
        Assert.DoesNotContain("instanceManifestBackupMissing", ready.BlockingIssues);
    }

    [Fact]
    public void DocumentedBackupJournalStillBlocksUntilRealFailureRestoreAndRestartAcceptance()
    {
        using var fixture = new RollbackFixture();
        var packagePath = Path.Combine(fixture.Root, "GNN-update.zip");
        var bytes = System.Text.Encoding.UTF8.GetBytes("package");
        File.WriteAllBytes(packagePath, bytes);
        var hash = Convert.ToHexString(SHA256.HashData(bytes)).ToLowerInvariant();
        var manifest = new UpdateReleaseManifest(
            AppVersion: "0.1.0",
            PackageFileName: "GNN-update.zip",
            PackageSize: bytes.Length,
            PackageSha256: hash,
            UpdateServerUrl: "https://update.example.test/release.json",
            SignatureFormat: "authenticode",
            Signature: "fixture-supplied-signature-observation",
            PublisherCertificateThumbprint: "ABC123",
            RollbackInstruction: "保留上一版本包、配置与实例清单；失败时还原程序文件，不删除用户实例。",
            ReleaseNotesUrl: "https://example.test/release-notes",
            PackageDownloadUrl: "https://update.example.test/GNN-update.zip",
            ManifestSignature: "fixture-supplied-manifest-signature-observation");
        var rollbackObservation = new UpdateBackupRollbackObservation(
            PreviousVersionPackageBackedUp: true,
            LauncherConfigurationBackedUp: true,
            InstanceManifestBackedUp: true,
            BackupInventoryRecorded: true,
            BackupChecksumsRecorded: true,
            RollbackJournalRecorded: true,
            RollbackPlanRestorable: true,
            ProtectedUserDataPreserved: true,
            RealRollbackAcceptanceCompleted: false,
            EvidenceNotes: ["离线夹具：未执行失败注入、真实还原、退出实例、程序替换或回滚后重启。"]);

        var ready = ReleaseClosureReadiness.EvaluateUpdateChannel(
            manifest,
            packagePath,
            ["ABC123"],
            GreenTrustObservation(),
            rollbackObservation);

        Assert.True(ready.BackupRollback.PreviousVersionPackageBackedUp);
        Assert.True(ready.BackupRollback.RollbackJournalRecorded);
        Assert.False(ready.BackupRollback.RealRollbackAcceptanceCompleted);
        Assert.False(ready.BackupRollback.BackupRollbackReady);
        Assert.False(ready.ReadyForAutoUpdate);
        Assert.Contains("realRollbackAcceptanceMissing", ready.BlockingIssues);
    }

    [Fact]
    public void ReplacementRestartObservationMissingBlocksAutoUpdateEvenWhenTrustAndBackupAreGreen()
    {
        using var fixture = new RollbackFixture();
        var packagePath = Path.Combine(fixture.Root, "GNN-update.zip");
        var bytes = System.Text.Encoding.UTF8.GetBytes("package");
        File.WriteAllBytes(packagePath, bytes);
        var hash = Convert.ToHexString(SHA256.HashData(bytes)).ToLowerInvariant();
        var manifest = GreenManifest(hash, bytes.Length);

        var ready = ReleaseClosureReadiness.EvaluateUpdateChannel(
            manifest,
            packagePath,
            ["ABC123"],
            GreenTrustObservation(),
            GreenBackupRollbackObservation());

        Assert.True(ready.CodeSigningTrustReady);
        Assert.True(ready.BackupRollback.BackupRollbackReady);
        Assert.False(ready.ReplacementRestart.ReplacementRestartReady);
        Assert.False(ready.ReadyForAutoUpdate);
        Assert.Contains("replacementRestartObservationMissing", ready.BlockingIssues);
    }

    [Fact]
    public void ReplacementRestartReadinessRequiresExitReplacementEntrypointAndHealthyNewInstance()
    {
        using var fixture = new RollbackFixture();
        var packagePath = Path.Combine(fixture.Root, "GNN-update.zip");
        var bytes = System.Text.Encoding.UTF8.GetBytes("package");
        File.WriteAllBytes(packagePath, bytes);
        var hash = Convert.ToHexString(SHA256.HashData(bytes)).ToLowerInvariant();
        var manifest = GreenManifest(hash, bytes.Length);
        var observation = new UpdateReplacementRestartObservation(
            RunningInstanceExitConfirmed: false,
            ProgramFilesReplaced: false,
            RestartEntrypointPrepared: false,
            NewInstanceLaunchedAndHealthy: false,
            RealReplacementRestartAcceptanceCompleted: true,
            EvidenceNotes: ["离线夹具：退出、替换、重启入口和新实例健康均未由外部受信流程确认。"]);

        var ready = ReleaseClosureReadiness.EvaluateUpdateChannel(
            manifest,
            packagePath,
            ["ABC123"],
            GreenTrustObservation(),
            GreenBackupRollbackObservation(),
            observation);

        Assert.False(ready.ReplacementRestart.ReplacementRestartReady);
        Assert.False(ready.ReadyForAutoUpdate);
        Assert.Contains("runningInstanceExitNotConfirmed", ready.BlockingIssues);
        Assert.Contains("programFilesNotReplaced", ready.BlockingIssues);
        Assert.Contains("restartEntrypointNotPrepared", ready.BlockingIssues);
        Assert.Contains("newInstanceNotLaunchedHealthy", ready.BlockingIssues);
        Assert.DoesNotContain("realReplacementRestartAcceptanceMissing", ready.BlockingIssues);
    }

    [Fact]
    public void DocumentedReplacementRestartStillBlocksUntilRealNewInstanceAcceptance()
    {
        using var fixture = new RollbackFixture();
        var packagePath = Path.Combine(fixture.Root, "GNN-update.zip");
        var bytes = System.Text.Encoding.UTF8.GetBytes("package");
        File.WriteAllBytes(packagePath, bytes);
        var hash = Convert.ToHexString(SHA256.HashData(bytes)).ToLowerInvariant();
        var manifest = GreenManifest(hash, bytes.Length);
        var observation = new UpdateReplacementRestartObservation(
            RunningInstanceExitConfirmed: true,
            ProgramFilesReplaced: true,
            RestartEntrypointPrepared: true,
            NewInstanceLaunchedAndHealthy: true,
            RealReplacementRestartAcceptanceCompleted: false,
            EvidenceNotes: ["离线夹具：未执行真实退出后替换、重启或替换后健康验收。"]);

        var ready = ReleaseClosureReadiness.EvaluateUpdateChannel(
            manifest,
            packagePath,
            ["ABC123"],
            GreenTrustObservation(),
            GreenBackupRollbackObservation(),
            observation);

        Assert.True(ready.ReplacementRestart.ProgramFilesReplaced);
        Assert.True(ready.ReplacementRestart.RestartEntrypointPrepared);
        Assert.False(ready.ReplacementRestart.RealReplacementRestartAcceptanceCompleted);
        Assert.False(ready.ReplacementRestart.ReplacementRestartReady);
        Assert.False(ready.ReadyForAutoUpdate);
        Assert.Contains("realReplacementRestartAcceptanceMissing", ready.BlockingIssues);
    }

    [Fact]
    public void UpdateChannelReadinessFailsWhenPackageHashSignaturePublisherServerOrRollbackIsMissing()
    {
        var manifest = new UpdateReleaseManifest(
            "0.1.0",
            "GNN-update.zip",
            1,
            new string('0', 64),
            "http://update.example.test",
            "",
            "",
            "",
            "",
            "");

        var readiness = ReleaseClosureReadiness.EvaluateUpdateChannel(manifest, null, []);

        Assert.False(readiness.PackageHashReady);
        Assert.False(readiness.SignatureConfigured);
        Assert.False(readiness.TrustedPublisherConfigured);
        Assert.False(readiness.UpdateServerReady);
        Assert.False(readiness.PackageDownloadUrlReady);
        Assert.False(readiness.RollbackConfigured);
        Assert.False(readiness.ReadyForAutoUpdate);
        Assert.Contains("packageFileMissing", readiness.BlockingIssues);
        Assert.Contains("signatureNotConfigured", readiness.BlockingIssues);
        Assert.Contains("trustedPublisherNotConfigured", readiness.BlockingIssues);
        Assert.Contains("updateServerUrlNotHttps", readiness.BlockingIssues);
        Assert.Contains("packageDownloadUrlNotHttps", readiness.BlockingIssues);
        Assert.Contains("rollbackPolicyMissing", readiness.BlockingIssues);
        Assert.Contains("replacementRestartPolicyMissing", readiness.BlockingIssues);
        Assert.False(readiness.ReplacementRestart.ReplacementRestartReady);
    }

    [Fact]
    public void LicenseBaselineKeepsExternalRuntimeAndThirdPartyModInventoryPending()
    {
        var licenses = ReleaseClosureReadiness.CurrentLicenseBaseline();

        Assert.DoesNotContain(licenses, item => item.BundledInLauncher);
        Assert.Contains(licenses, item => item.Name == "OpenJDK" && item.Status == "ExternalRuntimePending");
        Assert.Contains(licenses, item => item.Name.Contains("Minecraft") && item.Status == "ThirdPartyInventoryPending");
    }

    [Fact]
    public void CleanMachineChecklistSeparatesOfflineCoveredChecksFromFreshEnvironmentChecks()
    {
        var requirements = ReleaseClosureReadiness.CleanMachineRequirements();

        Assert.Equal(9, requirements.Count);
        Assert.All(requirements, item => Assert.False(string.IsNullOrWhiteSpace(item.RequiredEvidence)));
        Assert.Contains(requirements, item => item.Id == "CM-01" && item.RequiresCleanMachine);
        Assert.Contains(requirements, item => item.Id == "CM-04" && item.RequiresCleanMachine);
        Assert.Contains(requirements, item => item.Id == "CM-06" && item.RequiresCleanMachine);
        Assert.Contains(requirements, item => item.Id == "CM-03" && item.CurrentOfflineBaselineCovered);
        Assert.Contains(requirements, item => item.Id == "CM-08" && item.CurrentOfflineBaselineCovered);
    }

    private static CodeSigningTrustObservation GreenTrustObservation() => new(
        PackageSignatureVerified: true,
        TrustChainRootedToTrustedRoot: true,
        CodeSigningEkuConfirmed: true,
        TimestampValid: true,
        RevocationChecked: true,
        RevocationStatusClean: true,
        ManifestSignatureVerified: true,
        RealTrustAcceptanceCompleted: true,
        EvidenceNotes: ["离线夹具观察结果；不调用 WinVerifyTrust、X509Chain、OCSP/CRL 或时间戳机构。"]);

    private static UpdateBackupRollbackObservation GreenBackupRollbackObservation() => new(
        PreviousVersionPackageBackedUp: true,
        LauncherConfigurationBackedUp: true,
        InstanceManifestBackedUp: true,
        BackupInventoryRecorded: true,
        BackupChecksumsRecorded: true,
        RollbackJournalRecorded: true,
        RollbackPlanRestorable: true,
        ProtectedUserDataPreserved: true,
        RealRollbackAcceptanceCompleted: true,
        EvidenceNotes: ["离线夹具观察结果；不复制备份、还原程序、退出实例、替换 GNN.exe 或重启。"]);

    private static UpdateReplacementRestartObservation GreenReplacementRestartObservation() => new(
        RunningInstanceExitConfirmed: true,
        ProgramFilesReplaced: true,
        RestartEntrypointPrepared: true,
        NewInstanceLaunchedAndHealthy: true,
        RealReplacementRestartAcceptanceCompleted: true,
        EvidenceNotes: ["离线夹具观察结果；本测试不退出进程、不替换程序文件、不启动新实例或执行重启后健康复核。"]);

    private static UpdateReleaseManifest GreenManifest(string packageSha256, int packageSize) => new(
        AppVersion: "0.1.0",
        PackageFileName: "GNN-update.zip",
        PackageSize: packageSize,
        PackageSha256: packageSha256,
        UpdateServerUrl: "https://update.example.test/release.json",
        SignatureFormat: "authenticode",
        Signature: "fixture-supplied-signature-observation",
        PublisherCertificateThumbprint: "ABC123",
        RollbackInstruction: "保留上一版本包、配置与实例清单；失败时还原程序文件，不删除用户实例。",
        ReleaseNotesUrl: "https://example.test/release-notes",
        PackageDownloadUrl: "https://update.example.test/GNN-update.zip",
        ManifestSignature: "fixture-supplied-manifest-signature-observation",
        ReplacementRestartInstruction: "退出当前实例后，由受信外部更新流程替换程序文件并重启新实例；当前离线合同不执行退出、替换或重启。");

    private static void WriteFile(string root, string relativePath, string contents)
    {
        var path = Path.Combine(root, relativePath.Replace('/', Path.DirectorySeparatorChar));
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, contents);
    }

    private sealed class RollbackFixture : IDisposable
    {
        public string Root { get; } = Path.Combine(
            Path.GetTempPath(),
            "gnn-release-closure-tests",
            Guid.NewGuid().ToString("N"));

        public RollbackFixture() => Directory.CreateDirectory(Root);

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
