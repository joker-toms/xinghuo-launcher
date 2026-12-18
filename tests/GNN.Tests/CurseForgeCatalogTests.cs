using GNN.Core;
using Xunit;

namespace GNN.Tests;

/// <summary>CurseForge 目录解析与下载域名白名单的离线契约：固定 JSON，不发网络请求。</summary>
public sealed class CurseForgeCatalogTests
{
    private const string SearchJson = """
    {
      "data": [
        {
          "id": 238222,
          "name": "Just Enough Items (JEI)",
          "slug": "jei",
          "summary": "View Items and Recipes",
          "downloadCount": 350000000,
          "logo": {"thumbnailUrl": "https://media.forgecdn.net/avatars/thumbnails/9/23/64/64/jei.png"},
          "links": {"websiteUrl": "https://www.curseforge.com/minecraft/mc-mods/jei"},
          "authors": [{"name": "mezz"}],
          "categories": [{"name": "Map and Information"}, {"name": "Storage"}],
          "latestFiles": [
            {
              "id": 4567,
              "displayName": "jei-1.20.1-forge-15.2.0.27.jar",
              "fileName": "jei-1.20.1-forge-15.2.0.27.jar",
              "releaseType": 1,
              "fileLength": 1234567,
              "fileDate": "2023-09-01T10:00:00Z",
              "gameVersions": ["1.20.1", "Forge"],
              "hashes": [{"value": "ABCDEF0123456789", "algo": 1}, {"value": "ffeedd", "algo": 2}],
              "downloadUrl": "https://edge.forgecdn.net/files/4567/890/jei.jar"
            },
            {
              "id": 4568,
              "displayName": "jei-sources.jar",
              "fileName": "jei-sources.jar",
              "releaseType": 3,
              "fileLength": 100,
              "gameVersions": ["1.20.1"],
              "hashes": [{"value": "00", "algo": 2}]
            }
          ]
        }
      ],
      "pagination": {"index": 0, "pageSize": 20, "resultCount": 1, "totalCount": 8123}
    }
    """;

    [Fact]
    public void ParseSearch_keeps_names_icon_and_pagination()
    {
        var page = CurseForgeClient.ParseSearch(SearchJson, 0, 20);

        Assert.Equal(8123, page.Total);
        Assert.Single(page.Projects);
        var project = page.Projects[0];
        Assert.Equal("Just Enough Items (JEI)", project.Name);
        Assert.Equal("mezz", project.Author);
        Assert.Contains("https://media.forgecdn.net/avatars", project.IconUrl);
        Assert.Equal(2, project.Categories.Count);
        Assert.Equal(2, project.Files.Count);
    }

    [Fact]
    public void ParseSearch_reads_sha1_and_release_type()
    {
        var page = CurseForgeClient.ParseSearch(SearchJson, 0, 20);
        var release = page.Projects[0].Files[0];
        var alpha = page.Projects[0].Files[1];

        Assert.Equal("abcdef0123456789", release.Sha1);
        Assert.Equal("release", release.ReleaseType);
        Assert.Equal(1234567, release.FileLength);
        Assert.Equal("1.20.1", release.GameVersions[0]);
        Assert.Equal("alpha", alpha.ReleaseType);
        Assert.Null(alpha.Sha1);
    }

    [Fact]
    public void ParseSearch_rejects_payload_without_data()
    {
        Assert.Throws<InstallValidationException>(() => CurseForgeClient.ParseSearch("""{"pagination":{"totalCount":0}}""", 0, 20));
    }

    [Fact]
    public void TrustedDownloadUrl_accepts_forgecdn_subdomains()
    {
        CurseForgeClient.EnsureTrustedDownloadUrl("https://edge.forgecdn.net/files/4567/890/jei.jar");
        CurseForgeClient.EnsureTrustedDownloadUrl("https://mediafilez.forgecdn.net/files/1/2/a.jar");
    }

    [Theory]
    [InlineData("http://edge.forgecdn.net/files/1/2/a.jar")]
    [InlineData("https://evil.example.com/a.jar")]
    [InlineData("https://forgecdn.net.evil.com/a.jar")]
    [InlineData("")]
    public void TrustedDownloadUrl_rejects_other_hosts(string url)
    {
        Assert.Throws<InstallValidationException>(() => CurseForgeClient.EnsureTrustedDownloadUrl(url));
    }

    [Fact]
    public async Task Client_without_key_refuses_to_search()
    {
        var client = new CurseForgeClient("");
        Assert.False(client.HasKey);
        await Assert.ThrowsAsync<InstallValidationException>(() =>
            client.SearchAsync("jei", "1.20.1", [], 0, 20));
    }

    [Theory]
    [InlineData("238222", 238222)]
    [InlineData(" 238222 ", 238222)]
    [InlineData("https://www.curseforge.com/minecraft/mc-mods/238222", 238222)]
    [InlineData("https://www.curseforge.com/minecraft/mc-mods/238222/jei", 238222)]
    public void ExtractProjectId_reads_number_or_project_link(string text, int expected)
    {
        Assert.Equal(expected, CurseForgeClient.ExtractProjectId(text));
    }

    [Theory]
    [InlineData("jei")]
    [InlineData("https://www.curseforge.com/minecraft/mc-mods/jei")]
    [InlineData("https://www.curseforge.com/minecraft/mc-mods/jei/files/9882487")]
    public void ExtractProjectId_ignores_slug_and_file_links(string text)
    {
        Assert.Null(CurseForgeClient.ExtractProjectId(text));
    }

