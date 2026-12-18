using GNN.Core;
using Xunit;

namespace GNN.Tests;

public sealed class InstanceResourceLibraryTests
{
    [Fact]
    public void ScanLocalInstanceResourcesAcrossModsPacksShadersWorldsDatapacksAndModpacks()
    {
        using var fixture = new ResourceFixture();
        WriteFile(fixture.Root, "mods/a.jar", "mod-a");
        WriteFile(fixture.Root, "mods/b.jar.disabled", "mod-disabled");
        WriteFile(fixture.Root, "resourcepacks/r.zip", "pack");
        WriteFile(fixture.Root, "shaderpacks/s.zip", "shader");
        WriteFile(fixture.Root, "saves/world/datapacks/dp.zip", "datapack");
        WriteFile(fixture.Root, "saves/world/datapacks/old.disabled", "disabled-datapack");
        WriteFile(fixture.Root, "modpacks/p.mrpack", "modpack");

        var inventory = InstanceResourceLibrary.Scan(fixture.Root);

        Assert.Equal(2, inventory.Counts[ResourceKind.Mod]);
        Assert.Equal(1, inventory.Counts[ResourceKind.ResourcePack]);
        Assert.Equal(1, inventory.Counts[ResourceKind.ShaderPack]);
        Assert.Equal(1, inventory.Counts[ResourceKind.World]);
        Assert.Equal(2, inventory.Counts[ResourceKind.Datapack]);
        Assert.Equal(1, inventory.Counts[ResourceKind.Modpack]);
        Assert.Contains(inventory.Items, item => item.Kind == ResourceKind.Mod && !item.Enabled);
        Assert.Contains(inventory.Items, item => item.Kind == ResourceKind.Datapack && !item.Enabled);
        Assert.DoesNotContain(inventory.MissingDirectories, dir => dir is "mods" or "resourcepacks" or "shaderpacks" or "saves" or "modpacks");
    }

    [Fact]
    public void ScanRejectsMissingInstanceRoot()
    {
        var root = Path.Combine(Path.GetTempPath(), "gnn-resource-missing", Guid.NewGuid().ToString("N"));

        Assert.Throws<DirectoryNotFoundException>(() => InstanceResourceLibrary.Scan(root));
    }

    [Fact]
    public void ScanWithOnlyKindSkipsOtherResourceTypes()
    {
        using var fixture = new ResourceFixture();
        WriteFile(fixture.Root, "mods/a.jar", "mod-a");
        WriteFile(fixture.Root, "mods/b.jar", "mod-b");
        WriteFile(fixture.Root, "resourcepacks/r.zip", "pack");
        WriteFile(fixture.Root, "shaderpacks/s.zip", "shader");
        WriteFile(fixture.Root, "saves/world/datapacks/dp.zip", "datapack");
        WriteFile(fixture.Root, "modpacks/p.mrpack", "modpack");

        var inventory = InstanceResourceLibrary.Scan(fixture.Root, ResourceKind.Mod);

        Assert.Equal(2, inventory.Items.Count);
        Assert.All(inventory.Items, item => Assert.Equal(ResourceKind.Mod, item.Kind));
        Assert.Equal(0, inventory.Counts[ResourceKind.World]);
        Assert.Equal(0, inventory.Counts[ResourceKind.Datapack]);
        Assert.Equal(0, inventory.Counts[ResourceKind.ResourcePack]);
    }

    [Fact]
    public void ScanWithWorldKindDoesNotEmitDatapackEntries()
    {
        using var fixture = new ResourceFixture();
        WriteFile(fixture.Root, "saves/world/datapacks/dp.zip", "datapack");
        WriteFile(fixture.Root, "mods/a.jar", "mod-a");

        var inventory = InstanceResourceLibrary.Scan(fixture.Root, ResourceKind.World);

        Assert.Single(inventory.Items);
        Assert.Equal(ResourceKind.World, inventory.Items[0].Kind);
        Assert.Equal(0, inventory.Counts[ResourceKind.Datapack]);
        Assert.Equal(0, inventory.Counts[ResourceKind.Mod]);
    }

    [Fact]
    public void KnownProvidersKeepCurseforgeBlockedWhileModrinthIsAuthorized()
    {
        var providers = InstanceResourceLibrary.KnownProviders();
        var modrinth = Assert.Single(providers, provider => provider.Id == "modrinth");
        var curseforge = Assert.Single(providers, provider => provider.Id == "curseforge");

        Assert.False(modrinth.RequiresApiKey);
        Assert.True(curseforge.RequiresApiKey);
        Assert.Equal("x-api-key", curseforge.AuthHeaderName);

        var modrinthDecision = InstanceResourceLibrary.OnlineCatalog(modrinth, ResourceKind.Mod);
        var modrinthWorld = InstanceResourceLibrary.OnlineCatalog(modrinth, ResourceKind.World);
        var curseforgeDecision = InstanceResourceLibrary.OnlineCatalog(curseforge, ResourceKind.Mod);

        Assert.True(modrinthDecision.Allowed);
        Assert.Contains("P-GNN13", modrinthDecision.Reason);
        Assert.False(modrinthWorld.Allowed);
        Assert.False(curseforgeDecision.Allowed);
        Assert.Contains("termsAcceptance", modrinthDecision.Requirements);
        Assert.Contains("artifactVerification", modrinthDecision.Requirements);
        Assert.Contains("installOrder", modrinthDecision.Requirements);
        Assert.Contains("apiKey", curseforgeDecision.Requirements);
    }

    [Fact]
    public void OnlineCatalogRejectsUnsupportedResourceKindWithoutClaimingDownloadSupport()
    {
        var curseforge = InstanceResourceLibrary.KnownProviders().First(provider => provider.Id == "curseforge");

        var decision = InstanceResourceLibrary.OnlineCatalog(curseforge, ResourceKind.Datapack);

        Assert.False(decision.Allowed);
        Assert.Contains("不支持", decision.Reason);
    }

    private static void WriteFile(string root, string relativePath, string contents)
    {
        var path = Path.Combine(root, relativePath.Replace('/', Path.DirectorySeparatorChar));
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, contents);
    }

    private sealed class ResourceFixture : IDisposable
    {
        public string Root { get; } = Path.Combine(
            Path.GetTempPath(),
            "gnn-resource-library-tests",
            Guid.NewGuid().ToString("N"));

        public ResourceFixture() => Directory.CreateDirectory(Root);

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
