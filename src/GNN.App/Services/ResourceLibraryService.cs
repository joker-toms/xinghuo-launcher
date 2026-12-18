using System.IO;
using GNN.Core;

namespace GNN.App.Services;

/// <summary>资源库页面要用的一份数据：本地清单 + 类型计数 + 缺失目录。</summary>
public sealed record ResourceLibrarySnapshot(ResourceInventory Inventory, IReadOnlyList<ResourceItem> Items);

/// <summary>在线目录查询结果，附带给界面显示的分页信息。</summary>
public sealed record ResourceLibrarySearchPage(ModrinthSearchResult Result, ResourceKind Kind);

/// <summary>一次待执行的中文命名：前置标记来自 jar 内依赖关系，冲突项不会落盘。</summary>
public sealed record ModRenamePlan(
    string RelativePath,
    string OldName,
    string NewName,
    string ChineseName,
    bool Prerequisite,
    IReadOnlyList<string> Dependents,
    bool Conflict)
{
    public bool Changed => !Conflict && !string.Equals(OldName, NewName, StringComparison.Ordinal);
}

/// <summary>
/// 资源库应用层：本地启停/删除与 Modrinth 查询/直装的编排。
/// 网络失败只返回可读错误，不写半成品；本地动作全部走 Core 的路径与冲突校验。
/// </summary>
public sealed class ResourceLibraryService
{
    private readonly ModrinthClient _client;
    private readonly ModrinthInstaller _installer;

    public ResourceLibraryService(
        ModrinthClient? client = null,
        ModrinthInstaller? installer = null)
    {
        _client = client ?? ModrinthClient.Default;
        _installer = installer ?? ModrinthInstaller.Default;
    }

    public ResourceLibrarySnapshot Scan(string instanceRoot, ResourceKind? only = null)
    {
        var inventory = InstanceResourceLibrary.Scan(instanceRoot, only);
        return new ResourceLibrarySnapshot(inventory, inventory.Items);
    }

    public string Toggle(string instanceRoot, ResourceItem item) =>
        ResourceLibraryManager.Toggle(instanceRoot, item.RelativePath);

    public void Delete(string instanceRoot, ResourceItem item) =>
        ResourceLibraryManager.Delete(instanceRoot, item.RelativePath);

    /// <summary>该类型是否允许走在线目录：地图与未授权来源直接给出原因。</summary>
    public ProvisioningDecision OnlineDecision(ResourceKind kind)
    {
        var provider = InstanceResourceLibrary.KnownProviders().First(info => info.Id == "modrinth");
        return InstanceResourceLibrary.OnlineCatalog(provider, kind);
    }

    public async Task<ResourceLibrarySearchPage> SearchAsync(
        ResourceKind kind,
        string query,
        IReadOnlyList<string> gameVersions,
        IReadOnlyList<string> loaders,
        int offset = 0,
        int limit = 20,
        string sortIndex = ModrinthCatalog.DefaultSortIndex,
        CancellationToken cancellationToken = default)
    {
        var decision = OnlineDecision(kind);
        if (!decision.Allowed)
        {
            throw new InstallValidationException(decision.Reason);
        }

        var result = await _client
            .SearchAsync(new ModrinthSearchQuery(query ?? string.Empty, kind, gameVersions, loaders, limit, offset, sortIndex), cancellationToken)
            .ConfigureAwait(false);
        return new ResourceLibrarySearchPage(result, kind);
    }

    /// <summary>CurseForge 覆盖 Mod/材质包/光影/地图/数据包/整合包；游戏本体没有对应类目，仍走原版安装。</summary>
    public ProvisioningDecision CurseForgeDecision(ResourceKind kind, string? apiKey)
    {
        if (CurseForgeClient.ClassIdFor(kind) is null)
        {
            return new ProvisioningDecision(false, "CurseForge 不提供游戏本体：本体请走「安装新版本」的原版管线", new Dictionary<string, string>());
        }

        return string.IsNullOrWhiteSpace(apiKey)
            ? new ProvisioningDecision(false, "CurseForge 需要 API Key：设置页填入后启用", new Dictionary<string, string>())
            : new ProvisioningDecision(true, "CurseForge 官方只读接口", new Dictionary<string, string>());
    }

    public async Task<CurseForgeSearchResult> SearchCurseForgeAsync(
        ResourceKind kind,
        string query,
        string? gameVersion,
        IReadOnlyList<string> loaders,
        string? apiKey,
        int offset = 0,
        int limit = 20,
        CancellationToken cancellationToken = default)
    {
        var decision = CurseForgeDecision(kind, apiKey);
        if (!decision.Allowed)
        {
            throw new InstallValidationException(decision.Reason);
        }

        var classId = CurseForgeClient.ClassIdFor(kind)
            ?? throw new InstallValidationException("CurseForge 没有该类型的类目。");

        var client = new CurseForgeClient(apiKey!);
        return await client
            .SearchAsync(query ?? string.Empty, gameVersion, loaders, offset, limit, classId, cancellationToken)
            .ConfigureAwait(false);
    }

    /// <summary>文件列表与类型无关：只要 Key 可用就允许，安装时再按 kind 决定落盘目录。</summary>
    public async Task<IReadOnlyList<CurseForgeFile>> GetCurseForgeFilesAsync(
        int modId,
        string? apiKey,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(apiKey))
        {
            throw new InstallValidationException("CurseForge 需要 API Key：设置页填入后才能读取文件列表。");
        }

