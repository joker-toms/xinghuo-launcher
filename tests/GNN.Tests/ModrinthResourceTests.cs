using System.Net;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text;
using GNN.Core;
using Xunit;

namespace GNN.Tests;

public sealed class ModrinthCatalogTests
{
    private const string SearchJson = """
    {
      "hits": [
        {
          "project_id": "AABBCCDD",
          "slug": "complementary-reimagined",
          "title": "Complementary Reimagined",
          "description": "A shader pack for 1.21",
          "categories": ["shaders", "iris"],
          "client_side": "required",
          "server_side": "unsupported",
          "project_type": "shader",
          "downloads": 12345678,
          "follows": 4321,
          "author": "EminGT",
          "versions": ["1.21.1", "1.20.1"],
          "license": "custom",
          "date_modified": "2026-11-02T10:00:00Z"
        }
      ],
      "offset": 0,
      "limit": 20,
      "total_hits": 1
    }
    """;

    private const string VersionsJson = """
    [
      {
        "id": "ver-1",
        "project_id": "AABBCCDD",
        "name": "Reimagined 2.3",
        "version_number": "r2.3",
        "version_type": "release",
        "game_versions": ["1.21.1"],
        "loaders": ["iris"],
        "date_published": "2026-11-01T08:30:00Z",
        "files": [
          {
            "url": "https://cdn.modrinth.com/data/AABBCCDD/versions/ver-1/Reimagined.zip",
            "filename": "Reimagined.zip",
            "size": 987654,
            "primary": true,
            "hashes": { "sha1": "ABCDEF0123456789ABCDEF0123456789ABCDEF01", "sha512": "aa" }
          },
          {
            "url": "https://cdn.modrinth.com/data/AABBCCDD/versions/ver-1/extra.zip",
            "filename": "extra.zip",
            "size": 100,
            "primary": false,
            "hashes": { "sha1": "1111111111111111111111111111111111111111" }
          }
        ]
      }
    ]
    """;

    [Fact]
    public void ParseSearchMapsProjectFieldsAndKind()
    {
        var result = ModrinthCatalog.ParseSearch(SearchJson);

        var project = Assert.Single(result.Projects);
        Assert.Equal("AABBCCDD", project.Id);
        Assert.Equal("Complementary Reimagined", project.Title);
        Assert.Equal(ResourceKind.ShaderPack, project.Kind);
        Assert.Equal("EminGT", project.Author);
        Assert.Equal(12345678, project.Downloads);
        Assert.Equal(4321, project.Follows);
        Assert.Equal("custom", project.License);
        Assert.Equal("https://modrinth.com/shader/complementary-reimagined", project.PageUrl);
        Assert.Equal(1, result.TotalHits);
    }

    [Fact]
    public void BuildSearchUrlCarriesTypeVersionAndLoaderFacets()
    {
        var query = new ModrinthSearchQuery(
            "complementary",
            ResourceKind.ShaderPack,
            ["1.21.1"],
            ["iris", "Fabric"],
            24,
            48);

        var url = ModrinthCatalog.BuildSearchUrl(query);
        var decoded = Uri.UnescapeDataString(url);

        Assert.Contains("limit=24", url);
        Assert.Contains("offset=48", url);
        Assert.Contains("query=complementary", url);
        Assert.Contains("project_type:shader", decoded);
        Assert.Contains("versions:1.21.1", decoded);
        Assert.Contains("categories:iris", decoded);
        Assert.Contains("categories:fabric", decoded);
    }

    [Fact]
    public void BuildSearchUrlWithoutKindStillBuildsVersionFacet()
    {
        var url = Uri.UnescapeDataString(ModrinthCatalog.BuildSearchUrl(
            new ModrinthSearchQuery("sodium", null, ["1.20.1"], [])));

        Assert.DoesNotContain("project_type", url);
        Assert.Contains("versions:1.20.1", url);
        Assert.Contains("/search?", url);
        Assert.Contains("index=relevance", url);
    }

