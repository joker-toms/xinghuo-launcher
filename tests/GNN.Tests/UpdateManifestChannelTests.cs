using System.Security.Cryptography;
using GNN.Core;
using Xunit;

namespace GNN.Tests;

public sealed class UpdateManifestChannelTests
{
    [Fact]
    public void ParseValidHttpsManifestMapsIntegrityAndDownloadFields()
    {
        var bytes = new byte[] { 9, 8, 7, 6 };
        var hash = Convert.ToHexString(SHA256.HashData(bytes)).ToLowerInvariant();
        var json = $$"""
        {
          "appVersion": "0.0.8",
          "packageFileName": "GNN-update.zip",
          "packageSize": {{bytes.Length}},
          "packageSha256": "{{hash}}",
          "packageDownloadUrl": "https://update.example.test/GNN-update.zip",
          "updateServerUrl": "https://update.example.test/manifest.json",
          "signatureFormat": "CMS",
          "signature": "configured-not-cryptographically-verified-by-this-test",
          "publisherCertificateThumbprint": "AB:CD:EF",
          "rollbackInstruction": "保留上一版本包；失败时还原程序文件，不删除用户实例。",
          "replacementRestartInstruction": "退出当前实例后，由受信外部更新流程替换程序文件并重启新实例。",
          "releaseNotesUrl": "https://update.example.test/release-notes"
        }
        """;

        var result = UpdateManifestParser.TryParse(json);

        Assert.True(result.IsValid);
        Assert.NotNull(result.Manifest);
        Assert.Equal("0.0.8", result.Manifest.AppVersion);
        Assert.Equal("GNN-update.zip", result.Manifest.PackageFileName);
        Assert.Equal(bytes.Length, result.Manifest.PackageSize);
        Assert.Equal(hash, result.Manifest.PackageSha256);
        Assert.Equal("https://update.example.test/GNN-update.zip", result.Manifest.PackageDownloadUrl);
        Assert.Equal("退出当前实例后，由受信外部更新流程替换程序文件并重启新实例。", result.Manifest.ReplacementRestartInstruction);
    }

    [Theory]
    [InlineData("packageDownloadUrl", "http://update.example.test/GNN-update.zip", "packageDownloadUrlNotHttps")]
    [InlineData("updateServerUrl", "http://update.example.test/manifest.json", "updateServerUrlNotHttps")]
    [InlineData("releaseNotesUrl", "http://update.example.test/release-notes", "releaseNotesUrlNotHttps")]
    public void ParseRejectsNonHttpsOptionalAndRequiredUrls(string fieldName, string url, string expectedIssue)
    {
        var bytes = new byte[] { 1, 2, 3 };
        var hash = Convert.ToHexString(SHA256.HashData(bytes)).ToLowerInvariant();
        var manifest = CreateManifest(bytes);
        var json = $$"""
        {
          "appVersion": "0.0.8",
          "packageFileName": "GNN-update.zip",
          "packageSize": {{bytes.Length}},
          "packageSha256": "{{hash}}",
          "packageDownloadUrl": "https://update.example.test/GNN-update.zip",
          "updateServerUrl": "https://update.example.test/manifest.json",
          "releaseNotesUrl": "https://update.example.test/release-notes",
          "{{fieldName}}": "{{url}}"
        }
        """;

        Assert.Contains(fieldName, json);
        Assert.Contains(url, json);

        var result = UpdateManifestParser.TryParse(json);

        Assert.False(result.IsValid);
        Assert.Contains(expectedIssue, result.Issues);
    }

    [Fact]
    public void ParseRejectsPackageFileNameTraversal()
    {
        var manifest = CreateManifest(new byte[] { 1 });
        var json = $$"""
        {
          "appVersion": "0.0.8",
          "packageFileName": "../GNN-update.zip",
          "packageSize": {{manifest.PackageSize}},
          "packageSha256": "{{manifest.PackageSha256}}",
          "packageDownloadUrl": "https://update.example.test/GNN-update.zip",
          "updateServerUrl": "https://update.example.test/manifest.json"
        }
        """;

        var result = UpdateManifestParser.TryParse(json);

        Assert.False(result.IsValid);
        Assert.Contains("packageFileNameUnsafe", result.Issues);
    }

    [Fact]
    public void ParseRejectsInvalidSha256()
    {
        var manifest = CreateManifest(new byte[] { 1 });
        var json = $$"""
        {
          "appVersion": "0.0.8",
          "packageFileName": "GNN-update.zip",
          "packageSize": {{manifest.PackageSize}},
          "packageSha256": "not-a-sha256",
          "packageDownloadUrl": "https://update.example.test/GNN-update.zip",
          "updateServerUrl": "https://update.example.test/manifest.json"
        }
        """;

        var result = UpdateManifestParser.TryParse(json);

        Assert.False(result.IsValid);
        Assert.Contains("packageSha256Invalid", result.Issues);
    }

