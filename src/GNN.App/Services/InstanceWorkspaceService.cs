using GNN.Core;

namespace GNN.App.Services;

public sealed record InstanceImportSummary(
    IReadOnlyList<InstanceDescriptor> Imported,
    string MinecraftDir,
    IReadOnlyList<string> Failures);

/// <summary>实例列表、PCL 导入与实例登记表的应用层工作区服务。</summary>
public sealed class InstanceWorkspaceService
{
    private readonly IInstanceRepository _repository;

    public InstanceWorkspaceService(IInstanceRepository repository)
    {
        _repository = repository;
    }

    public IReadOnlyList<InstanceDescriptor> LoadAll() => _repository.LoadAll();

    public InstanceDescriptor Import(InstanceDescriptor descriptor) => _repository.Import(descriptor);

    public InstanceDescriptor RegisterInstalledInstance(InstallReport report)
    {
        ArgumentNullException.ThrowIfNull(report);
        var descriptor = InstanceDescriptor.Load(report.MinecraftDir)
            ?? throw new InvalidOperationException("安装完成，但实例描述符缺失或无法读取。");
        return _repository.Import(descriptor);
    }

    public async Task<InstanceIntegrityReport> VerifyAsync(
        string instanceName,
        CancellationToken cancellationToken = default)
    {
        var descriptor = _repository.Find(instanceName)
            ?? throw new InvalidOperationException($"未找到实例：{instanceName}");
        return await InstanceManifestService
            .VerifyAsync(descriptor.MinecraftDir, cancellationToken)
            .ConfigureAwait(false);
    }

    public InstanceImportSummary ImportFolder(string selectedPath)
    {
        var scan = InstanceImporter.Scan(selectedPath);
        var imported = new List<InstanceDescriptor>();
        var failures = new List<string>(scan.Errors);

        foreach (var descriptor in scan.Instances)
        {
            try
            {
                imported.Add(_repository.Import(descriptor));
            }
            catch (Exception ex)
            {
                failures.Add($"{descriptor.Name}: {ex.Message}");
            }
        }

        return new InstanceImportSummary(imported, scan.MinecraftDir, failures);
    }
}