    [Fact]
    public void BuildSearchUrlHonoursSortIndexAndDropsUnknownOnes()
    {
        var downloads = new ModrinthSearchQuery("sodium", ResourceKind.Mod, ["1.20.1"], ["forge"], 30, 0, "downloads");
        Assert.Contains("index=downloads", ModrinthCatalog.BuildSearchUrl(downloads));

        var bogus = new ModrinthSearchQuery("sodium", ResourceKind.Mod, ["1.20.1"], ["forge"], 30, 0, "下载量");
        Assert.Contains("index=relevance", ModrinthCatalog.BuildSearchUrl(bogus));
        Assert.Equal("relevance", ModrinthCatalog.NormalizeSortIndex(null));
        Assert.Equal("newest", ModrinthCatalog.NormalizeSortIndex("newest"));
    }

    [Fact]
    public void ParseVersionsKeepsPrimaryFileAndDropsMalformedHashes()
    {
        var versions = ModrinthCatalog.ParseVersions(VersionsJson);

        var version = Assert.Single(versions);
        Assert.Equal("r2.3", version.VersionNumber);
        Assert.Equal("release", version.VersionType);
        Assert.Equal(2, version.Files.Count);
        Assert.Equal("Reimagined.zip", version.PreferredFile!.FileName);
        Assert.Equal("abcdef0123456789abcdef0123456789abcdef01", version.PreferredFile.Sha1);
        Assert.Null(version.PreferredFile.Sha512); // "aa" 长度不对，按缺失处理
        Assert.NotNull(version.Published);
    }

    [Fact]
    public void BuildVersionsUrlQuotesGameVersionsAndLoaders()
    {
        var url = ModrinthCatalog.BuildVersionsUrl("AABBCCDD", ["1.21.1"], ["fabric"]);

        Assert.Contains("/project/AABBCCDD/version?", url);
        Assert.Contains("game_versions=", url);
        Assert.Contains("loaders=", url);
        Assert.Contains(Uri.EscapeDataString("[\"1.21.1\"]"), url);
    }

    [Fact]
    public void TrustedDownloadUrlRejectsHttpForeignHostAndRelative()
    {
        ModrinthCatalog.EnsureTrustedDownloadUrl("https://cdn.modrinth.com/data/x/y.zip");

        Assert.Throws<InstallValidationException>(() => ModrinthCatalog.EnsureTrustedDownloadUrl("http://cdn.modrinth.com/data/x/y.zip"));
        Assert.Throws<InstallValidationException>(() => ModrinthCatalog.EnsureTrustedDownloadUrl("https://example.com/y.zip"));
        Assert.Throws<InstallValidationException>(() => ModrinthCatalog.EnsureTrustedDownloadUrl("y.zip"));
    }
}

public sealed class ModrinthInstallerTests
{
    [Fact]
    public async Task InstallWritesVerifiedArchiveIntoModsDirectory()
    {
        var payload = ZipBytes("mod payload");
        using var fixture = new InstanceFixture();
        var file = FileOf(payload, "sample-mod.jar", sha512: Sha512(payload));
        var installer = new ModrinthInstaller(new HttpClient(new StubHandler(_ => BytesResponse(payload))), retryCount: 0);

        var result = await installer.InstallAsync(VersionWith(file), ResourceKind.Mod, fixture.Root);

        Assert.Equal("SHA-512", result.VerifiedAlgorithm);
        Assert.Equal(Path.Combine(fixture.Root, "mods", "sample-mod.jar"), result.FilePath);
        Assert.True(System.IO.File.Exists(result.FilePath));
        Assert.Equal(payload.Length, result.SizeBytes);
        Assert.Empty(Directory.GetFiles(Path.Combine(fixture.Root, "mods"), "*.part"));
    }

    [Fact]
    public async Task InstallFailsClosedWhenChecksumDoesNotMatch()
    {
        var payload = ZipBytes("tampered");
        using var fixture = new InstanceFixture();
        var file = FileOf(payload, "bad.jar", sha512: new string('0', 128));
        var installer = new ModrinthInstaller(new HttpClient(new StubHandler(_ => BytesResponse(payload))), retryCount: 0);

        var error = await Assert.ThrowsAsync<InstallValidationException>(
            () => installer.InstallAsync(VersionWith(file), ResourceKind.Mod, fixture.Root));

        Assert.Contains("SHA-512", error.Message);
        Assert.Empty(Directory.GetFiles(Path.Combine(fixture.Root, "mods")));
    }

