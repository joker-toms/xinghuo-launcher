using System.Diagnostics;
using System.IO;
using System.Text;
using System.Text.Json;
using GNN.Core;

namespace GNN.App.Services;

/// <summary>
/// 真实原版安装与启动回归宿主：只用于命令行验收，不进入离线测试路径。
/// 证据落盘到 docs/regression-<date>，失败时保留安装报告、启动计划摘要、启动日志和崩溃报告路径。
/// </summary>
public sealed record RegressionOptions(
    string VersionId,
    string Mirror,
    string InstanceName,
    string JavaPath,
    string? InstanceDir,
    string? EvidenceDir,
    int TimeoutSeconds,
    bool SecondInstallSkipCheck,
    bool KeepRunningOnSuccess);

public sealed class RealRegressionRunner
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        PropertyNameCaseInsensitive = true,
        Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
    };

    private readonly AppServices _services;

    public RealRegressionRunner(AppServices services)
    {
        _services = services;
    }

    public async Task<int> RunAsync(RegressionOptions options, CancellationToken cancellationToken = default)
    {
        var startedAt = DateTime.Now;
        var projectRoot = FindProjectRoot();
        var date = startedAt.ToString("yyyy-MM-dd");
        var evidenceDir = string.IsNullOrWhiteSpace(options.EvidenceDir)
            ? Path.Combine(projectRoot, "docs", $"regression-{date}")
            : Path.GetFullPath(options.EvidenceDir);
        var instanceDir = string.IsNullOrWhiteSpace(options.InstanceDir)
            ? Path.Combine(projectRoot, "release", $"regression-{date}", "instance", options.VersionId)
            : Path.GetFullPath(options.InstanceDir);

        Directory.CreateDirectory(evidenceDir);
        Directory.CreateDirectory(instanceDir);

        var installLog = new List<string>();
        var summary = new Dictionary<string, object?>
        {
            ["startedAt"] = startedAt.ToString("o"),
            ["projectRoot"] = projectRoot,
            ["evidenceDir"] = evidenceDir,
            ["instanceDir"] = instanceDir,
            ["versionId"] = options.VersionId,
            ["mirror"] = options.Mirror,
            ["instanceName"] = options.InstanceName,
            ["javaPath"] = options.JavaPath,
            ["timeoutSeconds"] = options.TimeoutSeconds,
            ["secondInstallSkipCheck"] = options.SecondInstallSkipCheck,
            ["keepRunningOnSuccess"] = options.KeepRunningOnSuccess,
            ["permissions"] = new Dictionary<string, string>
            {
                ["P-GNN05"] = "single-use; public source/mirror download only; loader and mods are out of scope",
                ["P-GNN06"] = "not consumed: this runner does not install or uninstall a packaged launcher build",
            },
        };

        try
        {
            WriteJson(Path.Combine(evidenceDir, "regression-input.json"), summary);

            var javaVersion = await CaptureJavaVersionAsync(options.JavaPath, cancellationToken).ConfigureAwait(false);
            summary["javaVersion"] = javaVersion;

            var packagedManifest = Path.Combine(AppPaths.BaseDir, "assets", "versions.json");
            var manifest = await _services.ManifestService.LoadAsync(
                options.Mirror,
                packagedManifest,
                AppPaths.CacheDir,
                cancellationToken).ConfigureAwait(false);
            var selectedVersion = manifest.Manifest.Versions.FirstOrDefault(
                v => string.Equals(v.Id, options.VersionId, StringComparison.OrdinalIgnoreCase));
            summary["manifest"] = new
            {
                requestedSource = manifest.RequestedSource,
                resolvedSource = manifest.Source,
                detail = manifest.Detail,
                latestRelease = manifest.Manifest.LatestRelease,
                latestSnapshot = manifest.Manifest.LatestSnapshot,
                versionCount = manifest.Manifest.Versions.Count,
                selectedVersion,
            };

            var request = new InstallRequest(
                options.VersionId,
                instanceDir,
                options.InstanceName,
                options.Mirror,
                "原版",
                "");
            var progressLogPath = Path.Combine(evidenceDir, "install-progress.log");
            var progress = new Progress<(string Message, int Done, int Total)>(report =>
            {
                var line = $"{DateTime.Now:HH:mm:ss.fff} {report.Message} {report.Done}/{report.Total}";
                lock (installLog)
                {
                    installLog.Add(line);
                    File.AppendAllText(progressLogPath, line + Environment.NewLine, Encoding.UTF8);
                }
            });

            var firstReport = await _services.Installation.InstallAsync(request, progress, cancellationToken)
                .ConfigureAwait(false);
            var firstIntegrity = await InstanceManifestService.VerifyAsync(firstReport.MinecraftDir, cancellationToken)
                .ConfigureAwait(false);
            if (!firstIntegrity.IsValid)
            {
                throw new InvalidOperationException($"首轮安装后实例完整性复核失败：{string.Join("；", firstIntegrity.Issues)}");
            }

            summary["firstInstall"] = firstReport;
            summary["firstInstallIntegrity"] = firstIntegrity;
            WriteJson(Path.Combine(evidenceDir, "install-report-first.json"), firstReport);
            WriteAllLines(Path.Combine(evidenceDir, "install-progress.log"), installLog);

            var descriptorDirectory = Path.GetDirectoryName(firstReport.InstanceDescriptorPath)
                ?? firstReport.InstanceDescriptorPath;
            var descriptor = InstanceDescriptor.Load(descriptorDirectory);
            if (descriptor is null)
            {
                throw new InvalidOperationException("安装完成后未找到实例描述符：" + firstReport.InstanceDescriptorPath);
            }

            _services.InstanceWorkspace.Import(descriptor);
            var registered = _services.InstanceWorkspace.LoadAll().FirstOrDefault(i =>
                string.Equals(i.VersionId, firstReport.VersionId, StringComparison.OrdinalIgnoreCase)
                && string.Equals(i.MinecraftDir, firstReport.MinecraftDir, StringComparison.OrdinalIgnoreCase));
            if (registered is null)
            {
                throw new InvalidOperationException("实例描述符已写入，但实例仓储未加载到该新安装实例。");
            }

            summary["registeredInstance"] = registered;
            CopyIfExists(firstReport.InstanceDescriptorPath, Path.Combine(evidenceDir, "instance.json"));

            InstallReport? secondReport = null;
            if (options.SecondInstallSkipCheck)
            {
                secondReport = await _services.Installation.InstallAsync(request, progress, cancellationToken)
                    .ConfigureAwait(false);
                var secondIntegrity = await InstanceManifestService.VerifyAsync(secondReport.MinecraftDir, cancellationToken)
                    .ConfigureAwait(false);
                if (!secondIntegrity.IsValid)
                {
                    throw new InvalidOperationException($"二次安装后实例完整性复核失败：{string.Join("；", secondIntegrity.Issues)}");
                }

                summary["secondInstall"] = secondReport;
                summary["secondInstallIntegrity"] = secondIntegrity;
                WriteJson(Path.Combine(evidenceDir, "install-report-second.json"), secondReport);
            }

            var resolved = VersionResolver.Resolve(firstReport.MinecraftDir, firstReport.VersionId, new LaunchEnvironment());
            summary["resolvedVersion"] = new
            {
                resolved.VersionId,
                resolved.MinecraftVersion,
                resolved.MainClass,
                resolved.AssetIndexId,
                resolved.Assets,
                resolved.JavaMajor,
                libraryCount = resolved.Libraries.Count,
                resolved.Type,
                resolved.ReleaseTime,
            };

            var config = LauncherConfig.Load() with
            {
                JavaPath = options.JavaPath,
                AccountType = "offline",
                OfflineName = "GNNRegression",
                MsUsername = "",
                MsUuid = "",
                MsXuid = "",
                MsAccessToken = "",
                MsRefreshToken = "",
                MsProfileExpiresAt = "",
                MemoryMode = "fixed",
                MemoryMb = 2048,
                LastVersion = options.VersionId,
            };

            var started = _services.Launch.Start(registered, config, options.JavaPath);
            var plan = started.Plan;
            var session = started.Session;

            summary["launchPlan"] = new
            {
                plan.JavaPath,
                plan.MainClass,
                plan.WorkingDirectory,
                plan.NativesDirectory,
                plan.AssetsDirectory,
                plan.AssetIndex,
                classPathCount = plan.ClassPath.Count,
                classPathFiles = plan.ClassPath.Select(Path.GetFileName).ToArray(),
                jvmArguments = plan.JvmArguments,
                gameArguments = plan.GameArguments,
                plan.Warnings,
                plan.LauncherLogPath,
                plan.LatestLogPath,
                clientJar = resolved.ClientJar,
            };
            WriteJson(Path.Combine(evidenceDir, "launch-plan.json"), summary["launchPlan"]);

            var waitTask = Task.Delay(TimeSpan.FromSeconds(options.TimeoutSeconds), cancellationToken);
            var completed = await Task.WhenAny(session.MainMenuTask, session.ExitTask, waitTask)
                .ConfigureAwait(false);
            var reached = completed == session.MainMenuTask && session.MainMenuTask.Result;
            var exited = completed == session.ExitTask;
            var exitCode = exited ? session.ExitTask.Result : (int?)null;

            summary["launchResult"] = new
            {
                reachedMainMenu = reached,
                exitedBeforeTimeout = exited,
                exitCode,
                processId = session.Process.Id,
                lineCount = session.LineCount,
                crashReportPath = session.CrashReportPath,
                completedAt = DateTime.Now.ToString("o"),
            };

            CopyIfExists(plan.LauncherLogPath, Path.Combine(evidenceDir, "launcher.log"));
            CopyIfExists(plan.LatestLogPath, Path.Combine(evidenceDir, "latest.log"));
            if (!string.IsNullOrEmpty(session.CrashReportPath))
            {
                CopyIfExists(session.CrashReportPath, Path.Combine(evidenceDir, "crash-report.txt"));
            }

            summary["keyLogLines"] = ReadKeyLines(Path.Combine(evidenceDir, "launcher.log"), 80);
            summary["instanceInventory"] = Inventory(firstReport.MinecraftDir);

            if (reached && options.KeepRunningOnSuccess)
            {
                summary["status"] = "main-menu-reached; Java process intentionally kept running for external screenshot, then cleanup must stop processId";
            }
            else
            {
                session.Stop();
                await Task.WhenAny(session.ExitTask, Task.Delay(TimeSpan.FromSeconds(10), cancellationToken))
                    .ConfigureAwait(false);
                summary["status"] = reached
                    ? "main-menu-reached"
                    : exited
                        ? $"client exited before main menu, code={exitCode}"
                        : $"main menu not reached within {options.TimeoutSeconds}s";
                summary["stoppedAt"] = DateTime.Now.ToString("o");
                summary["finalCrashReportPath"] = session.CrashReportPath;
                session.Dispose();
            }

            WriteJson(Path.Combine(evidenceDir, "regression-summary.json"), summary);
            return reached ? 0 : 2;
        }
        catch (Exception ex)
        {
            summary["status"] = $"failed: {ex.GetType().Name}: {ex.Message}";
            summary["errorStackTrace"] = ex.ToString();
            WriteJson(Path.Combine(evidenceDir, "regression-summary.json"), summary);
            WriteAllLines(Path.Combine(evidenceDir, "install-progress.log"), installLog);
            return 2;
        }
    }

    private static async Task<Dictionary<string, string?>> CaptureJavaVersionAsync(string javaPath, CancellationToken cancellationToken)
    {
        var resolved = JavaExecutable.Resolve(javaPath);
        var psi = new ProcessStartInfo(resolved)
        {
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            CreateNoWindow = true,
        };
        psi.ArgumentList.Add("-version");

        using var process = Process.Start(psi) ?? throw new InvalidOperationException("无法启动 Java 进程读取版本。");
        var output = await process.StandardOutput.ReadToEndAsync(cancellationToken).ConfigureAwait(false);
        var error = await process.StandardError.ReadToEndAsync(cancellationToken).ConfigureAwait(false);
        await process.WaitForExitAsync(cancellationToken).ConfigureAwait(false);
        return new Dictionary<string, string?>
        {
            ["path"] = resolved,
            ["exitCode"] = process.ExitCode.ToString(),
            ["stdout"] = output.Trim(),
            ["stderr"] = error.Trim(),
        };
    }

    private static string FindProjectRoot()
    {
        var dir = new DirectoryInfo(AppPaths.BaseDir);
        while (dir is not null)
        {
            if (File.Exists(Path.Combine(dir.FullName, "GNN.sln")))
            {
                return dir.FullName;
            }

            dir = dir.Parent;
        }

        return AppPaths.BaseDir;
    }

    private static void WriteJson(string path, object? value)
    {
        File.WriteAllText(path, JsonSerializer.Serialize(value, JsonOptions), Encoding.UTF8);
    }

    private static void WriteAllLines(string path, IEnumerable<string> lines)
    {
        File.WriteAllLines(path, lines, Encoding.UTF8);
    }

    private static void CopyIfExists(string? source, string target)
    {
        if (string.IsNullOrWhiteSpace(source) || !File.Exists(source))
        {
            return;
        }

        Directory.CreateDirectory(Path.GetDirectoryName(target)!);
        File.Copy(source, target, overwrite: true);
    }

    private static List<string> ReadKeyLines(string path, int max)
    {
        if (!File.Exists(path))
        {
            return [];
        }

        var keywords = new[]
        {
            "Loading Minecraft", "Sound engine started", "OpenAL", "Narrator", "LWJGL",
            "Exception", "ERROR", "crash", "CrashReport", "main menu", "Created:",
        };
        return File.ReadLines(path)
            .Where(line => keywords.Any(k => line.Contains(k, StringComparison.OrdinalIgnoreCase)))
            .Take(max)
            .ToList();
    }

    private static object Inventory(string root)
    {
        if (!Directory.Exists(root))
        {
            return new { exists = false };
        }

        var files = Directory.EnumerateFiles(root, "*", SearchOption.AllDirectories)
            .Where(p => !p.EndsWith(".part", StringComparison.OrdinalIgnoreCase))
            .ToArray();
        var bytes = files.Sum(p => new FileInfo(p).Length);
        return new
        {
            exists = true,
            fileCount = files.Length,
            totalBytes = bytes,
            libraries = Directory.Exists(Path.Combine(root, "libraries"))
                ? Directory.EnumerateFiles(Path.Combine(root, "libraries"), "*", SearchOption.AllDirectories).Count()
                : 0,
            assetObjects = Directory.Exists(Path.Combine(root, "assets", "objects"))
                ? Directory.EnumerateFiles(Path.Combine(root, "assets", "objects"), "*", SearchOption.AllDirectories).Count()
                : 0,
        };
    }
}
