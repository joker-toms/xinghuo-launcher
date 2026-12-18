using System.IO.Compression;
using GNN.Core;
using Xunit;

namespace GNN.Tests;

public sealed class VersionResolverTests
{
    [Fact]
    public void LibrariesWithSameCoordinatesButDifferentClassifiersAreBothKept()
    {
        using var fixture = new TempFixture();
        fixture.WriteVersion("base", """
        {
          "id": "base",
          "mainClass": "net.minecraft.client.main.Main",
          "assets": "test",
          "assetIndex": { "id": "test" },
          "libraries": [
            {
              "name": "org.lwjgl:lwjgl:3.3.1",
              "downloads": { "artifact": { "path": "org/lwjgl/lwjgl/3.3.1/lwjgl-3.3.1.jar" } }
            },
            {
              "name": "org.lwjgl:lwjgl:3.3.1:natives-windows",
              "downloads": { "artifact": { "path": "org/lwjgl/lwjgl/3.3.1/lwjgl-3.3.1-natives-windows.jar" } },
              "rules": [ { "action": "allow", "os": { "name": "windows" } } ]
            }
          ]
        }
        """);

        var resolved = VersionResolver.Resolve(fixture.MinecraftDir, "base");

        Assert.Equal(2, resolved.Libraries.Count);
        Assert.Contains(resolved.Libraries, l => l.Name == "org.lwjgl:lwjgl:3.3.1");
        Assert.Contains(resolved.Libraries, l => l.Name == "org.lwjgl:lwjgl:3.3.1:natives-windows");
    }

