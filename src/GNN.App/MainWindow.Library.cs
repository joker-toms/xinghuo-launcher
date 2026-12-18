// 星火启动器 · 资源库：在线目录检索与安装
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
    // ── 资源库子页：在线目录 + 本地已装 ─────────────────────────────
    internal static class LibNameText
    {
        private const string SourceLabel = "百科：";

        /// <summary>把「百科：中文名」这类带来源标签的展示名还原成纯中文名。</summary>
        public static string Label(string raw)
        {
            var text = raw?.Trim() ?? string.Empty;
            return text.StartsWith(SourceLabel, StringComparison.Ordinal) ? text[SourceLabel.Length..].Trim() : text;
        }
    }

    public sealed class LibProjectVm : INotifyPropertyChanged
    {
        private string _cnName = string.Empty;
        private string _pageUrl = string.Empty;
        private ImageBrush? _cover;

        public LibProjectVm(string id, string title, string subtitle, string metrics, string query, string icon, string iconUrl = "", IReadOnlyList<string>? tags = null)
        {
            Id = id;
            Title = title;
            Subtitle = subtitle;
            Metrics = metrics;
            Query = query;
            Icon = icon;
            Cover = BuildCover(iconUrl);
            Tags = tags ?? [];
        }

        /// <summary>远程封面（Modrinth icon_url / CurseForge logo）；取不到时返回 null，界面回落到类型字形。</summary>
        private static ImageBrush? BuildCover(string iconUrl)
        {
            if (string.IsNullOrWhiteSpace(iconUrl) || !Uri.TryCreate(iconUrl, UriKind.Absolute, out var uri))
            {
                return null;
            }

            try
            {
                var bitmap = new BitmapImage();
                bitmap.BeginInit();
                bitmap.UriSource = uri;
                bitmap.CacheOption = BitmapCacheOption.OnLoad;
                bitmap.CreateOptions = BitmapCreateOptions.IgnoreImageCache;
                bitmap.EndInit();
                return new ImageBrush(bitmap) { Stretch = Stretch.UniformToFill };
            }
            catch (Exception)
            {
                return null;
            }
        }

        public string Id { get; }
        public string Title { get; }
        public string Subtitle { get; }
        public string Metrics { get; }
        public string Query { get; }

        /// <summary>该条资源类型对应的字形（与页签同一套）。</summary>
        public string Icon { get; }

        /// <summary>列表条目的方形封面；为空时只显示类型字形。工作台查询会先出列表再异步补图。</summary>
        public ImageBrush? Cover
        {
            get => _cover;
            set
            {
                if (ReferenceEquals(_cover, value))
                {
                    return;
                }

                _cover = value;
                PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(Cover)));
            }
        }

        /// <summary>分类标签（取自目录的 categories）；无标签时整行折叠。</summary>
        public IReadOnlyList<string> Tags { get; }

        public Visibility TagsVisibility => Tags.Count == 0 ? Visibility.Collapsed : Visibility.Visible;
        public bool HasPage => _pageUrl.Length > 0;

        /// <summary>主行：有百科中文名时显示中文名，否则退回原名。</summary>
        public string DisplayName => string.IsNullOrWhiteSpace(_cnName) ? Title : LibNameText.Label(_cnName);

        /// <summary>次行：有百科中文名时显示原名称，否则留空（整行折叠）。</summary>
        public string OriginalName => string.IsNullOrWhiteSpace(_cnName) ? string.Empty : Title;

        public Visibility OriginalVisibility => string.IsNullOrWhiteSpace(_cnName) ? Visibility.Collapsed : Visibility.Visible;

        public string CnName
        {
            get => _cnName;
            set
            {
                if (_cnName == value)
                {
                    return;
                }

                _cnName = value;
                PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(CnName)));
                PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(DisplayName)));
                PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(OriginalName)));
                PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(OriginalVisibility)));
            }
        }

        public string PageUrl
        {
            get => _pageUrl;
            set
            {
                if (_pageUrl == value)
                {
                    return;
                }

                _pageUrl = value;
                PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(PageUrl)));
                PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(HasPage)));
            }
        }

        public event PropertyChangedEventHandler? PropertyChanged;
    }

    public sealed class LibLocalVm : INotifyPropertyChanged
    {
        private string _cnName = string.Empty;
        private string _pageUrl = string.Empty;
        private System.Windows.Media.ImageSource? _cover;

        public LibLocalVm(string relativePath, string name, string detail, string toggleLabel, bool enabled, string query, string icon,
            System.Windows.Media.ImageSource? cover = null, string tagText = "")
        {
            RelativePath = relativePath;
            Name = name;
            Detail = detail;
            ToggleLabel = toggleLabel;
            Enabled = enabled;
            Query = query;
            Icon = icon;
            Cover = cover;
            TagText = tagText;
        }

        public string RelativePath { get; }
        public string Name { get; }
        public string Detail { get; }
        public string ToggleLabel { get; }
        public bool Enabled { get; }
        public string Query { get; }

        /// <summary>分类标签：Mod / 数据包 / 光影 等，卡片左上角的小胶囊。</summary>
        public string TagText { get; }

        /// <summary>状态标签：启用 / 已停用。</summary>
        public string StateText => Enabled ? "启用" : "已停用";

        /// <summary>该条资源类型对应的字形。</summary>
        public string Icon { get; }

        /// <summary>包内封面图；先绑列表再异步解码填充，读不到时为 null，模板回落到字形。</summary>
        public System.Windows.Media.ImageSource? Cover
        {
            get => _cover;
            set
            {
                if (ReferenceEquals(_cover, value))
                {
                    return;
                }

                _cover = value;
                PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(Cover)));
                PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(CoverVisibility)));
                PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(GlyphVisibility)));
            }
        }

        public Visibility CoverVisibility => Cover is null ? Visibility.Collapsed : Visibility.Visible;
        public Visibility GlyphVisibility => Cover is null ? Visibility.Visible : Visibility.Collapsed;

        public bool HasPage => OpenUrl.Length > 0;

        /// <summary>百科按钮目标：有精确页面就开页面，没匹配到就开 MC 百科站内搜索。</summary>
        public string OpenUrl => _pageUrl.Length > 0
            ? _pageUrl
            : Query.Length >= 2 ? "https://search.mcmod.cn/s?key=" + Uri.EscapeDataString(Query) : string.Empty;

        /// <summary>主行：有百科中文名时显示中文名，否则显示完整文件名。</summary>
        public string DisplayName => string.IsNullOrWhiteSpace(_cnName) ? Name : LibNameText.Label(_cnName);

        /// <summary>次行：有百科中文名时显示去掉中文前缀的原始文件名，否则留空。</summary>
        public string OriginalName => string.IsNullOrWhiteSpace(_cnName) ? string.Empty : ModNaming.StripPrefix(Name);

        public Visibility OriginalVisibility => string.IsNullOrWhiteSpace(_cnName) ? Visibility.Collapsed : Visibility.Visible;

        public string CnName
        {
            get => _cnName;
            set
            {
                if (_cnName == value)
                {
                    return;
                }

                _cnName = value;
                PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(CnName)));
                PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(DisplayName)));
                PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(OriginalName)));
                PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(OriginalVisibility)));
            }
        }

        public string PageUrl
        {
            get => _pageUrl;
            set
            {
                if (_pageUrl == value)
                {
                    return;
                }

                _pageUrl = value;
                PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(PageUrl)));
                PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(OpenUrl)));
                PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(HasPage)));
            }
        }

        public event PropertyChangedEventHandler? PropertyChanged;
    }

    private readonly List<LibProjectVm> _libProjects = [];
    private ResourceKind _libKind = ResourceKind.ShaderPack;
    private string? _libWorld;
    private CancellationTokenSource? _libSearchCts;
    private CancellationTokenSource? _mcmodCts;
    private CancellationTokenSource? _mcmodLocalCts;

    // 来源与分页状态；Modrinth 每页 30 条，CurseForge 每页 20 条（官方接口上限 50）。
    private const int LibModrinthPageSize = 100;
    private const int LibCurseForgePageSize = 100;
    /// <summary>CurseForge 单次请求上限 50，凑满一页 100 需要连取两批。</summary>
    private const int LibCurseForgeBatchSize = 50;
    private string _libSource = "modrinth";
    private int _libPageIndex;
    private int _libPageCount = 1;
    private int _libTotalHits;
    private string _libModrinthDesc = string.Empty;
    private readonly Dictionary<string, (int ModId, CurseForgeFile File)> _cfCandidates = new(StringComparer.Ordinal);

    private void LibTab_Checked(object sender, RoutedEventArgs e)
    {
        if (LibTitle is null)
        {
            return;
        }

        var index = int.TryParse((sender as FrameworkElement)?.Tag?.ToString(), out var i) ? i : 0;
        _mcmodLocalCts?.Cancel();
        var isDownload = index == 4;
        if (LibDownloadPane is not null)
        {
            LibDownloadPane.Visibility = isDownload ? Visibility.Visible : Visibility.Collapsed;
            LibOnlineCard.Visibility = isDownload ? Visibility.Collapsed : Visibility.Visible;
        }

        if (isDownload)
        {
            return;
        }

        _libKind = index switch
        {
            1 => ResourceKind.ResourcePack,
            2 => ResourceKind.World,
            3 => ResourceKind.Modpack,
            5 => ResourceKind.Mod,
            6 => ResourceKind.Datapack,
            _ => ResourceKind.ShaderPack,
        };

        // 「本地已装」已迁到启动页资源副栏目，由 WorkTab_Checked → RefreshLocalList 负责，这里不再刷新。

        var (title, desc) = index switch
        {
            1 => ("材质包", "来自 Modrinth：按游戏版本与加载器筛选，哈希校验后直装 resourcepacks"),
            2 => ("地图", "地图目录暂未开放，改用工作台的本地导入"),
            3 => ("整合包", "来自 Modrinth：按游戏版本筛选，哈希校验后落到 modpacks"),
            5 => ("Mod", "来自 Modrinth：按游戏版本与加载器筛选，哈希校验后直装 mods"),
            6 => ("数据包", "来自 Modrinth：按游戏版本筛选，哈希校验后装进所选存档的 datapacks"),
            _ => ("光影", "来自 Modrinth：按游戏版本与光影加载器筛选，直装 shaderpacks"),
        };
        LibTitle.Text = title;
        LibIcon.Text = index switch
        {
            4 => "\uE7F4",  // 显示器：本体
            5 => "\uEA86",  // 方块：Mod
            1 => "\uE790",  // 调色板：材质包
            2 => "\uE909",  // 地球：地图（与「世界」同一类，用同一字形）
            3 => "\uE7B8",  // 包裹：整合包
            6 => "\uE8B7",  // 文件夹：数据包
            _ => "\uE706",  // 太阳：光影
        };

        // 数据包只对单个世界生效，切到该页签才显示存档选择器。
        if (LibWorldPicker is not null)
        {
            var isDatapack = _libKind == ResourceKind.Datapack;
            LibWorldPicker.Visibility = isDatapack ? Visibility.Visible : Visibility.Collapsed;
            if (isDatapack)
            {
                RefreshWorldChoices(selectFirst: true);
            }
        }
        _libModrinthDesc = desc;
        UpdateSourceHint();

        UpdateFilterLine();

        if (_libKind == ResourceKind.World && _libSource != "curseforge")
        {
            _libProjects.Clear();
            LibResultList.ItemsSource = null;
            ShowLibEmpty("地图目录未开放", "Modrinth 没有世界存档类项目；把存档拖进工作台「世界」即可登记，或在来源里切到 CurseForge 按项目 ID 查地图。");
            return;
        }

        _ = SearchLibraryAsync();
    }

    private async void LibSearch_Click(object sender, RoutedEventArgs e) => await SearchLibraryAsync();

    private IReadOnlyList<string> SelectedChips(string group) =>
        FilterPanelOf(group)?.Children.OfType<CheckBox>()
            .Where(chip => chip.IsChecked == true && !(chip.Tag as string ?? "").EndsWith("|all"))
            .Select(chip => (chip.Tag as string ?? "").Split('|').ElementAtOrDefault(1) ?? "")
            .Where(value => value.Length > 0)
            .ToArray() ?? [];

    /// <summary>排序组的当前值：相关度也是有效排序键，所以这里不看 Neutral 标记。</summary>
    private string SortChipValue() =>
        FilterPanelOf("sort")?.Children.OfType<CheckBox>()
            .Where(chip => chip.IsChecked == true)
            .Select(chip => (chip.Tag as string ?? "").Split('|').ElementAtOrDefault(1) ?? "")
            .FirstOrDefault(value => value.Length > 0)
        ?? ModrinthCatalog.DefaultSortIndex;

    private void UpdateSourceHint()
    {
        if (LibDesc is null)
        {
            return;
        }

        LibDesc.Text = _libSource == "curseforge"
            ? "来自 CurseForge 官方接口：需 API Key（设置页填入）；Mod、材质包、光影、地图、数据包、整合包都可查，填项目 ID / 链接直达，留空看精选（按当前类型筛）"
            : _libModrinthDesc;
    }

    /// <summary>来源是单选页签：由 GroupName 保证互斥，切到别的来源就按新来源重查第一页。</summary>
    private void LibSource_Checked(object sender, RoutedEventArgs e)
    {
        if (sender is not RadioButton chip)
        {
            return;
        }

        var source = (chip.Tag as string) ?? "modrinth";
        if (string.Equals(source, _libSource, StringComparison.Ordinal))
        {
            UpdateSourceHint();
            return;
        }

        _libSource = source;
        UpdateSourceHint();
        if (LibTitle is not null)
        {
            _ = SearchLibraryAsync();
        }
    }

    private void LibPageNav_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not Button button)
        {
            return;
        }

        var delta = (button.Tag as string) == "+1" ? 1 : -1;
        var target = Math.Clamp(_libPageIndex + delta, 0, Math.Max(0, _libPageCount - 1));
        if (target != _libPageIndex)
        {
            _ = SearchLibraryAsync(target);
        }
    }

    private void LibPageJump_Click(object sender, RoutedEventArgs e)
    {
        if (sender is Button { Tag: int page } && page >= 0 && page != _libPageIndex)
        {
            _ = SearchLibraryAsync(page);
        }
    }

    /// <summary>渲染分页条：总数为 0 时整个条隐藏，页码按窗口算法生成，中间用省略号。</summary>
    private void UpdatePager(int pageIndex, int pageCount, int totalHits, int shown)
    {
        if (LibPagerBar is null)
        {
            return;
        }

        _libPageIndex = pageIndex;
        _libPageCount = Math.Max(1, pageCount);
        _libTotalHits = totalHits;

        LibPagerBar.Visibility = shown > 0 ? Visibility.Visible : Visibility.Collapsed;
        LibPageNumbers.Children.Clear();
        if (shown <= 0)
        {
            return;
        }

        LibPageInfo.Text = $"第 {pageIndex + 1} / {_libPageCount} 页 · 本页 {shown} 条 · 共 {totalHits:N0} 条";
        LibPagePrev.IsEnabled = pageIndex > 0;
        LibPageNext.IsEnabled = pageIndex + 1 < _libPageCount;

        foreach (var page in SearchPaging.Window(pageIndex, _libPageCount))
        {
            var isEllipsis = page < 0;
            var button = new Button
            {
                Content = isEllipsis ? "…" : (page + 1).ToString(),
                Tag = page,
                Style = (Style)FindResource("GhostButton"),
                Height = 26,
                MinWidth = 26,
                Padding = new Thickness(6, 0, 6, 0),
                FontSize = 10.5,
                Margin = new Thickness(2, 0, 2, 0),
                IsEnabled = !isEllipsis && page != pageIndex,
            };
            if (!isEllipsis)
            {
                button.Click += LibPageJump_Click;
            }

            LibPageNumbers.Children.Add(button);
        }
    }

    /// <summary>发起新查询前清空列表与来源候选，避免上一批结果（含别的资源类型）残留在加载层下方。</summary>
    private void ClearLibResults(int pageIndex)
    {
        _libProjects.Clear();
        _cfCandidates.Clear();
        LibResultList.ItemsSource = null;
        LibResultList.ItemsSource = _libProjects;
        UpdatePager(pageIndex, 1, 0, 0);
    }

    private async Task SearchLibraryAsync(int pageIndex = 0)
    {
        if (_libKind == ResourceKind.World && _libSource != "curseforge")
        {
            return;
        }

        _libSearchCts?.Cancel();
        _libSearchCts = new CancellationTokenSource();
        var token = _libSearchCts.Token;
        // 先清掉上一批结果：加载层是半透明的，不清会看到上一次（可能是别的资源类型）的卡片。
        ClearLibResults(pageIndex);
        ShowLibEmpty("正在查询目录…", _libSource == "curseforge" ? "CurseForge 官方只读接口" : "Modrinth 公开只读接口");
        try
        {
            if (_libSource == "curseforge")
            {
                await SearchCurseForgeCoreAsync(pageIndex, token);
            }
            else
            {
                await SearchModrinthCoreAsync(pageIndex, token);
            }
        }
        catch (OperationCanceledException)
        {
            // 新的搜索已接管，不覆盖状态栏。
        }
        catch (Exception ex)
        {
            // 失败时清掉上一次的条目，避免旧来源结果留在列表里被误读成本次结果。
            _libProjects.Clear();
            _cfCandidates.Clear();
            BindLibraryResults();
            ShowLibEmpty("查询失败", ex.Message);
            StatusText.Text = "资源库查询失败：" + ex.Message;
            UpdatePager(pageIndex, 1, 0, 0);
        }
    }

    private async Task SearchModrinthCoreAsync(int pageIndex, CancellationToken token)
    {
        var decision = _services.ResourceLibrary.OnlineDecision(_libKind);
        if (!decision.Allowed)
        {
            ShowLibEmpty("该类型暂未开放", decision.Reason);
            UpdatePager(0, 1, 0, 0);
            return;
        }

        var offset = Math.Max(0, pageIndex) * LibModrinthPageSize;
        var page = await _services.ResourceLibrary.SearchAsync(
            _libKind, SearchBox.Text.Trim(), SelectedChips("ver"), SelectedChips("mode"), offset, LibModrinthPageSize, SortChipValue(), token);
        if (token.IsCancellationRequested)
        {
            return;
        }

        _libProjects.Clear();
        _cfCandidates.Clear();
        foreach (var project in page.Result.Projects)
        {
            var versions = project.GameVersions.Count == 0 ? "版本未标注" : string.Join(" / ", project.GameVersions.Take(3));
            _libProjects.Add(new LibProjectVm(
                project.Id,
                project.Title,
                $"{project.Author} · {(string.IsNullOrWhiteSpace(project.License) ? "许可未标注" : project.License)} · {versions}",
                $"{project.Downloads:N0} 次下载",
                project.Slug,
                KindGlyph(_libKind),
                project.IconUrl,
                LibTags(project.Categories)));
        }

        BindLibraryResults();
        var total = page.Result.TotalHits;
        UpdatePager(pageIndex, SearchPaging.PageCount(total, LibModrinthPageSize), total, _libProjects.Count);
        StatusText.Text = _libProjects.Count == 0
            ? $"资源库：第 {pageIndex + 1} 页没有结果（共 {total:N0} 条）"
            : $"资源库：第 {pageIndex + 1} 页显示 {_libProjects.Count} 条（共 {total:N0} 条）";
        ApplyMcmodCache(_libProjects);
        StartMcmodEnrichProjects();
    }

    private async Task SearchCurseForgeCoreAsync(int pageIndex, CancellationToken token)
    {
        var decision = _services.ResourceLibrary.CurseForgeDecision(_libKind, _config.CurseForgeApiKey);
        if (!decision.Allowed)
        {
            _libProjects.Clear();
            _cfCandidates.Clear();
            BindLibraryResults();
            ShowLibEmpty("CurseForge 暂不可用", decision.Reason);
            UpdatePager(0, 1, 0, 0);
            return;
        }

        var version = GetLibraryVersion();
        var loaders = SelectedChips("mode");
        if (loaders.Count == 0 && version is not null)
        {
            loaders = DefaultLoaders(_libKind, LibraryLoader(version));
        }

        var offset = Math.Max(0, pageIndex) * LibCurseForgePageSize;
        var gameVersion = version is null ? null : LibraryGameVersion(version);

        // 单页 100 条：CurseForge 一次最多给 50，按批取满或取到没有更多为止。
        var projects = new List<CurseForgeProject>();
        var seenIds = new HashSet<int>();
        var total = 0;
        for (var fetched = 0; fetched < LibCurseForgePageSize; fetched += LibCurseForgeBatchSize)
        {
            var batch = await _services.ResourceLibrary.SearchCurseForgeAsync(
                _libKind,
                SearchBox.Text.Trim(),
                gameVersion,
                loaders,
                _config.CurseForgeApiKey,
                offset + fetched,
                Math.Min(LibCurseForgeBatchSize, LibCurseForgePageSize - fetched),
                token);
            if (token.IsCancellationRequested)
            {
                return;
            }

            total = Math.Max(total, batch.Total);
            var added = 0;
            foreach (var project in batch.Projects)
            {
                if (seenIds.Add(project.Id))
                {
                    projects.Add(project);
                    added++;
                }
            }

            // 不满一批、或整批都是重复（精选不分页）时停止，避免重复请求。
            if (batch.Projects.Count < LibCurseForgeBatchSize || added == 0)
            {
                break;
            }
        }

        _libProjects.Clear();
        _cfCandidates.Clear();

        // 精选/搜索返回的 latestFiles 常被裁到一两个文件；没有可用文件的项目补拉一次完整文件列表。
        // 归档后缀按类型区分：Mod 是 jar，材质包/光影/数据包/整合包/地图都是 zip。
        // 例外：用户直接粘项目 ID / 项目链接时不受当前页签类型限制，jar 与 zip 都收，否则会出现
        // “状态栏说共 1 条、列表却是空的”（例如在光影页查 Mod 的 238222）。
        var directProjectId = CurseForgeClient.ExtractProjectId(SearchBox.Text.Trim());
        var archiveSuffix = _libKind == ResourceKind.Mod ? ".jar" : ".zip";
        bool IsArchive(string fileName) => directProjectId is not null
            ? fileName.EndsWith(".jar", StringComparison.OrdinalIgnoreCase)
                || fileName.EndsWith(".zip", StringComparison.OrdinalIgnoreCase)
            : fileName.EndsWith(archiveSuffix, StringComparison.OrdinalIgnoreCase);
        List<CurseForgeFile> UsableArchives(IEnumerable<CurseForgeFile> files) => files
            .Where(item => !string.IsNullOrWhiteSpace(item.Sha1) && IsArchive(item.FileName))
            .ToList();

        var filesById = new Dictionary<int, List<CurseForgeFile>>();
        var needFiles = new List<int>();
        foreach (var project in projects)
        {
            var usable = UsableArchives(project.Files);
            if (usable.Count > 0)
            {
                filesById[project.Id] = usable;
            }
            else if (project.Id > 0)
            {
                needFiles.Add(project.Id);
            }
        }

        if (needFiles.Count > 0)
        {
            using var gate = new SemaphoreSlim(4);
            var fetched = await Task.WhenAll(needFiles.Select(async modId =>
            {
                await gate.WaitAsync(token).ConfigureAwait(true);
                try
                {
                    var files = await _services.ResourceLibrary
                        .GetCurseForgeFilesAsync(modId, _config.CurseForgeApiKey, token)
                        .ConfigureAwait(true);
                    return (modId, Files: UsableArchives(files));
                }
                catch (Exception) when (!token.IsCancellationRequested)
                {
                    // 单个项目取文件失败就跳过这一条，不影响整页。
                    return (modId, Files: new List<CurseForgeFile>());
                }
                finally
                {
                    gate.Release();
                }
            }));
            if (token.IsCancellationRequested)
            {
                return;
            }

            foreach (var (modId, files) in fetched)
            {
                if (files.Count > 0)
                {
                    filesById[modId] = files;
                }
            }
        }

        foreach (var project in projects)
        {
            if (!filesById.TryGetValue(project.Id, out var candidates) || candidates.Count == 0)
            {
                continue;
            }

            // 口径：先看版本匹配，再优先正式版，最后取最新。
            // 版本不符不直接丢弃，改为排在后面并标注「未匹配当前版本」。
            var file = directProjectId is not null
                ? CurseForgeClient.PickBestFile(candidates, gameVersion, ".jar")
                    ?? CurseForgeClient.PickBestFile(candidates, gameVersion, ".zip")
                : CurseForgeClient.PickBestFile(candidates, gameVersion, archiveSuffix);
            if (file is null)
            {
                continue;
            }

            var id = "cf:" + project.Id;
            _cfCandidates[id] = (project.Id, file);
            var sizeKb = file.FileLength <= 0 ? "大小未知" : $"{file.FileLength / 1024} KB";
            var versionText = file.GameVersions.Count == 0 ? "版本未标注" : string.Join(" / ", file.GameVersions.Take(3));
            var versionMismatch = gameVersion is not null
                && !file.GameVersions.Contains(gameVersion, StringComparer.OrdinalIgnoreCase);
            _libProjects.Add(new LibProjectVm(
                id,
                project.Name,
                $"{project.Author} · CurseForge · {versionText} · {file.ReleaseType} · {sizeKb}{(versionMismatch ? " · 未匹配当前版本" : string.Empty)}",
                $"{project.Downloads:N0} 次下载",
                project.Slug,
                KindGlyph(_libKind),
                project.IconUrl,
                LibTags(project.Categories)));
        }

        BindLibraryResults();
        if (_libProjects.Count == 0 && directProjectId is not null)
        {
            ShowLibEmpty("CurseForge 项目没有可用文件",
                $"项目 {directProjectId} 没取到带 SHA-1 校验的 jar/zip；确认 ID 或换成项目链接再试。");
        }
        UpdatePager(pageIndex, SearchPaging.PageCount(total, LibCurseForgePageSize), total, _libProjects.Count);
        StatusText.Text = _libProjects.Count == 0
            ? directProjectId is not null
                ? $"CurseForge：项目 {directProjectId} 没有可用的 jar/zip（需要带 SHA-1），确认项目 ID 后再试"
                : $"CurseForge：精选里没有该类型的项目（共 {total:N0} 条），填项目 ID 或链接可直接查"
            : $"CurseForge：第 {pageIndex + 1} 页显示 {_libProjects.Count} 条（共 {total:N0} 条）";
        ApplyMcmodCache(_libProjects);
        StartMcmodEnrichProjects();
    }

    private void BindLibraryResults()
    {
        LibResultList.ItemsSource = null;
        LibResultList.ItemsSource = _libProjects;
        if (_libProjects.Count == 0)
        {
            ShowLibEmpty(_libSource == "curseforge" ? "CurseForge 精选暂无该类型" : "没有匹配结果",
                _libSource == "curseforge"
                    ? "精选由官方每天轮换，只覆盖部分类型；填项目 ID（如 238222）或粘贴项目链接可直达任意类型，只显示带 SHA-1 校验值的 jar/zip"
                    : "换关键词，或放宽版本与加载器筛选");
        }
        else
        {
            LibEmptyPanel.Visibility = Visibility.Collapsed;
            LibResultList.ScrollIntoView(_libProjects[0]);
        }
    }

    private void ShowLibEmpty(string title, string hint)
    {
        LibEmptyPanel.Visibility = Visibility.Visible;
        LibEmptyTitle.Text = title;
        LibEmptyHint.Text = hint;
    }

    private void LibOpenMcmod_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not Button { Tag: string url } || !Uri.TryCreate(url, UriKind.Absolute, out var uri))
        {
            return;
        }

        if (uri.Scheme is not ("http" or "https") || !uri.Host.EndsWith("mcmod.cn", StringComparison.OrdinalIgnoreCase))
        {
            StatusText.Text = "百科链接不在 mcmod.cn 域名内，已拒绝打开";
            return;
        }

        Process.Start(new ProcessStartInfo(uri.ToString()) { UseShellExecute = true });
        StatusText.Text = "已在浏览器打开百科页面：" + uri;
    }

    private void ApplyMcmodCache(IReadOnlyList<LibProjectVm> items)
    {
        foreach (var item in items)
        {
            var entry = _services.Mcmod.Cached(item.Title) ?? _services.Mcmod.Cached(item.Query);
            if (entry is not null)
            {
                item.CnName = "百科：" + entry.DisplayName;
                item.PageUrl = entry.PageUrl;
            }
        }
    }

    private void ApplyMcmodCache(IReadOnlyList<LibLocalVm> items)
    {
        foreach (var item in items)
        {
            var entry = _services.Mcmod.Cached(item.Query);
            if (entry is not null)
            {
                item.CnName = "百科：" + entry.DisplayName;
                item.PageUrl = entry.PageUrl;
            }
        }
    }

    private void StartMcmodEnrichProjects()
    {
        _mcmodCts?.Cancel();
        _mcmodCts = new CancellationTokenSource();
        _ = EnrichProjectsAsync(_libProjects.ToArray(), _mcmodCts.Token);
    }

    private async Task EnrichProjectsAsync(IReadOnlyList<LibProjectVm> projects, CancellationToken token)
    {
        var pending = projects.Where(item => item.PageUrl.Length == 0).ToArray();
        if (pending.Length == 0)
        {
            return;
        }

        var done = 0;
        var hits = 0;
        foreach (var project in pending)
        {
            if (token.IsCancellationRequested)
            {
                return;
            }

            try
            {
                var entry = await _services.Mcmod.LookupProjectAsync(project.Title, project.Query, token);
                if (entry is not null)
                {
                    hits++;
                    await Dispatcher.InvokeAsync(() =>
                    {
                        project.CnName = "百科：" + entry.DisplayName;
                        project.PageUrl = entry.PageUrl;
                    });
                }
            }
            catch (OperationCanceledException)
            {
                return;
            }
            catch (Exception)
            {
                // 单条查询失败不打断整批匹配。
            }

            done++;
            if (done % 5 == 0)
            {
                StatusText.Text = $"MC 百科匹配 {done}/{pending.Length}…";
            }
        }

        _services.Mcmod.Flush();
        StatusText.Text = $"资源库：显示 {projects.Count} 条；百科命中 {hits}/{pending.Length}";
    }

    private void StartMcmodEnrichLocal(IReadOnlyList<LibLocalVm> items)
    {
        // 列表已经按启动页子页签筛过类型，这里不再看资源库页签的 _libKind。
        if (items.Count == 0)
        {
            return;
        }

        _mcmodLocalCts?.Cancel();
        _mcmodLocalCts = new CancellationTokenSource();
        _ = EnrichLocalAsync(items, _mcmodLocalCts.Token);
    }

    private async Task EnrichLocalAsync(IReadOnlyList<LibLocalVm> items, CancellationToken token)
    {
        var pending = items.Where(item => item.PageUrl.Length == 0 && item.Query.Length >= 2).ToArray();
        if (pending.Length == 0)
        {
            return;
        }

        StatusText.Text = $"MC 百科匹配：{pending.Length} 个 mod 待查询（有缓存会很快）";
        var done = 0;
        var hits = 0;
        foreach (var item in pending)
        {
            if (token.IsCancellationRequested)
            {
                return;
            }

            try
            {
                var entry = await _services.Mcmod.LookupFileAsync(ModNaming.StripPrefix(item.Name), token);
                if (entry is not null)
                {
                    hits++;
                    await Dispatcher.InvokeAsync(() =>
                    {
                        item.CnName = "百科：" + entry.DisplayName;
                        item.PageUrl = entry.PageUrl;
                    });
                }
            }
            catch (OperationCanceledException)
            {
                return;
            }
            catch (Exception)
            {
                // 单条失败跳过，继续下一个。
            }

            done++;
            if (done % 10 == 0)
            {
                StatusText.Text = $"MC 百科匹配 {done}/{pending.Length}，命中 {hits}";
            }
        }

        _services.Mcmod.Flush();
        StatusText.Text = $"MC 百科匹配完成：{hits}/{pending.Length} 命中（缓存 {_services.Mcmod.HitCount} 条）";
    }

    private async void LibInstall_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not Button { Tag: string projectId } button)
        {
            return;
        }

        var version = GetLibraryVersion();
        var root = LibraryRoot(version);
        if (root is null)
        {
            StatusText.Text = "先在启动页选一个实例，再安装资源";
            return;
        }

        string? worldName = null;
        if (_libKind == ResourceKind.Datapack)
        {
            worldName = _libWorld;
            if (string.IsNullOrWhiteSpace(worldName))
            {
                StatusText.Text = "先在筛选行选一个存档；数据包只对单个世界生效";
                return;
            }
        }

        var project = _libProjects.FirstOrDefault(item => item.Id == projectId);
        button.IsEnabled = false;
        try
        {
            if (projectId.StartsWith("cf:", StringComparison.Ordinal))
            {
                if (!_cfCandidates.TryGetValue(projectId, out var candidate))
                {
                    StatusText.Text = "CurseForge 候选已过期，请重新搜索后再安装";
                    return;
                }

                var cfProgress = new Progress<double>(value =>
                    StatusText.Text = $"下载 {project?.Title ?? projectId} {candidate.File.FileName}：{value:P0}");
                var cfResult = await _services.ResourceLibrary.InstallCurseForgeAsync(
                    candidate.ModId, candidate.File, _libKind, root, _config.CurseForgeApiKey, worldName, cfProgress);
                var cfChinese = await TryLookupProjectNameAsync(project);
                var cfPath = _services.ResourceLibrary.RenameInstalled(root, cfResult.FilePath, cfChinese);
                StatusText.Text = $"已安装 {Path.GetFileName(cfPath)}（{cfResult.VerifiedAlgorithm} 校验通过，来源 CurseForge）";
                RefreshLocalList(force: true);
                return;
            }

            var loaders = SelectedChips("mode");
            if (loaders.Count == 0)
            {
                loaders = DefaultLoaders(_libKind, LibraryLoader(version));
            }

            var gameVersion = LibraryGameVersion(version);
            StatusText.Text = $"正在解析 {project?.Title ?? projectId} 的可用版本…";
            var picked = await _services.ResourceLibrary.ResolveInstallableVersionAsync(projectId, gameVersion, loaders);
            var progress = new Progress<double>(value =>
                StatusText.Text = $"下载 {project?.Title ?? projectId} {picked.VersionNumber}：{value:P0}");
            var result = await _services.ResourceLibrary.InstallAsync(
                picked, _libKind, root, worldName, progress);
            var chinese = await TryLookupProjectNameAsync(project);
            var finalPath = _services.ResourceLibrary.RenameInstalled(root, result.FilePath, chinese);
            StatusText.Text = $"已安装 {Path.GetFileName(finalPath)}（{result.VerifiedAlgorithm} 校验通过）";
            RefreshLocalList(force: true);
        }
        catch (AlreadyInstalledException ex)
        {
            StatusText.Text = "已存在，跳过：" + ex.Message;
        }
        catch (Exception ex)
        {
            StatusText.Text = "安装失败：" + ex.Message;
        }
        finally
        {
            button.IsEnabled = true;
        }
    }

    /// <summary>装之前查一次百科中文名；查不到不影响安装，只是不加前缀。</summary>
    private async Task<string?> TryLookupProjectNameAsync(LibProjectVm? project)
    {
        if (project is null || _libKind != ResourceKind.Mod)
        {
            return null;
        }

        try
        {
            var entry = await _services.Mcmod.LookupProjectAsync(project.Title, project.Query);
            _services.Mcmod.Flush();
            return string.IsNullOrWhiteSpace(entry?.DisplayName) ? null : entry!.DisplayName;
        }
        catch (Exception)
        {
            return null;
        }
    }

    /// <summary>给本地已装 Mod 批量加中文名前缀；前置标记来自 jar 内依赖声明，只改文件名。</summary>
    private async void LibRename_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not Button button)
        {
            return;
        }

        var version = GetLibraryVersion();
        var root = LibraryRoot(version);
        if (root is null)
        {
            StatusText.Text = "先在启动页选一个实例，再整理文件名";
            return;
        }

        if (_libKind != ResourceKind.Mod)
        {
            StatusText.Text = "只有 Mod 支持中文命名";
            return;
        }

        button.IsEnabled = false;
        var token = _mcmodLocalCts?.Token ?? CancellationToken.None;
        try
        {
            var mods = _services.ResourceLibrary.Scan(root).Items
                .Where(item => item.Kind == ResourceKind.Mod)
                .ToList();
            var names = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            var done = 0;
            foreach (var item in mods)
            {
                done++;
                var baseName = ModNaming.StripPrefix(item.FileName);
                var query = _services.Mcmod.QueryForFile(baseName);
                var entry = _services.Mcmod.Cached(query) ?? _services.Mcmod.Cached(baseName);
                if (entry is null && query.Length >= 2)
                {
                    StatusText.Text = $"查询百科中文名 {done}/{mods.Count}：{baseName}";
                    try
                    {
                        entry = await _services.Mcmod.LookupFileAsync(baseName, token);
                    }
                    catch (OperationCanceledException)
                    {
                        throw;
                    }
                    catch (Exception)
                    {
                        // 单条查不到就跳过，保持原名。
                    }
                }

                if (!string.IsNullOrWhiteSpace(entry?.DisplayName))
                {
                    names[baseName] = entry!.DisplayName;
                }
            }

            _services.Mcmod.Flush();
            StatusText.Text = "正在解析依赖关系并改名…";
            var plans = await Task.Run(() => _services.ResourceLibrary.PlanModRenames(root, names));
            var applied = await Task.Run(() => _services.ResourceLibrary.ApplyModRenames(root, plans));
            var prerequisite = plans.Count(plan => plan.Changed && plan.Prerequisite);
            var conflict = plans.Count(plan => plan.Conflict);
            RefreshLocalList(force: true);
            StatusText.Text = $"中文命名完成：改名 {applied} 个（其中前置 {prerequisite} 个）"
                + (conflict > 0 ? $"，{conflict} 个因同名跳过" : string.Empty)
                + (names.Count < mods.Count ? $"，{mods.Count - names.Count} 个没查到中文名保持原样" : string.Empty);
        }
        catch (OperationCanceledException)
        {
            StatusText.Text = "中文命名已取消";
        }
        catch (Exception ex)
        {
            StatusText.Text = "中文命名失败：" + ex.Message;
        }
        finally
        {
            button.IsEnabled = true;
        }
    }

    private static IReadOnlyList<string> DefaultLoaders(ResourceKind kind, string? instanceLoader)
    {
        if (kind == ResourceKind.ShaderPack)
        {
            return ["iris"];
        }

        if (kind == ResourceKind.Datapack)
        {
            // Modrinth 把数据包单独归到 datapack 加载器，不能沿用实例的 mod 加载器。
            return ["datapack"];
        }

        var loader = (instanceLoader ?? string.Empty).ToLowerInvariant();
        foreach (var candidate in new[] { "fabric", "neoforge", "forge", "quilt" })
        {
            if (loader.Contains(candidate, StringComparison.Ordinal))
            {
                return [candidate];
            }
        }

        return [];
    }
}
