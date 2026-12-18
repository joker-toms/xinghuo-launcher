using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using GNN.Core;
using Xunit;

namespace GNN.Tests;

public sealed class GameInstallerTests
{
    [Fact]
    public async Task InstallWritesVersionClientLibraryAssetsAndDescriptor()
    {
        using var fixture = new InstallFixture();
        var source = new FakeInstallSource();
        var assetBytes = Array.Empty<byte>();
        var assetHash = Convert.ToHexString(SHA1.HashData(assetBytes)).ToLowerInvariant();
        source.AssetBytes = assetBytes;
        source.Artifacts["index.json"] = Encoding.UTF8.GetBytes(JsonSerializer.Serialize(new
        {
            objects = new Dictionary<string, object>
            {
                ["oak.png"] = new { hash = assetHash, size = assetBytes.Length },
            },
        }));

        var version = SampleVersion();
        var report = await GameInstaller.InstallAsync(
            version,
            fixture.Root,
            "测试实例",
            "无",
            "",
            source);

        Assert.True(File.Exists(Path.Combine(fixture.Root, "versions", "test", "test.json")));
        Assert.True(File.Exists(Path.Combine(fixture.Root, "versions", "test", "test.jar")));
        Assert.True(File.Exists(Path.Combine(fixture.Root, "libraries", "com", "example", "lib", "1.0", "lib-1.0.jar")));
        Assert.True(File.Exists(Path.Combine(fixture.Root, "assets", "indexes", "test.json")));
        Assert.True(File.Exists(Path.Combine(fixture.Root, "assets", "objects", assetHash[..2], assetHash)));
        Assert.True(File.Exists(Path.Combine(fixture.Root, "instance.json")));
        Assert.Equal(1, report.Client.Downloaded);
        Assert.Equal(1, report.Libraries.Downloaded);
        Assert.Equal(0, report.Natives.Downloaded);
        Assert.Equal(1, report.AssetIndex.Downloaded);
        Assert.Equal(1, report.AssetObjects.Downloaded);
        Assert.True(report.DownloadedCount >= 2);
        Assert.Equal(0, report.SkippedCount);

        var descriptor = InstanceDescriptor.Load(fixture.Root);
        Assert.NotNull(descriptor);
        Assert.Equal("test", descriptor!.VersionId);
        Assert.Equal("managed", descriptor.Kind);
        Assert.Equal("ready", descriptor.Status);
    }

    [Fact]
    public async Task InstalledInstanceCanBuildLaunchPlan()
    {
        using var fixture = new InstallFixture();
        var source = new FakeInstallSource();
        var assetBytes = Array.Empty<byte>();
        var assetHash = Convert.ToHexString(SHA1.HashData(assetBytes)).ToLowerInvariant();
        source.AssetBytes = assetBytes;
        source.Artifacts["index.json"] = Encoding.UTF8.GetBytes(JsonSerializer.Serialize(new
        {
            objects = new Dictionary<string, object>
            {
                ["oak.png"] = new { hash = assetHash, size = assetBytes.Length },
            },
        }));

        await GameInstaller.InstallAsync(SampleVersion(), fixture.Root, "plan-instance", "无", "", source);
        var descriptor = InstanceDescriptor.Load(fixture.Root)!;
        var javaPath = Path.Combine(fixture.Root, "java.exe");
        File.WriteAllText(javaPath, "");

        var plan = LaunchPlanner.Build(descriptor, new LauncherConfig { JavaPath = javaPath }, javaPath);

        Assert.Equal("net.minecraft.client.main.Main", plan.MainClass);
        Assert.Equal("test", plan.AssetIndex);
        Assert.Equal(Path.Combine(fixture.Root, "assets"), plan.AssetsDirectory);
        Assert.Equal(Path.Combine(AppPaths.ConfigDir, "natives", "test"), plan.NativesDirectory);
        Assert.Equal(fixture.Root, plan.WorkingDirectory);
        Assert.Contains(plan.ClassPath, entry => entry.EndsWith(Path.Combine("versions", "test", "test.jar"), StringComparison.OrdinalIgnoreCase));
        Assert.Contains(plan.ClassPath, entry => entry.EndsWith(Path.Combine("libraries", "com", "example", "lib", "1.0", "lib-1.0.jar"), StringComparison.OrdinalIgnoreCase));
        Assert.DoesNotContain(plan.ClassPath, entry => entry.Contains("natives", StringComparison.OrdinalIgnoreCase));
        Assert.True(File.Exists(Path.Combine(fixture.Root, "assets", "objects", assetHash[..2], assetHash)));
    }

