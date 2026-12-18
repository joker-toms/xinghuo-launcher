using GNN.Core;

namespace GNN.App.Services;

/// <summary>App 组合根：集中注册 Core 端口默认实现与应用层工作流服务。</summary>
public sealed record AppServices(
    IVersionChainClient VersionChainClient,
    IInstanceRepository InstanceRepository,
    IGameLauncher GameLauncher,
    IInstallArtifactSourceFactory InstallSourceFactory,
    VersionManifestService ManifestService,
    InstanceWorkspaceService InstanceWorkspace,
    InstallWorkflowService Installation,
    LaunchSessionService Launch,
    IMicrosoftAccountService MicrosoftAuth,
    LoaderProvisioningService LoaderProvisioning,
    ResourceLibraryService ResourceLibrary,
    McmodNameService Mcmod,
    ModTranslationService Translation)
{
    public static AppServices Default { get; } = CreateDefault();

    private static AppServices CreateDefault()
    {
        var chain = OnlineVersionChainClient.Default;
        var repository = InstanceStoreRepository.Default;
        var launcher = ProcessGameLauncher.Default;
        var sourceFactory = OnlineInstallSourceFactory.Default;
        var manifest = VersionManifestService.Default;
        var instanceWorkspace = new InstanceWorkspaceService(repository);
        var installation = new InstallWorkflowService(chain, sourceFactory);
        var launch = new LaunchSessionService(launcher);
        var microsoftAuth = new MicrosoftAccountService();
        var loaderProvisioning = new LoaderProvisioningService();
        var resourceLibrary = new ResourceLibraryService();
        var mcmod = new McmodNameService();
        var translation = new ModTranslationService();

        return new AppServices(
            chain,
            repository,
            launcher,
            sourceFactory,
            manifest,
            instanceWorkspace,
            installation,
            launch,
            microsoftAuth,
            loaderProvisioning,
            resourceLibrary,
            mcmod,
            translation);
    }
}
