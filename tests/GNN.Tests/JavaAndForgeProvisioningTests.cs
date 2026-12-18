using System.Diagnostics;
using System.IO.Compression;
using System.Text;
using System.Text.Json;
using GNN.Core;
using Xunit;

namespace GNN.Tests;

/// <summary>Java 运行时与 Forge 加载器安装的离线合同：目录解析、zip 越界拒绝与版本目录选择。</summary>
public sealed class JavaAndForgeProvisioningTests
{
    private const string AdoptiumSample = """
        [
          {
            "binary": {
              "os": "windows",
              "architecture": "x64",
              "image_type": "jdk",
              "package": {
                "link": "https://github.com/adoptium/temurin21-binaries/releases/download/jdk-21.0.5%2B11/OpenJDK21U-jdk_x64_windows_hotspot_21.0.5_11.zip",
                "checksum": "SHA256:0d1e2c3b4a5968778695a4b3c2d1e0f9081726354a4b5c6d7e8f90a1b2c3d4e5",
                "name": "OpenJDK21U-jdk_x64_windows_hotspot_21.0.5_11.zip",
                "size": 190000000
              }
            },
            "release_name": "jdk-21.0.5+11",
            "version": { "major": 21, "semver": "21.0.5+11" }
          }
        ]
        """;

    [Fact]
    public void AdoptiumCatalogPicksWindowsX64JdkAndNormalizesChecksum()
    {
        var package = AdoptiumJavaCatalog.Parse(AdoptiumSample);

        Assert.Equal("windows", package.Os);
        Assert.Equal("x64", package.Arch);
        Assert.Equal(21, package.MajorVersion);
        Assert.Equal("jdk-21.0.5+11", package.ReleaseName);
        Assert.Equal(64, package.Sha256!.Length);
        Assert.DoesNotContain(":", package.Sha256);
        Assert.Equal(190_000_000, package.Size);
        Assert.EndsWith(".zip", package.FileName);
    }

    [Fact]
    public void AdoptiumCatalogRejectsCatalogWithoutWindowsJdk()
    {
        const string linuxOnly = """
            [ { "binary": { "os": "linux", "architecture": "x64", "image_type": "jdk",
                "package": { "link": "https://example.invalid/linux.zip", "checksum": "sha256:abc" } },
              "release_name": "jdk-21" } ]
            """;

        var exception = Assert.Throws<InstallValidationException>(() => AdoptiumJavaCatalog.Parse(linuxOnly));
        Assert.Contains("Windows x64", exception.Message);
    }