    [Fact]
    public async Task InstallRejectsNonZipPayloadEvenWhenHashMatches()
    {
        var payload = Encoding.UTF8.GetBytes("<html>login required</html>");
        using var fixture = new InstanceFixture();
        var file = FileOf(payload, "fake.jar", sha1: Sha1(payload));
        var installer = new ModrinthInstaller(new HttpClient(new StubHandler(_ => BytesResponse(payload))), retryCount: 0);

        var error = await Assert.ThrowsAsync<InstallValidationException>(
            () => installer.InstallAsync(VersionWith(file), ResourceKind.Mod, fixture.Root));

        Assert.Contains("ZIP", error.Message);
        Assert.Empty(Directory.GetFiles(Path.Combine(fixture.Root, "mods")));
    }

    [Fact]
    public async Task InstallRefusesFileWithoutAnyHash()
    {
        var payload = ZipBytes("no hash");
        using var fixture = new InstanceFixture();
        var file = FileOf(payload, "nohash.jar");
        var installer = new ModrinthInstaller(new HttpClient(new StubHandler(_ => BytesResponse(payload))), retryCount: 0);

        var error = await Assert.ThrowsAsync<InstallValidationException>(
            () => installer.InstallAsync(VersionWith(file), ResourceKind.Mod, fixture.Root));

        Assert.Contains("校验值", error.Message);
    }

    [Fact]
    public async Task DatapackTargetRequiresWorldNameAndStaysInsideSaves()
    {
        var payload = ZipBytes("datapack");
        using var fixture = new InstanceFixture();
        var file = FileOf(payload, "dp.zip", sha512: Sha512(payload));
        var installer = new ModrinthInstaller(new HttpClient(new StubHandler(_ => BytesResponse(payload))), retryCount: 0);

        await Assert.ThrowsAsync<InstallValidationException>(
            () => installer.InstallAsync(VersionWith(file), ResourceKind.Datapack, fixture.Root));
        await Assert.ThrowsAsync<InstallValidationException>(
            () => installer.InstallAsync(VersionWith(file), ResourceKind.Datapack, fixture.Root, "../escape"));

        var result = await installer.InstallAsync(VersionWith(file), ResourceKind.Datapack, fixture.Root, "world-1");
        Assert.Equal(Path.Combine(fixture.Root, "saves", "world-1", "datapacks", "dp.zip"), result.FilePath);
    }

    [Fact]
    public async Task InstallRejectsUntrustedDownloadHostBeforeAnyRequest()
    {
        var payload = ZipBytes("x");
        using var fixture = new InstanceFixture();
        var file = FileOf(payload, "x.jar", sha512: Sha512(payload)) with { Url = "https://evil.example.com/x.jar" };
        var installer = new ModrinthInstaller(new HttpClient(new StubHandler(_ => BytesResponse(payload))), retryCount: 0);

        var error = await Assert.ThrowsAsync<InstallValidationException>(
            () => installer.InstallAsync(VersionWith(file), ResourceKind.Mod, fixture.Root));

        Assert.Contains("白名单", error.Message);
    }

    private static ModrinthFile FileOf(byte[] payload, string name, string? sha1 = null, string? sha512 = null) =>
        new("https://cdn.modrinth.com/data/x/versions/1/" + name, name, payload.Length, sha1, sha512, true);

    private static ModrinthVersion VersionWith(ModrinthFile file) =>
        new("v1", "p1", "Sample", "1.0", "release", ["1.21.1"], ["fabric"], DateTimeOffset.UtcNow, [file]);

    private static byte[] ZipBytes(string text)
    {
        using var stream = new MemoryStream();
        using (var zip = new System.IO.Compression.ZipArchive(stream, System.IO.Compression.ZipArchiveMode.Create, leaveOpen: true))
        {
            using var writer = new StreamWriter(zip.CreateEntry("data.txt").Open());
            writer.Write(text);
        }

        return stream.ToArray();
    }

    private static string Sha1(byte[] payload) => Convert.ToHexString(SHA1.HashData(payload)).ToLowerInvariant();
    private static string Sha512(byte[] payload) => Convert.ToHexString(SHA512.HashData(payload)).ToLowerInvariant();

    private static HttpResponseMessage BytesResponse(byte[] payload) => new(HttpStatusCode.OK)
    {
        Content = new ByteArrayContent(payload),
    };

