// 星火启动器 · 崩溃分析
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Net.Http;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Microsoft.Win32;
using GNN.Core;
using GNN.Rules;
using GNN.App.Services;

namespace GNN.App;

public partial class MainWindow
{
    // ── 崩溃分析 ─────────────────────────────────────────────────
    private void Browse_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new OpenFileDialog
        {
            Title = "选择崩溃报告或日志",
            Filter = "日志与报告|*.log;*.txt;*.json;*.crash|所有文件|*.*",
        };

        if (dialog.ShowDialog(this) == true)
        {
            LoadFile(dialog.FileName);
        }
    }

    private sealed record CrashReportEntry(string Name, string Meta, string Path);

    /// <summary>扫当前实例与 gnncfg\instances 下的 crash-reports 与 logs\latest.log，按修改时间取最近 8 份。</summary>
    private void ScanInstanceReports_Click(object sender, RoutedEventArgs e) => ScanInstanceReports(announce: true);

    private void ScanInstanceReports(bool announce)
    {
        var roots = new List<string>();
        if (CurrentInstanceRoot() is { } current && Directory.Exists(current))
        {
            roots.Add(current);
        }

        var configRoot = System.IO.Path.Combine(AppPaths.ConfigDir, "instances");
        if (Directory.Exists(configRoot))
        {
            foreach (var dir in Directory.EnumerateDirectories(configRoot))
            {
                if (!roots.Contains(dir, StringComparer.OrdinalIgnoreCase))
                {
                    roots.Add(dir);
                }
            }
        }

        var found = new List<CrashReportEntry>();
        foreach (var root in roots)
        {
            var label = new DirectoryInfo(root).Name;
            var crashDir = System.IO.Path.Combine(root, "crash-reports");
            if (Directory.Exists(crashDir))
            {
                foreach (var file in Directory.EnumerateFiles(crashDir, "*.*", SearchOption.TopDirectoryOnly)
                             .Where(path => path.EndsWith(".txt", StringComparison.OrdinalIgnoreCase)
                                            || path.EndsWith(".log", StringComparison.OrdinalIgnoreCase)
                                            || path.EndsWith(".crash", StringComparison.OrdinalIgnoreCase)))
                {
                    found.Add(Describe(file, label));
                }
            }

            var latest = System.IO.Path.Combine(root, "logs", "latest.log");
            if (File.Exists(latest))
            {
                found.Add(Describe(latest, label + " · latest.log"));
            }
        }

        var items = found.OrderByDescending(entry => new FileInfo(entry.Path).LastWriteTimeUtc).Take(8).ToList();
        CrashReportList.ItemsSource = items;
        CrashRecentPanel.Visibility = items.Count == 0 ? Visibility.Collapsed : Visibility.Visible;
        CrashScanInfo.Text = items.Count == 0 ? "没找到" : $"最近 {items.Count} 份";
        if (announce)
        {
            StatusText.Text = items.Count == 0
                ? roots.Count == 0 ? "没有可用实例：先在启动页选一个实例" : "实例里没有崩溃报告，也没有 logs\\latest.log"
                : $"扫到 {items.Count} 份最近报告，点一条即可载入分析";
        }

        static CrashReportEntry Describe(string path, string label)
        {
            var info = new FileInfo(path);
            return new CrashReportEntry(info.Name, $"{label} · {info.LastWriteTime:MM-dd HH:mm}", path);
        }
    }

    private void CrashReport_Click(object sender, RoutedEventArgs e)
    {
        if ((sender as FrameworkElement)?.Tag is not string path || !File.Exists(path))
        {
            return;
        }

        LoadFile(path);
        Analyze_Click(this, new RoutedEventArgs());
    }

    private void DropZone_DragEnter(object sender, DragEventArgs e)
    {
        e.Effects = e.Data.GetDataPresent(DataFormats.FileDrop) ? DragDropEffects.Copy : DragDropEffects.None;
        e.Handled = true;
    }

    private void DropZone_Drop(object sender, DragEventArgs e)
    {
        if (e.Data.GetData(DataFormats.FileDrop) is string[] { Length: > 0 } files)
        {
            LoadFile(files[0]);
        }
    }

    private void LoadFile(string path)
    {
        try
        {
            var text = File.ReadAllText(path);
            _loadedPath = path;
            _loadedText = text;
            PasteBox.Clear();
            var lines = text.Replace("\r\n", "\n").Split('\n').Length;
            FileInfo.Text = $"{System.IO.Path.GetFileName(path)} · {new FileInfo(path).Length / 1024.0:F1} KB · {lines} 行";
            StatusText.Text = "文件已载入，可以开始分析";
        }
        catch (Exception ex)
        {
            StatusText.Text = $"读取失败：{ex.Message}";
        }
    }

    private void Clear_Click(object sender, RoutedEventArgs e)
    {
        _loadedPath = null;
        _loadedText = null;
        PasteBox.Clear();
        FileInfo.Text = "尚未选择文件";
        _hits.Clear();
        HitsEmpty.Visibility = Visibility.Visible;
        HitsEmpty.Text = "选择文件或粘贴日志后点「开始分析」；命中结果会按置信度从高到低排序，并附上原文证据行。";
        SummaryHits.Text = "—";
        SummaryConf.Text = "—";
        SummaryLines.Text = "—";
        SummaryElapsed.Text = "—";
        VerdictText.Text = "等待分析";
        StatusText.Text = "已清空";
    }

    private void Analyze_Click(object sender, RoutedEventArgs e)
    {
        if (_analyzer is null)
        {
            StatusText.Text = "规则包未加载，无法分析";
            return;
        }

        var pasted = PasteBox.Text.Trim();
        string text;
        string source;
        if (pasted.Length > 0)
        {
            text = pasted;
            source = "粘贴内容";
        }
        else if (_loadedText is not null)
        {
            text = _loadedText;
            source = System.IO.Path.GetFileName(_loadedPath ?? "日志");
        }
        else
        {
            StatusText.Text = "先选择文件，或把日志粘到左边的输入框";
            return;
        }

        ApplyReport(_analyzer.Analyze(text, source));
    }

    private void ApplyReport(CrashReport report)
    {
        _hits.Clear();
        foreach (var hit in report.Hits)
        {
            _hits.Add(new CrashHitVm(hit));
        }

        SummaryHits.Text = report.Hits.Count.ToString();
        SummaryConf.Text = report.HasHits ? report.TopConfidence.ToString("P0") : "—";
        SummaryLines.Text = report.TotalLines.ToString();
        SummaryElapsed.Text = $"{report.Elapsed.TotalMilliseconds:F0} ms";
        VerdictText.Text = report.HasHits
            ? $"{report.Verdict}（{report.Hits.Count} 条判据命中，按置信度排序）"
            : "未命中已知判据：可能是其它类型崩溃，或日志不完整";

        HitsEmpty.Visibility = report.HasHits ? Visibility.Collapsed : Visibility.Visible;
        HitsEmpty.Text = "未命中已知判据。可以把日志完整贴上再看一遍，或打开「判据库」确认已有判据是否覆盖该现象。";

        RecentTitle.Text = report.HasHits ? report.Verdict : "最近一次：未命中已知判据";
        RecentMeta.Text = $"{report.Source} · 扫描 {report.TotalLines} 行 · 命中 {report.Hits.Count} 条 · {DateTime.Now:HH:mm:ss}";
        if (report.HasHits)
        {
            RecentAdvice.Text = $"建议：{report.Hits[0].Advice}";
            RecentAdvice.Visibility = Visibility.Visible;
        }
        else
        {
            RecentAdvice.Visibility = Visibility.Collapsed;
        }

        StatusText.Text = report.HasHits ? $"分析完成 · 命中 {report.Hits.Count} 条" : "分析完成 · 未命中已知判据";
        StatusChipText.Text = report.HasHits ? "规则命中" : "未命中";
    }

    public void NavigateTo(int index)
    {
        var navs = new[] { NavLaunch, NavWorkbench, NavLibrary, NavSettings };
        if (index >= 0 && index < navs.Length)
        {
            navs[index].IsChecked = true;
        }
    }

    public void ShowDemoAnalysis(string logText)
    {
        PasteBox.Text = logText;
        NavWorkbench.IsChecked = true;
        WorkTabCrash.IsChecked = true;
        Analyze_Click(this, new RoutedEventArgs());
    }

    public void ShowWorkTab(int index)
    {
        // 0–3、8、9 是光影/材质包/世界/整合包/数据包/Mod，已经并入启动页「资源」副栏目；4–7 仍是工作台四页。
        if (index is (>= 0 and <= 3) or 8 or 9)
        {
            NavLaunch.IsChecked = true;
            LaunchTabRes.IsChecked = true;
            var resTabs = new[] { WorkTabShaders, WorkTabTextures, WorkTabWorlds, WorkTabPacks, WorkTabDatapack, WorkTabMods };
            resTabs[index switch { 8 => 4, 9 => 5, _ => index }].IsChecked = true;
            RefreshActiveResourceTab();
            return;
        }

        NavWorkbench.IsChecked = true;
        var tabs = new[] { WorkTabCrash, WorkTabTrans, WorkTabModInfo, WorkTabSites };
        var offset = index - 4;
        if (offset >= 0 && offset < tabs.Length)
        {
            tabs[offset].IsChecked = true;
            // 目标页可能本来就是选中态（例如崩溃页是默认页），Checked 不会再触发，这里直接同步一次面板可见性。
            WorkTab_Checked(tabs[offset], new RoutedEventArgs());
        }
    }

    public void ShowLibraryTab(int index)
    {
        NavLibrary.IsChecked = true;
        var tabs = new[] { LibShaders, LibTextures, LibMaps, LibPacks, LibGame };
        if (index >= 0 && index < tabs.Length)
        {
            tabs[index].IsChecked = true;
        }
    }

    /// <summary>隐藏自检用：点中几组筛选并打开模糊搜索，验证多选联动与提示文案。</summary>
    public void ShowFilterDemo()
    {
        CheckChip(PanelVer, "1.21.1");
        CheckChip(PanelMode, "Fabric");
        CheckChip(PanelSort, "下载量");
        FuzzyBox.IsChecked = true;
    }

    /// <summary>隐藏自检用：往 mod 查询框填一个关键词，验证提示与结果文案。</summary>
    public void ShowModQueryDemo()
    {
        ModQueryBox.Text = "create";
    }

    /// <summary>隐藏自检用：依次跑「导航实例信息 → 资料查询 → 报告扫描与分析」，返回一行结论。</summary>
    public async Task<string> SelfCheckWorkbenchAsync()
    {
        ShowWorkTab(7);
        UpdateSiteInstanceInfo();
        var site = SiteInstanceInfo.Text;

        ShowWorkTab(6);
        ModQueryBox.Text = "sodium";
        await SearchModInfoAsync();
        var search = $"{ModResultList.Items.Count} 条；{ModQueryResult.Text}";

        // 崩溃页放在最后，截图即停在「命中结果」上。
        ShowWorkTab(4);
        ScanInstanceReports(announce: false);
        var analysis = "无报告";
        if (CrashReportList.Items.Count > 0)
        {
            // 自检优先拿真正的崩溃报告（名字含 crash），没有才退回最新一份。
            var newest = CrashReportList.Items.OfType<CrashReportEntry>()
                             .FirstOrDefault(entry => entry.Name.Contains("crash", StringComparison.OrdinalIgnoreCase))
                         ?? CrashReportList.Items.OfType<CrashReportEntry>().FirstOrDefault();
            if (newest is not null)
            {
                LoadFile(newest.Path);
                Analyze_Click(this, new RoutedEventArgs());
                analysis = $"{newest.Name} 命中 {SummaryHits.Text} 条/置信 {SummaryConf.Text}";
            }
        }

        var reports = $"{CrashReportList.Items.Count} 份；{CrashScanInfo.Text}；{analysis}";
        var summary = $"crash[{reports}] site[{site}] modsearch[{search}]";
        LogSmoke("workbench check " + summary);
        return summary;
    }

    private static void CheckChip(Panel panel, string content)
    {
        var chip = panel.Children.OfType<CheckBox>()
            .FirstOrDefault(c => (c.Content?.ToString() ?? "") == content);
        if (chip is not null)
        {
            chip.IsChecked = true;
        }
    }

    public void ShowRulesDrawer()
    {
        ShowWorkTab(4);
        RulesDrawer.Visibility = Visibility.Visible;
    }
}
