using System.IO.Compression;
using System.Text;
using GNN.Core;
using GNN.App.Services;
using Xunit;

namespace GNN.Tests;

/// <summary>中文名前缀与前置标记：只依赖本地 jar 与临时目录，不联网。</summary>
public sealed class ModNamingTests
{
    [Theory]
    [InlineData("sodium-fabric-0.5.8.jar", "钠", false, "【钠】sodium-fabric-0.5.8.jar")]
    [InlineData("fabric-api-0.92.2.jar", "Fabric API", true, "【前置·Fabric API】fabric-api-0.92.2.jar")]
    [InlineData("jei-1.20.1.jar.disabled", "JEI物品管理器", false, "【JEI物品管理器】jei-1.20.1.jar.disabled")]
    public void Build_PutsChineseNameBeforeOriginal(string original, string chinese, bool prerequisite, string expected) =>
        Assert.Equal(expected, ModNaming.Build(original, chinese, prerequisite));

    [Fact]
    public void Build_IsIdempotent_AndSwitchesPrerequisiteFlag()
    {
        var once = ModNaming.Build("create-0.5.1.jar", "机械动力", false);
        var twice = ModNaming.Build(once, "机械动力", false);
        Assert.Equal(once, twice);

        var promoted = ModNaming.Build(once, "机械动力", true);
        Assert.Equal("【前置·机械动力】create-0.5.1.jar", promoted);
    }

    [Fact]
    public void Build_WithoutChineseName_KeepsOriginal()
    {
        Assert.Equal("【钠】sodium.jar", ModNaming.Build("【钠】sodium.jar", null, false));
        Assert.Equal("sodium.jar", ModNaming.Build("sodium.jar", "  ", false));
    }

    [Fact]
    public void Build_SanitizesInvalidCharacters()
    {
        var name = ModNaming.Build("a.jar", "A/B:C*", false);
        Assert.DoesNotContain('/', name);
        Assert.DoesNotContain(':', name);
        Assert.DoesNotContain('*', name);
        Assert.EndsWith("a.jar", name);
    }

    [Fact]
    public void StripPrefix_RemovesPrerequisiteMarker()
    {
        Assert.Equal("fabric-api.jar", ModNaming.StripPrefix("【前置·Fabric API】fabric-api.jar"));
        Assert.Equal("sodium.jar", ModNaming.StripPrefix("【钠】sodium.jar"));
        Assert.Equal("plain.jar", ModNaming.StripPrefix("plain.jar"));
    }

    [Fact]
    public void Read_FabricMetadata_ReturnsIdAndDependencies()
    {
        using var temp = new TempDir();
        var jar = temp.WriteJar("fabric.jar", ("fabric.mod.json", """
            {"id":"sodium","name":"Sodium","depends":{"minecraft":">=1.20","fabricloader":">=0.15","fabric-api":"*"}}
            """));
        var info = ModArchive.Read(jar);
        Assert.Equal("sodium", info.ModId);
        Assert.Equal("Sodium", info.DisplayName);
        Assert.Contains("fabric-api", info.Dependencies);
        Assert.False(ModArchive.IsMeaningfulDependency("minecraft"));
        Assert.False(ModArchive.IsMeaningfulDependency("fabricloader"));
        Assert.True(ModArchive.IsMeaningfulDependency("fabric-api"));
    }

    [Fact]
    public void Read_ForgeMetadata_SkipsPlatformSections()
    {
        using var temp = new TempDir();
        var jar = temp.WriteJar("forge.jar", ("META-INF/mods.toml", """
            modLoader="javafml"
            loaderVersion="[47,)"
            [[mods]]
            modId="jei"
            displayName="JEI"
            [[dependencies.jei]]
            modId="forge"
            mandatory=true
            [[dependencies.jei]]
            modId="minecraft"
            mandatory=true
            [[dependencies.jei]]
            modId="curios"
            mandatory=true
            """));
        var info = ModArchive.Read(jar);
        Assert.Equal("jei", info.ModId);
        Assert.Contains("curios", info.Dependencies);
        Assert.False(ModArchive.IsMeaningfulDependency("forge"));
    }

    [Fact]
    public void DetectDependents_MarksOnlyRealPrerequisites()
    {
        var mods = new (string, ModArchiveInfo)[]
        {
            ("fabric-api.jar", new ModArchiveInfo("fabric-api", "Fabric API", ["minecraft"])),
            ("sodium.jar", new ModArchiveInfo("sodium", "Sodium", ["minecraft", "fabric-api"])),
            ("iris.jar", new ModArchiveInfo("iris", "Iris", ["sodium", "fabric-api"])),
            ("lonely.jar", new ModArchiveInfo("lonely", "Lonely", ["minecraft"])),
        };

        var dependents = ModDependencyMap.DetectDependents(mods);
        Assert.Contains("sodium.jar", dependents.Keys);
        Assert.Contains("fabric-api.jar", dependents.Keys);
        Assert.DoesNotContain("lonely.jar", dependents.Keys);
        Assert.Contains("Iris", dependents["sodium.jar"]);
    }

