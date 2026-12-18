using System.IO.Compression;
using GNN.Core;
using Xunit;

namespace GNN.Tests;

/// <summary>异常退出诊断与导出打包：判定分类、文案、缺文件容错。</summary>
public sealed class GameExitDiagnosisTests
{
    private const string Crash = @"C:\mc\crash-reports\crash-2026-12-18_18.02.11-client.txt";
    private const string GameLog = @"C:\mc\logs\latest.log";

    [Fact]
    public void CrashBeforeMenuIsAbnormalAndKeepsReport()
    {
        var d = GameExitDiagnosis.Evaluate(false, 1, Crash, GameLog);

        Assert.True(d.IsAbnormal);
        Assert.Equal(GameExitKind.CrashBeforeMenu, d.Kind);
        Assert.Equal("游戏启动崩溃", d.Title);
        Assert.Equal(Crash, d.CrashReportPath);
        Assert.Contains("crash-2026-12-18", d.Detail);
    }

    [Fact]
    public void CrashAfterMenuIsClassifiedAsPlayingCrash()
    {
        var d = GameExitDiagnosis.Evaluate(true, 0, Crash, GameLog);

        Assert.True(d.IsAbnormal);
        Assert.Equal(GameExitKind.CrashWhilePlaying, d.Kind);
        Assert.Contains("已进入主菜单", d.Detail);
    }

    [Fact]
    public void ExitWithoutMenuAndWithoutReportIsLaunchFailure()
    {
        var d = GameExitDiagnosis.Evaluate(false, 0, null, GameLog);

        Assert.True(d.IsAbnormal);
        Assert.Equal(GameExitKind.ExitBeforeMenu, d.Kind);
        Assert.Null(d.CrashReportPath);
        Assert.Contains("Java 版本", d.Detail);
    }

    [Fact]
    public void NonZeroExitAfterMenuIsAbnormal()
    {
        var d = GameExitDiagnosis.Evaluate(true, -1073741819, null, GameLog);

        Assert.True(d.IsAbnormal);
        Assert.Equal(GameExitKind.NonZeroExit, d.Kind);
        Assert.Contains("-1073741819", d.Detail);
    }

    [Fact]
    public void CleanExitAfterMenuIsNormal()
    {
        var d = GameExitDiagnosis.Evaluate(true, 0, null, GameLog);

        Assert.False(d.IsAbnormal);
        Assert.Equal(GameExitKind.Normal, d.Kind);
    }

    [Fact]
    public void StatusChipFollowsActualKind()
    {
        Assert.Equal("就绪", GameExitDiagnosis.Evaluate(true, 0, null, GameLog).StatusChip);
        Assert.Equal("启动崩溃", GameExitDiagnosis.Evaluate(false, 1, Crash, GameLog).StatusChip);
        Assert.Equal("运行中崩溃", GameExitDiagnosis.Evaluate(true, 0, Crash, GameLog).StatusChip);
        Assert.Equal("启动失败", GameExitDiagnosis.Evaluate(false, 0, null, GameLog).StatusChip);
        Assert.Equal("异常退出", GameExitDiagnosis.Evaluate(true, -1, null, GameLog).StatusChip);
    }

    [Fact]
    public void SuggestedArchiveNameStripsInvalidChars()
    {
        var name = GameExitDiagnosis.Evaluate(false, 2, null, null).SuggestedArchiveName("1.20.1 Forge|测试");

        Assert.EndsWith(".zip", name);
        Assert.DoesNotContain('|', name);
        Assert.Contains("1.20.1", name);
    }

    [Fact]
    public void ArchiveContainsSummaryLogAndReportAndSkipsMissingFiles()
    {
        var dir = Path.Combine(Path.GetTempPath(), $"gnn-exit-{Guid.NewGuid():N}");
        Directory.CreateDirectory(dir);
        var log = Path.Combine(dir, "latest.log");
        var crash = Path.Combine(dir, "crash-a.txt");
        File.WriteAllText(log, "[18:02:11] [main/ERROR]: Mixin apply failed");
        File.WriteAllText(crash, "---- Minecraft Crash Report ----");
        var zipPath = Path.Combine(dir, "report.zip");

        try
        {
            var diagnosis = GameExitDiagnosis.Evaluate(false, 1, crash, log);
            GameExitArchive.Write(zipPath, diagnosis, new[] { Path.Combine(dir, "missing.log") });

            using var zip = ZipFile.OpenRead(zipPath);
            var names = zip.Entries.Select(e => e.FullName).ToList();
            Assert.Contains("诊断.txt", names);
            Assert.Contains($"崩溃报告/{Path.GetFileName(crash)}", names);
            Assert.Contains($"日志/{Path.GetFileName(log)}", names);
            Assert.DoesNotContain(names, n => n.Contains("missing"));

            using var reader = new StreamReader(zip.GetEntry("诊断.txt")!.Open());
            var summary = reader.ReadToEnd();
            Assert.Contains("游戏启动崩溃", summary);
            Assert.Contains("退出码：1", summary);
        }
        finally
        {
            Directory.Delete(dir, recursive: true);
        }
    }
}
