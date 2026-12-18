using System.IO.Compression;
using GNN.Core;
using Xunit;

namespace GNN.Tests;

public sealed class ResourceIconReaderTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "gnn-icon-" + Guid.NewGuid().ToString("N"));

    public ResourceIconReaderTests() => Directory.CreateDirectory(_dir);

    public void Dispose()
    {
        try
        {
            Directory.Delete(_dir, recursive: true);
        }
        catch (IOException)
        {
        }
    }

    [Fact]
    public void Reads_pack_png_for_resource_pack_zip()
    {
        var path = Path.Combine(_dir, "pack.zip");
        WriteZip(path, ("pack.png", [1, 2, 3, 4]));

        var bytes = ResourceIconReader.TryRead(path);

        Assert.Equal([1, 2, 3, 4], bytes);
    }

    [Fact]
    public void Reads_logo_file_declared_in_mods_toml()
    {
        var path = Path.Combine(_dir, "mod.jar");
        WriteZip(path,
            ("META-INF/mods.toml", System.Text.Encoding.UTF8.GetBytes("logoFile=\"assets/logo_64.png\"")),
            ("assets/logo_64.png", [9, 8, 7]));

        Assert.Equal([9, 8, 7], ResourceIconReader.TryRead(path));
    }

    [Fact]
    public void Reads_fabric_icon_object_smallest_size()
    {
        var path = Path.Combine(_dir, "fabric.jar");
        WriteZip(path,
            ("fabric.mod.json", System.Text.Encoding.UTF8.GetBytes("{\"icon\":{\"128\":\"a128.png\",\"64\":\"a64.png\"}}")),
            ("a64.png", [5, 5]),
            ("a128.png", [6, 6]));

        Assert.Equal([5, 5], ResourceIconReader.TryRead(path));
    }

    [Fact]
    public void Returns_null_for_missing_or_unknown_archive()
    {
        Assert.Null(ResourceIconReader.TryRead(Path.Combine(_dir, "missing.jar")));

        var empty = Path.Combine(_dir, "empty.jar");
        WriteZip(empty);
        Assert.Null(ResourceIconReader.TryRead(empty));

        var text = Path.Combine(_dir, "readme.txt");
        File.WriteAllText(text, "x");
        Assert.Null(ResourceIconReader.TryRead(text));
    }

    private static void WriteZip(string path, params (string Name, byte[] Data)[] entries)
    {
        using var zip = ZipFile.Open(path, ZipArchiveMode.Create);
        foreach (var (name, data) in entries)
        {
            var entry = zip.CreateEntry(name);
            using var stream = entry.Open();
            stream.Write(data);
        }
    }
}