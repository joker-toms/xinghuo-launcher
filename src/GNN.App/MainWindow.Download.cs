// 星火启动器 · 本体下载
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
    // ── 资源库：本体下载（清单为官方 manifest 快照）─────────────
    public sealed record DownloadVersionVm(string Id, string Type, string TypeLabel, string Date, string Badge);

    private GameVersions.Manifest _manifest = GameVersions.Empty;
    private ManifestResult? _manifestResult;
    private bool _suppressDownload;

    private void InitDownloadUi() => LoadPackagedManifest();

    private void LoadPackagedManifest()
    {
        var path = Path.Combine(AppPaths.BaseDir, "assets", "versions.json");
        _manifest = GameVersions.Load(path);
        _manifestResult = new ManifestResult(_manifest, VersionManifestService.SourceLocalSnapshot, "内置离线快照", "local-snapshot");
        UpdateManifestInfo();
        ApplyDownloadFilter();
    }

    private async Task ReloadManifestAsync()
    {
        var packagedPath = Path.Combine(AppPaths.BaseDir, "assets", "versions.json");
        AppPaths.EnsureConfigDir();

        var requestedSource = SelectedSource();
        try
        {
            _manifestResult = await _services.ManifestService
                .LoadAsync(requestedSource, packagedPath, AppPaths.CacheDir)
                .ConfigureAwait(true);
            _manifest = _manifestResult.Manifest;
        }
        catch (Exception ex)
        {
            var packaged = GameVersions.Load(packagedPath);
            _manifest = packaged;
            _manifestResult = new ManifestResult(
                packaged,
                VersionManifestService.SourceLocalSnapshot,
                $"清单刷新失败，回退内置快照：{ex.Message}",
                requestedSource);
        }

        UpdateManifestInfo();
        ApplyDownloadFilter();
        StatusText.Text = $"版本清单已刷新：{_manifest.Versions.Count} 条 · {ManifestSourceLabel(_manifestResult.Source)}";
    }

    private void UpdateManifestInfo()
    {
        var resolvedSource = _manifestResult?.Source ?? VersionManifestService.SourceLocalSnapshot;
        var requestedSource = _manifestResult?.RequestedSource ?? "local-snapshot";
        DownloadManifestInfo.Text = _manifest.Versions.Count == 0
            ? "清单缺失：assets\\versions.json"
            : $"清单 {_manifest.Versions.Count} 条 · 请求 {RequestedSourceLabel(requestedSource)} · 解析 {ManifestSourceLabel(resolvedSource)} · {_manifest.Generated}";
    }

    private static string RequestedSourceLabel(string requestedSource) => requestedSource switch
    {
        "official" => "官方",
        "bmclapi" => "BMCLAPI",
        "local-snapshot" => "内置快照",
        _ => "自动",
    };

    private static string ManifestSourceLabel(string source) => source switch
    {
        VersionManifestService.SourceOnlineOfficial => "官方在线",
        VersionManifestService.SourceOnlineBmclapi => "BMCLAPI 在线",
        VersionManifestService.SourceCacheOfficial => "官方缓存",
        VersionManifestService.SourceCacheBmclapi => "BMCLAPI 缓存",
        _ => "内置快照",
    };

    private static string ResolveInstallSource(string selectedSource, string? manifestSource) => manifestSource switch
    {
        VersionManifestService.SourceOnlineBmclapi or VersionManifestService.SourceCacheBmclapi => "bmclapi",
        VersionManifestService.SourceOnlineOfficial or VersionManifestService.SourceCacheOfficial => "official",
        _ => selectedSource == "bmclapi" ? "bmclapi" : "official",
    };

    private void ApplyDownloadFilter()
    {
        if (DownloadList is null || _manifest.Versions.Count == 0)
        {
            return;
        }

        _suppressDownload = true;
        var types = new List<string>();
        foreach (var chip in new[] { DownloadChipRelease, DownloadChipSnapshot, DownloadChipOld })
        {
            if (chip?.IsChecked == true)
            {
                types.Add(chip.Tag?.ToString() ?? "");
            }
        }

        if (types.Count == 0)
        {
            types.AddRange(GameVersions.Types);
        }

        var items = GameVersions.Filter(_manifest, types, DownloadSearchBox?.Text);
        var selectedId = (DownloadList.SelectedItem as DownloadVersionVm)?.Id;
        _downloadVersions.Clear();
        foreach (var entry in items)
        {
            var badge = entry.Id == _manifest.LatestRelease ? "最新正式版"
                : entry.Id == _manifest.LatestSnapshot ? "最新快照"
                : "";
            _downloadVersions.Add(new DownloadVersionVm(
                entry.Id, entry.Type, GameVersions.TypeLabel(entry.Type), entry.Date, badge));
        }

        DownloadCountText.Text = items.Count == 0 ? "没有匹配的版本" : $"共 {items.Count} 个版本";
        DownloadSearchHint.Visibility = string.IsNullOrWhiteSpace(DownloadSearchBox?.Text)
            ? Visibility.Visible
            : Visibility.Collapsed;

        if (selectedId is not null)
        {
            DownloadList.SelectedItem = _downloadVersions.FirstOrDefault(v => v.Id == selectedId);
        }

        _suppressDownload = false;
        UpdateInstallSummary();
    }

    private string SelectedLoader() =>
        LoaderPanel.Children.OfType<RadioButton>().FirstOrDefault(r => r.IsChecked == true)?.Tag?.ToString() ?? "无";

    private string SelectedSource() =>
        SourceAuto.IsChecked == true ? "auto"
        : SourceBmclapi.IsChecked == true ? "bmclapi"
        : "official";

    private string SelectedJavaMode() => JavaAuto.IsChecked == true ? "auto" : "ignore";

    private void JavaMode_Checked(object sender, RoutedEventArgs e)
    {
        if (!_ready || JavaHint is null)
        {
            return;
        }

        UpdateJavaHint();
    }

    private void UpdateJavaHint()
    {
        if (JavaHint is null)
        {
            return;
        }

        JavaHint.Foreground = (Brush)Application.Current.Resources["MutedBrush"];
        var vm = DownloadList?.SelectedItem as DownloadVersionVm;
        if (vm is null)
        {
            JavaHint.Text = SelectedJavaMode() == "auto" ? "自动匹配：App 选择本机满足版本要求的 Java，Core 仅提示；自动安装尚未接入" : "忽略：不校验 Java 版本";
            return;
        }

        var required = JavaRules.RequiredMajor(vm.Id, vm.Type, vm.Date);
        if (SelectedJavaMode() == "ignore")
        {
            JavaHint.Text = $"已忽略：不校验 Java（{vm.Id} 需要 Java {required}）";
            return;
        }

        var hit = JavaScanner.Detect(_config.JavaPath).FirstOrDefault(j => JavaRules.Matches(required, j.Major));
        if (hit is null)
        {
            JavaHint.Text = $"需要 Java {required} · 本机无匹配；自动安装尚未接入，启动前需手动安装";
            return;
        }

        JavaHint.Text = $"需要 Java {required} · 本机 {hit.Version} 已匹配";
        JavaHint.Foreground = (Brush)Application.Current.Resources["OkTextBrush"];
    }

    private void UpdateInstallSummary()
    {
        if (DownloadList is null || DownloadPickText is null)
        {
            return;
        }

        var vm = DownloadList.SelectedItem as DownloadVersionVm;
        if (vm is null)
        {
            DownloadPickText.Text = "未选版本";
            InstallPathText.Text = "目录：gnncfg\\instances\\";
            InstallButton.IsEnabled = false;
            LoaderVersionBox.IsEnabled = false;
            InstallHint.Text = "选好版本后可安装原版；加载器选项仍只记录安装意图";
            UpdateJavaHint();
            return;
        }

        var loader = SelectedLoader();
        DownloadPickText.Text = $"已选：{vm.Id} · {vm.TypeLabel} · {vm.Date}";
        InstallNameBox.Text = loader == "无" ? vm.Id : $"{vm.Id} + {loader}";
        LoaderVersionBox.IsEnabled = loader != "无";
        InstallPathText.Text = $"目录：gnncfg\\instances\\{InstallNameBox.Text}";
        InstallButton.IsEnabled = true;
        InstallHint.Text = loader == "无"
            ? $"将安装 {vm.Id} 原版；版本 JSON、库、资源与 SHA-1 校验由安装管线处理"
            : $"将记录 {vm.Id} + {loader}；加载器自动安装仍未接入";
    }

    private void DownloadFilter_Checked(object sender, RoutedEventArgs e) => ApplyDownloadFilter();

    private void DownloadSearch_TextChanged(object sender, TextChangedEventArgs e) => ApplyDownloadFilter();

    private async void DownloadReload_Click(object sender, RoutedEventArgs e) => await ReloadManifestAsync();

    private void DownloadList_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_suppressDownload)
        {
            return;
        }

        UpdateInstallSummary();
        if (DownloadList.SelectedItem is DownloadVersionVm vm)
        {
            StatusText.Text = $"已选版本 {vm.Id}（{vm.TypeLabel}）";
        }
    }

    private void Loader_Checked(object sender, RoutedEventArgs e)
    {
        if (!_ready || InstallNameBox is null)
        {
            return;
        }

        UpdateInstallSummary();
        StatusText.Text = SelectedLoader() == "无"
            ? "安装方式：仅本体"
            : $"安装方式：本体 + {SelectedLoader()}";
    }

    private void InstallName_TextChanged(object sender, TextChangedEventArgs e)
    {
        // 安装名称由选择自动生成，用户改完后直接参与落盘命名
    }

    private void Install_Click(object sender, RoutedEventArgs e)
    {
        if (_installing)
        {
            _installCts?.Cancel();
            InstallHint.Text = "正在取消安装…";
            return;
        }

        var vm = DownloadList.SelectedItem as DownloadVersionVm;
        if (vm is null)
        {
            InstallHint.Text = "先在左边选一个版本";
            return;
        }

        var loader = SelectedLoader();
        var requestedSource = SelectedSource();
        var resolvedSource = ResolveInstallSource(requestedSource, _manifestResult?.Source);
        var javaMode = SelectedJavaMode();
        var javaRequired = JavaRules.RequiredMajor(vm.Id, vm.Type, vm.Date);
        var javaHit = javaMode == "auto"
            ? JavaScanner.Detect(_config.JavaPath).FirstOrDefault(j => JavaRules.Matches(javaRequired, j.Major))
            : null;
        if (javaHit is not null)
        {
            JavaPathBox.Text = javaHit.Path;
            SaveConfig(silent: true);
        }

        var name = InstallNameBox.Text.Trim();
        if (name.Length == 0)
        {
            name = vm.Id;
        }

        if (!InstanceNames.IsValidUserInstanceName(name, out var invalidNameReason))
        {
            InstallHint.Text = $"安装名称不合法：{invalidNameReason}";
            StatusText.Text = "未开始安装：实例名不合法";
            StatusChipText.Text = "名称无效";
            return;
        }

        AppPaths.EnsureConfigDir();
        File.AppendAllText(
            Path.Combine(AppPaths.LogDir, "install.log"),
            $"{DateTime.Now:yyyy-MM-dd HH:mm:ss} install requested version={vm.Id} type={vm.Type} loader={loader} loaderVersion={LoaderVersionBox.Text} requestedSource={requestedSource} resolvedSource={resolvedSource} javaMode={javaMode} javaReq={javaRequired} javaFound={(javaHit is null ? "none" : javaHit.Version)} javaPath={(javaHit?.Path ?? "")} name={name} dir=gnncfg\\instances\\{name}{Environment.NewLine}");

        if (loader != "无")
        {
            if (loader != "Forge")
            {
                InstallHint.Text = $"加载器 {loader} 自动安装本轮只接入 Forge：本次仅记录安装意图，不修改已安装实例";
                StatusText.Text = $"安装请求已记录：{name}（{vm.Id} + {loader}）";
                StatusChipText.Text = "安装请求已记录";
                RefreshLogs();
                return;
            }

            _installing = true;
            _installCts = new CancellationTokenSource();
            InstallButton.Content = "取消安装";
            InstallButton.IsEnabled = true;
            InstallHint.Text = "准备安装：原版本体 + Forge（缺 Java 时自动下载私有运行时）…";
            StatusText.Text = "安装进行中";
            StatusChipText.Text = "安装中";
            _ = InstallForgeAsync(vm, name, resolvedSource, javaMode, javaHit?.Path, _installCts.Token);
            RefreshLogs();
            return;
        }

        _installing = true;
        _installCts = new CancellationTokenSource();
        InstallButton.Content = "取消安装";
        InstallButton.IsEnabled = true;
        InstallHint.Text = "正在连接在线版本清单，准备原版安装…";
        StatusText.Text = "安装进行中";
        StatusChipText.Text = "安装中";
        _ = InstallVanillaAsync(vm, name, resolvedSource, _installCts.Token);
        RefreshLogs();
    }

    private async Task InstallVanillaAsync(DownloadVersionVm vm, string name, string source, CancellationToken cancellationToken)
    {
        var logPath = Path.Combine(AppPaths.LogDir, "install.log");
        try
        {
            var instanceDir = Path.Combine(AppPaths.ConfigDir, "instances", InstanceNames.Sanitize(name));
            InstallHint.Text = "正在获取版本 JSON 与下载清单…";

            var progress = new Progress<(string Message, int Done, int Total)>(report =>
            {
                InstallHint.Text = $"{report.Message}：{report.Done}/{report.Total}";
            });
            var report = await _services.Installation.InstallAsync(
                new InstallRequest(vm.Id, instanceDir, name, source, "原版", ""),
                progress,
                cancellationToken);

            var registered = _services.InstanceWorkspace.RegisterInstalledInstance(report);
            InstallHint.Text = $"安装完成：{report.VersionId}，新增 {report.DownloadedCount} 项，跳过 {report.SkippedCount} 项";
            StatusText.Text = $"实例已安装：{registered.Name}";
            StatusChipText.Text = "原版安装完成";
            RefreshVersions();
            var match = _versions.FirstOrDefault(version =>
                version.Descriptor is not null &&
                version.Descriptor.Name.Equals(registered.Name, StringComparison.OrdinalIgnoreCase));
            if (match is not null)
            {
                VersionsList.SelectedItem = match;
            }

            File.AppendAllText(logPath, $"{DateTime.Now:yyyy-MM-dd HH:mm:ss} install finished instance={instanceDir} version={report.VersionId} downloaded={report.DownloadedCount} skipped={report.SkippedCount} registered={registered.Name}{Environment.NewLine}");
        }
        catch (OperationCanceledException)
        {
            InstallHint.Text = "安装已取消；本次新建的安装文件已回滚";
            StatusText.Text = "安装已取消";
            StatusChipText.Text = "已取消";
            File.AppendAllText(logPath, $"{DateTime.Now:yyyy-MM-dd HH:mm:ss} install canceled version={vm.Id} name={name}{Environment.NewLine}");
        }
        catch (Exception ex)
        {
            InstallHint.Text = "安装失败：" + ex.Message;
            StatusText.Text = "安装失败；本次新建文件已回滚，未覆盖已安装实例";
            StatusChipText.Text = "安装失败";
            File.AppendAllText(logPath, $"{DateTime.Now:yyyy-MM-dd HH:mm:ss} install failed version={vm.Id} name={name} error={ex.Message}{Environment.NewLine}");
        }
        finally
        {
            _installing = false;
            _installCts?.Dispose();
            _installCts = null;
            InstallButton.Content = "开始安装";
            InstallButton.IsEnabled = true;
            RefreshLogs();
        }
    }

    /// <summary>Forge 安装：先装原版本体，再按需下载私有 Java 并跑 Forge 官方安装器，成功后把实例描述改成加载器版本。</summary>
    private async Task InstallForgeAsync(
        DownloadVersionVm vm,
        string name,
        string source,
        string javaMode,
        string? detectedJava,
        CancellationToken cancellationToken)
    {
        var logPath = Path.Combine(AppPaths.LogDir, "install.log");
        try
        {
            var instanceDir = Path.Combine(AppPaths.ConfigDir, "instances", InstanceNames.Sanitize(name));
            var progress = new Progress<(string Message, int Done, int Total)>(report =>
            {
                InstallHint.Text = $"{report.Message}：{report.Done}/{report.Total}";
            });
            var javaProgress = new Progress<string>(message => InstallHint.Text = message);

            InstallHint.Text = "安装原版本体…";
            var report = await _services.Installation.InstallAsync(
                new InstallRequest(vm.Id, instanceDir, name, source, "原版", ""),
                progress,
                cancellationToken);

            InstallHint.Text = $"原版就绪：{report.VersionId}，开始安装 Forge…";
            var required = JavaRules.RequiredMajor(vm.Id, vm.Type, vm.Date);
            var provision = await _services.LoaderProvisioning.InstallForgeAsync(
                new LoaderProvisionRequest(
                    vm.Id,
                    instanceDir,
                    "Forge",
                    required,
                    javaMode == "auto" ? detectedJava : null,
                    javaMode == "auto"),
                javaProgress,
                cancellationToken);

            var descriptor = InstanceDescriptor.Load(instanceDir);
            var registered = descriptor is not null ? _services.InstanceWorkspace.Import(descriptor) : null;
            InstallHint.Text =
                $"安装完成：{provision.TargetVersionId}，Java {(provision.JavaDownloaded ? "已下载私有运行时" : "复用已有运行时")}；原版新增 {report.DownloadedCount} 项";
            StatusText.Text = registered is null
                ? $"Forge 已安装：{provision.TargetVersionId}"
                : $"实例已安装：{registered.Name}（Forge {provision.LoaderVersion}）";
            StatusChipText.Text = "Forge 安装完成";
            RefreshVersions();
            if (registered is not null)
            {
                var match = _versions.FirstOrDefault(version =>
                    version.Descriptor is not null &&
                    version.Descriptor.Name.Equals(registered.Name, StringComparison.OrdinalIgnoreCase));
                if (match is not null)
                {
                    VersionsList.SelectedItem = match;
                }
            }

            File.AppendAllText(
                logPath,
                $"{DateTime.Now:yyyy-MM-dd HH:mm:ss} forge install finished instance={instanceDir} base={report.VersionId} forge={provision.LoaderVersion} target={provision.TargetVersionId} java={provision.JavaExe} javaDownloaded={provision.JavaDownloaded} versionJson={provision.VersionJsonPath}{Environment.NewLine}");
        }
        catch (OperationCanceledException)
        {
            InstallHint.Text = "安装已取消；原版本体保留，Forge 未完成";
            StatusText.Text = "安装已取消";
            StatusChipText.Text = "已取消";
            File.AppendAllText(logPath, $"{DateTime.Now:yyyy-MM-dd HH:mm:ss} forge install canceled version={vm.Id} name={name}{Environment.NewLine}");
        }
        catch (Exception ex)
        {
            InstallHint.Text = "Forge 安装失败：" + ex.Message;
            StatusText.Text = "安装失败；原版本体可用，加载器未装上";
            StatusChipText.Text = "安装失败";
            File.AppendAllText(logPath, $"{DateTime.Now:yyyy-MM-dd HH:mm:ss} forge install failed version={vm.Id} name={name} error={ex.Message}{Environment.NewLine}");
        }
        finally
        {
            _installing = false;
            _installCts?.Dispose();
            _installCts = null;
            InstallButton.Content = "开始安装";
            InstallButton.IsEnabled = true;
            RefreshLogs();
        }
    }

    /// <summary>自检：拉清单、切筛选、选版本、挑加载器，核对安装意图真的落进 install.log。</summary>
    public string SelfCheckDownload()
    {
        var problems = new List<string>();
        try
        {
            NavigateTo(2);
            LibGame.IsChecked = true;
            if (LibDownloadPane.Visibility != Visibility.Visible)
            {
                problems.Add("本体下载页没显示");
            }

            if (_manifest.Versions.Count == 0)
            {
                problems.Add("版本清单为空");
            }

            if (_downloadVersions.Count == 0)
            {
                problems.Add("正式版列表为空");
            }

            DownloadChipSnapshot.IsChecked = true;
            ApplyDownloadFilter();
            if (!_downloadVersions.Any(v => v.Type == "snapshot"))
            {
                problems.Add("勾选快照后仍没有快照条目");
            }

            DownloadChipSnapshot.IsChecked = false;
            ApplyDownloadFilter();
            DownloadList.SelectedIndex = 0;
            if (DownloadList.SelectedItem is not DownloadVersionVm vm)
            {
                problems.Add("选不中任何版本");
                return "fail: " + string.Join(" / ", problems);
            }

            var fabric = LoaderPanel.Children.OfType<RadioButton>().FirstOrDefault(r => r.Tag?.ToString() == "Fabric");
            if (fabric is null)
            {
                problems.Add("找不到 Fabric 加载器按钮");
            }
            else
            {
                fabric.IsChecked = true;
            }

            if (!InstallNameBox.Text.Contains("Fabric"))
            {
                problems.Add($"安装名称未带加载器：{InstallNameBox.Text}");
            }

            if (!InstallButton.IsEnabled)
            {
                problems.Add("选好版本后安装按钮仍禁用");
            }

            if (!SourceAuto.IsChecked.GetValueOrDefault())
            {
                problems.Add("下载源默认不是自动选择");
            }

            SourceOfficial.IsChecked = true;
            if (SelectedSource() != "official")
            {
                problems.Add($"切官方源后取值={SelectedSource()}");
            }

            SourceBmclapi.IsChecked = true;
            if (SelectedSource() != "bmclapi")
            {
                problems.Add($"切 BMCLAPI 后取值={SelectedSource()}");
            }

            SourceAuto.IsChecked = true;
            if (SelectedSource() != "auto")
            {
                problems.Add($"切回自动选择后取值={SelectedSource()}");
            }

            if (!JavaAuto.IsChecked.GetValueOrDefault())
            {
                problems.Add("Java 默认不是自动匹配");
            }

            if (JavaHint.Text.Length == 0 || !JavaHint.Text.Contains("Java", StringComparison.Ordinal))
            {
                problems.Add($"Java 提示没带版本要求：{JavaHint.Text}");
            }

            JavaIgnore.IsChecked = true;
            if (!JavaHint.Text.Contains("忽略", StringComparison.Ordinal))
            {
                problems.Add($"切忽略后提示未更新：{JavaHint.Text}");
            }

            JavaAuto.IsChecked = true;
            if (!JavaHint.Text.Contains("Java", StringComparison.Ordinal))
            {
                problems.Add($"切回自动匹配后提示未更新：{JavaHint.Text}");
            }

            Install_Click(this, new RoutedEventArgs());
            var log = Path.Combine(AppPaths.LogDir, "install.log");
            if (!File.Exists(log) || !File.ReadAllText(log).Contains(vm.Id))
            {
                problems.Add("install.log 没记录到所选版本");
            }
            if (!File.Exists(log) || !File.ReadAllText(log).Contains("requestedSource=auto"))
            {
                problems.Add("install.log 没有记录用户原始选择源 auto");
            }
            if (!File.Exists(log) || !File.ReadAllText(log).Contains("resolvedSource=official"))
            {
                problems.Add("install.log 没有把解析后源与原始选择源分开记录");
            }
            if (!File.Exists(log) || !File.ReadAllText(log).Contains("javaMode=auto"))
            {
                problems.Add("install.log 的 Java 模式不是自动匹配");
            }
            if (!File.Exists(log) || !File.ReadAllText(log).Contains("javaReq=21"))
            {
                problems.Add("install.log 记录的 Java 要求不对");
            }
            if (!SourceAuto.IsChecked.GetValueOrDefault())
            {
                problems.Add("下载源不是自动选择");
            }
        }
        catch (Exception ex)
        {
            problems.Add($"{ex.GetType().Name}: {ex.Message}");
        }

        return problems.Count == 0 ? "ok" : "fail: " + string.Join(" / ", problems);
    }
}