    [Theory]
    [InlineData(InstanceDescriptor.StatusInstalling)]
    [InlineData(InstanceDescriptor.StatusIncomplete)]
    [InlineData(InstanceDescriptor.StatusFailed)]
    public void NonReadyDescriptorIsBlockedBeforeLaunch(string status)
    {
        using var fixture = new InstallFixture();
        var descriptor = new InstanceDescriptor
        {
            Name = "bad-instance",
            MinecraftDir = fixture.Root,
            VersionId = "test",
            Status = status,
        };

        var exception = Assert.Throws<LaunchValidationException>(() =>
            LaunchPlanner.Build(descriptor, new LauncherConfig(), string.Empty));

        Assert.Contains(status, exception.Message, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task SecondInstallSkipsExistingVerifiedFiles()
    {
        using var fixture = new InstallFixture();
        var source = new FakeInstallSource();
        var assetBytes = Array.Empty<byte>();
        var assetHash = Convert.ToHexString(SHA1.HashData(assetBytes)).ToLowerInvariant();
        source.AssetBytes = assetBytes;
        source.Artifacts["index.json"] = Encoding.UTF8.GetBytes(JsonSerializer.Serialize(new
        {
            objects = new Dictionary<string, object>
            {
                ["grass.png"] = new { hash = assetHash, size = assetBytes.Length },
            },
        }));

        var version = SampleVersion();
        await GameInstaller.InstallAsync(version, fixture.Root, "instance", "无", "", source);
        var second = await GameInstaller.InstallAsync(version, fixture.Root, "instance", "无", "", source);

        Assert.True(second.SkippedCount >= 2);
        Assert.Equal(0, second.DownloadedCount);
        Assert.Equal(1, second.Client.Skipped);
        Assert.Equal(1, second.Libraries.Skipped);
        Assert.Equal(1, second.AssetIndex.Skipped);
        Assert.Equal(1, second.AssetObjects.Skipped);
    }

    [Fact]
    public async Task InstallWritesFreshFullInstanceManifestAndDetectsChangedFile()
    {
        using var fixture = new InstallFixture();
        var source = new FakeInstallSource();
        var assetBytes = Array.Empty<byte>();
        var assetHash = Convert.ToHexString(SHA1.HashData(assetBytes)).ToLowerInvariant();
        source.AssetBytes = assetBytes;
        source.Artifacts["index.json"] = Encoding.UTF8.GetBytes(JsonSerializer.Serialize(new
        {
            objects = new Dictionary<string, object>
            {
                ["oak.png"] = new { hash = assetHash, size = assetBytes.Length },
            },
        }));

        var report = await GameInstaller.InstallAsync(SampleVersion(), fixture.Root, "manifest-instance", "无", "", source);

        Assert.NotEmpty(report.InstalledFiles);
        Assert.Equal(64, report.ManifestSha256!.Length);
        var valid = await InstanceManifestService.VerifyAsync(fixture.Root);
        Assert.True(valid.IsValid);
        Assert.Equal(report.InstalledFiles.Count, valid.FileCount);
        Assert.Equal(0, valid.UnexpectedCount);

        var versionJson = Path.Combine(fixture.Root, "versions", "test", "test.json");
        File.AppendAllText(versionJson, " ");
        var changed = await InstanceManifestService.VerifyAsync(fixture.Root);
        Assert.False(changed.IsValid);
        Assert.Equal(1, changed.ChangedCount);
    }

    [Fact]
    public async Task InstallReportExposesPostInstallIntegrityReport()
    {
        using var fixture = new InstallFixture();
        var source = new FakeInstallSource();
        var assetBytes = Array.Empty<byte>();
        var assetHash = Convert.ToHexString(SHA1.HashData(assetBytes)).ToLowerInvariant();
        source.AssetBytes = assetBytes;
        source.Artifacts["index.json"] = Encoding.UTF8.GetBytes(JsonSerializer.Serialize(new
        {
            objects = new Dictionary<string, object>
            {
                ["oak.png"] = new { hash = assetHash, size = assetBytes.Length },
            },
        }));

        var report = await GameInstaller.InstallAsync(SampleVersion(), fixture.Root, "integrity-report", "无", "", source);

        Assert.NotNull(report.Integrity);
        Assert.True(report.Integrity!.IsValid);
        Assert.Equal(report.InstalledFiles.Count, report.Integrity.FileCount);
        Assert.Equal(0, report.Integrity.MissingCount);
        Assert.Equal(0, report.Integrity.ChangedCount);
        Assert.Equal(0, report.Integrity.UnexpectedCount);
    }

    [Fact]
    public async Task FreshInstanceManifestRejectsUnexpectedFile()
    {
        using var fixture = new InstallFixture();
        var source = new FakeInstallSource();
        var assetBytes = Array.Empty<byte>();
        var assetHash = Convert.ToHexString(SHA1.HashData(assetBytes)).ToLowerInvariant();
        source.AssetBytes = assetBytes;
        source.Artifacts["index.json"] = Encoding.UTF8.GetBytes(JsonSerializer.Serialize(new
        {
            objects = new Dictionary<string, object>
            {
                ["oak.png"] = new { hash = assetHash, size = assetBytes.Length },
            },
        }));

        await GameInstaller.InstallAsync(SampleVersion(), fixture.Root, "unexpected-instance", "无", "", source);
        File.WriteAllText(Path.Combine(fixture.Root, "unexpected.txt"), "extra");

        var report = await InstanceManifestService.VerifyAsync(fixture.Root);

        Assert.False(report.IsValid);
        Assert.Equal(1, report.UnexpectedCount);
    }

    [Fact]
    public async Task ResumableSourceCompletesInstallWithoutLeavingPartFiles()
    {
        using var fixture = new InstallFixture();
        var source = new FakeResumableSource();
        var assetBytes = Array.Empty<byte>();
        var assetHash = Convert.ToHexString(SHA1.HashData(assetBytes)).ToLowerInvariant();
        source.AssetBytes = assetBytes;
        source.Artifacts["index.json"] = Encoding.UTF8.GetBytes(JsonSerializer.Serialize(new
        {
            objects = new Dictionary<string, object>
            {
                ["oak.png"] = new { hash = assetHash, size = assetBytes.Length },
            },
        }));

        await GameInstaller.InstallAsync(SampleVersion(), fixture.Root, "resumable", "无", "", source);

        Assert.Empty(Directory.EnumerateFiles(fixture.Root, "*.part", SearchOption.AllDirectories));
        Assert.True(File.Exists(Path.Combine(fixture.Root, "versions", "test", "test.jar")));
    }

    [Theory]
    [InlineData(InstallArtifactKind.Library, "libraries/com/example/lib/1.0/lib.jar", "https://libraries.minecraft.net/com/example/lib/1.0/lib.jar", "https://bmclapi2.bangbang93.com/maven/com/example/lib/1.0/lib.jar")]
    [InlineData(InstallArtifactKind.ClientJar, "versions/1.20.1/1.20.1.jar", "https://piston-data.mojang.com/v1/objects/client/client.jar", "https://bmclapi2.bangbang93.com/version/1.20.1/client")]
    [InlineData(InstallArtifactKind.VersionJson, "", "https://launchermeta.mojang.com/mc/game/version/1.20.1.json", "https://bmclapi2.bangbang93.com/mc/game/version/1.20.1.json")]
    [InlineData(InstallArtifactKind.AssetIndex, "assets/indexes/1.20.1.json", "https://piston-meta.mojang.com/v1/packages/index/1.20.1.json", "https://bmclapi2.bangbang93.com/v1/packages/index/1.20.1.json")]
    public void ResolvesBmclapiKnownArtifactMappings(InstallArtifactKind kind, string relativePath, string sourceUrl, string expected)
    {
        var actual = OnlineInstallSource.ResolveUrl("bmclapi", kind, relativePath, sourceUrl);
        Assert.Equal(expected, actual);
    }

    [Fact]
    public void OfficialUrlIsLeftUnchanged()
    {
        var url = "https://libraries.minecraft.net/com/example/lib/1.0/lib.jar";
        var actual = OnlineInstallSource.ResolveUrl("official", InstallArtifactKind.Library, "", url);
        Assert.Equal(url, actual);
    }

    [Fact]
    public void UnknownHostIsNotRewrittenByBmclapi()
    {
        var url = "https://example.invalid/com/example/lib/1.0/lib.jar";
        var actual = OnlineInstallSource.ResolveUrl("bmclapi", InstallArtifactKind.Library, "", url);
        Assert.Equal(url, actual);
    }

    [Fact]
    public void AssetObjectUrlKeepsTwoCharHashPrefixOnBmclapi()
    {
        const string hash = "abcdef1234567890";
        var official = OnlineInstallSource.ResolveAssetObjectUrl("official", hash);
        var mirror = OnlineInstallSource.ResolveAssetObjectUrl("bmclapi", hash);

        Assert.Equal("https://resources.download.minecraft.net/ab/abcdef1234567890", official);
        Assert.Equal("https://bmclapi2.bangbang93.com/assets/ab/abcdef1234567890", mirror);
    }

    [Theory]
    [InlineData("../escape.jar")]
    [InlineData("..\\escape.jar")]
    [InlineData("/escape.jar")]
    public async Task UnsafeClientJarPathIsRejectedBeforeMaterialize(string relativePath)
    {
        using var fixture = new InstallFixture();
        var source = new FakeInstallSource();

        await Assert.ThrowsAsync<InstallValidationException>(() =>
            GameInstaller.InstallAsync(
                SampleVersion(clientPath: relativePath),
                fixture.Root,
                "instance",
                "无",
                "",
                source));

        Assert.Empty(Directory.EnumerateFileSystemEntries(fixture.Root));
    }

    [Theory]
    [InlineData("../../escape-library.jar")]
    [InlineData("libraries/../../escape-library.jar")]
    public async Task UnsafeLibraryPathIsRejectedBeforeMaterialize(string relativePath)
    {
        using var fixture = new InstallFixture();
        var source = new FakeInstallSource();

        await Assert.ThrowsAsync<InstallValidationException>(() =>
            GameInstaller.InstallAsync(
                SampleVersion(libraryPath: relativePath),
                fixture.Root,
                "instance",
                "无",
                "",
                source));

        Assert.Empty(Directory.EnumerateFileSystemEntries(fixture.Root));
    }

    [Fact]
    public async Task UnsafeAssetObjectPathIsRejectedBeforeMaterialize()
    {
        using var fixture = new InstallFixture();
        var source = new FakeInstallSource();
        var assetBytes = Array.Empty<byte>();
        var assetHash = Convert.ToHexString(SHA1.HashData(assetBytes)).ToLowerInvariant();
        source.AssetBytes = assetBytes;
        source.Artifacts["index.json"] = Encoding.UTF8.GetBytes(JsonSerializer.Serialize(new
        {
            objects = new Dictionary<string, object>
            {
                ["oak.png"] = new { hash = "../../escape", size = assetBytes.Length },
            },
        }));

        await Assert.ThrowsAsync<InstallValidationException>(() =>
            GameInstaller.InstallAsync(SampleVersion(), fixture.Root, "instance", "无", "", source));

        Assert.Empty(Directory.EnumerateFileSystemEntries(fixture.Root));
    }

    [Fact]
    public async Task HashMismatchIsRejectedBeforeWrite()
    {
        using var fixture = new InstallFixture();
        var source = new FakeInstallSource();
        var version = SampleVersion(clientSha1: "0000000000000000000000000000000000000000");
        source.Artifacts["client.jar"] = new byte[] { 1, 2, 3 };

        await Assert.ThrowsAsync<InstallValidationException>(() =>
            GameInstaller.InstallAsync(version, fixture.Root, "instance", "无", "", source));

        Assert.False(File.Exists(Path.Combine(fixture.Root, "versions", "test", "test.jar")));
    }

    [Fact]
    public async Task ParentVersionChainIsInstalledAndMergedByResolver()
    {
        using var fixture = new InstallFixture();
        var source = new FakeInstallSource();
        var assetBytes = Array.Empty<byte>();
        var assetHash = Convert.ToHexString(SHA1.HashData(assetBytes)).ToLowerInvariant();
        source.AssetBytes = assetBytes;
        source.Artifacts["parent-index.json"] = Encoding.UTF8.GetBytes(JsonSerializer.Serialize(new
        {
            objects = new Dictionary<string, object>
            {
                ["oak.png"] = new { hash = assetHash, size = assetBytes.Length },
            },
        }));

        var parentBase = SampleVersion(id: "parent", mainClass: "ParentMain", assetIndexId: "parent-index", indexUrl: "parent-index.json");
        var parent = new VersionJson
        {
            Id = parentBase.Id,
            MainClass = parentBase.MainClass,
            Assets = parentBase.Assets,
            AssetIndex = parentBase.AssetIndex,
            Downloads = parentBase.Downloads,
            Libraries =
            [
                new VersionLibrary
                {
                    Name = "com.example:parent-lib:1.0",
                    Downloads = new VersionDownloads
                    {
                        Artifact = new VersionArtifact
                        {
                            Url = "parent-lib.jar",
                            Size = 1,
                        },
                    },
                },
            ],
        };
        var child = new VersionJson
        {
            Id = "child",
            InheritsFrom = "parent",
        };

        await GameInstaller.InstallAsync([parent, child], fixture.Root, "chain-instance", "无", "", source);

        Assert.True(File.Exists(Path.Combine(fixture.Root, "versions", "parent", "parent.json")));
        Assert.True(File.Exists(Path.Combine(fixture.Root, "versions", "child", "child.json")));
        Assert.True(File.Exists(Path.Combine(fixture.Root, "libraries", "com", "example", "parent-lib", "1.0", "parent-lib-1.0.jar")));

        var chain = VersionChain.Load(fixture.Root, "child");
        Assert.Equal(2, chain.Nodes.Count);
        Assert.Equal("ParentMain", chain.LastText(node => node.MainClass));
        Assert.Equal("parent-index", chain.LastText(node => node.AssetIndex?.Id));
    }

    [Fact]
    public async Task MissingParentVersionIsRejectedBeforeInstallingArtifacts()
    {
        using var fixture = new InstallFixture();
        var source = new FakeInstallSource();
        var child = new VersionJson
        {
            Id = "child",
            InheritsFrom = "parent",
        };

        await Assert.ThrowsAsync<InstallValidationException>(() =>
            GameInstaller.InstallAsync([child], fixture.Root, "orphan", "无", "", source));

        Assert.False(File.Exists(Path.Combine(fixture.Root, "versions", "child", "child.json")));
        Assert.False(File.Exists(Path.Combine(fixture.Root, "instance.json")));
        Assert.Empty(Directory.EnumerateFileSystemEntries(fixture.Root));
    }

    [Fact]
    public async Task FailedInstallRollsBackNewFilesAndRemovesEmptyInstanceRoot()
    {
        using var fixture = new InstallFixture();
        var source = new FakeInstallSource
        {
            FailUrl = "index.json",
        };

        await Assert.ThrowsAsync<InstallValidationException>(() =>
            GameInstaller.InstallAsync(SampleVersion(), fixture.Root, "failed", "无", "", source));

        Assert.Empty(Directory.EnumerateFileSystemEntries(fixture.Root));
        Assert.False(File.Exists(Path.Combine(fixture.Root, "versions", "test", "test.jar")));
    }

    private static VersionJson SampleVersion(
        string id = "test",
        string? mainClass = "net.minecraft.client.main.Main",
        string? assetIndexId = null,
        string? indexUrl = null,
        string? clientSha1 = null,
        string? inheritsFrom = null,
        string? clientPath = null,
        string? libraryPath = null)
    {
        var indexId = assetIndexId ?? "test";
        return new VersionJson
        {
            Id = id,
            MainClass = mainClass,
            Assets = indexId,
            InheritsFrom = inheritsFrom,
            AssetIndex = new VersionAssetIndex
            {
                Id = indexId,
                Url = indexUrl ?? "index.json",
                Size = 2,
            },
            Downloads = new VersionDownloads
            {
                Client = new VersionArtifact
                {
                    Url = "client.jar",
                    Path = clientPath ?? $"versions/{id}/{id}.jar",
                    Sha1 = clientSha1,
                    Size = 1,
                },
            },
            Libraries =
            [
                new VersionLibrary
                {
                    Name = "com.example:lib:1.0",
                    Downloads = new VersionDownloads
                    {
                        Artifact = new VersionArtifact
                        {
                            Url = "lib.jar",
                            Path = libraryPath ?? "libraries/com/example/lib/1.0/lib-1.0.jar",
                            Size = 1,
                        },
                    },
                },
            ],
        };
    }

    private class FakeInstallSource : IInstallArtifactSource
    {
        public Dictionary<string, byte[]> Artifacts { get; } = new(StringComparer.OrdinalIgnoreCase);
        public byte[] AssetBytes { get; set; } = [];
        public string? FailUrl { get; set; }

        public Task<byte[]> GetArtifactAsync(InstallArtifact artifact, CancellationToken cancellationToken)
        {
            if (string.Equals(artifact.Url, FailUrl, StringComparison.OrdinalIgnoreCase))
            {
                throw new InstallValidationException("模拟安装失败");
            }

            return Task.FromResult(Artifacts.TryGetValue(artifact.Url, out var bytes) ? bytes : []);
        }

        public Task<byte[]> GetAssetObjectAsync(string hash, long size, CancellationToken cancellationToken) =>
            Task.FromResult(AssetBytes);
    }

    private sealed class FakeResumableSource : FakeInstallSource, IResumableInstallSource
    {
        public async Task DownloadArtifactToFileAsync(InstallArtifact artifact, string partPath, CancellationToken cancellationToken)
        {
            var bytes = await GetArtifactAsync(artifact, cancellationToken).ConfigureAwait(false);
            File.WriteAllBytes(partPath, bytes);
        }

        public async Task DownloadAssetObjectToFileAsync(string hash, long size, string partPath, CancellationToken cancellationToken)
        {
            var bytes = await GetAssetObjectAsync(hash, size, cancellationToken).ConfigureAwait(false);
            File.WriteAllBytes(partPath, bytes);
        }
    }

    private sealed class InstallFixture : IDisposable
    {
        public string Root { get; } = Path.Combine(
            Path.GetTempPath(),
            "gnn-install-tests",
            Guid.NewGuid().ToString("N"));

        public InstallFixture() => Directory.CreateDirectory(Root);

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
