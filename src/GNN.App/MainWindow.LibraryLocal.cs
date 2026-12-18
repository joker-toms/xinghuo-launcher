// 星火启动器 · 资源库：本地已装与本地封面缓存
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
    private void LibLocalRefresh_Click(object sender, RoutedEventArgs e) => RefreshLocalList(force: true);

    /// <summary>本地封面缓存：键是路径+写入时间，包更新后自动失效；后台线程也会写，统一加锁。</summary>
    private static readonly Dictionary<string, ImageSource?> LocalCoverCache = new(StringComparer.OrdinalIgnoreCase);
    private static readonly object LocalCoverLock = new();
    private const int LocalCoverCacheLimit = 1600;

    private static ImageSource? LoadLocalCover(string filePath)
    {
        DateTime stamp;
        try
        {
            if (!File.Exists(filePath))
            {
                return null;
            }

            stamp = File.GetLastWriteTimeUtc(filePath);
        }
        catch (IOException)
        {
            return null;
        }

        var key = $"{filePath}|{stamp.Ticks}";
        lock (LocalCoverLock)
        {
            if (LocalCoverCache.TryGetValue(key, out var cached))
            {
                return cached;
            }
        }

        ImageSource? image = null;
        var bytes = ResourceIconReader.TryRead(filePath);
        if (bytes is not null)
        {
            try
            {
                using var stream = new MemoryStream(bytes);
                var bitmap = new BitmapImage();
                bitmap.BeginInit();
                bitmap.CacheOption = BitmapCacheOption.OnLoad;
                bitmap.DecodePixelWidth = 96;
                bitmap.StreamSource = stream;
                bitmap.EndInit();
                bitmap.Freeze();
                image = bitmap;
            }
            catch (Exception ex) when (ex is NotSupportedException or ArgumentException)
            {
                image = null;
            }
        }

        lock (LocalCoverLock)
        {
            // 缓存只做加速，不做无限增长；满额后清空重来，比逐条淘汰更省事。
            if (LocalCoverCache.Count >= LocalCoverCacheLimit)
            {
                LocalCoverCache.Clear();
            }

            LocalCoverCache[key] = image;
        }

        return image;
    }

    /// <summary>按实例+类型缓存的扫描结果；20 秒内切页签不重复枚举磁盘。</summary>
    private readonly Dictionary<string, (DateTime At, ResourceInventory Snapshot)> _localScanCache = new(StringComparer.OrdinalIgnoreCase);
    private readonly object _localScanLock = new();
    private static readonly TimeSpan LocalScanTtl = TimeSpan.FromSeconds(20);

    /// <summary>每次刷新发一个票号，回来时票号变了就丢弃结果，避免慢扫描覆盖新页签的列表。</summary>
    private int _localListTicket;

    private ResourceInventory ScanLocalCached(string root, ResourceKind kind, bool force)
    {
        var key = $"{root}|{kind}";
        lock (_localScanLock)
        {
            if (!force && _localScanCache.TryGetValue(key, out var hit) && DateTime.UtcNow - hit.At < LocalScanTtl)
            {
                return hit.Snapshot;
            }
        }

        var snapshot = _services.ResourceLibrary.Scan(root, kind).Inventory;
        lock (_localScanLock)
        {
            _localScanCache[key] = (DateTime.UtcNow, snapshot);
        }

        return snapshot;
    }

    /// <summary>后台线程执行：只做扫描与行数据组装，不碰封面，保证名字和标签先上屏。</summary>
    private (IReadOnlyList<LibLocalVm> Items, ResourceInventory Snapshot) BuildLocalItems(string root, ResourceKind kind, bool force)
    {
        var snapshot = ScanLocalCached(root, kind, force);
        var rows = new List<LibLocalVm>();
        foreach (var item in snapshot.Items
                     .Where(item => item.Kind == kind)
                     .OrderBy(item => item.FileName, StringComparer.OrdinalIgnoreCase))
        {
            rows.Add(new LibLocalVm(
                item.RelativePath,
                item.FileName,
                DescribeLocal(item),
                item.Enabled ? "停用" : "启用",
                item.Enabled,
                _services.Mcmod.QueryForFile(ModNaming.StripPrefix(item.FileName)),
                KindGlyph(item.Kind),
                null,
                KindLabel(kind)));
        }

        return (rows, snapshot);
    }

    /// <summary>列表上屏后按批解包封面，每批 12 个，解完一批就更新一批。</summary>
    private async Task FillCoversAsync(IReadOnlyList<LibLocalVm> items, string root, int ticket)
    {
        var watch = Stopwatch.StartNew();
        var filled = 0;
        const int batchSize = 12;
        try
        {
            for (var offset = 0; offset < items.Count; offset += batchSize)
            {
                if (ticket != _localListTicket)
                {
                    return;
                }

                var slice = items.Skip(offset).Take(batchSize).ToArray();
                var covers = await Task.Run(() => slice
                    .Select(vm => LoadLocalCover(Path.Combine(root, vm.RelativePath)))
                    .ToArray());
                if (ticket != _localListTicket)
                {
                    return;
                }

                for (var i = 0; i < slice.Length; i++)
                {
                    slice[i].Cover = covers[i];
                    if (covers[i] is not null)
                    {
                        filled++;
                    }
                }
            }

            LogLocalTiming($"covers {filled}/{items.Count} 用时 {watch.ElapsedMilliseconds} ms");
        }
        catch (Exception ex)
        {
            LogLocalTiming($"covers aborted {filled}/{items.Count} 用时 {watch.ElapsedMilliseconds} ms: {ex.Message}");
        }
    }

    /// <summary>启动页「资源」副栏目里的本地已装列表：按当前子页签对应的类型取数。</summary>
    /// <remarks>扫描与行组装在后台线程完成，列表先只带名字和标签上屏；封面再由 <see cref="FillCoversAsync"/> 分批解码补上。票号机制保证快速切页签不会串列表。</remarks>
    private async void RefreshLocalList(bool force = false)
    {
        var kind = LaunchResourceKind(_workTabIndex);
        var version = GetLibraryVersion();
        var root = LibraryRoot(version);
        var ticket = ++_localListTicket;
        if (root is null)
        {
            LibLocalList.ItemsSource = null;
            LibLocalCount.Text = "未选择实例";
            LibLocalLine.Text = "先到启动页选一个实例，这里会列出它的本地资源";
            ResEmptyPanel.Visibility = Visibility.Visible;
            ResEmptyTitle.Text = "请先选择实例";
            ResPath.Text = "本地资源扫描需要实例目录；在线目录查询与直装请到资源库页";
            LibRenameButton.Visibility = Visibility.Collapsed;
            return;
        }

        LibLocalCount.Text = $"{KindLabel(kind)} 扫描中…";
        LibRenameButton.Visibility = kind == ResourceKind.Mod ? Visibility.Visible : Visibility.Collapsed;
        ResEmptyPanel.Visibility = Visibility.Collapsed;
        var watch = Stopwatch.StartNew();

        try
        {
            var (items, snapshot) = await Task.Run(() => BuildLocalItems(root, kind, force));
            if (ticket != _localListTicket)
            {
                // 用户已经切到别的页签或实例，本次结果作废。
                return;
            }

            watch.Stop();
            LogLocalTiming($"kind={kind} names={items.Count} 用时 {watch.ElapsedMilliseconds} ms");
            ApplyMcmodCache(items);
            LibLocalList.ItemsSource = items;
            LibLocalCount.Text = $"{KindLabel(kind)} {items.Count} 项";
            LibLocalLine.Text = $"实例：{root}\n合计 {snapshot.TotalCount} 项资源，{(items.Count == 0 ? "该类型为空" : "可启停、删除或跳百科")}";
            ResEmptyPanel.Visibility = items.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
            if (items.Count == 0)
            {
                ResEmptyTitle.Text = $"这里还没有{KindLabel(kind)}";
                ResPath.Text = $"实例：{root}";
            }

            StartMcmodEnrichLocal(items);
            _ = FillCoversAsync(items, root, ticket);
        }
        catch (Exception ex)
        {
            if (ticket != _localListTicket)
            {
                return;
            }

            LibLocalList.ItemsSource = null;
            LibLocalCount.Text = "扫描失败";
            LibLocalLine.Text = ex.Message;
            ResEmptyPanel.Visibility = Visibility.Visible;
            ResEmptyTitle.Text = "本地资源扫描失败";
            ResPath.Text = ex.Message;
        }
    }

    /// <summary>自检：量一次冷扫描与一次缓存命中，用来核对卡顿优化是否生效。</summary>
    public string SelfCheckLocalScan()
    {
        var root = CurrentInstanceRoot();
        if (root is null)
        {
            return "skip: no instance";
        }

        var watch = Stopwatch.StartNew();
        var cold = BuildLocalItems(root, ResourceKind.Mod, force: true);
        var coldMs = watch.ElapsedMilliseconds;

        watch.Restart();
        var warm = BuildLocalItems(root, ResourceKind.Mod, force: false);
        var warmMs = watch.ElapsedMilliseconds;

        // 对照：旧版每次全量扫描所有类型（含存档体积统计）。
        watch.Restart();
        _ = _services.ResourceLibrary.Scan(root).Inventory;
        var fullMs = watch.ElapsedMilliseconds;

        // 封面解码现在不在上屏路径上，这里量一次全量耗时代表后台补齐的总量。
        watch.Restart();
        var decoded = 0;
        foreach (var vm in cold.Items)
        {
            if (LoadLocalCover(Path.Combine(root, vm.RelativePath)) is not null)
            {
                decoded++;
            }
        }

        var coverMs = watch.ElapsedMilliseconds;

        return $"mods={cold.Items.Count} cold={coldMs}ms warm={warmMs}ms full={fullMs}ms covers={decoded}/{cold.Items.Count} cover={coverMs}ms identical={cold.Items.Count == warm.Items.Count}";
    }

    /// <summary>本地列表耗时写 smoke.log，便于对比优化前后（失败不影响界面）。</summary>
    private static void LogLocalTiming(string text)
    {
        try
        {
            AppPaths.EnsureConfigDir();
            File.AppendAllText(
                Path.Combine(AppPaths.LogDir, "smoke.log"),
                $"{DateTime.Now:yyyy-MM-dd HH:mm:ss} local list {text}{Environment.NewLine}");
        }
        catch
        {
            // 诊断日志失败不影响主流程。
        }
    }

    private static string KindLabel(ResourceKind kind) => kind switch
    {
        ResourceKind.ResourcePack => "材质包",
        ResourceKind.World => "世界",
        ResourceKind.Modpack => "整合包",
        ResourceKind.Datapack => "数据包",
        ResourceKind.Mod => "Mod",
        _ => "光影",
    };

    private string? CurrentInstanceRoot() => LibraryRoot(GetLibraryVersion());

    /// <summary>资源库用的实例：优先列表选中项，未选中时退回列表首个实例，避免刚进页面就显示"未选择实例"。</summary>
    private VersionVm? GetLibraryVersion() =>
        GetSelectedVersion() ?? VersionsList.Items.OfType<VersionVm>().FirstOrDefault();

    /// <summary>PCL 导入的实例没有描述对象，用列表项登记的目录兜底。</summary>
    private static string? LibraryRoot(VersionVm? version) =>
        version?.Descriptor?.ResolvedGameDir is { Length: > 0 } resolved
            ? resolved
            : version?.Path is { Length: > 0 } path && Directory.Exists(path) ? path : null;

    private static string? LibraryGameVersion(VersionVm? version)
    {
        // 导入实例常把目录名写进 MinecraftVersion（如 1.20.1-Forge_47.4.28），只取前面的纯版本号。
        foreach (var raw in new[] { version?.Descriptor?.MinecraftVersion, version?.Name })
        {
            var match = System.Text.RegularExpressions.Regex.Match(raw ?? string.Empty, @"^\s*(\d+\.\d+(?:\.\d+)?)");
            if (match.Success)
            {
                return match.Groups[1].Value;
            }
        }

        return null;
    }

    private static string LibraryLoader(VersionVm? version) =>
        version?.Descriptor?.Loader is { Length: > 0 } loader ? loader : version?.Loader ?? string.Empty;

    /// <summary>本地条目副标题：体积只出现一次，元数据本身是体积时不再拼接。</summary>
    private static string DescribeLocal(ResourceItem item)
    {
        var size = $"{item.SizeBytes / 1024.0:F0} KB";
        var meta = item.Metadata?.Trim() ?? string.Empty;
        if (meta.Length == 0 || string.Equals(meta, size, StringComparison.OrdinalIgnoreCase))
        {
            return size;
        }

        return $"{meta} · {size}";
    }

    private void LibLocalToggle_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not Button { Tag: string relativePath } || CurrentInstanceRoot() is not { } root)
        {
            return;
        }

        try
        {
            var updated = _services.ResourceLibrary.Toggle(root, new ResourceItem(_libKind, relativePath, Path.GetFileName(relativePath), 0, "", true));
            StatusText.Text = $"已{(updated.EndsWith(".disabled", StringComparison.OrdinalIgnoreCase) ? "停用" : "启用")}：{Path.GetFileName(updated)}";
            RefreshLocalList(force: true);
        }
        catch (Exception ex)
        {
            StatusText.Text = "启停失败：" + ex.Message;
        }
    }

    private void LibLocalDelete_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not Button { Tag: string relativePath } || CurrentInstanceRoot() is not { } root)
        {
            return;
        }

        if (MessageBox.Show($"删除 {Path.GetFileName(relativePath)}？此操作不进回收站。", "星火启动器", MessageBoxButton.OKCancel, MessageBoxImage.Warning) != MessageBoxResult.OK)
        {
            return;
        }

        try
        {
            _services.ResourceLibrary.Delete(root, new ResourceItem(_libKind, relativePath, Path.GetFileName(relativePath), 0, "", true));
            StatusText.Text = $"已删除：{Path.GetFileName(relativePath)}";
            RefreshLocalList(force: true);
        }
        catch (Exception ex)
        {
            StatusText.Text = "删除失败：" + ex.Message;
        }
    }

    private void LibOpenFolder_Click(object sender, RoutedEventArgs e)
    {
        if (CurrentInstanceRoot() is not { } root)
        {
            StatusText.Text = "先选实例再打开目录";
            return;
        }

        try
        {
            var relative = _libKind switch
            {
                ResourceKind.Mod => "mods",
                ResourceKind.ResourcePack => "resourcepacks",
                ResourceKind.ShaderPack => "shaderpacks",
                ResourceKind.Modpack => "modpacks",
                _ => "saves",
            };
            var path = ResourceLibraryManager.Resolve(root, relative);
            Directory.CreateDirectory(path);
            Process.Start(new ProcessStartInfo(path) { UseShellExecute = true });
            StatusText.Text = "已打开：" + path;
        }
        catch (Exception ex)
        {
            StatusText.Text = "打开目录失败：" + ex.Message;
        }
    }
}
