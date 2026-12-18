using System.Text.RegularExpressions;
using GNN.Core;
using Xunit;

namespace GNN.Tests;

public sealed class InstanceManifestTests
{
    [Fact]
    public async Task CaptureExcludesManifestFileAndRecordsManagedFiles()
    {
        using var fixture = new ManifestFixture();
        WriteManagedFile(fixture.Root, Path.Combine("versions", "test", "test.json"), "{}");
        WriteManagedFile(fixture.Root, Path.Combine("assets", "indexes", "test.json"), "{}");
        WriteManagedFile(fixture.Root, Path.Combine("libraries", "com", "example", "lib", "1.0", "lib-1.0.jar"), "lib");

        var manifest = await InstanceManifestService.CaptureAsync(fixture.Root);

        Assert.Equal(3, manifest.Files.Count);
        Assert.DoesNotContain(manifest.Files, file =>
            string.Equals(file.RelativePath, InstanceManifestService.FileName, StringComparison.OrdinalIgnoreCase));
        Assert.Equal(
            manifest.Files.OrderBy(file => file.RelativePath, StringComparer.OrdinalIgnoreCase).Select(file => file.RelativePath),
            manifest.Files.Select(file => file.RelativePath),
            StringComparer.OrdinalIgnoreCase);
        Assert.Equal(64, manifest.ManifestSha256.Length);

        var report = await InstanceManifestService.VerifyAsync(fixture.Root);
        Assert.True(report.IsValid);
        Assert.Equal(3, report.FileCount);
        Assert.Equal(0, report.MissingCount);
        Assert.Equal(0, report.ChangedCount);
        Assert.Equal(0, report.UnexpectedCount);
    }

    [Fact]
    public async Task VerifyReportsMissingManifestBeforeScanningManagedFiles()
    {
        using var fixture = new ManifestFixture();

        var report = await InstanceManifestService.VerifyAsync(fixture.Root);

        Assert.False(report.IsValid);
        Assert.Equal(0, report.MissingCount);
        Assert.Equal(0, report.ChangedCount);
        Assert.Equal(0, report.UnexpectedCount);
        Assert.Contains("缺少安装清单", Assert.Single(report.Issues));
    }

    [Fact]
    public async Task VerifyReportsMissingManagedFile()
    {
        using var fixture = new ManifestFixture();
        WriteManagedFile(fixture.Root, Path.Combine("versions", "test", "test.json"), "{}");
        WriteManagedFile(fixture.Root, Path.Combine("assets", "indexes", "test.json"), "{}");
        await InstanceManifestService.CaptureAsync(fixture.Root);

        File.Delete(Path.Combine(fixture.Root, "versions", "test", "test.json"));
        var report = await InstanceManifestService.VerifyAsync(fixture.Root);

        Assert.False(report.IsValid);
        Assert.Equal(1, report.MissingCount);
        Assert.Equal(0, report.ChangedCount);
        Assert.Equal(0, report.UnexpectedCount);
        Assert.Contains(report.Issues, issue => issue.Contains("缺少文件：versions/test/test.json"));
    }

    [Fact]
    public async Task VerifyDetectsTamperedManifestHashWhenFilesAreUnchanged()
    {
        using var fixture = new ManifestFixture();
        WriteManagedFile(fixture.Root, Path.Combine("versions", "test", "test.json"), "{}");
        await InstanceManifestService.CaptureAsync(fixture.Root);

        var manifestPath = InstanceManifestService.ManifestPath(fixture.Root);
        var manifestText = await File.ReadAllTextAsync(manifestPath);
        var tampered = Regex.Replace(
            manifestText,
            "\"ManifestSha256\"\\s*:\\s*\"[0-9a-fA-F]{64}\"",
            "\"ManifestSha256\": \"0000000000000000000000000000000000000000000000000000000000000000\"");
        await File.WriteAllTextAsync(manifestPath, tampered);

        var report = await InstanceManifestService.VerifyAsync(fixture.Root);

        Assert.False(report.IsValid);
        Assert.Equal(0, report.MissingCount);
        Assert.Equal(0, report.ChangedCount);
        Assert.Equal(0, report.UnexpectedCount);
        Assert.Contains(report.Issues, issue => issue.Contains("SHA-256"));
    }

    private static void WriteManagedFile(string root, string relativePath, string content)
    {
        var path = Path.Combine(root, relativePath);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, content);
    }

    private sealed class ManifestFixture : IDisposable
    {
        public string Root { get; } = Path.Combine(
            Path.GetTempPath(),
            "gnn-manifest-tests",
            Guid.NewGuid().ToString("N"));

        public ManifestFixture() => Directory.CreateDirectory(Root);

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