    [Fact]
    public void ExtractArchiveRejectsEntryEscapingTargetDirectory()
    {
        var root = Path.Combine(Path.GetTempPath(), "gnn-java-zip-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        var archivePath = Path.Combine(root, "evil.zip");
        var target = Path.Combine(root, "out");
        try
        {
            using (var archive = ZipFile.Open(archivePath, ZipArchiveMode.Create))
            {
                var entry = archive.CreateEntry("../escaped.txt");
                using var writer = new StreamWriter(entry.Open());
                writer.Write("boom");
            }

            var exception = Assert.Throws<InstallValidationException>(
                () => JavaRuntimeProvisioner.ExtractArchive(archivePath, target));
            Assert.Contains("越界", exception.Message);
            Assert.False(File.Exists(Path.Combine(root, "escaped.txt")));
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    [Fact]
    public void FindJavaExecutablePrefersJavawAndWalksIntoVersionDirectory()
    {
        var root = Path.Combine(Path.GetTempPath(), "gnn-java-find-" + Guid.NewGuid().ToString("N"));
        var bin = Path.Combine(root, "jdk-21.0.5+11", "bin");
        Directory.CreateDirectory(bin);
        try
        {
            File.WriteAllText(Path.Combine(bin, "java.exe"), "");
            var console = JavaRuntimeProvisioner.FindJavaExecutable(root);
            Assert.Equal(Path.Combine(bin, "java.exe"), console);

            File.WriteAllText(Path.Combine(bin, "javaw.exe"), "");
            var windowed = JavaRuntimeProvisioner.FindJavaExecutable(root);
            Assert.Equal(Path.Combine(bin, "javaw.exe"), windowed);
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    [Fact]
    public void InstalledRuntimeManifestIsIgnoredWhenExeDisappeared()
    {
        var root = Path.Combine(Path.GetTempPath(), "gnn-java-manifest-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        try
        {
            var exe = Path.Combine(root, "bin", "java.exe");
            Directory.CreateDirectory(Path.GetDirectoryName(exe)!);
            File.WriteAllText(exe, "");
            File.WriteAllText(
                Path.Combine(root, JavaRuntimeProvisioner.ManifestFileName),
                JsonSerializer.Serialize(new { javaExe = exe }));
            Assert.Equal(exe, JavaRuntimeProvisioner.TryReadInstalledJavaExe(root));

            File.Delete(exe);
            Assert.Null(JavaRuntimeProvisioner.TryReadInstalledJavaExe(root));
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    private const string PromotionsSample = """
        { "homepage": "https://files.minecraftforge.net/",
          "promos": { "1.21.1-latest": "52.0.4", "1.21.1-recommended": "52.0.3", "1.20.1-latest": "47.3.0" } }
        """;

    [Fact]
    public void ForgeCatalogPrefersRecommendedThenLatest()
    {
        var build = ForgeLoaderCatalog.Select(PromotionsSample, "1.21.1");
        Assert.NotNull(build);
        Assert.Equal("52.0.3", build!.ForgeVersion);
        Assert.Equal("recommended", build.Channel);
        Assert.Equal("1.21.1-forge-52.0.3", build.TargetVersionId);
        Assert.Equal(
            "https://maven.minecraftforge.net/net/minecraftforge/forge/1.21.1-52.0.3/forge-1.21.1-52.0.3-installer.jar",
            build.InstallerUrl);

        var latestOnly = ForgeLoaderCatalog.Select(PromotionsSample, "1.20.1");
        Assert.NotNull(latestOnly);
        Assert.Equal("47.3.0", latestOnly!.ForgeVersion);
        Assert.Equal("latest", latestOnly.Channel);

        Assert.Null(ForgeLoaderCatalog.Select(PromotionsSample, "1.19.2"));
    }

    [Fact]
    public async Task ForgeInstallerRefusesMissingJavaBeforeStartingProcess()
    {
        var installer = new ForgeLoaderInstaller();
        var build = ForgeLoaderCatalog.Create("1.21.1", "52.0.3", "recommended");
        var root = Path.Combine(Path.GetTempPath(), "gnn-forge-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        try
        {
            var exception = await Assert.ThrowsAsync<InstallValidationException>(() =>
                installer.InstallAsync(build, Path.Combine(root, "missing-java.exe"), root, Path.Combine(root, "installer.jar"), null, CancellationToken.None));
            Assert.Contains("Java 不存在", exception.Message);
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }
}

/// <summary>
/// P3 真实联网验收：下载 Adoptium JDK 21 到临时目录、校验 SHA-256、真实跑 java -version；
/// 再用该 Java 跑 Forge 官方安装器把加载器装进已装好的 1.21.1 实例，核对版本 JSON。
/// </summary>
[Trait("Category", "RealAcceptance")]
[Trait("Category", "RealP3")]
public sealed class RealP3ProvisioningAcceptanceTests
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        PropertyNameCaseInsensitive = true,
        Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
    };

    [Fact]
    public async Task JavaRuntimeDownloadAndForgeInstallReachRealFilesAndProcesses()
    {
        var projectRoot = FindProjectRoot();
        var evidenceDir = Path.Combine(projectRoot, "docs", "p3-closure-2026-12-13");
        Directory.CreateDirectory(evidenceDir);
        var workRoot = Path.Combine(Path.GetTempPath(), "gnn-p3-real");
        Directory.CreateDirectory(workRoot);

        var evidence = new Dictionary<string, object?>
        {
            ["startedAt"] = DateTime.Now.ToString("o"),
            ["scope"] = "Adoptium JDK 21 download + SHA-256 verify + java -version; Forge official installer on an installed 1.21.1 instance.",
            ["permissions"] = new[] { "P-GNN09", "P-GNN10" },
        };

        using var cts = new CancellationTokenSource(TimeSpan.FromMinutes(40));
        var ct = cts.Token;

        try
        {
            var provisioner = new JavaRuntimeProvisioner();
            var package = await provisioner.ResolveLatestAsync(21, ct);
            evidence["javaPackage"] = new
            {
                package.Vendor,
                package.ReleaseName,
                package.MajorVersion,
                package.Url,
                package.Sha256,
                package.Size,
            };
            Assert.Equal(21, package.MajorVersion);
            Assert.False(string.IsNullOrEmpty(package.Sha256));

            var progressLines = new List<string>();
            var progress = new Progress<string>(line =>
            {
                lock (progressLines)
                {
                    progressLines.Add(line);
                }
            });

            var runtimeRoot = Path.Combine(workRoot, "runtimes");
            var installed = await provisioner.InstallAsync(package, runtimeRoot, progress, ct);
            evidence["javaRuntime"] = new
            {
                installed.JavaExePath,
                installed.ReleaseName,
                installed.Downloaded,
                installed.Sha256,
                installed.ArchiveBytes,
            };
            Assert.True(File.Exists(installed.JavaExePath));
            Assert.Equal(package.Size, installed.ArchiveBytes);
            Assert.Equal(package.Sha256, installed.Sha256, ignoreCase: true);

            var versionText = await RunJavaVersionAsync(installed.JavaExePath, ct);
            evidence["javaVersionOutput"] = versionText;
            Assert.Contains("21.", versionText);

            var reused = await provisioner.InstallAsync(package, runtimeRoot, null, ct);
            evidence["reuse"] = new { reused.Downloaded, reused.JavaExePath };
            Assert.False(reused.Downloaded);

            var forge = new ForgeLoaderInstaller();
            var build = await forge.ResolveAsync("1.21.1", ct)
                ?? throw new InvalidOperationException("Forge 没有 1.21.1 构建。");
            var installerPath = await forge.DownloadInstallerAsync(build, Path.Combine(workRoot, "forge-cache"), progress, ct);
            var minecraftDir = Path.Combine(projectRoot, "docs", "p1-closure-2026-12-13", "instance-official", "1.21.1");
            if (!File.Exists(Path.Combine(minecraftDir, "versions", "1.21.1", "1.21.1.json")))
            {
                evidence["status"] = "blocked: 缺少 1.21.1 原版实例，先跑 P1 官方安装用例。";
                WriteJson(evidenceDir, "p3-summary.json", evidence);
                return;
            }

            var outcome = await forge.InstallAsync(build, installed.JavaExePath, minecraftDir, installerPath, progress, ct);
            evidence["forge"] = new
            {
                build.MinecraftVersion,
                build.ForgeVersion,
                build.Channel,
                build.InstallerUrl,
                outcome.ExitCode,
                outcome.VersionJsonExists,
                outcome.VersionJsonPath,
                elapsedSeconds = Math.Round(outcome.Elapsed.TotalSeconds, 1),
                logTail = outcome.LogTail,
            };
            Assert.Equal(0, outcome.ExitCode);
            Assert.True(outcome.VersionJsonExists, "Forge 安装器必须生成版本 JSON。");

            evidence["status"] = "closed";
        }
        catch (Exception ex)
        {
            evidence["status"] = $"failed: {ex.GetType().Name}: {ex.Message}";
            evidence["errorStackTrace"] = ex.ToString();
            throw;
        }
        finally
        {
            evidence["finishedAt"] = DateTime.Now.ToString("o");
            WriteJson(evidenceDir, "p3-summary.json", evidence);
        }
    }

    private static async Task<string> RunJavaVersionAsync(string javaExe, CancellationToken ct)
    {
        var info = new ProcessStartInfo
        {
            FileName = javaExe,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            CreateNoWindow = true,
        };
        info.ArgumentList.Add("-version");
        using var process = Process.Start(info) ?? throw new InvalidOperationException("无法启动 java -version。");
        var stdout = await process.StandardOutput.ReadToEndAsync(ct);
        var stderr = await process.StandardError.ReadToEndAsync(ct);
        await process.WaitForExitAsync(ct);
        return (stdout + stderr).Trim();
    }

    private static void WriteJson(string dir, string name, object payload) =>
        File.WriteAllText(Path.Combine(dir, name), JsonSerializer.Serialize(payload, JsonOptions), Encoding.UTF8);

    private static string FindProjectRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null)
        {
            if (Directory.Exists(Path.Combine(dir.FullName, "src", "GNN.Core")))
            {
                return dir.FullName;
            }

            dir = dir.Parent;
        }

        throw new InvalidOperationException("找不到仓库根目录。");
    }
}