        var client = new CurseForgeClient(apiKey!);
        return await client.GetFilesAsync(modId, 50, cancellationToken).ConfigureAwait(false);
    }

    public Task<ModrinthInstallResult> InstallCurseForgeAsync(
        int modId,
        CurseForgeFile file,
        ResourceKind kind,
        string instanceRoot,
        string? apiKey,
        string? worldName = null,
        IProgress<double>? progress = null,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(apiKey))
        {
            throw new InstallValidationException("CurseForge 需要 API Key：设置页填入后才能下载。");
        }

        var installer = new CurseForgeInstaller(new CurseForgeClient(apiKey));
        return installer.InstallAsync(modId, file, kind, instanceRoot, worldName, progress, cancellationToken);
    }

    /// <summary>在项目版本里挑一个能装进当前实例的：同版本类型 release 优先，再按发布时间倒序。</summary>
    public async Task<ModrinthVersion> ResolveInstallableVersionAsync(
        string projectId,
        string? gameVersion,
        IReadOnlyList<string> loaders,
        CancellationToken cancellationToken = default)
    {
        var gameVersions = string.IsNullOrWhiteSpace(gameVersion) ? [] : new[] { gameVersion! };
        var versions = await _client.GetVersionsAsync(projectId, gameVersions, loaders, cancellationToken).ConfigureAwait(false);
        var picked = versions
            .OrderByDescending(version => version.VersionType == "release")
            .ThenByDescending(version => version.Published ?? DateTimeOffset.MinValue)
            .FirstOrDefault();

        return picked ?? throw new InstallValidationException(
            gameVersion is null
                ? "该项目没有可用版本。"
                : $"该项目没有适配 {gameVersion} 与所选加载器的版本。");
    }

    public Task<ModrinthInstallResult> InstallAsync(
        ModrinthVersion version,
        ResourceKind kind,
        string instanceRoot,
        string? worldName = null,
        IProgress<double>? progress = null,
        CancellationToken cancellationToken = default) =>
        _installer.InstallAsync(version, kind, instanceRoot, worldName, progress, cancellationToken);

    /// <summary>装完把中文名加到文件名前面；没有中文名就保持原样，避免瞎改。</summary>
    public string RenameInstalled(string instanceRoot, string absolutePath, string? chineseName, bool prerequisite = false)
    {
        if (string.IsNullOrWhiteSpace(chineseName))
        {
            return absolutePath;
        }

        var relative = Path.GetRelativePath(instanceRoot, absolutePath).Replace('\\', '/');
        var newName = ModNaming.Build(Path.GetFileName(absolutePath), chineseName, prerequisite);
        if (string.Equals(newName, Path.GetFileName(absolutePath), StringComparison.Ordinal))
        {
            return absolutePath;
        }

        var updated = ResourceLibraryManager.Rename(instanceRoot, relative, newName);
        return Path.Combine(instanceRoot, updated.Replace('/', Path.DirectorySeparatorChar));
    }

    /// <summary>
    /// 给本地已装 Mod 规划中文命名：中文名由调用方提供（缓存或百科查询结果），
    /// 前置标记由 jar 内依赖声明推导，遇到同名文件先标记冲突不覆盖。
    /// </summary>
    public IReadOnlyList<ModRenamePlan> PlanModRenames(
        string instanceRoot,
        IReadOnlyDictionary<string, string> chineseByFileName)
    {
        var mods = InstanceResourceLibrary.Scan(instanceRoot).Items
            .Where(item => item.Kind == ResourceKind.Mod)
            .ToList();
        if (mods.Count == 0)
        {
            return [];
        }

        var metadata = mods
            .Select(item => (item.FileName, Info: ModArchive.Read(ResourceLibraryManager.Resolve(instanceRoot, item.RelativePath))))
            .ToList();
        var dependents = ModDependencyMap.DetectDependents(metadata);

        var plans = new List<ModRenamePlan>(mods.Count);
        foreach (var item in mods)
        {
            var baseName = ModNaming.StripPrefix(item.FileName);
            chineseByFileName.TryGetValue(baseName, out var chinese);
            if (string.IsNullOrWhiteSpace(chinese))
            {
                chineseByFileName.TryGetValue(item.FileName, out chinese);
            }

            dependents.TryGetValue(item.FileName, out var usedBy);
            usedBy ??= [];
            var prerequisite = usedBy.Count > 0;
            var newName = ModNaming.Build(item.FileName, chinese, prerequisite);
            if (string.Equals(newName, item.FileName, StringComparison.Ordinal))
            {
                continue;
            }

            var target = Path.Combine(Path.GetDirectoryName(ResourceLibraryManager.Resolve(instanceRoot, item.RelativePath))!, newName);
            plans.Add(new ModRenamePlan(
                item.RelativePath,
                item.FileName,
                newName,
                chinese ?? string.Empty,
                prerequisite,
                usedBy,
                File.Exists(target)));
        }

        return plans;
    }

    /// <summary>执行命名计划，返回成功个数；单个失败不影响其余文件。</summary>
    public int ApplyModRenames(string instanceRoot, IReadOnlyList<ModRenamePlan> plans)
    {
        var done = 0;
        foreach (var plan in plans.Where(plan => plan.Changed))
        {
            ResourceLibraryManager.Rename(instanceRoot, plan.RelativePath, plan.NewName);
            done++;
        }

        return done;
    }
}
