using GNN.App.Services;
using GNN.Core;
using Xunit;

namespace GNN.Tests;

public sealed class InstallWorkflowServiceTests
{
    [Fact]
    public async Task LoaderRequestIsDeferredToLoaderProvisioningBeforeFetchingChain()
    {
        var chain = new FakeVersionChainClient();
        var sourceFactory = new FakeInstallSourceFactory();
        var service = new InstallWorkflowService(chain, sourceFactory);
        var request = new InstallRequest(
            "1.20.1",
            Path.Combine(Path.GetTempPath(), "gnn-service-test-instance"),
            "blocked-loader",
            "official",
            "Fabric",
            "");

        var exception = await Assert.ThrowsAsync<InstallValidationException>(() =>
            service.InstallAsync(request, null, CancellationToken.None));

        Assert.Contains("加载器安装流程", exception.Message);
        Assert.False(chain.FetchCalled);
        Assert.False(sourceFactory.CreateCalled);
    }

    private sealed class FakeVersionChainClient : IVersionChainClient
    {
        public bool FetchCalled { get; private set; }

        public Task<IReadOnlyList<VersionJson>> FetchChainAsync(
            string versionId,
            string mirror,
            CancellationToken cancellationToken = default)
        {
            FetchCalled = true;
            return Task.FromResult<IReadOnlyList<VersionJson>>([]);
        }
    }

    private sealed class FakeInstallSourceFactory : IInstallArtifactSourceFactory
    {
        public bool CreateCalled { get; private set; }

        public IInstallArtifactSource Create(string mirror)
        {
            CreateCalled = true;
            throw new NotImplementedException("加载器阻断时不应创建安装来源。");
        }
    }
}
