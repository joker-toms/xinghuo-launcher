// 星火启动器 · 主窗口核心：字段、构造、版本标签、规则包加载、导航（其余功能按分区拆在同名 MainWindow.*.cs 文件）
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

public partial class MainWindow : Window
{
    private readonly ObservableCollection<CrashHitVm> _hits = [];
    private readonly ObservableCollection<DownloadVersionVm> _downloadVersions = [];
    private readonly List<VersionVm> _versions = [];
    private readonly List<RadioButton> _accentSwatches = [];
    private readonly List<RadioButton> _gradientSwatches = [];
    private readonly List<RadioButton> _bgGradientSwatches = [];
    private readonly List<RadioButton> _toneButtons = [];
    private readonly List<RadioButton> _fontButtons = [];
    private readonly List<RadioButton> _scaleButtons = [];
    private readonly AppServices _services;
    private RulePack? _pack;
    private CrashAnalyzer? _analyzer;
    private LauncherConfig _config = new();
    private readonly List<RadioButton> _splashButtons = [];
    private LaunchSession? _activeSession;
    /// <summary>启动前置阶段（刷新令牌、解析版本链）重入保护：此时 _activeSession 还没建立，只靠按钮禁用挡不住双击。</summary>
    private bool _launching;
    private string? _loadedPath;
    private string? _loadedText;
    private bool _ready;
    private bool _syncingTheme;
    private DateTime _scaleAppliedAt = DateTime.MinValue;
    private double _previewScale;
    private bool _installing;
    private bool _accountBusy;
    private string? _accountFailureMessage;
    private CancellationTokenSource? _installCts;
    private int _workTabIndex;
    private bool _crashReportsScanned;

    public MainWindow()
        : this(AppServices.Default)
    {
    }

    private MainWindow(AppServices services)
    {
        _services = services;
        UiFontScale.Attach();
        InitializeComponent();
        HitsList.ItemsSource = _hits;
        DownloadList.ItemsSource = _downloadVersions;

        LoadRulePack();
        FillPaths();
        _config = LauncherConfig.Load();
        ApplyTheme();
        ApplyFont();
        InitThemeUi();
        InitFontUi();
        InitSplashUi();
        InitDownloadUi();
        InitFilterUi();
        InitSponsorUi();
        ApplyConfigToUi();
        RefreshVersions();
        RefreshLogs();
        UpdateVersionLabels();
        UpdateAccountUi();
        UpdateLaunchState();
        UpdateFilterSummary();
        _ready = true;
        SyncThemeUi();

        // 崩溃分析页签在 XAML 里默认选中，Checked 触发时面板还没建好；这里补一次让初始页可见。
        WorkTab_Checked(WorkTabCrash, new RoutedEventArgs());
    }

    private void UpdateVersionLabels()
    {
        NavVersion.Text = $"版本 {GNNInfo.Version}";
        AboutVersion.Text = $"{GNNInfo.Version}（{GNNInfo.Stage}）";
        StatusRight.Text = $"GNN {GNNInfo.Version} · 便携模式";
        Title = GNNInfo.FullTitle;
    }

    // ── 规则包 ────────────────────────────────────────────────────
    private void LoadRulePack()
    {
        var path = Path.Combine(AppPaths.RulesDir, "crash-rules.json");
        try
        {
            _pack = RulePack.Load(path);
            _analyzer = new CrashAnalyzer(_pack);
            RulesList.ItemsSource = _pack.Rules;
            if (_pack.Rules.Count > 0)
            {
                RulesList.SelectedIndex = 0;
            }

            RuleCountText.Text = $"{_pack.Rules.Count} 条 · 包 v{_pack.PackVersion}";
            RuleDrawerButton.Content = $"判据库 {_pack.Rules.Count}";
            NavRuleCount.Text = $"判据 {_pack.Rules.Count} 条";
            AboutPack.Text = $"v{_pack.PackVersion} · {_pack.Rules.Count} 条 · schema {_pack.Schema}";
            StatusText.Text = "规则包已加载，等待操作";
            AppPaths.EnsureConfigDir();
            File.AppendAllText(
                Path.Combine(AppPaths.LogDir, "smoke.log"),
                $"{DateTime.Now:yyyy-MM-dd HH:mm:ss} rules loaded: {_pack.Rules.Count}{Environment.NewLine}");
        }
        catch (Exception ex)
        {
            RuleCountText.Text = "规则包加载失败";
            NavRuleCount.Text = "判据加载失败";
            StatusText.Text = $"规则包加载失败：{ex.Message}";
            StatusChipText.Text = "规则包异常";
        }
    }