    [Fact]
    public void ChildClientJarIsPreferredOverParentJar()
    {
        using var fixture = new TempFixture();
        fixture.WriteVersion("base", """
        {
          "id": "base",
          "mainClass": "net.minecraft.client.main.Main",
          "assets": "test",
          "assetIndex": { "id": "test" },
          "libraries": []
        }
        """);
        fixture.WriteVersion("forge", """
        {
          "id": "forge",
          "inheritsFrom": "base",
          "mainClass": "cpw.mods.bootstraplauncher.BootstrapLauncher",
          "libraries": []
        }
        """);
        fixture.WriteBytes(Path.Combine("versions", "base", "base.jar"), [1, 2, 3]);
        fixture.WriteBytes(Path.Combine("versions", "forge", "forge.jar"), [4, 5, 6]);

        var resolved = VersionResolver.Resolve(fixture.MinecraftDir, "forge");

        Assert.NotNull(resolved.ClientJar);
        Assert.EndsWith("forge.jar", resolved.ClientJar, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void ModernNativesClassifierEntryIsExtracted()
    {
        using var fixture = new TempFixture();
        var nativePath = Path.Combine("org", "example", "native", "1.0", "native-1.0-natives-windows.jar");
        fixture.WriteZip(nativePath, "demo.dll", "native-bytes");
        fixture.WriteVersion("base", """
        {
          "id": "base",
          "mainClass": "net.minecraft.client.main.Main",
          "libraries": [
            {
              "name": "org.example:native:1.0:natives-windows",
              "downloads": { "artifact": { "path": "org/example/native/1.0/native-1.0-natives-windows.jar" } },
              "rules": [ { "action": "allow", "os": { "name": "windows" } } ]
            }
          ]
        }
        """);

        var resolved = VersionResolver.Resolve(fixture.MinecraftDir, "base");
        var target = Path.Combine(fixture.MinecraftDir, "natives-out");
        VersionResolver.ExtractNatives(resolved, fixture.MinecraftDir, target, new LaunchEnvironment());

        Assert.True(File.Exists(Path.Combine(target, "demo.dll")));
    }

    [Fact]
    public void ForgeIgnoreListCoversFallbackParentClientJar()
    {
        using var fixture = new TempFixture();
        fixture.WriteVersion("base", """
        {
          "id": "base",
          "mainClass": "net.minecraft.client.main.Main",
          "assets": "test",
          "assetIndex": { "id": "test" },
          "javaVersion": { "majorVersion": 17 },
          "arguments": { "game": [], "jvm": [ "-cp", "${classpath}" ] },
          "libraries": []
        }
        """);
        fixture.WriteVersion("forge", """
        {
          "id": "forge",
          "inheritsFrom": "base",
          "mainClass": "cpw.mods.bootstraplauncher.BootstrapLauncher",
          "arguments": {
            "game": [],
            "jvm": [ "-DignoreList=foo,${version_name}.jar", "-cp", "${classpath}" ]
          },
          "libraries": []
        }
        """);
        fixture.WriteBytes(Path.Combine("versions", "base", "base.jar"), [1, 2, 3]);
        fixture.WriteText(Path.Combine("assets", "indexes", "test.json"), "{}");
        var java = fixture.WriteBytes("java.exe", [0]);

        var instance = new InstanceDescriptor
        {
            Name = "forge",
            MinecraftDir = fixture.MinecraftDir,
            VersionId = "forge",
            GameDir = fixture.MinecraftDir,
            MinecraftVersion = "base",
            Loader = "Forge",
        };

        var plan = LaunchPlanner.Build(instance, new LauncherConfig(), java);

        var ignore = plan.JvmArguments.Single(a => a.StartsWith("-DignoreList=", StringComparison.OrdinalIgnoreCase));
        Assert.Contains("base.jar", ignore);
    }

    [Fact]
    public void ImporterReadsBaseMinecraftVersionAndForgeVersion()
    {
        using var fixture = new TempFixture();
        fixture.WriteVersion("1.20.1", """
        {
          "id": "1.20.1",
          "mainClass": "net.minecraft.client.main.Main",
          "libraries": []
        }
        """);
        fixture.WriteVersion("1.20.1-forge-47.4.28", """
        {
          "id": "1.20.1-forge-47.4.28",
          "inheritsFrom": "1.20.1",
          "mainClass": "cpw.mods.bootstraplauncher.BootstrapLauncher",
          "libraries": [
            { "name": "net.minecraftforge:fmlloader:1.20.1-47.4.28" }
          ]
        }
        """);

        var descriptor = InstanceImporter.ImportOne(fixture.MinecraftDir, "1.20.1-forge-47.4.28");

        Assert.Equal("1.20.1", descriptor.MinecraftVersion);
        Assert.Equal("Forge", descriptor.Loader);
        Assert.Equal("47.4.28", descriptor.LoaderVersion);
    }

    private sealed class TempFixture : IDisposable
    {
        public string MinecraftDir { get; }

        public TempFixture()
        {
            MinecraftDir = Path.Combine(Path.GetTempPath(), "gnn-resolver-tests", Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(MinecraftDir);
        }

        public void WriteVersion(string id, string json)
        {
            WriteText(Path.Combine("versions", id, id + ".json"), json);
        }

        public string WriteText(string relativePath, string text)
        {
            var path = Path.Combine(MinecraftDir, relativePath);
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            File.WriteAllText(path, text);
            return path;
        }

        public string WriteBytes(string relativePath, byte[] bytes)
        {
            var path = Path.Combine(MinecraftDir, relativePath);
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            File.WriteAllBytes(path, bytes);
            return path;
        }

        public void WriteZip(string relativePath, string entryName, string text)
        {
            var path = Path.Combine(MinecraftDir, "libraries", relativePath);
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            using var archive = new ZipArchive(File.Create(path), ZipArchiveMode.Create);
            var entry = archive.CreateEntry(entryName);
            using var writer = new StreamWriter(entry.Open());
            writer.Write(text);
        }

        public void Dispose()
        {
            try
            {
                Directory.Delete(MinecraftDir, recursive: true);
            }
            catch
            {
                // 临时目录清理失败不影响测试结论。
            }
        }
    }
}
