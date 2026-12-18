// 星火启动器 · 资料查询与站点导航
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
    private void OpenModsDir_Click(object sender, RoutedEventArgs e)
    {
        var instances = System.IO.Path.Combine(AppPaths.ConfigDir, "instances");
        OpenFolder(Directory.Exists(instances) ? instances : AppPaths.EnsureConfigDir());
    }

    private void ModQuery_Changed(object sender, TextChangedEventArgs e)
    {
        if (ModQueryHint is null)
        {
            return;
        }

        var empty = string.IsNullOrWhiteSpace(ModQueryBox.Text);
        ModQueryHint.Visibility = empty ? Visibility.Visible : Visibility.Collapsed;
        ModQueryResult.Text = empty
            ? "输入名称后点任一站点，会带关键词打开搜索页；本工具不抓取页面内容。"
            : $"将用「{ModQueryBox.Text.Trim()}」搜索；点右侧按钮或下面任一站点即可。";
    }

    private void ModQueryModrinth_Click(object sender, RoutedEventArgs e) => OpenModSearch("Modrinth", "modrinth");

    private CancellationTokenSource? _modQueryCts;
    private static readonly HttpClient CoverClient = new() { Timeout = TimeSpan.FromSeconds(12) };

    /// <summary>异步取远程封面：先下载字节，再在 UI 线程解码并冻结，避免 OnLoad 同步下载卡住界面。</summary>
    private static async Task<ImageBrush?> LoadCoverAsync(string iconUrl, CancellationToken token)
    {
        if (string.IsNullOrWhiteSpace(iconUrl) || !Uri.TryCreate(iconUrl, UriKind.Absolute, out var uri))
        {
            return null;
        }

        var bytes = await CoverClient.GetByteArrayAsync(uri, token).ConfigureAwait(false);
        if (bytes.Length == 0)
        {
            return null;
        }

        return await Application.Current.Dispatcher.InvokeAsync(() =>
        {
            using var stream = new MemoryStream(bytes);
            var bitmap = new BitmapImage();
            bitmap.BeginInit();
            bitmap.CacheOption = BitmapCacheOption.OnLoad;
            bitmap.StreamSource = stream;
            bitmap.EndInit();
            bitmap.Freeze();
            return new ImageBrush(bitmap) { Stretch = Stretch.UniformToFill };
        });
    }

    /// <summary>并发 6 路补封面；失败就保持类型字形，不影响列表。</summary>
    private static async Task FillModCoversAsync(IReadOnlyList<LibProjectVm> items, IReadOnlyList<string> urls, CancellationToken token)
    {
        using var gate = new SemaphoreSlim(6);
        var tasks = new List<Task>();
        for (var i = 0; i < items.Count; i++)
        {
            var item = items[i];
            var url = i < urls.Count ? urls[i] : string.Empty;
            tasks.Add(Task.Run(async () =>
            {
                await gate.WaitAsync(token).ConfigureAwait(false);
                try
                {
                    var brush = await LoadCoverAsync(url, token).ConfigureAwait(false);
                    if (brush is not null)
                    {
                        await Application.Current.Dispatcher.InvokeAsync(() => item.Cover = brush);
                    }
                }
                catch (OperationCanceledException)
                {
                }
                catch (Exception)
                {
                }
                finally
                {
                    gate.Release();
                }
            }, token));
        }

        await Task.WhenAll(tasks).ConfigureAwait(false);
    }

    /// <summary>站内查 Modrinth：拉搜索结果，卡片里直接给封面、标签与项目页跳转。</summary>
    private async void ModQuerySearch_Click(object sender, RoutedEventArgs e) => await SearchModInfoAsync();

    private void ModQueryBox_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter)
        {
            e.Handled = true;
            _ = SearchModInfoAsync();
        }
    }

    private void ModQueryClear_Click(object sender, RoutedEventArgs e)
    {
        ModQueryBox.Clear();
        ModResultList.ItemsSource = null;
        ModResultEmpty.Visibility = Visibility.Visible;
        ModResultEmptyTitle.Text = "还没有查询结果";
        ModQueryResult.Text = "输入名称后点「站内搜索」；结果里的 Files 与 Dependencies 才是版本适配的准。";
        StatusText.Text = "已清空查询";
    }

    private async Task SearchModInfoAsync()
    {
        var query = ModQueryBox.Text.Trim();
        if (query.Length == 0)
        {
            ModQueryResult.Text = "先填一个关键词，例如 create、jei、sodium。";
            return;
        }

        _modQueryCts?.Cancel();
        _modQueryCts?.Dispose();
        _modQueryCts = new CancellationTokenSource();
        var token = _modQueryCts.Token;

        ModQueryResult.Text = $"正在查询「{query}」…";
        ModResultEmpty.Visibility = Visibility.Visible;
        ModResultEmptyTitle.Text = "正在查询";
        try
        {
            var page = await _services.ResourceLibrary.SearchAsync(
                ResourceKind.Mod, query, [], [], limit: 20, cancellationToken: token);
            if (token.IsCancellationRequested)
            {
                return;
            }

            var items = new List<LibProjectVm>();
            var icons = new List<string>();
            foreach (var project in page.Result.Projects)
            {
                var vm = new LibProjectVm(
                    project.Id,
                    project.Title,
                    $"{project.Author} · {project.Downloads:N0} 次下载",
                    project.GameVersions.Count > 0 ? $"适配 {project.GameVersions.Count} 个版本" : "版本见项目页",
                    query,
                    "\uEA86",
                    string.Empty,
                    project.Categories.Take(4).ToList())
                {
                    PageUrl = project.PageUrl,
                };
                items.Add(vm);
                icons.Add(project.IconUrl);
            }

            ModResultList.ItemsSource = items;
            _ = FillModCoversAsync(items, icons, token);
            ModResultEmpty.Visibility = items.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
            ModResultEmptyTitle.Text = items.Count == 0 ? "没有匹配的 mod" : string.Empty;
            ModQueryResult.Text = items.Count == 0
                ? $"Modrinth 没有返回「{query}」的结果：换个英文名或 slug 再试。"
                : $"在 Modrinth 找到 {page.Result.TotalHits:N0} 个结果，显示前 {items.Count} 条；双击条目或点「打开」看项目页。";
            StatusText.Text = $"查询完成：{query} · {items.Count} 条";
        }
        catch (OperationCanceledException)
        {
        }
        catch (Exception ex)
        {
            ModResultEmpty.Visibility = Visibility.Collapsed;
            ModQueryResult.Text = $"查询失败：{ex.Message}；免费接口偶尔限流，稍后重试或改用下方站点搜索。";
            StatusText.Text = "查询失败";
        }
    }

    private void ModResultList_MouseDoubleClick(object sender, MouseButtonEventArgs e)
    {
        if (ModResultList.SelectedItem is LibProjectVm { HasPage: true } item)
        {
            OpenUrl(item.PageUrl);
        }
    }

    private void OpenUrlButton_Click(object sender, RoutedEventArgs e)
    {
        if ((sender as FrameworkElement)?.Tag is string url && url.StartsWith("http", StringComparison.OrdinalIgnoreCase))
        {
            OpenUrl(url);
        }
    }

    /// <summary>用条目名去 MC百科搜中文资料。</summary>
    private void ModInfoMcmod_Click(object sender, RoutedEventArgs e)
    {
        if ((sender as FrameworkElement)?.Tag is string title && title.Length > 0)
        {
            OpenUrl($"https://search.mcmod.cn/s?key={Uri.EscapeDataString(title)}");
            ModQueryResult.Text = $"已在 MC百科 搜「{title}」；中文名与前置关系以百科条目为准。";
        }
    }

    private void OpenModrinth_Click(object sender, RoutedEventArgs e) => OpenModSearch("Modrinth", "modrinth");

    private void OpenCurseForge_Click(object sender, RoutedEventArgs e) => OpenModSearch("CurseForge", "curseforge");

    private void OpenMcbbs_Click(object sender, RoutedEventArgs e) => OpenModSearch("MC百科", "mcmod");

    private void OpenWikiSearch_Click(object sender, RoutedEventArgs e) => OpenModSearch("Minecraft Wiki", "wiki");

    private void OpenModSearch(string label, string site)
    {
        var q = ModQueryBox.Text.Trim();
        var qs = Uri.EscapeDataString(q);
        var url = site switch
        {
            "curseforge" => q.Length == 0
                ? "https://www.curseforge.com/minecraft/mc-mods"
                : $"https://www.curseforge.com/minecraft/search?search={qs}",
            "mcmod" => q.Length == 0 ? "https://www.mcmod.cn/" : $"https://search.mcmod.cn/s?key={qs}",
            "wiki" => q.Length == 0 ? "https://zh.minecraft.wiki/" : $"https://zh.minecraft.wiki/?search={qs}",
            _ => q.Length == 0 ? "https://modrinth.com/mods" : $"https://modrinth.com/mods?q={qs}",
        };

        OpenUrl(url);
        ModQueryResult.Text = q.Length == 0
            ? $"关键词为空，已打开 {label} 主页；填个名称再点会直接带关键词搜索。"
            : $"已在 {label} 用「{q}」搜索；页面里的 Files 与 Dependencies 才是版本适配的准。";
    }

    private void OpenSite_Click(object sender, RoutedEventArgs e)
    {
        if ((sender as FrameworkElement)?.Tag is string url && url.StartsWith("http", StringComparison.OrdinalIgnoreCase))
        {
            OpenUrl(url);
        }
    }

    private void SiteQuery_Changed(object sender, TextChangedEventArgs e)
    {
        if (SiteQueryHint is null)
        {
            return;
        }

        SiteQueryHint.Visibility = string.IsNullOrWhiteSpace(SiteQueryBox.Text) ? Visibility.Visible : Visibility.Collapsed;
    }

    private void SiteQueryBox_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter)
        {
            e.Handled = true;
            SiteSearch_Click(sender, new RoutedEventArgs());
        }
    }

    /// <summary>把关键词带进指定站点的搜索页；空关键词就回站点主页。</summary>
    private void SiteSearch_Click(object sender, RoutedEventArgs e)
    {
        var site = (sender as FrameworkElement)?.Tag as string ?? "mcmod";
        var query = SiteQueryBox.Text.Trim();
        var escaped = Uri.EscapeDataString(query);
        var (label, url) = site switch
        {
            "modrinth" => ("Modrinth", query.Length == 0 ? "https://modrinth.com/mods" : $"https://modrinth.com/mods?q={escaped}"),
            "curseforge" => ("CurseForge", query.Length == 0 ? "https://www.curseforge.com/minecraft/mc-mods" : $"https://www.curseforge.com/minecraft/search?search={escaped}"),
            "wiki" => ("Minecraft Wiki", query.Length == 0 ? "https://zh.minecraft.wiki/" : $"https://zh.minecraft.wiki/?search={escaped}"),
            _ => ("MC百科", query.Length == 0 ? "https://www.mcmod.cn/" : $"https://search.mcmod.cn/s?key={escaped}"),
        };

        OpenUrl(url);
        StatusText.Text = query.Length == 0 ? $"已打开 {label} 主页" : $"已在 {label} 搜「{query}」";
    }

    /// <summary>打开当前实例下的固定子目录；不存在时给出提示而不是硬建。</summary>
    private void OpenInstanceFolder_Click(object sender, RoutedEventArgs e)
    {
        if ((sender as FrameworkElement)?.Tag is not string relative)
        {
            return;
        }

        if (CurrentInstanceRoot() is not { } root)
        {
            StatusText.Text = "先在启动页选一个实例";
            return;
        }

        var dir = relative == "." ? root : System.IO.Path.Combine(root, relative);
        if (!Directory.Exists(dir))
        {
            StatusText.Text = $"该实例还没有 {relative} 目录（进一次游戏后会生成）";
            return;
        }

        OpenFolder(dir);
    }

    private void UpdateSiteInstanceInfo()
    {
        if (SiteInstanceInfo is null)
        {
            return;
        }

        SiteInstanceInfo.Text = CurrentInstanceRoot() is { } root
            ? new DirectoryInfo(root).Name
            : "未选择实例";
    }

    private void OpenUrl(string url)
    {
        try
        {
            Process.Start(new ProcessStartInfo(url) { UseShellExecute = true });
            StatusText.Text = $"已在浏览器打开：{url}";
        }
        catch (Exception ex)
        {
            StatusText.Text = $"打开链接失败：{ex.Message}";
        }
    }

    private sealed class ModEntry : INotifyPropertyChanged
    {
        private int _pending = -1;

        public ModEntry(string name, string meta, string loader, string path)
        {
            Name = name;
            Meta = meta;
            Loader = loader;
            Path = path;
        }

        public string Name { get; }
        public string Meta { get; }
        public string Loader { get; }
        public string Path { get; }

        /// <summary>-1 表示还没统计；0 表示全都有中文；其余是待译条数。</summary>
        public int Pending
        {
            get => _pending;
            set
            {
                if (_pending == value)
                {
                    return;
                }

                _pending = value;
                PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(PendingText)));
                PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(PendingVisibility)));
            }
        }

        public string PendingText => _pending < 0 ? string.Empty : _pending == 0 ? "已全译" : $"待译 {_pending}";

        public Visibility PendingVisibility => _pending < 0 ? Visibility.Collapsed : Visibility.Visible;

        public event PropertyChangedEventHandler? PropertyChanged;
    }
}
