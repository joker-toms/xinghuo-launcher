// 星火启动器 · 筛选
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
    // ── 资源库筛选（下拉栏目：版本 / 加载器 / 排序，单选）────────────
    private static readonly (string Label, string Value, bool Neutral)[] ModeOptions =
    [
        ("全部", "all", true),
        ("Fabric", "fabric", false),
        ("Forge", "forge", false),
        ("NeoForge", "neoforge", false),
        ("Quilt", "quilt", false),
        ("Iris", "iris", false),
        ("OptiFine", "optifine", false),
    ];

    // 排序的「相关度」是默认项：它不计入筛选条件，和「全部」一样是中性值。
    private static readonly (string Label, string Value, bool Neutral)[] SortOptions =
    [
        ("相关度", "relevance", true),
        ("下载量", "downloads", false),
        ("最新", "newest", false),
    ];

    private bool _suppressFilter;
    private string _filterVersionSignature = string.Empty;

    private Panel? FilterPanelOf(string group) => group switch
    {
        "ver" => PanelVer,
        "mode" => PanelMode,
        "sort" => PanelSort,
        _ => null,
    };

    private Popup? FilterPopupOf(string group) => group switch
    {
        "ver" => VerPopup,
        "mode" => ModePopup,
        "sort" => SortPopup,
        _ => null,
    };

    private Button? FilterHeadOf(string spec) => spec switch
    {
        "ver" => VerHead,
        "mode" => ModeHead,
        "sort" => SortHead,
        _ => null,
    };

    /// <summary>构造三组下拉：加载器与排序是固定项，版本先铺缓存清单，再异步换成在线全量正式版。</summary>
    private void InitFilterUi()
    {
        BuildGroupChips("mode", ModeOptions);
        BuildGroupChips("sort", SortOptions);
        BuildVersionChips(GameVersionService.Default.Cached);
        _ = RefreshGameVersionsAsync();
    }

    private void BuildGroupChips(string group, IReadOnlyList<(string Label, string Value, bool Neutral)> options)
    {
        var panel = FilterPanelOf(group);
        if (panel is null)
        {
            return;
        }

        panel.Children.Clear();
        foreach (var (label, value, neutral) in options)
        {
            panel.Children.Add(MakeFilterChip(group, label, value, neutral, neutral));
        }
    }

    /// <summary>铺版本项：全部 + 全量正式版（新→旧），保留当前选择。</summary>
    private void BuildVersionChips(IReadOnlyList<string> versions)
    {
        var panel = PanelVer;
        if (panel is null || versions.Count == 0)
        {
            return;
        }

        var current = SelectedChips("ver").FirstOrDefault() ?? string.Empty;
        _suppressFilter = true;
        try
        {
            panel.Children.Clear();
            panel.Children.Add(MakeFilterChip("ver", "全部", "all", current.Length == 0, true));
            foreach (var version in versions)
            {
                panel.Children.Add(MakeFilterChip(
                    "ver", version, version, string.Equals(version, current, StringComparison.OrdinalIgnoreCase), false));
            }
        }
        finally
        {
            _suppressFilter = false;
        }

        UpdateFilterLine();
    }

    private CheckBox MakeFilterChip(string group, string label, string value, bool isChecked, bool neutral)
    {
        var chip = new CheckBox
        {
            Style = (Style)FindResource("FilterChip"),
            Content = label,
            Tag = $"{group}|{value}|{(neutral ? "all" : "opt")}",
            IsChecked = isChecked,
            Height = 28,
            Padding = new Thickness(12, 0, 12, 0),
            Margin = new Thickness(0, 0, 6, 6),
        };
        chip.Checked += Filter_Checked;
        chip.Unchecked += Filter_Checked;
        return chip;
    }

    /// <summary>在线刷新正式版清单（缓存 30 天）；拉不到就保持缓存/内置清单，不打扰用户。</summary>
    private async Task RefreshGameVersionsAsync()
    {
        try
        {
            var versions = await GameVersionService.Default.EnsureAsync();
            if (versions.Count == 0)
            {
                return;
            }

            var signature = string.Join(",", versions);
            if (string.Equals(signature, _filterVersionSignature, StringComparison.Ordinal))
            {
                return;
            }

            _filterVersionSignature = signature;
            await Dispatcher.InvokeAsync(() => BuildVersionChips(versions));
        }
        catch (Exception)
        {
            // 版本清单刷新失败不影响已有选项。
        }
    }

    private void Filter_Checked(object sender, RoutedEventArgs e)
    {
        if (LibFilterLine is null || _suppressFilter)
        {
            return;
        }

        if (sender is CheckBox { Tag: string tag } chip)
        {
            var parts = tag.Split('|');
            var panel = parts.Length == 3 ? FilterPanelOf(parts[0]) : null;
            if (panel is not null)
            {
                _suppressFilter = true;
                try
                {
                    if (parts[2] == "all")
                    {
                        // 「全部」是常驻项，点它只做复位，不允许被取消成空选。
                        if (chip.IsChecked != true)
                        {
                            chip.IsChecked = true;
                        }

                        foreach (var other in panel.Children.OfType<CheckBox>().Where(other => !ReferenceEquals(other, chip)))
                        {
                            other.IsChecked = false;
                        }
                    }
                    else if (chip.IsChecked == true)
                    {
                        // 下拉语义是单选：选中一项就把同组其它项关掉。
                        foreach (var other in panel.Children.OfType<CheckBox>().Where(other => !ReferenceEquals(other, chip)))
                        {
                            other.IsChecked = false;
                        }
                    }
                    else if (panel.Children.OfType<CheckBox>().All(other => other.IsChecked != true))
                    {
                        var allChip = panel.Children.OfType<CheckBox>()
                            .FirstOrDefault(other => (other.Tag as string ?? "").EndsWith("|all"));
                        if (allChip is not null)
                        {
                            allChip.IsChecked = true;
                        }
                    }
                }
                finally
                {
                    _suppressFilter = false;
                }
            }
        }

        CloseFilterDrops();
        UpdateFilterLine();
    }

    private void UpdateFilterLine()
    {
        if (LibFilterLine is null)
        {
            return;
        }

        var groups = new (string Spec, string Label)[]
        {
            ("ver", "版本"), ("mode", "加载器"), ("sort", "排序"),
        };

        var picked = new List<string>();
        foreach (var (spec, label) in groups)
        {
            var panel = FilterPanelOf(spec);
            if (panel is null)
            {
                continue;
            }

            var values = panel.Children.OfType<CheckBox>()
                .Where(c => c.IsChecked == true && !(c.Tag as string ?? "").EndsWith("|all"))
                .Select(c => c.Content?.ToString() ?? "")
                .ToArray();

            if (values.Length > 0)
            {
                picked.Add($"{label} {string.Join("、", values)}");
            }
        }

        var keyword = SearchBox.Text.Trim();
        if (keyword.Length > 0)
        {
            picked.Add($"关键词 {keyword}" + (FuzzyBox.IsChecked == true ? "（模糊）" : ""));
        }

        LibFilterLine.Text = picked.Count == 0
            ? "当前筛选：未设置（显示热门结果）"
            : $"当前筛选：{string.Join(" · ", picked)}";

        UpdateFilterSummary();
    }

    /// <summary>
    /// 点标题时判断该组此刻是否「刚刚被这一下点关掉」：Popup 是 StaysOpen=False，真实鼠标按下会让弹层先自动关闭，
    /// 到 Click 再读 IsOpen 已是 false，若不记时间就会变成「关不掉、只能点别处」。
    /// </summary>
    private void LibFilterHead_PreviewMouseDown(object sender, MouseButtonEventArgs e)
    {
        if (sender is Button { Tag: string spec } && FilterPopupOf(spec) is { IsOpen: true })
        {
            _filterClosedAt[spec] = Environment.TickCount64;
        }
    }

    /// <summary>点下拉标题：同组以外的下拉自动收起，再点点开的那组则关闭。</summary>
    private void LibFilterDrop_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not Button { Tag: string spec })
        {
            return;
        }

        var popup = FilterPopupOf(spec);
        if (popup is null)
        {
            return;
        }

        var justClosed = _filterClosedAt.TryGetValue(spec, out var closedAt)
            && Environment.TickCount64 - closedAt < 400;
        _filterClosedAt.Remove(spec);

        var willOpen = !popup.IsOpen && !justClosed;
        CloseFilterDrops();
        popup.IsOpen = willOpen;
        UpdateFilterSummary();
    }

    private readonly Dictionary<string, long> _filterClosedAt = [];

    private void CloseFilterDrops()
    {
        foreach (var spec in new[] { "ver", "mode", "sort" })
        {
            var popup = FilterPopupOf(spec);
            if (popup is not null)
            {
                popup.IsOpen = false;
            }
        }
    }

    /// <summary>标题回写当前选择：写作「版本　1.20.1　▾」，展开时箭头朝上。</summary>
    private void UpdateFilterSummary()
    {
        foreach (var (spec, label) in new (string Spec, string Label)[] { ("ver", "版本"), ("mode", "加载器"), ("sort", "排序") })
        {
            var panel = FilterPanelOf(spec);
            var head = FilterHeadOf(spec);
            if (panel is null || head is null)
            {
                continue;
            }

            var values = panel.Children.OfType<CheckBox>()
                .Where(chip => chip.IsChecked == true)
                .Select(chip => chip.Content?.ToString() ?? string.Empty)
                .Where(value => value.Length > 0)
                .ToArray();
            var summary = values.Length == 0 ? "全部" : string.Join("、", values);
            var arrow = FilterPopupOf(spec)?.IsOpen == true ? "▴" : "▾";
            head.Content = $"{label}　{summary}　{arrow}";
        }
    }

    private void SearchBox_TextChanged(object sender, TextChangedEventArgs e)
    {
        if (SearchHint is null)
        {
            return;
        }

        SearchHint.Visibility = string.IsNullOrEmpty(SearchBox.Text) ? Visibility.Visible : Visibility.Collapsed;
        UpdateFilterLine();
    }

    private void OpenResDir_Click(object sender, RoutedEventArgs e)
    {
        var instances = System.IO.Path.Combine(AppPaths.ConfigDir, "instances");
        OpenFolder(Directory.Exists(instances) ? instances : AppPaths.EnsureConfigDir());
    }
}
