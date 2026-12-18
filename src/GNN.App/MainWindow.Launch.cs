// 星火启动器 · 版本列表、启动流程、退出弹窗与启动页副栏目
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
    // ── 版本列表 ─────────────────────────────────────────────────
    private void RefreshVersions_Click(object sender, RoutedEventArgs e) => RefreshVersions();

    private void ImportPcl_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new OpenFolderDialog
        {
            Title = "选择 PCL 的 .minecraft 目录",
            Multiselect = false,
        };

        if (dialog.ShowDialog(this) == true)
        {
            ImportPclFolder(dialog.FolderName);
        }
    }

    /// <summary>供按钮和隐藏窗口自检共用；只登记路径，不复制游戏文件。</summary>
    public int ImportPclFolder(string selectedPath)
    {
        try
        {
            var summary = _services.InstanceWorkspace.ImportFolder(selectedPath);
            if (summary.Imported.Count == 0)
            {
                StatusText.Text = "没有找到可导入的版本";
                StatusChipText.Text = "未导入";
                LaunchHint.Text = summary.Failures.Count > 0
                    ? "扫描失败：" + string.Join(" / ", summary.Failures.Take(2))
                    : "该目录下没有 versions 或版本 JSON";
                return 0;
            }

            var imported = summary.Imported;
            var failures = summary.Failures;

            RefreshVersions();
            var last = imported.LastOrDefault();
            if (last is not null)
            {
                var vm = _versions.FirstOrDefault(v =>
                    v.Descriptor is not null
                    && v.Descriptor.VersionId.Equals(last.VersionId, StringComparison.OrdinalIgnoreCase)
                    && v.Descriptor.MinecraftDir.Equals(last.MinecraftDir, StringComparison.OrdinalIgnoreCase));
                if (vm is not null)
                {
                    VersionsList.SelectedItem = vm;
                }
            }

            StatusText.Text = $"已导入 {imported.Count} 个 PCL 实例（{summary.MinecraftDir}）";
            StatusChipText.Text = "PCL 实例已导入";
            LaunchHint.Text = failures.Count > 0
                ? $"导入完成，{failures.Count} 个版本跳过：{failures[0]}"
                : $"已导入 {imported.Count} 个版本；选中后可直接真实启动。";
            return imported.Count;
        }
        catch (Exception ex)
        {
            StatusText.Text = $"导入失败：{ex.Message}";
            StatusChipText.Text = "导入失败";
            return 0;
        }
    }

    private void RefreshVersions()
    {
        var previous = GetSelectedVersion()?.Name ?? _config.LastVersion;
        _versions.Clear();

        foreach (var descriptor in _services.InstanceWorkspace.LoadAll()
                     .OrderBy(d => d.Name, StringComparer.OrdinalIgnoreCase))
        {
            var loader = string.IsNullOrWhiteSpace(descriptor.LoaderVersion)
                ? descriptor.Loader
                : $"{descriptor.Loader} {descriptor.LoaderVersion}";
            var mods = descriptor.ModCount > 0 ? $"{descriptor.ModCount} 个 mods" : "无 mods";
            var sourceLabel = descriptor.Kind == "managed" ? "GNN 安装" : "PCL 导入";
            var statusSuffix = string.Equals(descriptor.Status, InstanceDescriptor.StatusReady, StringComparison.OrdinalIgnoreCase)
                ? ""
                : " · 不可启动";
            var meta = $"MC {descriptor.MinecraftVersion} · {loader} · {mods} · {sourceLabel}{statusSuffix}";
            _versions.Add(new VersionVm(
                descriptor.Name,
                meta,
                loader,
                descriptor.ResolvedGameDir,
                descriptor));
        }

        var instancesDir = System.IO.Path.Combine(AppPaths.ConfigDir, "instances");
        if (Directory.Exists(instancesDir))
        {
            foreach (var dir in Directory.GetDirectories(instancesDir))
            {
                if (InstanceDescriptor.Load(dir) is not null)
                {
                    continue;
                }

                var info = new DirectoryInfo(dir);
                var hasDescriptorFile = File.Exists(System.IO.Path.Combine(dir, "instance.json"));
                var mods = Directory.Exists(System.IO.Path.Combine(dir, "mods"));
                _versions.Add(new VersionVm(
                    info.Name,
                    // 有 instance.json 却解析不出来时要把这一行显示出来，不能让它悄悄从列表里消失。
                    hasDescriptorFile
                        ? "instance.json 无法解析 · 不可启动"
                        : $"{info.LastWriteTime:yyyy-MM-dd} · {(mods ? "含 mods" : "无 mods")}",
                    hasDescriptorFile ? "未知" : mods ? "模组" : "原版",
                    dir));
            }
        }

        VersionsList.ItemsSource = null;
        VersionsList.ItemsSource = _versions;
        VersionCountText.Text = $"{_versions.Count} 个";
        VersionsEmpty.Visibility = _versions.Count == 0 ? Visibility.Visible : Visibility.Collapsed;

        var match = _versions.FirstOrDefault(v => v.Name == previous);
        if (match is not null)
        {
            VersionsList.SelectedItem = match;
        }
        else if (_versions.Count > 0)
        {
            VersionsList.SelectedIndex = 0;
        }

        UpdateLaunchState();
        NavVersionText.Text = $"版本：{GetSelectedVersion()?.Name ?? "未选择"}";
    }

    private void Versions_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        UpdateLaunchState();
        NavVersionText.Text = $"版本：{GetSelectedVersion()?.Name ?? "未选择"}";
        if (_ready)
        {
            SaveConfig(silent: true);
        }
    }

    private VersionVm? GetSelectedVersion() => VersionsList.SelectedItem as VersionVm;

    private void ExportPack_Click(object sender, RoutedEventArgs e)
    {
        var version = GetSelectedVersion();
        if (version is null)
        {
            StatusText.Text = "先在左侧选一个实例，再导出整合包";
            return;
        }

        if (!Directory.Exists(version.Path))
        {
            StatusText.Text = $"实例目录不存在：{version.Path}";
            return;
        }

        var dialog = new ExportDialog(version) { Owner = this };
        if (dialog.ShowDialog() == true && dialog.Result is { } result)
        {
            RecordExport(version, result);
            StatusText.Text = $"整合包已导出：{result.Files} 个文件 · {result.ZipPath}";
            StatusChipText.Text = "整合包已导出";
            SaveHint.Text = $"已导出 {result.Files} 个文件，可把 zip 发给别人";
        }
    }

    /// <summary>导出落盘记录：zip 路径、文件数、包含项都写进 logs\export.log。</summary>
    private void RecordExport(VersionVm version, ExportResult result)
    {
        AppPaths.EnsureConfigDir();
        File.AppendAllText(
            Path.Combine(AppPaths.LogDir, "export.log"),
            $"{DateTime.Now:yyyy-MM-dd HH:mm:ss} export instance={version.Name} loader={version.Loader} zip={result.ZipPath} files={result.Files} bytes={result.Bytes} dirs={string.Join("+", result.IncludedDirs)}{Environment.NewLine}");
    }

    /// <summary>把导出对话框渲染成 PNG（隐藏窗口，用于交付核验，不弹到用户桌面）。</summary>
    public bool ShowExportDialogShot(string target)
    {
        var version = _versions.FirstOrDefault(v => v.Name == "ExportCheck") ?? _versions.FirstOrDefault();
        if (version is null)
        {
            return false;
        }

        var dialog = new ExportDialog(version)
        {
            WindowStartupLocation = WindowStartupLocation.Manual,
            Left = -8000,
            Top = 0,
            ShowInTaskbar = false,
        };
        dialog.Show();
        dialog.UpdateLayout();
        App.CaptureWindow(dialog, target);
        dialog.Close();
        return true;
    }

    /// <summary>自检：造一个测试实例，验证导出按钮可用、zip 内容齐全、export.log 有记录。</summary>
    public string SelfCheckExport()
    {
        var problems = new List<string>();
        var inst = Path.Combine(AppPaths.ConfigDir, "instances", "ExportCheck");
        try
        {
            Directory.CreateDirectory(Path.Combine(inst, "mods"));
            Directory.CreateDirectory(Path.Combine(inst, "config"));
            Directory.CreateDirectory(Path.Combine(inst, "saves"));
            File.WriteAllText(Path.Combine(inst, "mods", "demo.jar"), "demo-mod");
            File.WriteAllText(Path.Combine(inst, "config", "demo.txt"), "demo-config");
            File.WriteAllText(Path.Combine(inst, "saves", "world.dat"), "demo-save");
            File.WriteAllText(Path.Combine(inst, "options.txt"), "lang:zh_CN");

            RefreshVersions();
            var vm = _versions.FirstOrDefault(v => v.Name == "ExportCheck");
            if (vm is null)
            {
                problems.Add("测试实例没被版本列表识别");
                return "fail: " + string.Join(" / ", problems);
            }

            VersionsList.SelectedItem = vm;
            if (ExportPackButton is null || !ExportPackButton.IsEnabled)
            {
                problems.Add("选中实例后导出按钮仍禁用");
            }

            var zip = Path.Combine(AppPaths.LogDir, "exportcheck.zip");
            var result = ModpackExporter.Export(inst, zip, vm.Name, ExportOptions.Default, vm.Loader);
            RecordExport(vm, result);
            if (!File.Exists(zip))
            {
                problems.Add("zip 没有生成");
            }
            else
            {
                using var archive = System.IO.Compression.ZipFile.OpenRead(zip);
                var names = archive.Entries.Select(x => x.FullName).ToHashSet();
                if (!names.Contains("mods/demo.jar"))
                {
                    problems.Add("zip 里缺 mods");
                }

                if (!names.Contains("config/demo.txt"))
                {
                    problems.Add("zip 里缺 config");
                }

                if (!names.Contains("options.txt"))
                {
                    problems.Add("zip 里缺根文件");
                }

                if (!names.Contains("gnn-pack.json"))
                {
                    problems.Add("zip 里缺 gnn-pack.json");
                }

                if (names.Contains("saves/world.dat"))
                {
                    problems.Add("默认导出不应带存档");
                }
            }

            var log = Path.Combine(AppPaths.LogDir, "export.log");
            if (!File.Exists(log) || !File.ReadAllText(log).Contains("instance=ExportCheck"))
            {
                problems.Add("export.log 没记录本次导出");
            }

            File.Delete(zip);
        }
        catch (Exception ex)
        {
            problems.Add($"{ex.GetType().Name}: {ex.Message}");
        }
        finally
        {
            // 自检造的假实例必须自己收干净：留在 gnncfg/instances 下会变成一条“不可启动”的孤儿行，
            // 让「已安装版本」计数虚高，还会被上次选择记住、把真正的实例挤掉。
            TryDeleteDirectory(inst);
            RefreshVersions();
        }

        return problems.Count == 0 ? "ok" : "fail: " + string.Join(" / ", problems);
    }

    private static void TryDeleteDirectory(string dir)
    {
        try
        {
            if (Directory.Exists(dir))
            {
                Directory.Delete(dir, recursive: true);
            }
        }
        catch (IOException)
        {
            // 目录被占用时保留现场，由下一次刷新按孤儿行展示，不阻断自检结论。
        }
        catch (UnauthorizedAccessException)
        {
            // 同上。
        }
    }

    private void UpdateLaunchState()
    {
        if (VersionsList is null || LaunchButton is null)
        {
            return;
        }

        var selected = GetSelectedVersion();
        var hasVersion = selected is not null;
        var canLaunch = selected?.Descriptor is not null;
        var busy = _activeSession is not null;
        var javaReady = !string.IsNullOrWhiteSpace(_config.JavaPath) && File.Exists(_config.JavaPath);

        LaunchButton.IsEnabled = canLaunch && !busy;
        LaunchButton.Content = busy ? "游戏运行中" : "启动游戏";
        if (ExportPackButton is not null)
        {
            ExportPackButton.IsEnabled = hasVersion && !busy;
        }

        if (VerifyInstanceButton is not null)
        {
            VerifyInstanceButton.IsEnabled = canLaunch && !busy;
        }

        UpdateLaunchLink(hasVersion);
        LaunchHint.Text = busy
            ? $"游戏运行中：{selected?.Name}"
            : canLaunch
                ? javaReady
                    ? $"{selected!.Name} · 真实启动已接入；离线账户与当前内存/Java 设置生效。"
                    : $"{selected!.Name} · 还没指定 Java：点「自动检测」或手动填 java.exe 完整路径后再启动。"
                : hasVersion
                    ? "这个实例缺少可启动描述；点「导入 PCL 实例」登记 .minecraft 目录后才能启动。"
                    : "暂无实例：先导入 PCL 的 .minecraft 目录。";
    }

    private void UpdateLaunchLink(bool hasVersion) =>
        GoLibraryLink.Visibility = hasVersion ? Visibility.Collapsed : Visibility.Visible;

    /// <summary>无版本时的快捷入口：切到资源库，用户自己挑版本/材质包。</summary>
    private void GoLibrary_Click(object sender, RoutedEventArgs e)
    {
        NavigateTo(2);
        StatusText.Text = "已切到资源库：挑好版本或材质包，再回启动页";
    }

    /// <summary>自检：无版本时链接可见，点击后确实切到资源库。</summary>
    public string SelfCheckLaunchLink()
    {
        var problems = new List<string>();
        var previous = VersionsList.SelectedItem;
        try
        {
            // 固定造出「无版本」场景，避免本机已选实例导致自检结果随环境漂移。
            VersionsList.SelectedItem = null;
            UpdateLaunchState();
            if (GoLibraryLink.Visibility != Visibility.Visible)
            {
                problems.Add("无版本时「去资源库」不可见");
            }

            if (!GoLibraryLink.IsEnabled)
            {
                problems.Add("「去资源库」被禁用");
            }

            GoLibrary_Click(this, new RoutedEventArgs());
            if (!NavLibrary.IsChecked.GetValueOrDefault())
            {
                problems.Add("点击后资源库导航未选中");
            }

            if (NavLaunch.IsChecked.GetValueOrDefault())
            {
                problems.Add("点击后启动导航仍选中");
            }
        }
        catch (Exception ex)
        {
            problems.Add($"{ex.GetType().Name}: {ex.Message}");
        }
        finally
        {
            VersionsList.SelectedItem = previous;
            UpdateLaunchState();
        }

        return problems.Count == 0 ? "ok" : "fail: " + string.Join(" / ", problems);
    }

    /// <summary>自检：资料导航中出现 MCNav 入口，且地址、按钮文案正确。</summary>
    public string SelfCheckSites()
    {
        var problems = new List<string>();
        try
        {
            ShowWorkTab(7);
            if (WorkSitesPane.Visibility != Visibility.Visible)
            {
                problems.Add("资料导航页未显示");
            }

            if (!McNavSiteButton.IsVisible)
            {
                problems.Add("MCNav 入口不可见");
            }

            if ((McNavSiteButton.Tag as string) != "https://www.mcnav.net/")
            {
                problems.Add("MCNav 地址不正确");
            }

            if (McNavSiteButton.Content?.ToString() != "打开导航")
            {
                problems.Add("MCNav 按钮文案不正确");
            }
        }
        catch (Exception ex)
        {
            problems.Add($"{ex.GetType().Name}: {ex.Message}");
        }

        return problems.Count == 0 ? "ok" : "fail: " + string.Join(" / ", problems);
    }

    public LaunchSession? ActiveSession => _activeSession;

    public bool SelectVersionForCheck(string versionId)
    {
        var vm = _versions.FirstOrDefault(v =>
            v.Descriptor?.VersionId.Equals(versionId, StringComparison.OrdinalIgnoreCase) == true
            || v.Name.Equals(versionId, StringComparison.OrdinalIgnoreCase));
        if (vm is null)
        {
            return false;
        }

        VersionsList.SelectedItem = vm;
        UpdateLaunchState();
        return true;
    }

    public void SetJavaForCheck(string javaPath)
    {
        _config = _config with { JavaPath = javaPath };
        JavaPathBox.Text = javaPath;
        SaveConfig(silent: true);
        UpdateLaunchState();
    }

    private async void VerifyInstance_Click(object sender, RoutedEventArgs e)
    {
        var version = GetSelectedVersion();
        if (version?.Descriptor is null)
        {
            LaunchHint.Text = "先选择一个已登记实例，再做完整性校验。";
            return;
        }

        if (_activeSession is not null)
        {
            LaunchHint.Text = "游戏运行中：退出后再校验实例完整性。";
            return;
        }

        VerifyInstanceButton.IsEnabled = false;
        LaunchHint.Text = "正在校验实例清单、文件大小与 SHA-1…";
        StatusText.Text = "完整性校验进行中";
        StatusChipText.Text = "校验中";
        RefreshLogs();

        try
        {
            var report = await InstanceManifestService.VerifyAsync(version.Descriptor.MinecraftDir);
            if (report.IsValid)
            {
                LaunchHint.Text = $"完整性通过：{report.FileCount} 个受管文件，缺失/变更/意外均为 0。";
                LaunchLogLine.Text = "安装清单与当前文件集一致";
                StatusText.Text = $"实例完整性通过：{version.Name}";
                StatusChipText.Text = "校验通过";
            }
            else
            {
                LaunchHint.Text = $"完整性未通过：缺少 {report.MissingCount}，变更 {report.ChangedCount}，意外 {report.UnexpectedCount}。";
                LaunchLogLine.Text = report.Issues.FirstOrDefault() ?? "安装清单与当前文件集不一致";
                StatusText.Text = $"实例完整性异常：{version.Name}";
                StatusChipText.Text = "校验异常";
            }
        }
        catch (Exception ex)
        {
            LaunchHint.Text = "完整性校验失败：" + ex.Message;
            StatusText.Text = "完整性校验失败";
            StatusChipText.Text = "校验失败";
        }
        finally
        {
            VerifyInstanceButton.IsEnabled = true;
            RefreshLogs();
        }
    }

    public void StartSelectedForCheck() => Launch_Click(LaunchButton, new RoutedEventArgs());

    private async void Launch_Click(object sender, RoutedEventArgs e)
    {
        if (_activeSession is not null || _launching)
        {
            return;
        }

        SaveConfig(silent: true);
        var version = GetSelectedVersion();
        if (version?.Descriptor is null)
        {
            LaunchHint.Text = "先导入 PCL 的 .minecraft 目录，选中实例后再启动。";
            return;
        }

        if (string.IsNullOrWhiteSpace(_config.JavaPath) || !File.Exists(_config.JavaPath))
        {
            LaunchHint.Text = "还没有可用的 Java：先点「自动检测」或手动指定";
            StatusText.Text = "启动被拦下：Java 未就绪";
            StatusChipText.Text = "Java 未就绪";
            return;
        }

        // 从这里到 _activeSession 建立之前都在 await 网络：先进重入保护并禁用按钮，
        // 防止双击触发两次刷新（刷新令牌会轮换）或拉起两个游戏进程。
        _launching = true;
        LaunchButton.IsEnabled = false;
        LaunchButton.Content = "启动中…";
        LaunchPlan plan;
        LaunchSession session;
        try
        {
            try
            {
                await RefreshMicrosoftAccountAsync();
            }
            catch (Exception ex)
            {
                StatusText.Text = "正版令牌刷新失败";
                StatusChipText.Text = "启动失败";
                // 先刷新界面状态再写提示：UpdateLaunchState 会重写 LaunchHint，顺序反了原因就被冲掉。
                UpdateLaunchState();
                LaunchHint.Text = $"无法自动续期正版登录：{ex.Message}";
                return;
            }

            LaunchHint.Text = "正在解析版本链、libraries 与 natives…";
            LaunchLogLine.Text = "";
            StatusText.Text = $"正在启动 {version.Name}";
            StatusChipText.Text = "启动中";

            var started = _services.Launch.Start(version.Descriptor, _config, _config.JavaPath);
            plan = started.Plan;
            session = started.Session;
        }
        catch (LaunchValidationException ex)
        {
            StatusText.Text = "启动前置检查失败";
            StatusChipText.Text = "启动失败";
            UpdateLaunchState();
            LaunchHint.Text = ex.Message;
            LaunchLogLine.Text = ex.Details.Count > 0 ? "缺：" + string.Join(" / ", ex.Details) : "";
            return;
        }
        catch (Exception ex)
        {
            StatusText.Text = "启动 Java 失败";
            StatusChipText.Text = "启动失败";
            UpdateLaunchState();
            LaunchHint.Text = $"启动 Java 失败：{ex.Message}";
            return;
        }
        finally
        {
            _launching = false;
        }

        _activeSession = session;
        LaunchButton.Content = "游戏运行中";
        LaunchHint.Text = $"{version.Name} · 已拉起 Java，等待主菜单…";
        StatusText.Text = $"游戏启动中 · 日志 {Path.GetFileName(plan.LauncherLogPath)}";
        StatusChipText.Text = "启动中";

        session.LogLine += line => Dispatcher.BeginInvoke(new Action(() => UpdateLaunchLog(line)));
        UpdateLaunchState();

        var menu = await session.MainMenuTask;
        if (menu)
        {
            LaunchHint.Text = $"{version.Name} · 已进入主菜单";
            StatusText.Text = "已进入主菜单";
            StatusChipText.Text = "已进入主菜单";
            LaunchLogLine.Text = "主菜单已就绪";
        }

        var exitCode = await session.ExitTask;
        _activeSession = null;
        var crashReport = session.CrashReportPath;
        var launcherLog = plan.LauncherLogPath;
        session.Dispose();
        UpdateLaunchState();

        var diagnosis = GameExitDiagnosis.Evaluate(menu, exitCode, crashReport, launcherLog);
        if (!diagnosis.IsAbnormal)
        {
            LaunchHint.Text = $"{version.Name} · 游戏已退出";
            StatusText.Text = "游戏已退出";
            StatusChipText.Text = diagnosis.StatusChip;
            return;
        }

        LaunchHint.Text = diagnosis.CrashReportPath is not null
            ? $"{diagnosis.Title}：{Path.GetFileName(diagnosis.CrashReportPath)}"
            : $"{diagnosis.Title}（exit={exitCode}）";
        LaunchLogLine.Text = diagnosis.CrashReportPath ?? "可到工作台崩溃分析查看日志";
        StatusText.Text = diagnosis.Title;
        StatusChipText.Text = diagnosis.StatusChip;

        ShowGameExitDialog(diagnosis, version.Name, launcherLog);
    }

    /// <summary>异常退出确认窗：确认 / 导入工作台自动分析 / 导出，三条出路都不阻断后续手动操作。</summary>
    private void ShowGameExitDialog(GameExitDiagnosis diagnosis, string instanceName, string? launcherLog)
    {
        var dialog = new GameExitDialog(diagnosis, instanceName) { Owner = this };
        dialog.ShowDialog();
        switch (dialog.Choice)
        {
            case GameExitChoice.Analyze:
                AnalyzeGameExit(diagnosis);
                break;
            case GameExitChoice.Export:
                ExportGameExit(diagnosis, instanceName, launcherLog);
                break;
        }
    }

    private void AnalyzeGameExit(GameExitDiagnosis diagnosis)
    {
        // 崩溃报告比普通日志更集中，优先分析它；没有报告再看游戏日志。
        var path = diagnosis.CrashReportPath ?? diagnosis.GameLogPath;
        if (path is null || !File.Exists(path))
        {
            LaunchHint.Text = "没有找到可分析的日志或崩溃报告";
            return;
        }

        NavWorkbench.IsChecked = true;
        WorkTabCrash.IsChecked = true;
        LoadFile(path);
        Analyze_Click(this, new RoutedEventArgs());
        LaunchHint.Text = $"已把 {Path.GetFileName(path)} 导入工作台分析";
    }

    private void ExportGameExit(GameExitDiagnosis diagnosis, string instanceName, string? launcherLog)
    {
        var save = new SaveFileDialog
        {
            Title = "导出游戏异常报告",
            FileName = diagnosis.SuggestedArchiveName(instanceName),
            Filter = "压缩包 (*.zip)|*.zip",
            DefaultExt = ".zip",
            AddExtension = true,
            // 不指定 InitialDirectory：保存位置完全由用户在对话框里自己选。
        };

        if (save.ShowDialog(this) != true)
        {
            return;
        }

        try
        {
            var extra = launcherLog is not null && launcherLog != diagnosis.GameLogPath
                ? new[] { launcherLog }
                : Array.Empty<string>();
            GameExitArchive.Write(save.FileName, diagnosis, extra);
            LaunchHint.Text = $"异常报告已导出：{save.FileName}";
            StatusText.Text = "异常报告已导出";
        }
        catch (Exception ex)
        {
            LaunchHint.Text = $"导出失败：{ex.Message}";
        }
    }

    private void UpdateLaunchLog(string line)
    {
        var text = line.Trim();
        if (text.Length == 0)
        {
            return;
        }

        var important = _activeSession is null
                        || text.Contains("ERROR", StringComparison.OrdinalIgnoreCase)
                        || text.Contains("FATAL", StringComparison.OrdinalIgnoreCase)
                        || text.Contains("Mod loading", StringComparison.OrdinalIgnoreCase)
                        || text.Contains("Sound engine", StringComparison.OrdinalIgnoreCase)
                        || text.Contains("Done (", StringComparison.OrdinalIgnoreCase)
                        || text.Contains("Exception", StringComparison.OrdinalIgnoreCase)
                        || text.Contains("Caused by", StringComparison.OrdinalIgnoreCase);
        if (!important && _activeSession?.LineCount % 15 != 0)
        {
            return;
        }

        LaunchLogLine.Text = text.Length > 160 ? text[..160] + "…" : text;
    }

    private void GoCrash_Click(object sender, RoutedEventArgs e)
    {
        NavWorkbench.IsChecked = true;
        WorkTabCrash.IsChecked = true;
    }

    // ── 启动页副栏目：版本设置 / 资源 ─────────────────────────────
    private void LaunchTab_Checked(object sender, RoutedEventArgs e)
    {
        if (LaunchSettingsPane is null || LaunchResPane is null)
        {
            return;
        }

        var index = int.TryParse((sender as FrameworkElement)?.Tag?.ToString(), out var i) ? i : 0;
        var isRes = index == 1;
        LaunchSettingsPane.Visibility = isRes ? Visibility.Collapsed : Visibility.Visible;
        LaunchResPane.Visibility = isRes ? Visibility.Visible : Visibility.Collapsed;

        if (isRes)
        {
            RefreshActiveResourceTab();
        }
    }

    /// <summary>资源副栏目已经在启用页里，补一次标题与本地扫描，避免切过来还是旧文案。</summary>
    private void RefreshActiveResourceTab()
    {
        var current = new[] { WorkTabShaders, WorkTabTextures, WorkTabWorlds, WorkTabPacks, WorkTabDatapack, WorkTabMods }
            .FirstOrDefault(tab => tab?.IsChecked == true) ?? WorkTabShaders;
        WorkTab_Checked(current, new RoutedEventArgs());
    }
}