    [Fact]
    public void ParseFileList_reads_multiple_files()
    {
        const string json = """
        {"data":[
          {"id":1,"fileName":"jei-1.20.1-forge-15.2.0.27.jar","releaseType":1,"fileLength":10,
           "gameVersions":["1.20.1","Forge"],"hashes":[{"value":"AB","algo":1}]},
          {"id":2,"fileName":"jei-1.20.1-forge-15.3.0.40-beta.jar","releaseType":2,"fileLength":11,
           "gameVersions":["1.20.1","Forge"],"hashes":[{"value":"CD","algo":1}]}
        ]}
        """;
        var files = CurseForgeClient.ParseFileList(json);

        Assert.Equal(2, files.Count);
        Assert.Equal("ab", files[0].Sha1);
        Assert.Equal("beta", files[1].ReleaseType);
    }

    [Fact]
    public void ParseFileList_rejects_payload_without_data()
    {
        Assert.Throws<InstallValidationException>(() => CurseForgeClient.ParseFileList("""{"pagination":{"totalCount":0}}"""));
    }

    private static CurseForgeFile File(string name, string sha1, string release, string date, params string[] versions) =>
        new(0, name, name, release, 100, string.IsNullOrEmpty(sha1) ? null : sha1, versions.ToList(),
            date.Length == 0 ? null : DateTimeOffset.Parse(date), "https://edge.forgecdn.net/a.jar");

    [Fact]
    public void PickBestFile_prefers_release_over_newer_beta()
    {
        var files = new[]
        {
            File("a-1.20.1-beta.jar", "aa", "beta", "2024-06-01T00:00:00Z", "1.20.1"),
            File("a-1.20.1.jar", "bb", "release", "2024-01-01T00:00:00Z", "1.20.1")
        };

        Assert.Equal("bb", CurseForgeClient.PickBestFile(files, "1.20.1")!.Sha1);
    }

    [Fact]
    public void PickBestFile_prefers_matching_version_over_other_version()
    {
        var files = new[]
        {
            File("a-1.19.2.jar", "old", "release", "2024-06-01T00:00:00Z", "1.19.2"),
            File("a-1.20.1.jar", "match", "release", "2023-01-01T00:00:00Z", "1.20.1")
        };

        Assert.Equal("match", CurseForgeClient.PickBestFile(files, "1.20.1")!.Sha1);
    }

    [Fact]
    public void PickBestFile_falls_back_when_no_version_matches()
    {
        var files = new[]
        {
            File("a-1.19.2.jar", "old", "release", "2024-06-01T00:00:00Z", "1.19.2")
        };

        Assert.Equal("old", CurseForgeClient.PickBestFile(files, "1.20.1")!.Sha1);
    }

    [Fact]
    public void PickBestFile_skips_non_jar_and_missing_sha1()
    {
        var files = new[]
        {
            File("a-sources.jar", "", "release", "2024-06-01T00:00:00Z", "1.20.1"),
            File("a.zip", "zz", "release", "2024-06-01T00:00:00Z", "1.20.1"),
            File("a.jar", "ok", "release", "2024-01-01T00:00:00Z", "1.20.1")
        };

        Assert.Equal("ok", CurseForgeClient.PickBestFile(files, "1.20.1")!.Sha1);
    }

    [Fact]
    public void ParseProject_maps_featured_node()
    {
        const string node = """
        {"id":1011903,"name":"Cobblemon.gg","slug":"cobblemon-gg","summary":"s","downloadCount":12,
         "logo":{"thumbnailUrl":"https://media.forgecdn.net/a.png"},
         "links":{"websiteUrl":"https://www.curseforge.com/minecraft/mc-mods/cobblemon-gg"},
         "authors":[{"name":"someone"}],"categories":[{"name":"Adventure"}],
         "latestFiles":[{"id":1,"fileName":"a.jar","releaseType":2,"fileLength":10,"hashes":[{"value":"AB","algo":1}],"gameVersions":["1.20.1"]}]}
        """;
        using var doc = System.Text.Json.JsonDocument.Parse(node);
        var project = CurseForgeClient.ParseProject(doc.RootElement);

        Assert.Equal(1011903, project.Id);
        Assert.Equal("someone", project.Author);
        Assert.Equal("beta", project.Files[0].ReleaseType);
        Assert.Equal("ab", project.Files[0].Sha1);
    }

    [Theory]
    [InlineData(ResourceKind.Mod, 6)]
    [InlineData(ResourceKind.ResourcePack, 12)]
    [InlineData(ResourceKind.World, 17)]
    [InlineData(ResourceKind.Modpack, 4471)]
    [InlineData(ResourceKind.ShaderPack, 6552)]
    [InlineData(ResourceKind.Datapack, 6945)]
    public void ClassIdFor_maps_every_resource_kind(ResourceKind kind, int expected)
    {
        Assert.Equal(expected, CurseForgeClient.ClassIdFor(kind));
    }

    [Fact]
    public void PickBestFile_accepts_zip_for_non_mod_kinds()
    {
        var files = new[]
        {
            File("pack.zip", "zipsha", "release", "2024-05-01T00:00:00Z", "1.20.1")
        };

        Assert.Equal("zipsha", CurseForgeClient.PickBestFile(files, "1.20.1", ".zip")!.Sha1);
        Assert.Null(CurseForgeClient.PickBestFile(files, "1.20.1"));
    }
}