    [Fact]
    public async Task DownloaderReusesLocallyVerifiedCandidateWithoutTransportCall()
    {
        using var fixture = new DownloadFixture();
        var bytes = new byte[] { 4, 5, 6 };
        var manifest = CreateManifest(bytes);
        var target = Path.Combine(fixture.Root, manifest.PackageFileName);
        await File.WriteAllBytesAsync(target, bytes);
        var transport = new FakeUpdatePackageTransport();
        var downloader = new UpdatePackageDownloader(transport);

        var result = await downloader.DownloadAsync(manifest, target);

        Assert.True(result.ReusedExisting);
        Assert.False(result.DownloadedFromRemote);
        Assert.False(transport.Called);
        Assert.Equal(bytes.Length, result.SizeBytes);
        Assert.Equal(manifest.PackageSha256, result.Sha256);
    }

    [Fact]
    public async Task DownloaderWritesVerifiedCandidateAndRemovesPartFile()
    {
        using var fixture = new DownloadFixture();
        var bytes = new byte[] { 7, 8, 9, 10 };
        var manifest = CreateManifest(bytes);
        var target = Path.Combine(fixture.Root, manifest.PackageFileName);
        var transport = new FakeUpdatePackageTransport(bytes);
        var downloader = new UpdatePackageDownloader(transport);

        var result = await downloader.DownloadAsync(manifest, target);

        Assert.False(result.ReusedExisting);
        Assert.True(result.DownloadedFromRemote);
        Assert.True(File.Exists(target));
        Assert.False(File.Exists(target + ".part"));
        Assert.Equal(Convert.ToHexString(SHA256.HashData(bytes)).ToLowerInvariant(), result.Sha256);
    }

    [Fact]
    public async Task DownloaderRejectsHashMismatchAndDeletesPartFile()
    {
        using var fixture = new DownloadFixture();
        var expected = new byte[] { 11, 12, 13 };
        var actual = new byte[] { 14, 15, 16 };
        var manifest = CreateManifest(expected);
        var target = Path.Combine(fixture.Root, manifest.PackageFileName);
        var transport = new FakeUpdatePackageTransport(actual);
        var downloader = new UpdatePackageDownloader(transport);

        await Assert.ThrowsAsync<InstallValidationException>(() => downloader.DownloadAsync(manifest, target));

        Assert.False(File.Exists(target));
        Assert.False(File.Exists(target + ".part"));
    }

    [Fact]
    public async Task DownloaderRejectsNonHttpsPackageUrlBeforeTransportCall()
    {
        using var fixture = new DownloadFixture();
        var bytes = new byte[] { 17, 18, 19 };
        var manifest = CreateManifest(bytes, "http://update.example.test/GNN-update.zip");
        var target = Path.Combine(fixture.Root, manifest.PackageFileName);
        var transport = new FakeUpdatePackageTransport(bytes);
        var downloader = new UpdatePackageDownloader(transport);

        await Assert.ThrowsAsync<InstallValidationException>(() => downloader.DownloadAsync(manifest, target));

        Assert.False(transport.Called);
        Assert.False(File.Exists(target));
    }

    private static UpdateReleaseManifest CreateManifest(byte[] bytes, string? packageDownloadUrl = null)
    {
        var hash = Convert.ToHexString(SHA256.HashData(bytes)).ToLowerInvariant();
        return new UpdateReleaseManifest(
            AppVersion: "0.0.8",
            PackageFileName: "GNN-update.zip",
            PackageSize: bytes.Length,
            PackageSha256: hash,
            UpdateServerUrl: "https://update.example.test/manifest.json",
            SignatureFormat: "CMS",
            Signature: "configured-not-verified",
            PublisherCertificateThumbprint: "AB:CD:EF",
            RollbackInstruction: "保留上一版本包；失败回滚，不删除用户实例。",
            ReleaseNotesUrl: "https://update.example.test/release-notes",
            PackageDownloadUrl: packageDownloadUrl ?? "https://update.example.test/GNN-update.zip");
    }

    private sealed class FakeUpdatePackageTransport : IUpdatePackageTransport
    {
        private readonly byte[]? _bytes;

        public FakeUpdatePackageTransport(byte[]? bytes = null)
        {
            _bytes = bytes;
        }

        public bool Called { get; private set; }

        public async Task DownloadToPartAsync(Uri packageUri, string partPath, CancellationToken cancellationToken)
        {
            Called = true;
            if (_bytes is not null)
            {
                await File.WriteAllBytesAsync(partPath, _bytes, cancellationToken);
            }
        }
    }

    private sealed class DownloadFixture : IDisposable
    {
        public string Root { get; } = Path.Combine(
            Path.GetTempPath(),
            "gnn-update-channel-tests",
            Guid.NewGuid().ToString("N"));

        public DownloadFixture() => Directory.CreateDirectory(Root);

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