    [Fact]
    public void Rename_RejectsPathTraversalAndConflicts()
    {
        using var temp = new TempDir();
        var root = temp.Directory;
        var mods = Path.Combine(root, "mods");
        Directory.CreateDirectory(mods);
        File.WriteAllText(Path.Combine(mods, "a.jar"), "a");
        File.WriteAllText(Path.Combine(mods, "b.jar"), "b");

        Assert.Throws<InstallValidationException>(() => ResourceLibraryManager.Rename(root, "mods/a.jar", "..\\x.jar"));
        Assert.Throws<InstallValidationException>(() => ResourceLibraryManager.Rename(root, "mods/a.jar", "b.jar"));

        var updated = ResourceLibraryManager.Rename(root, "mods/a.jar", "【测试】a.jar");
        Assert.Equal("mods/【测试】a.jar", updated);
        Assert.True(File.Exists(Path.Combine(mods, "【测试】a.jar")));
    }

    [Fact]
    public void PlanAndApply_RenamesWithPrerequisiteMarker()
    {
        using var temp = new TempDir();
        var root = temp.Directory;
        var mods = Path.Combine(root, "mods");
        Directory.CreateDirectory(mods);
        temp.WriteJarAt(Path.Combine(mods, "fabric-api.jar"), ("fabric.mod.json", """{"id":"fabric-api","name":"Fabric API","depends":{"minecraft":"*"}}"""));
        temp.WriteJarAt(Path.Combine(mods, "sodium.jar"), ("fabric.mod.json", """{"id":"sodium","name":"Sodium","depends":{"fabric-api":"*"}}"""));

        var service = new ResourceLibraryService();
        var names = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            ["fabric-api.jar"] = "Fabric API",
            ["sodium.jar"] = "钠",
        };

        var plans = service.PlanModRenames(root, names);
        Assert.Equal(2, plans.Count);
        Assert.Contains(plans, plan => plan.NewName == "【前置·Fabric API】fabric-api.jar" && plan.Prerequisite);
        Assert.Contains(plans, plan => plan.NewName == "【钠】sodium.jar" && !plan.Prerequisite);

        var applied = service.ApplyModRenames(root, plans);
        Assert.Equal(2, applied);
        Assert.True(File.Exists(Path.Combine(mods, "【前置·Fabric API】fabric-api.jar")));
        Assert.True(File.Exists(Path.Combine(mods, "【钠】sodium.jar")));
        Assert.Empty(service.PlanModRenames(root, names));
    }

    [Theory]
    [InlineData("【钠】sodium.jar", "sodium.jar")]
    [InlineData("【前置·Fabric API】fabric-api.jar", "fabric-api.jar")]
    [InlineData("[JEI物品管理器] jei-1.20.1.jar", "jei-1.20.1.jar")]
    [InlineData("sodium.jar", "sodium.jar")]
    public void StripAnyPrefix_HandlesEveryHistoricalForm(string input, string expected) =>
        Assert.Equal(expected, ModNaming.StripAnyPrefix(input));

    [Fact]
    public void FindExistingArtifact_SeesSameFileUnderAnyPrefix()
    {
        using var temp = new TempDir();
        var mods = Path.Combine(temp.Directory, "mods");
        System.IO.Directory.CreateDirectory(mods);
        File.WriteAllBytes(Path.Combine(mods, "[JEI物品管理器] jei-1.20.1-forge-15.75.0.244.jar"), [0x50, 0x4B, 0x03, 0x04]);

        var hit = ModrinthInstaller.FindExistingArtifact(mods, "jei-1.20.1-forge-15.75.0.244.jar");
        Assert.NotNull(hit);
        Assert.Equal("[JEI物品管理器] jei-1.20.1-forge-15.75.0.244.jar", Path.GetFileName(hit));

        // 【】形态与 .disabled 也要算同一份
        File.WriteAllBytes(Path.Combine(mods, "【钠】sodium.jar.disabled"), [0x50, 0x4B, 0x03, 0x04]);
        Assert.NotNull(ModrinthInstaller.FindExistingArtifact(mods, "sodium.jar"));

        // 不同版本不算重复，允许升级并列
        Assert.Null(ModrinthInstaller.FindExistingArtifact(mods, "jei-1.20.1-forge-15.20.0.129.jar"));
    }

    [Fact]
    public void FindExistingArtifact_ReturnsNullWhenDirectoryMissing() =>
        Assert.Null(ModrinthInstaller.FindExistingArtifact(Path.Combine(Path.GetTempPath(), "gnn-no-such-" + Guid.NewGuid().ToString("N")), "a.jar"));

    private sealed class TempDir : IDisposable
    {
        public string Directory { get; } = Path.Combine(Path.GetTempPath(), "gnn-naming-" + Guid.NewGuid().ToString("N"));

        public TempDir() => System.IO.Directory.CreateDirectory(Directory);

        public string WriteJar(string name, params (string Entry, string Content)[] entries)
        {
            var path = Path.Combine(Directory, name);
            WriteJarAt(path, entries);
            return path;
        }

        public void WriteJarAt(string path, params (string Entry, string Content)[] entries)
        {
            using var stream = File.Create(path);
            using var zip = new ZipArchive(stream, ZipArchiveMode.Create);
            foreach (var (entry, content) in entries)
            {
                using var writer = new StreamWriter(zip.CreateEntry(entry).Open(), new UTF8Encoding(false));
                writer.Write(content);
            }
        }

        public void Dispose()
        {
            try
            {
                System.IO.Directory.Delete(Directory, recursive: true);
            }
            catch (IOException)
            {
            }
        }
    }
}