using GNN.Core;
using Xunit;

namespace GNN.Tests;

public sealed class InstallSourceFallbackTests
{
    [Fact]
    public async Task ArtifactAndAssetFallBackToSecondSourceAfterFirstFailure()
    {
        var first = new FakeInstallSource { Fail = true };
        var second = new FakeInstallSource();
        var fallback = new FallbackInstallSource(first, second);
        var artifact = new InstallArtifact("lib.jar", "https://example.invalid/lib.jar", null, 1, InstallArtifactKind.Library);

        var artifactBytes = await fallback.GetArtifactAsync(artifact, CancellationToken.None);
        var assetBytes = await fallback.GetAssetObjectAsync("hash", 1, CancellationToken.None);

        Assert.Equal(1, fallback.LastResolvedSourceIndex);
        Assert.Equal(1, first.ArtifactCalls);
        Assert.Equal(1, second.ArtifactCalls);
        Assert.Equal(1, first.AssetCalls);
        Assert.Equal(1, second.AssetCalls);
        Assert.Equal(second.ArtifactBytes, artifactBytes);
        Assert.Equal(second.AssetBytes, assetBytes);
    }

    [Fact]
    public async Task ResumableFallbackWritesPartFileFromSecondSource()
    {
        using var fixture = new TempPartFixture();
        var first = new FakeInstallSource { Fail = true };
        var second = new FakeInstallSource();
        var fallback = new FallbackInstallSource(first, second);
        var artifact = new InstallArtifact("lib.jar", "https://example.invalid/lib.jar", null, 1, InstallArtifactKind.Library);

        await fallback.DownloadArtifactToFileAsync(artifact, fixture.PartPath, CancellationToken.None);

        Assert.Equal(1, fallback.LastResolvedSourceIndex);
        Assert.Equal(1, first.ResumableArtifactCalls);
        Assert.Equal(1, second.ResumableArtifactCalls);
        Assert.Equal(second.ArtifactBytes, await File.ReadAllBytesAsync(fixture.PartPath));
    }

    [Fact]
    public async Task ResumableFallbackDeletesCorruptPartBeforeSecondSource()
    {
        using var fixture = new TempPartFixture();
        var first = new FakeInstallSource { Fail = true, WriteCorruptPartBeforeFail = true };
        var second = new FakeInstallSource { AppendExistingPart = true };
        var fallback = new FallbackInstallSource(first, second);
        var artifact = new InstallArtifact("lib.jar", "https://example.invalid/lib.jar", null, 1, InstallArtifactKind.Library);

        await fallback.DownloadArtifactToFileAsync(artifact, fixture.PartPath, CancellationToken.None);

        Assert.Equal(1, fallback.LastResolvedSourceIndex);
        Assert.Equal(second.ArtifactBytes, await File.ReadAllBytesAsync(fixture.PartPath));
    }

    [Fact]
    public async Task ThrowsInstallValidationExceptionWhenEverySourceFails()
    {
        var first = new FakeInstallSource { Fail = true };
        var second = new FakeInstallSource { Fail = true };
        var fallback = new FallbackInstallSource(first, second);
        var artifact = new InstallArtifact("lib.jar", "https://example.invalid/lib.jar", null, 1, InstallArtifactKind.Library);

        await Assert.ThrowsAsync<InstallValidationException>(() =>
            fallback.GetArtifactAsync(artifact, CancellationToken.None));
        Assert.Equal(-1, fallback.LastResolvedSourceIndex);
    }

    private sealed class FakeInstallSource : IInstallArtifactSource, IResumableInstallSource
    {
        public bool Fail { get; set; }
        public byte[] ArtifactBytes { get; } = [1, 2, 3];
        public byte[] AssetBytes { get; } = [4, 5, 6];
        public int ArtifactCalls { get; private set; }
        public int AssetCalls { get; private set; }
        public int ResumableArtifactCalls { get; private set; }
        public int ResumableAssetCalls { get; private set; }
        public bool WriteCorruptPartBeforeFail { get; set; }
        public bool AppendExistingPart { get; set; }

        public Task<byte[]> GetArtifactAsync(InstallArtifact artifact, CancellationToken cancellationToken)
        {
            ArtifactCalls++;
            if (Fail)
            {
                throw new InstallValidationException("模拟首个安装源失败");
            }

            return Task.FromResult(ArtifactBytes);
        }

        public Task<byte[]> GetAssetObjectAsync(string hash, long size, CancellationToken cancellationToken)
        {
            AssetCalls++;
            if (Fail)
            {
                throw new InstallValidationException("模拟首个资源源失败");
            }

            return Task.FromResult(AssetBytes);
        }

        public Task DownloadArtifactToFileAsync(InstallArtifact artifact, string partPath, CancellationToken cancellationToken)
        {
            ResumableArtifactCalls++;
            if (Fail)
            {
                if (WriteCorruptPartBeforeFail)
                {
                    File.WriteAllBytes(partPath, [9, 9, 9]);
                }

                throw new InstallValidationException("模拟首个续传源失败");
            }

            var existing = AppendExistingPart && File.Exists(partPath) ? File.ReadAllBytes(partPath) : [];
            File.WriteAllBytes(partPath, existing.Concat(ArtifactBytes).ToArray());
            return Task.CompletedTask;
        }

        public Task DownloadAssetObjectToFileAsync(string hash, long size, string partPath, CancellationToken cancellationToken)
        {
            ResumableAssetCalls++;
            if (Fail)
            {
                throw new InstallValidationException("模拟首个资源续传源失败");
            }

            File.WriteAllBytes(partPath, AssetBytes);
            return Task.CompletedTask;
        }
    }

    private sealed class TempPartFixture : IDisposable
    {
        public string PartPath { get; }

        public TempPartFixture()
        {
            Directory.CreateDirectory(Path.Combine(Path.GetTempPath(), "gnn-fallback-tests"));
            PartPath = Path.Combine(Path.GetTempPath(), "gnn-fallback-tests", Guid.NewGuid().ToString("N") + ".part");
        }

        public void Dispose()
        {
            try
            {
                if (File.Exists(PartPath))
                {
                    File.Delete(PartPath);
                }
            }
            catch
            {
                // 临时 .part 文件清理失败不影响测试结论。
            }
        }
    }
}