    private sealed class StubHandler(Func<HttpRequestMessage, HttpResponseMessage> respond) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
            Task.FromResult(respond(request));
    }

    private sealed class InstanceFixture : IDisposable
    {
        public string Root { get; } = Path.Combine(Path.GetTempPath(), "gnn-modrinth-install-tests", Guid.NewGuid().ToString("N"));

        public InstanceFixture() => Directory.CreateDirectory(Root);

        public void Dispose()
        {
            try
            {
                Directory.Delete(Root, recursive: true);
            }
            catch
            {
                // 清理失败不影响结论。
            }
        }
    }
}

public sealed class ResourceLibraryManagerTests
{
    [Fact]
    public void ToggleRenamesFileInBothDirections()
    {
        using var fixture = new InstanceFixture();
        WriteFile(fixture.Root, "mods/a.jar", "a");

        var disabled = ResourceLibraryManager.Toggle(fixture.Root, "mods/a.jar");
        Assert.Equal("mods/a.jar.disabled", disabled);
        Assert.False(System.IO.File.Exists(Path.Combine(fixture.Root, "mods", "a.jar")));

        var enabled = ResourceLibraryManager.Toggle(fixture.Root, disabled);
        Assert.Equal("mods/a.jar", enabled);
        Assert.True(System.IO.File.Exists(Path.Combine(fixture.Root, "mods", "a.jar")));
    }

    [Fact]
    public void ToggleRefusesWorldDirectory()
    {
        using var fixture = new InstanceFixture();
        Directory.CreateDirectory(Path.Combine(fixture.Root, "saves", "world"));

        Assert.Throws<InstallValidationException>(() => ResourceLibraryManager.Toggle(fixture.Root, "saves/world"));
    }

    [Fact]
    public void DeleteRemovesFileAndWorldDirectoryOnlyInsideSaves()
    {
        using var fixture = new InstanceFixture();
        WriteFile(fixture.Root, "resourcepacks/r.zip", "r");
        Directory.CreateDirectory(Path.Combine(fixture.Root, "saves", "world", "region"));

        ResourceLibraryManager.Delete(fixture.Root, "resourcepacks/r.zip");
        Assert.False(System.IO.File.Exists(Path.Combine(fixture.Root, "resourcepacks", "r.zip")));

        ResourceLibraryManager.Delete(fixture.Root, "saves/world");
        Assert.False(Directory.Exists(Path.Combine(fixture.Root, "saves", "world")));

        Directory.CreateDirectory(Path.Combine(fixture.Root, "mods"));
        Assert.Throws<InstallValidationException>(() => ResourceLibraryManager.Delete(fixture.Root, "mods"));
    }

    [Fact]
    public void ResolveRejectsTraversalAbsoluteAndDriveLetterPaths()
    {
        using var fixture = new InstanceFixture();

        Assert.Throws<InstallValidationException>(() => ResourceLibraryManager.Resolve(fixture.Root, "../outside"));
        Assert.Throws<InstallValidationException>(() => ResourceLibraryManager.Resolve(fixture.Root, "mods/../../outside"));
        Assert.Throws<InstallValidationException>(() => ResourceLibraryManager.Resolve(fixture.Root, @"C:\Windows\system32"));
        Assert.Throws<InstallValidationException>(() => ResourceLibraryManager.Resolve(fixture.Root, "/etc/passwd"));
        Assert.EndsWith(Path.Combine("mods", "a.jar"), ResourceLibraryManager.Resolve(fixture.Root, "mods/a.jar"));
    }

    private static void WriteFile(string root, string relativePath, string contents)
    {
        var path = Path.Combine(root, relativePath.Replace('/', Path.DirectorySeparatorChar));
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        System.IO.File.WriteAllText(path, contents);
    }

    private sealed class InstanceFixture : IDisposable
    {
        public string Root { get; } = Path.Combine(Path.GetTempPath(), "gnn-resource-manager-tests", Guid.NewGuid().ToString("N"));

        public InstanceFixture() => Directory.CreateDirectory(Root);

        public void Dispose()
        {
            try
            {
                Directory.Delete(Root, recursive: true);
            }
            catch
            {
                // 清理失败不影响结论。
            }
        }
    }
}