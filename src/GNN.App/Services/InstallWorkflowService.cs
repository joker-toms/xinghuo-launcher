using System.IO;
using GNN.Core;

namespace GNN.App.Services;

public sealed record InstallRequest(
    string VersionId,
    string InstanceDir,
    string InstanceName,
    string Mirror,
    string Loader,
    string LoaderVersion);

/// <summary>原版安装工作流：获取版本链、创建下载源并调用 Core 安装器；安装回滚仍由安装器负责。</summary>
public sealed class InstallWorkflowService
{
    private readonly IVersionChainClient _versionChainClient;
    private readonly IInstallArtifactSourceFactory _sourceFactory;

    public InstallWorkflowService(
        IVersionChainClient versionChainClient,
        IInstallArtifactSourceFactory sourceFactory)
    {
        _versionChainClient = versionChainClient;
        _sourceFactory = sourceFactory;
    }

    public Task<InstallReport> InstallAsync(
        InstallRequest request,
        IProgress<(string Message, int Done, int Total)>? progress,
        CancellationToken cancellationToken)
    {
        return InstallCoreAsync(request, progress, cancellationToken);
    }

    private async Task<InstallReport> InstallCoreAsync(
        InstallRequest request,
        IProgress<(string Message, int Done, int Total)>? progress,
        CancellationToken cancellationToken)
    {
        var loaderDecision = ProvisioningGate.Loader(request.Loader);
        if (!loaderDecision.Allowed)
        {
            throw new InstallValidationException(loaderDecision.Reason);
        }

        if (!IsVanilla(request.Loader))
        {
            throw new InstallValidationException(
                $"加载器 {request.Loader.Trim()} 由加载器安装流程负责：先装原版，再用私有 Java 跑官方安装器。本服务只安装原版。");
        }

        IReadOnlyList<VersionJson> chain;
        try
        {
            chain = await _versionChainClient
                .FetchChainAsync(request.VersionId, request.Mirror, cancellationToken)
                .ConfigureAwait(false);
        }
        catch (Exception onlineException) when (!cancellationToken.IsCancellationRequested && LocalVersionChainExists(request.InstanceDir, request.VersionId))
        {
            try
            {
                chain = await LoadLocalChainAsync(request.InstanceDir, request.VersionId, cancellationToken)
                    .ConfigureAwait(false);
            }
            catch
            {
                throw onlineException;
            }
        }

        return await GameInstaller.InstallAsync(
            chain,
            request.InstanceDir,
            request.InstanceName,
            request.Loader,
            request.LoaderVersion,
            _sourceFactory.Create(request.Mirror),
            progress,
            cancellationToken).ConfigureAwait(false);
    }

    private static bool IsVanilla(string? loader)
    {
        var normalized = (loader ?? string.Empty).Trim();
        return normalized.Length == 0 || normalized is "原版" or "无" or "vanilla" or "none";
    }

    private static bool LocalVersionChainExists(string instanceDir, string versionId)
    {
        if (string.IsNullOrWhiteSpace(instanceDir) || string.IsNullOrWhiteSpace(versionId))
        {
            return false;
        }

        return File.Exists(Path.Combine(instanceDir, "versions", versionId, versionId + ".json"));
    }

    private static async Task<IReadOnlyList<VersionJson>> LoadLocalChainAsync(
        string instanceDir,
        string versionId,
        CancellationToken cancellationToken)
    {
        var root = Path.GetFullPath(instanceDir);
        var chain = new List<VersionJson>();
        var visited = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var currentId = versionId;

        while (!string.IsNullOrWhiteSpace(currentId))
        {
            if (!visited.Add(currentId))
            {
                throw new InstallValidationException($"本地版本链存在循环：{currentId}");
            }

            var versionPath = InstanceNames.EnsureWithin(root, Path.Combine("versions", currentId, currentId + ".json"));
            if (!File.Exists(versionPath))
            {
                throw new InstallValidationException($"本地版本链缺少 {currentId}");
            }

            var versionJson = await File.ReadAllTextAsync(versionPath, cancellationToken).ConfigureAwait(false);
            var node = VersionJson.Parse(versionJson);
            chain.Add(node);
            currentId = node.InheritsFrom ?? "";
        }

        chain.Reverse();
        return chain;
    }
}
