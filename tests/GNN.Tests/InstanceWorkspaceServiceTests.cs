using GNN.App.Services;
using GNN.Core;
using Xunit;

namespace GNN.Tests;

public sealed class InstanceWorkspaceServiceTests
{
    [Fact]
    public async Task VerifyAsyncUsesRegisteredInstanceDirectory()
    {
        using var fixture = new WorkspaceFixture();
        await InstanceManifestService.CaptureAsync(fixture.Root);
        var descriptor = new InstanceDescriptor
        {
            Name = "demo",
            MinecraftDir = fixture.Root,
            VersionId = "test",
        };
        var service = new InstanceWorkspaceService(new FakeInstanceRepository([descriptor]));

        var report = await service.VerifyAsync(descriptor.Name);

        Assert.True(report.IsValid);
        Assert.Equal(0, report.MissingCount);
        Assert.Equal(0, report.ChangedCount);
        Assert.Equal(0, report.UnexpectedCount);
    }

    [Fact]
    public async Task VerifyAsyncRejectsUnknownInstanceBeforeReadingManifest()
    {
        var service = new InstanceWorkspaceService(new FakeInstanceRepository([]));

        await Assert.ThrowsAsync<InvalidOperationException>(() => service.VerifyAsync("missing"));
    }

    [Fact]
    public void RegisterInstalledInstanceLoadsDescriptorAndImportsRepository()
    {
        using var fixture = new WorkspaceFixture();
        var descriptor = new InstanceDescriptor
        {
            Name = "installed",
            MinecraftDir = fixture.Root,
            VersionId = "test",
        };
        descriptor.Save(fixture.Root);
        var report = new InstallReport(
            fixture.Root,
            "test",
            new InstallArtifactCount(1, 0, 1),
            new InstallArtifactCount(2, 0, 2),
            new InstallArtifactCount(3, 0, 3),
            new InstallArtifactCount(4, 0, 4),
            new InstallArtifactCount(5, 0, 5),
            15);
        var repository = new FakeInstanceRepository([]);
        var service = new InstanceWorkspaceService(repository);

        var registered = service.RegisterInstalledInstance(report);

        Assert.Equal(descriptor.Name, registered.Name);
        Assert.Equal(descriptor.MinecraftDir, registered.MinecraftDir);
        Assert.NotNull(repository.Find(descriptor.Name));
    }

    private sealed class FakeInstanceRepository : IInstanceRepository
    {
        private readonly List<InstanceDescriptor> _instances;

        public FakeInstanceRepository(IReadOnlyList<InstanceDescriptor> instances)
        {
            _instances = instances.ToList();
        }

        public IReadOnlyList<InstanceDescriptor> LoadAll() => _instances;

        public InstanceDescriptor Import(InstanceDescriptor descriptor)
        {
            _instances.RemoveAll(instance => instance.Name.Equals(descriptor.Name, StringComparison.OrdinalIgnoreCase));
            _instances.Add(descriptor);
            return descriptor;
        }

        public InstanceDescriptor? Find(string name) =>
            _instances.FirstOrDefault(instance => instance.Name.Equals(name, StringComparison.OrdinalIgnoreCase));
    }

    private sealed class WorkspaceFixture : IDisposable
    {
        public string Root { get; } = Path.Combine(
            Path.GetTempPath(),
            "gnn-workspace-tests",
            Guid.NewGuid().ToString("N"));

        public WorkspaceFixture() => Directory.CreateDirectory(Root);

        public void Dispose()
        {
            try
            {
                Directory.Delete(Root, recursive: true);
            }
            catch
            {
                // 临时目录清理失败不影响测试结论。
            }
        }
    }
}
