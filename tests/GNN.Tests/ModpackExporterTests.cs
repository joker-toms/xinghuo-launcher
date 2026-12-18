using GNN.Core;
using Xunit;

namespace GNN.Tests;

public class ModpackExporterTests
{
    [Fact]
    public void Export_PacksSelectedDirsAndMetadata()
    {
        var root = Path.Combine(Path.GetTempPath(), "gnn-export-" + Guid.NewGuid().ToString("N"));
        var inst = Path.Combine(root, "inst");
        Directory.CreateDirectory(Path.Combine(inst, "mods"));
        Directory.CreateDirectory(Path.Combine(inst, "config"));
        Directory.CreateDirectory(Path.Combine(inst, "saves"));
        File.WriteAllText(Path.Combine(inst, "mods", "a.jar"), "mod");
        File.WriteAllText(Path.Combine(inst, "config", "b.txt"), "cfg");
        File.WriteAllText(Path.Combine(inst, "saves", "c.dat"), "save");
        File.WriteAllText(Path.Combine(inst, "options.txt"), "lang:zh_CN");

        var zip = Path.Combine(root, "out.zip");
        var opts = new ExportOptions(true, true, false, false, false);
        var result = ModpackExporter.Export(inst, zip, "Demo pack", opts, "Fabric");

        Assert.Equal(zip, result.ZipPath);
        Assert.Equal(3, result.Files);
        Assert.Equal(new[] { "mods", "config" }, result.IncludedDirs);

        var names = new HashSet<string>();
        using (var archive = System.IO.Compression.ZipFile.OpenRead(zip))
        {
            names.UnionWith(archive.Entries.Select(e => e.FullName));
        }

        Assert.Contains("mods/a.jar", names);
        Assert.Contains("config/b.txt", names);
        Assert.Contains("options.txt", names);
        Assert.Contains("gnn-pack.json", names);
        Assert.DoesNotContain("saves/c.dat", names);
        Assert.True(new FileInfo(zip).Length > 0);

        Directory.Delete(root, true);
    }

    [Fact]
    public void Export_IncludesSavesWhenAsked()
    {
        var root = Path.Combine(Path.GetTempPath(), "gnn-export-" + Guid.NewGuid().ToString("N"));
        var inst = Path.Combine(root, "inst");
        Directory.CreateDirectory(Path.Combine(inst, "saves"));
        File.WriteAllText(Path.Combine(inst, "saves", "w.dat"), "world");

        var zip = Path.Combine(root, "out.zip");
        var opts = ExportOptions.Default with { Saves = true };
        var result = ModpackExporter.Export(inst, zip, "Keep saves", opts);

        var names = new List<string>();
        using (var archive = System.IO.Compression.ZipFile.OpenRead(zip))
        {
            names.AddRange(archive.Entries.Select(e => e.FullName));
        }

        Assert.Contains("saves/w.dat", names);
        Assert.Equal(1, result.Files);

        Directory.Delete(root, true);
    }

    [Fact]
    public void Export_MissingInstanceThrows()
    {
        var zip = Path.Combine(Path.GetTempPath(), "gnn-export-" + Guid.NewGuid().ToString("N") + ".zip");
        Assert.Throws<DirectoryNotFoundException>(() => ModpackExporter.Export(zip, zip, "none", ExportOptions.Default));
    }
}
