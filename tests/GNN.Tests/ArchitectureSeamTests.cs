using GNN.Core;
using Xunit;

namespace GNN.Tests;

public sealed class ArchitectureSeamTests
{
    [Fact]
    public void DefaultAdaptersImplementPortsAndKeepInstallSourceMapping()
    {
        Assert.IsAssignableFrom<IVersionChainClient>(OnlineVersionChainClient.Default);
        Assert.IsAssignableFrom<IInstanceRepository>(InstanceStoreRepository.Default);
        Assert.IsAssignableFrom<IGameLauncher>(ProcessGameLauncher.Default);
        Assert.IsAssignableFrom<IInstallArtifactSourceFactory>(OnlineInstallSourceFactory.Default);

        Assert.IsType<FallbackInstallSource>(OnlineInstallSourceFactory.Default.Create("official"));
        Assert.IsType<FallbackInstallSource>(OnlineInstallSourceFactory.Default.Create("bmclapi"));
        Assert.IsAssignableFrom<IResumableInstallSource>(OnlineInstallSourceFactory.Default.Create("official"));
    }
}
