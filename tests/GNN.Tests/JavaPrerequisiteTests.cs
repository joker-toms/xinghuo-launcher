using GNN.App;
using Xunit;

namespace GNN.Tests;

public sealed class JavaPrerequisiteTests
{
    [Fact]
    public void AcceptsInstalledMajorAtOrAboveRequiredMajor()
    {
        var installed = new[]
        {
            new JavaInstall("C:\\jdk8\\bin\\java.exe", 8, "1.8.0"),
            new JavaInstall("C:\\jdk21\\bin\\java.exe", 21, "21.0.1"),
        };

        var report = JavaPrerequisite.Check(21, installed);

        Assert.True(report.Ready);
        Assert.Equal(21, report.InstalledMajor);
        Assert.Empty(report.Details);
    }

    [Fact]
    public void HigherInstalledMajorSatisfiesLowerRequirement()
    {
        var installed = new[]
        {
            new JavaInstall("C:\\jdk21\\bin\\java.exe", 21, "21.0.1"),
        };

        var report = JavaPrerequisite.Check(17, installed);

        Assert.True(report.Ready);
        Assert.Equal(21, report.InstalledMajor);
    }

    [Fact]
    public void PrefersConfiguredJavaWhenItAlreadyMatches()
    {
        var configured = "C:\\jdk17\\bin\\java.exe";
        var installed = new[]
        {
            new JavaInstall("C:\\jdk21\\bin\\java.exe", 21, "21.0.1"),
            new JavaInstall(configured, 17, "17.0.10"),
        };

        var report = JavaPrerequisite.Check(17, installed, configured);

        Assert.True(report.Ready);
        Assert.Equal(17, report.InstalledMajor);
        Assert.Equal(configured, report.InstalledPath);
    }

    [Fact]
    public void RejectsLowerInstalledMajorBeforeGameProcessStarts()
    {
        var installed = new[]
        {
            new JavaInstall("C:\\jdk8\\bin\\java.exe", 8, "1.8.0"),
        };

        var report = JavaPrerequisite.Check(21, installed);

        Assert.False(report.Ready);
        Assert.Null(report.InstalledMajor);
        Assert.Contains("Java 21", report.Message);
        Assert.Contains("Java 8", string.Join("；", report.Details));
    }

    [Fact]
    public void ReportsMissingJavaWithoutClaimingAutoDownload()
    {
        var report = JavaPrerequisite.Check(17, []);

        Assert.False(report.Ready);
        Assert.Contains("未检测到本机 Java", string.Join("；", report.Details));
        Assert.Contains("不自动下载", string.Join("；", report.Details));
    }

    [Fact]
    public void SkipsHardCheckWhenVersionDoesNotDeclareMajor()
    {
        var report = JavaPrerequisite.Check(0, []);

        Assert.True(report.Ready);
        Assert.Equal(0, report.RequiredMajor);
        Assert.Null(report.InstalledMajor);
    }
}