    private void FillPaths()
    {
        PathBase.Text = AppPaths.BaseDir.TrimEnd('\\');
        PathConfig.Text = AppPaths.ConfigDir;
        PathLogs.Text = AppPaths.LogDir;
        PathRules.Text = AppPaths.RulesDir;
    }

    // ── 导航 ─────────────────────────────────────────────────────
    private void Nav_Checked(object sender, RoutedEventArgs e)
    {
        if (PageLaunch is null)
        {
            return;
        }

        var index = int.TryParse((sender as FrameworkElement)?.Tag?.ToString(), out var i) ? i : 0;
        var pages = new[] { PageLaunch, PageWorkbench, PageLibrary, PageSettings };
        for (var p = 0; p < pages.Length; p++)
        {
            pages[p].Visibility = p == index ? Visibility.Visible : Visibility.Collapsed;
        }

        (PageTitle.Text, PageSub.Text) = index switch
        {
            0 => ("启动", "选账户、选版本；下方副栏目在「版本设置」与「资源」之间切换"),
            1 => ("工作台", "崩溃分析、自动翻译与 mod 工具；光影/材质包/世界/整合包已并入启动页「资源」"),
            2 => ("资源库", "在线本体、光影、材质包、地图与整合包目录"),
            _ => ("设置", "路径、个性化、运行日志与版本信息"),
        };

        if (index == 3)
        {
            RefreshLogs();
            RefreshSettingsSponsorChannels();
        }

        if (index == 2 && LibTitle is not null)
        {
            // 资源库页签只在首次选中时触发 Checked，进入页面时补一次本地扫描与查询。
            RefreshLocalList();
        }
    }

    private void SaveCurseForgeKey_Click(object sender, RoutedEventArgs e)
    {
        var key = (CurseForgeKeyBox?.Text ?? string.Empty).Trim();
        _config = _config with { CurseForgeApiKey = key };
        _config.Save();
        StatusText.Text = key.Length == 0
            ? "已清空 CurseForge API Key；该来源在资源库里显示为未配置"
            : "CurseForge API Key 已保存到本机 gnncfg\\config.json";
        if (CurseForgeKeyHint is not null)
        {
            CurseForgeKeyHint.Text = key.Length == 0
                ? "还没有 Key：到 console.curseforge.com/#/api-keys 创建后粘贴到上面再保存。"
                : "已保存。资源库「来源」里选 CurseForge 即可搜索；Key 只存在本机配置里。";
        }

        if (_libSource == "curseforge" && LibTitle is not null)
        {
            _ = SearchLibraryAsync();
        }
    }
}


public sealed class CrashHitVm
{
    public CrashHitVm(CrashHit hit)
    {
        Id = hit.Id;
        Title = hit.Title;
        Category = hit.Category;
        Confidence = hit.Confidence;
        Advice = hit.Advice;
        Footer = $"来源 {hit.Source} · 建议按该条处置后再复跑同场景确认";
        EvidenceLines = hit.EvidenceLines;
        EvidenceCaption =
            $"证据 · 命中 {hit.MatchCount} 处 · 首次出现第 {hit.FirstLineNumber} 行 · 显示 {hit.EvidenceLines.Count} 行";
    }

    public string Id { get; }
    public string Title { get; }
    public string Category { get; }
    public double Confidence { get; }
    public string Advice { get; }
    public string Footer { get; }
    public string EvidenceCaption { get; }
    public IReadOnlyList<string> EvidenceLines { get; }
}

public sealed class LogFileVm
{
    public LogFileVm(FileInfo file)
    {
        Name = file.Name;
        FilePath = file.FullName;
        Meta = $"{file.Length / 1024.0:F1} KB · {file.LastWriteTime:MM-dd HH:mm}";
    }

    public string Name { get; }
    public string FilePath { get; }
    public string Meta { get; }
}

public sealed class VersionVm
{
    public VersionVm(string name, string meta, string loader, string path, InstanceDescriptor? descriptor = null)
    {
        Name = name;
        Meta = meta;
        Loader = loader;
        Path = path;
        Descriptor = descriptor;
    }

    public string Name { get; }
    public string Meta { get; }
    public string Loader { get; }
    public string Path { get; }
    public InstanceDescriptor? Descriptor { get; }
    public bool IsImported => Descriptor is not null;
}
