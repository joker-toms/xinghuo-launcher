using System.IO;
using System.Windows;
using GNN.Core;

namespace GNN.App;

/// <summary>异常退出弹窗的三个出口。</summary>
public enum GameExitChoice
{
    Confirm,
    Analyze,
    Export,
}

/// <summary>
/// 游戏异常退出确认窗：只负责展示结论与收集用户选择，
/// 分析、导出等实际动作由 MainWindow 执行，避免弹窗持有业务依赖。
/// </summary>
public partial class GameExitDialog : Window
{
    public GameExitChoice Choice { get; private set; } = GameExitChoice.Confirm;

    public GameExitDialog(GameExitDiagnosis diagnosis, string instanceName)
    {
        InitializeComponent();

        Title = diagnosis.Title;
        TitleText.Text = diagnosis.Title;
        MetaText.Text = $"{instanceName} · 退出码 {diagnosis.ExitCode} · "
                        + (diagnosis.ReachedMainMenu ? "进过主菜单" : "未进入主菜单");
        DetailText.Text = diagnosis.Detail;
        EvidenceText.Text = Evidence(diagnosis);
    }

    private static string Evidence(GameExitDiagnosis diagnosis)
    {
        var lines = new List<string>();
        if (diagnosis.CrashReportPath is not null)
        {
            lines.Add($"崩溃报告：{Path.GetFileName(diagnosis.CrashReportPath)}");
        }

        if (diagnosis.GameLogPath is not null)
        {
            lines.Add($"游戏日志：{Path.GetFileName(diagnosis.GameLogPath)}");
        }

        return lines.Count > 0 ? string.Join("\n", lines) : "没有找到崩溃报告或日志文件。";
    }

    private void Confirm_Click(object sender, RoutedEventArgs e)
    {
        Choice = GameExitChoice.Confirm;
        DialogResult = true;
    }

    private void Analyze_Click(object sender, RoutedEventArgs e)
    {
        Choice = GameExitChoice.Analyze;
        DialogResult = true;
    }

    private void Export_Click(object sender, RoutedEventArgs e)
    {
        Choice = GameExitChoice.Export;
        DialogResult = true;
    }
}
