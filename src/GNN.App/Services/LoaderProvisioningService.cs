using System.IO;
using GNN.Core;

namespace GNN.App.Services;

public sealed record LoaderProvisionRequest(
    string MinecraftVersion,
    string InstanceDir,
    string Loader,
    int RequiredJavaMajor,
    string? InstalledJavaExe,
    bool AllowJavaDownload);

public sealed record LoaderProvisionResult(
    string Loader,
    string LoaderVersion,
    string TargetVersionId,
    string JavaExe,
    bool JavaDownloaded,
    string VersionJsonPath);

/// <summary>
/// 加载器安装编排：先确认私有 Java（缺就按需下载），再下载并运行 Forge 官方安装器，最后核对版本 JSON 并把实例描述改成加载器版本。
/// 只做顺序编排与失败阻断，不修改系统 Java、PATH 或注册表。
/// </summary>
public sealed class LoaderProvisioningService
{
    private readonly JavaRuntimeProvisioner _java;
    private readonly ForgeLoaderInstaller _forge;
    private bool _lastJavaDownloaded;

    public LoaderProvisioningService(JavaRuntimeProvisioner? java = null, ForgeLoaderInstaller? forge = null)
    {
        _java = java ?? new JavaRuntimeProvisioner();
        _forge = forge ?? new ForgeLoaderInstaller();
    }

    public static string RuntimesDir => Path.Combine(AppPaths.ConfigDir, "runtimes");

    public async Task<LoaderProvisionResult> InstallForgeAsync(
        LoaderProvisionRequest request,
        IProgress<string>? progress,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        var gate = ProvisioningGate.Loader(request.Loader);
        if (!gate.Allowed)
        {
            throw new InstallValidationException(gate.Reason);
        }

        var javaExe = await EnsureJavaAsync(request, progress, cancellationToken).ConfigureAwait(false);

        var build = await _forge.ResolveAsync(request.MinecraftVersion, cancellationToken).ConfigureAwait(false)
            ?? throw new InstallValidationException($"Forge 没有 Minecraft {request.MinecraftVersion} 的推荐或最新构建。");

        progress?.Report($"Forge {build.ForgeVersion}（{build.Channel}）");
        var installer = await _forge
            .DownloadInstallerAsync(build, Path.Combine(AppPaths.CacheDir, "forge"), progress, cancellationToken)
            .ConfigureAwait(false);

        var outcome = await _forge
            .InstallAsync(build, javaExe, request.InstanceDir, installer, progress, cancellationToken)
            .ConfigureAwait(false);

        if (outcome.ExitCode != 0 || !outcome.VersionJsonExists)
        {
            RollbackVersionDirectory(request.InstanceDir, build);
            var tail = string.Join(" | ", outcome.LogTail.TakeLast(6));
            throw new InstallValidationException(
                $"Forge 安装器退出码 {outcome.ExitCode}，版本 JSON {(outcome.VersionJsonExists ? "已生成" : "缺失")}；已删除本轮新建的版本目录：{tail}");
        }

        var descriptor = InstanceDescriptor.Load(request.InstanceDir)
            ?? throw new InstallValidationException("Forge 已安装，但实例描述符缺失。");
        descriptor = descriptor with
        {
            VersionId = build.TargetVersionId,
            Loader = "Forge",
            LoaderVersion = build.ForgeVersion,
            MinecraftVersion = request.MinecraftVersion,
            Status = InstanceDescriptor.StatusReady,
        };
        descriptor.Save(request.InstanceDir);

        return new LoaderProvisionResult(
            "Forge",
            build.ForgeVersion,
            build.TargetVersionId,
            javaExe,
            _lastJavaDownloaded,
            outcome.VersionJsonPath ?? ForgeLoaderCatalog.VersionJsonPath(request.InstanceDir, build));
    }

    /// <summary>失败回滚：只删本轮安装器新建的版本目录，原版本体、库缓存与存档都不动。</summary>
    private static void RollbackVersionDirectory(string instanceDir, ForgeBuild build)
    {
        try
        {
            var dir = Path.Combine(instanceDir, "versions", build.TargetVersionId);
            if (Directory.Exists(dir))
            {
                Directory.Delete(dir, recursive: true);
            }
        }
        catch (IOException)
        {
            // 目录被占用时保留现场，错误信息里已带安装器日志尾部。
        }
        catch (UnauthorizedAccessException)
        {
        }
    }

    private async Task<string> EnsureJavaAsync(
        LoaderProvisionRequest request,
        IProgress<string>? progress,
        CancellationToken cancellationToken)
    {
        _lastJavaDownloaded = false;
        var reusable = JavaRuntimeProvisioner.TryReadInstalledJavaExe(RuntimesDir);
        if (!string.IsNullOrWhiteSpace(reusable))
        {
            progress?.Report("复用私有 Java 运行时");
            return reusable!;
        }

        if (!string.IsNullOrWhiteSpace(request.InstalledJavaExe) && File.Exists(request.InstalledJavaExe))
        {
            progress?.Report("使用已检测到的本机 Java");
            return request.InstalledJavaExe!;
        }

        if (!request.AllowJavaDownload)
        {
            throw new InstallValidationException(
                $"缺少 Java {request.RequiredJavaMajor}，且当前为“忽略 Java”模式；请改选自动匹配或手动指定 Java 路径。");
        }

        var javaGate = ProvisioningGate.JavaRuntime(request.RequiredJavaMajor);
        if (!javaGate.Allowed)
        {
            throw new InstallValidationException(javaGate.Reason);
        }

        progress?.Report($"下载 Java {request.RequiredJavaMajor}");
        var package = await _java.ResolveLatestAsync(request.RequiredJavaMajor, cancellationToken).ConfigureAwait(false);
        var installed = await _java
            .InstallAsync(package, RuntimesDir, progress, cancellationToken)
            .ConfigureAwait(false);
        _lastJavaDownloaded = installed.Downloaded;
        return installed.JavaExePath;
    }
}