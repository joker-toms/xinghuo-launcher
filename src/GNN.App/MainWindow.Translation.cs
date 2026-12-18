// 星火启动器 · 自动翻译 mod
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
    // ── 自动翻译 mod / 资料查询 / 站点导航 ─────────────────────────
    private List<ModEntry> _modItems = [];

    private void ScanMods_Click(object sender, RoutedEventArgs e) => RefreshMods();

    private void RefreshMods()
    {
        var roots = new List<string>();
        var configRoot = System.IO.Path.Combine(AppPaths.ConfigDir, "instances");
        if (Directory.Exists(configRoot))
        {
            roots.Add(configRoot);
        }

        // 启动页当前实例也扫进来，免得实例在别处时列表是空的。
        if (CurrentInstanceRoot() is { } current && !roots.Contains(current, StringComparer.OrdinalIgnoreCase))
        {
            roots.Add(current);
        }

        var items = new List<ModEntry>();
        foreach (var root in roots)
        {
            foreach (var jar in Directory.EnumerateFiles(root, "*.jar", SearchOption.AllDirectories))
            {
                var fi = new FileInfo(jar);
                var dir = fi.Directory;
                if (dir is null || !dir.Name.Equals("mods", StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                items.Add(new ModEntry(fi.Name, $"{fi.Length / 1024.0:F0} KB · {dir.Parent?.Name ?? "实例"}", "jar", fi.FullName));
            }
        }

        _modItems = items;
        ApplyTransFilter();
        TransEmpty.Visibility = items.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        TransEmpty.Text = roots.Count > 0
            ? "实例的 mods 里还没有 jar；也可以直接选一个 jar 看语言条目"
            : "还没有可用实例；先在启动页选实例，或直接选一个 jar";
        StatusText.Text = $"已扫描：{items.Count} 个 mod";
        if (items.Count > 0 && TransModList.SelectedIndex < 0)
        {
            TransModList.SelectedIndex = 0;
        }

        _ = RefreshTransStatsAsync();
    }

    private bool _transOnlyPending;
    private int _transStatsToken;

    private void TransOnlyPending_Changed(object sender, RoutedEventArgs e)
    {
        _transOnlyPending = TransOnlyPending?.IsChecked == true;
        ApplyTransFilter();
    }

    /// <summary>按「只看待译」开关重绑列表；保留原选中项，顺手更新空态文案。</summary>
    private void ApplyTransFilter()
    {
        if (TransModList is null || _modItems is null)
        {
            return;
        }

        var selected = TransModList.SelectedItem as ModEntry;
        var view = _transOnlyPending
            ? _modItems.Where(mod => mod.Pending > 0).ToList()
            : _modItems.ToList();

        TransModList.ItemsSource = view;
        if (selected is not null && view.Contains(selected))
        {
            TransModList.SelectedItem = selected;
        }

        if (view.Count == 0)
        {
            TransEmpty.Visibility = Visibility.Visible;
            TransEmpty.Text = _transOnlyPending
                ? "没有待译的 mod：可能都自带中文，或待译统计还没跑完"
                : "还没有扫到 mod：先扫实例，或直接选一个 jar";
        }
        else
        {
            TransEmpty.Visibility = Visibility.Collapsed;
        }
    }

    /// <summary>后台逐个读 jar 的 en_us，标出待译条数；结果只用于展示，不改文件。</summary>
    private async Task RefreshTransStatsAsync()
    {
        var token = ++_transStatsToken;
        var items = _modItems.ToList();
        if (items.Count == 0)
        {
            TransScanInfo.Text = "待译统计：没有可统计的 mod";
            TransProgress.Value = 0;
            return;
        }

        TransProgress.Minimum = 0;
        TransProgress.Maximum = items.Count;
        TransProgress.Value = 0;
        var pendingTotal = 0;
        for (var i = 0; i < items.Count; i++)
        {
            if (token != _transStatsToken)
            {
                return;
            }

            var item = items[i];
            try
            {
                var bundle = await Task.Run(() => ModLanguage.Read(item.Path));
                item.Pending = bundle.Pending.Count;
                pendingTotal += item.Pending;
            }
            catch (Exception)
            {
                item.Pending = -1;
            }

            TransProgress.Value = i + 1;
            if ((i + 1) % 10 == 0 || i + 1 == items.Count)
            {
                TransScanInfo.Text = $"待译统计：{i + 1}/{items.Count}，累计待译 {pendingTotal} 条";
                ApplyTransFilter();
            }
        }

        TransProgress.Value = 0;
        TransScanInfo.Text = $"待译统计完成：{items.Count} 个 mod，共 {pendingTotal} 条待译（选中条目看详情）";
    }

    private void PickModJar_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new OpenFileDialog
        {
            Title = "选择一个 mod jar",
            Filter = "模组|*.jar|所有文件|*.*",
        };

        if (dialog.ShowDialog(this) != true)
        {
            return;
        }

        var fi = new FileInfo(dialog.FileName);
        var entry = new ModEntry(fi.Name, $"{fi.Length / 1024.0:F0} KB · 手动选择", "jar", fi.FullName);
        _modItems = [entry, .. _modItems];
        _transOnlyPending = false;
        if (TransOnlyPending is not null)
        {
            TransOnlyPending.IsChecked = false;
        }

        ApplyTransFilter();
        TransModList.SelectedItem = entry;
        TransEmpty.Visibility = Visibility.Collapsed;
        _ = RefreshTransStatsAsync();
    }

    private void TransMod_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (TransModList.SelectedItem is not ModEntry mod)
        {
            return;
        }

        TransModName.Text = mod.Name;
        TransModMeta.Text = mod.Path;
        ApplyLangInfo(mod.Path);
        TransResult.Visibility = Visibility.Collapsed;
    }

    /// <summary>读 jar 里的语言条目：总数、已自带中文、待译与覆盖率，同时更新右侧统计条。</summary>
    private void ApplyLangInfo(string jarPath)
    {
        try
        {
            var bundle = ModLanguage.Read(jarPath);
            if (bundle.Total == 0)
            {
                TransLangInfo.Text = "没有 en_us 语言文件：可能是纯代码 mod，或不按 assets/<命名空间>/lang 打包。";
                TransStatTotal.Text = "0";
                TransStatZh.Text = "0";
                TransStatPending.Text = "0";
                TransCoverage.Value = 0;
                return;
            }

            TransLangInfo.Text = $"en_us 条目 {bundle.Total} 条，已自带中文 {bundle.AlreadyTranslated} 条，待翻译 {bundle.Pending.Count} 条；"
                                 + $"命名空间：{string.Join("、", bundle.Namespaces)}";
            TransStatTotal.Text = bundle.Total.ToString();
            TransStatZh.Text = bundle.AlreadyTranslated.ToString();
            TransStatPending.Text = bundle.Pending.Count.ToString();
            TransCoverage.Value = bundle.Total == 0 ? 0 : (double)(bundle.Total - bundle.Pending.Count) / bundle.Total;
        }
        catch (Exception ex)
        {
            TransLangInfo.Text = $"读取 jar 失败：{ex.Message}";
            TransStatTotal.Text = "—";
            TransStatZh.Text = "—";
            TransStatPending.Text = "—";
            TransCoverage.Value = 0;
        }
    }

    /// <summary>翻译成功后同步右侧待译数与覆盖率（jar 没变，只是多了外部资源包）。</summary>
    private void UpdateTranslationStatsAfterRun(ModLanguageBundle bundle, int remaining)
    {
        TransStatPending.Text = remaining.ToString();
        TransCoverage.Value = bundle.Total == 0 ? 0 : (double)(bundle.Total - remaining) / bundle.Total;
    }

    private CancellationTokenSource? _translationCts;

    private async void StartTranslate_Click(object sender, RoutedEventArgs e) => await TranslateSelectedAsync();

    /// <summary>翻译选中的 jar：后台翻译 → 写资源包 → 刷新面板。全程不改原 jar。</summary>
    private async Task TranslateSelectedAsync()
    {
        if (TransModList.SelectedItem is not ModEntry mod || !File.Exists(mod.Path))
        {
            TransResult.Visibility = Visibility.Visible;
            TransResult.Text = "先在左侧选一个 mod（或点「选择 jar」）。";
            return;
        }

        if (InstanceRootOf(mod.Path) is not { } instanceRoot)
        {
            TransResult.Visibility = Visibility.Visible;
            TransResult.Text = "这个 jar 不在 <实例>\\mods 下，找不到实例根目录，无法放资源包。";
            return;
        }

        if (_translationCts is not null)
        {
            return;
        }

        TransResult.Visibility = Visibility.Visible;
        TransStartButton.IsEnabled = false;
        TransResult.Text = "正在读语言文件…";
        _translationCts = new CancellationTokenSource();
        var token = _translationCts.Token;

        try
        {
            var bundle = await Task.Run(() => ModLanguage.Read(mod.Path), token);
            if (bundle.Total == 0)
            {
                TransResult.Text = "没有 en_us 语言文件，无需翻译。";
                return;
            }

            if (bundle.Pending.Count == 0)
            {
                TransResult.Text = $"全部 {bundle.Total} 条都已有中文，无需翻译。";
                return;
            }

            TransResult.Text = $"待翻译 {bundle.Pending.Count} 条，开始请求…";
            TransProgress.Minimum = 0;
            TransProgress.Maximum = bundle.Pending.Count;
            TransProgress.Value = 0;
            var progress = new Progress<(int Done, int Total)>(p =>
            {
                TransResult.Text = $"翻译中 {p.Done}/{p.Total}…";
                TransProgress.Value = p.Done;
            });
            var outcome = await _services.Translation.TranslateAsync(bundle.Pending, progress, token);

            if (outcome.Values.Count == 0)
            {
                TransResult.Text = $"翻译全部失败（{outcome.Failed} 条），检查网络后重试；已成功的条目会记进缓存。";
                return;
            }

            var packName = "GNN-ZH-" + SafePackName(Path.GetFileNameWithoutExtension(mod.Name));
            var packDir = await Task.Run(() => ModLanguage.WriteResourcePack(
                instanceRoot,
                packName,
                outcome.Values.Select(pair =>
                {
                    var parts = pair.Key.Split('\u0001');
                    return (Namespace: parts[0], Key: parts[1], Value: pair.Value);
                })), token);

            var skipped = bundle.Pending.Count - outcome.Values.Count;
            TransResult.Text = $"已生成资源包：{packDir}\n"
                               + $"译文 {outcome.Values.Count} 条（缓存复用 {outcome.Reused}，失败 {outcome.Failed}"
                               + (skipped > 0 ? $"，跳过无字母条目 {skipped - outcome.Failed}" : string.Empty)
                               + "）。原 jar 未改动。";
            StatusText.Text = $"自动翻译完成：{packName}";
            mod.Pending = Math.Max(0, bundle.Pending.Count - outcome.Values.Count);
            UpdateTranslationStatsAfterRun(bundle, mod.Pending);
            ApplyTransFilter();
        }
        catch (OperationCanceledException)
        {
            TransResult.Text = "已取消。";
        }
        catch (Exception ex)
        {
            TransResult.Text = "翻译失败：" + ex.Message;
        }
        finally
        {
            _translationCts.Dispose();
            _translationCts = null;
            TransStartButton.IsEnabled = true;
            TransProgress.Maximum = 1;
            TransProgress.Value = 0;
        }
    }

    /// <summary>打开当前实例的 resourcepacks（翻译包就放在这里）。</summary>
    private void OpenPacksDir_Click(object sender, RoutedEventArgs e)
    {
        if (CurrentInstanceRoot() is not { } root)
        {
            StatusText.Text = "先在启动页选一个实例";
            return;
        }

        var dir = Path.Combine(root, "resourcepacks");
        Directory.CreateDirectory(dir);
        OpenFolder(dir);
    }

    /// <summary>移除该 mod 生成的翻译资源包，等价于一键还原。</summary>
    private void RemoveTranslationPack_Click(object sender, RoutedEventArgs e)
    {
        if (TransModList.SelectedItem is not ModEntry mod || InstanceRootOf(mod.Path) is not { } instanceRoot)
        {
            TransResult.Visibility = Visibility.Visible;
            TransResult.Text = "先选一个在 <实例>\\mods 下的 mod。";
            return;
        }

        var packName = "GNN-ZH-" + SafePackName(Path.GetFileNameWithoutExtension(mod.Name));
        var packDir = Path.Combine(instanceRoot, "resourcepacks", packName);
        try
        {
            if (!Directory.Exists(packDir))
            {
                TransResult.Visibility = Visibility.Visible;
                TransResult.Text = "这个 mod 还没有生成过翻译包。";
                return;
            }

            Directory.Delete(packDir, recursive: true);
            TransResult.Visibility = Visibility.Visible;
            TransResult.Text = "已移除：" + packDir;
            StatusText.Text = "已移除翻译包：" + packName;
        }
        catch (Exception ex)
        {
            TransResult.Visibility = Visibility.Visible;
            TransResult.Text = "移除失败：" + ex.Message;
        }
    }

    /// <summary>jar 位于 &lt;实例&gt;\mods 下时返回实例根目录。</summary>
    private static string? InstanceRootOf(string jarPath)
    {
        var dir = Path.GetDirectoryName(jarPath);
        if (dir is null)
        {
            return null;
        }

        var parent = Path.GetDirectoryName(dir);
        return Path.GetFileName(dir).Equals("mods", StringComparison.OrdinalIgnoreCase) && parent is not null
            ? parent
            : null;
    }

    private static string SafePackName(string name)
    {
        var invalid = Path.GetInvalidFileNameChars();
        var cleaned = new string(name.Select(ch => invalid.Contains(ch) ? '_' : ch).ToArray()).Trim();
        return cleaned.Length == 0 ? "mod" : cleaned;
    }

    /// <summary>自检：挑一个待译条目不多的小 mod，抽样翻译并写一次临时资源包，结果写 smoke.log。</summary>
    public async Task RunTranslationCheckAsync()
    {
        try
        {
            var root = CurrentInstanceRoot();
            if (root is null || !Directory.Exists(Path.Combine(root, "mods")))
            {
                LogSmoke("translation check skip: no instance mods");
                return;
            }

            ModLanguageBundle? chosen = null;
            foreach (var jar in Directory.EnumerateFiles(Path.Combine(root, "mods"), "*.jar").OrderBy(x => x, StringComparer.OrdinalIgnoreCase))
            {
                var bundle = ModLanguage.Read(jar);
                if (bundle.Pending.Count is > 0 and <= 40)
                {
                    chosen = bundle;
                    break;
                }
            }

            if (chosen is null)
            {
                LogSmoke("translation check skip: no mod with 1-40 pending entries");
                return;
            }

            var sample = chosen.Pending.Take(12).ToList();
            var watch = Stopwatch.StartNew();
            var outcome = await _services.Translation.TranslateAsync(sample);
            var tempRoot = Path.Combine(Path.GetTempPath(), "gnn-trans-check");
            if (Directory.Exists(tempRoot))
            {
                Directory.Delete(tempRoot, true);
            }

            var packDir = ModLanguage.WriteResourcePack(
                tempRoot,
                "check",
                outcome.Values.Select(pair =>
                {
                    var parts = pair.Key.Split('\u0001');
                    return (Namespace: parts[0], Key: parts[1], Value: pair.Value);
                }));
            var langFiles = Directory.GetFiles(Path.Combine(packDir, "assets"), "zh_cn.json", SearchOption.AllDirectories).Length;
            var hasMeta = File.Exists(Path.Combine(packDir, "pack.mcmeta"));

            LogSmoke($"translation check jar={Path.GetFileName(chosen.JarPath)} total={chosen.Total} zh={chosen.AlreadyTranslated} "
                     + $"pending={chosen.Pending.Count} sampled={sample.Count} translated={outcome.Values.Count} "
                     + $"reused={outcome.Reused} failed={outcome.Failed} langFiles={langFiles} meta={hasMeta} "
                     + $"ms={watch.ElapsedMilliseconds}");
            Directory.Delete(tempRoot, true);
        }
        catch (Exception ex)
        {
            LogSmoke("translation check fail: " + ex.Message);
        }
    }

    private static void LogSmoke(string text)
    {
        try
        {
            AppPaths.EnsureConfigDir();
            File.AppendAllText(
                Path.Combine(AppPaths.LogDir, "smoke.log"),
                $"{DateTime.Now:yyyy-MM-dd HH:mm:ss} {text}{Environment.NewLine}");
        }
        catch (IOException)
        {
            // 日志失败不影响界面。
        }
    }

    /// <summary>自检：走一遍界面真实路径（选 jar → 开始翻译 → 生成资源包 → 清理），结果写 smoke.log。</summary>
    public async Task RunTranslateUiCheckAsync()
    {
        try
        {
            ShowWorkTab(5);
            RefreshMods();
            ModEntry? target = null;
            var pending = 0;
            foreach (var mod in _modItems)
            {
                if (!mod.Path.EndsWith(".jar", StringComparison.OrdinalIgnoreCase) || InstanceRootOf(mod.Path) is null)
                {
                    continue;
                }

                var bundle = ModLanguage.Read(mod.Path);
                if (bundle.Pending.Count is > 0 and <= 25)
                {
                    target = mod;
                    pending = bundle.Pending.Count;
                    break;
                }
            }

            if (target is null)
            {
                LogSmoke("translate ui check skip: no mod with 1-25 pending entries");
                return;
            }

            TransModList.SelectedItem = target;
            var watch = Stopwatch.StartNew();
            await TranslateSelectedAsync();
            LogSmoke($"translate ui check mod={target.Name} pending={pending} ms={watch.ElapsedMilliseconds} result={TransResult.Text.Replace("\n", " | ")}");

            var packDir = Path.Combine(
                InstanceRootOf(target.Path)!,
                "resourcepacks",
                "GNN-ZH-" + SafePackName(Path.GetFileNameWithoutExtension(target.Name)));
            if (Directory.Exists(packDir))
            {
                Directory.Delete(packDir, recursive: true);
            }

            LogSmoke($"translate ui check cleaned={!Directory.Exists(packDir)}");
        }
        catch (Exception ex)
        {
            LogSmoke("translate ui check fail: " + ex.Message);
        }
    }
}
