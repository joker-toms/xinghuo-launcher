// 星火启动器 · App 自检与验收辅助：界面离屏截图、启动/正版/导入自检、冒烟日志（由 App.xaml.cs 按区域拆出）
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using GNN.Core;
using GNN.App.Services;

namespace GNN.App;

public partial class App : Application
{
    /// <summary>把用户挑选的 .minecraft 目录导入实例工作区，返回一行自检结果文本。</summary>
    private static string ImportInstances(string selectedPath)
    {
        try
        {
            var summary = AppServices.Default.InstanceWorkspace.ImportFolder(selectedPath);
            if (summary.Imported.Count == 0)
            {
                return $"fail no versions path={summary.MinecraftDir} errors={string.Join(" | ", summary.Failures.Take(3))}";
            }

            return $"ok imported={summary.Imported.Count} path={summary.MinecraftDir} errors={summary.Failures.Count}"
                   + (summary.Failures.Count > 0 ? " first=" + summary.Failures[0] : "");
        }
        catch (Exception ex)
        {
            return $"fail import {ex.GetType().Name}: {ex.Message}";
        }
    }

    private async Task RunUiLaunchTestAsync(MainWindow window, string version, string? minecraftDir, string javaOverride)
    {
        var log = new StringBuilder();
        void Add(string line) => log.AppendLine($"{DateTime.Now:HH:mm:ss} {line}");

        try
        {
            window.WindowStartupLocation = WindowStartupLocation.Manual;
            window.Left = -8000;
            window.Top = 0;
            window.ShowInTaskbar = false;
            window.Show();

            if (!string.IsNullOrWhiteSpace(minecraftDir))
            {
                Add($"ui import {window.ImportPclFolder(minecraftDir)} versions");
            }

            if (!string.IsNullOrWhiteSpace(javaOverride))
            {
                window.SetJavaForCheck(javaOverride.Trim().Trim('"'));
            }

            if (!window.SelectVersionForCheck(version))
            {
                Add($"fail ui version not found {version}");
                WriteLaunchTestLog("uilaunchtest", log.ToString());
                Dispatcher.Invoke(() => Shutdown(2));
                return;
            }

            Add($"ui launch {version}");
            window.StartSelectedForCheck();

            var deadline = DateTime.UtcNow.AddSeconds(30);
            while (window.ActiveSession is null && DateTime.UtcNow < deadline)
            {
                await Task.Delay(200);
            }

            var session = window.ActiveSession;
            if (session is null)
            {
                Add("fail ui did not start a session");
                WriteLaunchTestLog("uilaunchtest", log.ToString());
                Dispatcher.Invoke(() => Shutdown(2));
                return;
            }

            Add($"ui session pid={session.Process.Id}");
            var wait = await Task.WhenAny(
                session.MainMenuTask,
                Task.Delay(TimeSpan.FromSeconds(300)));
            var reached = wait == session.MainMenuTask && session.MainMenuTask.Result;
            Add(reached ? "ui main menu reached" : "ui main menu not reached in 300s");

            if (reached)
            {
                await Task.Delay(600);
                var shot = Path.Combine(AppPaths.BaseDir, "..", "..", "..", "..", "..", "docs", "ui-launch-mainmenu.png");
                shot = Path.GetFullPath(shot);
                Capture(window, shot);
                Add($"ui shot {shot}");
            }

            session.Stop();
            await Task.WhenAny(session.ExitTask, Task.Delay(TimeSpan.FromSeconds(15)));
            Add("ui stopped");
            WriteLaunchTestLog("uilaunchtest", log.ToString());
            Dispatcher.Invoke(() => Shutdown(reached ? 0 : 2));
        }
        catch (Exception ex)
        {
            Add($"fail ui {ex.GetType().Name}: {ex.Message}");
            WriteLaunchTestLog("uilaunchtest", log.ToString());
            Dispatcher.Invoke(() => Shutdown(2));
        }
    }

    private async Task RunLaunchTestAsync(string version, string javaOverride, string minecraftDir)
    {
        var log = new StringBuilder();
        void Add(string line) => log.AppendLine($"{DateTime.Now:HH:mm:ss} {line}");

        try
        {
            var services = AppServices.Default;
            if (!string.IsNullOrWhiteSpace(minecraftDir))
            {
                Add("import " + ImportInstances(minecraftDir));
            }

            var config = LauncherConfig.Load();
            if (!string.IsNullOrWhiteSpace(javaOverride))
            {
                config = config with { JavaPath = javaOverride.Trim().Trim('"') };
            }

            if (string.IsNullOrWhiteSpace(config.JavaPath) || !File.Exists(config.JavaPath))
            {
                Add($"fail java missing path={config.JavaPath}");
                WriteLaunchTestLog("launchtest", log.ToString());
                Dispatcher.Invoke(() => Shutdown(2));
                return;
            }

            var instances = services.InstanceWorkspace.LoadAll();
            var instance = instances.FirstOrDefault(i =>
                i.VersionId.Equals(version, StringComparison.OrdinalIgnoreCase)
                || i.Name.Equals(version, StringComparison.OrdinalIgnoreCase));
            if (instance is null)
            {
                var names = string.Join(", ", instances.Select(i => i.VersionId));
                Add($"fail instance not found version={version} available={names}");
                WriteLaunchTestLog("launchtest", log.ToString());
                Dispatcher.Invoke(() => Shutdown(2));
                return;
            }

            Add($"instance={instance.VersionId} mc={instance.MinecraftVersion} loader={instance.Loader} mods={instance.ModCount}");
            // 账户口径：正版启动必须能从这里看到 msa + 昵称/UUID/XUID，令牌只记长度不记内容。
            Add($"account type={config.AccountType} name={config.OfflineName}/{config.MsUsername} "
                + $"uuid={config.MsUuid} xuid={config.MsXuid} tokenLen={config.MsAccessToken.Length}");
            var started = services.Launch.Start(instance, config, config.JavaPath);
            var plan = started.Plan;
            var session = started.Session;
            Add($"plan java={plan.JavaPath}");
            Add($"plan main={plan.MainClass} classpath={plan.ClassPath.Count} gameArgs={plan.GameArguments.Count} jvmArgs={plan.JvmArguments.Count}");
            Add("cp=" + string.Join("|", plan.ClassPath.Select(Path.GetFileName)));
            Add("ignoreList=" + (plan.JvmArguments.FirstOrDefault(a => a.StartsWith("-DignoreList=", StringComparison.OrdinalIgnoreCase)) ?? "none"));
            Add($"plan log={plan.LauncherLogPath}");
            Add($"started pid={session.Process.Id}");

            var wait = await Task.WhenAny(
                session.MainMenuTask,
                Task.Delay(TimeSpan.FromSeconds(300)));
            var reached = wait == session.MainMenuTask && session.MainMenuTask.Result;
            Add(reached ? "main menu reached" : "main menu not reached in 300s");

            if (!reached)
            {
                var exit = await Task.WhenAny(session.ExitTask, Task.Delay(TimeSpan.FromSeconds(15)));
                Add(exit == session.ExitTask
                    ? $"process exited code={session.ExitTask.Result}"
                    : "process still running; stopping");
            }

            session.Stop();
            await Task.WhenAny(session.ExitTask, Task.Delay(TimeSpan.FromSeconds(10)));
            Add($"crashReport={session.CrashReportPath ?? "none"}");
            session.Dispose();
            Add("done");

            WriteLaunchTestLog("launchtest", log.ToString());
            Dispatcher.Invoke(() => Shutdown(reached ? 0 : 2));
        }
        catch (Exception ex)
        {
            Add($"fail {ex.GetType().Name}: {ex.Message}");
            WriteLaunchTestLog("launchtest", log.ToString());
            Dispatcher.Invoke(() => Shutdown(2));
        }
    }

    private async Task RunRealRegressionAsync(
        string version,
        string mirror,
        string java,
        string instanceName,
        string? instanceDir,
        string? evidenceDir,
        int timeoutSeconds,
        bool secondInstall,
        bool keepRunningOnSuccess)
    {
        try
        {
            var runner = new RealRegressionRunner(AppServices.Default);
            var options = new RegressionOptions(
                version,
                mirror,
                instanceName,
                java,
                instanceDir,
                evidenceDir,
                timeoutSeconds,
                secondInstall,
                keepRunningOnSuccess);
            var code = await runner.RunAsync(options).ConfigureAwait(false);
            Dispatcher.Invoke(() => Shutdown(code));
        }
        catch (Exception ex)
        {
            WriteLaunchTestLog("realregression", $"{ex.GetType().Name}: {ex.Message}");
            Dispatcher.Invoke(() => Shutdown(2));
        }
    }

    private static readonly object LaunchTestLogLock = new();

    private static void WriteLaunchTestLog(string tag, string text)
    {
        try
        {
            AppPaths.EnsureConfigDir();
            lock (LaunchTestLogLock)
            {
                File.AppendAllText(
                    Path.Combine(AppPaths.LogDir, "launchtest.log"),
                    $"{DateTime.Now:yyyy-MM-dd HH:mm:ss} [{tag}] {text.TrimEnd()}\n",
                    Encoding.UTF8);
            }
        }
        catch
        {
            // 诊断日志失败不影响主流程。
        }
    }

    /// <summary>
    /// 正版登录无人值守自检：`--mslogin[=客户端ID]` 走真实设备码登录并把账户落盘，
    /// `--msrefresh` 用已存刷新令牌续期。日志只记昵称/UUID/XUID/到期时间，任何令牌都不落日志。
    /// </summary>
    private async Task RunMicrosoftAccountSelfTestAsync(string? clientIdOverride, bool refreshOnly)
    {
        void Log(string tag, string text) => WriteLaunchTestLog("mslogin", $"[{tag}] {text}");

        void Finish(int code) => Dispatcher.Invoke(() => Shutdown(code));

        try
        {
            var config = LauncherConfig.Load();
            var clientId = string.IsNullOrWhiteSpace(clientIdOverride) ? LauncherConfig.BundledMsClientId : clientIdOverride.Trim();
            var clientIdShown = MicrosoftClientId.TryNormalize(clientId, out var normalizedClientId)
                ? normalizedClientId
                : $"(空或非法格式: '{clientId}')";
            Log("start", $"mode={(refreshOnly ? "refresh" : "login")} clientId={clientIdShown}");

            if (refreshOnly)
            {
                var refreshed = await AppServices.Default.MicrosoftAuth
                    .RefreshAsync(clientId, config.MsRefreshToken, config.MsUuid, CancellationToken.None)
                    .ConfigureAwait(false);
                SaveMicrosoftAccount(refreshed);
                Log("ok", DescribeAccount(refreshed.Account) + " via=refresh");
                Finish(0);
                return;
            }

            var progress = new Progress<MicrosoftLoginProgress>(info =>
            {
                Log("devicecode", $"code={info.UserCode} uri={info.VerificationUri} complete={info.VerificationUriComplete}");
                var openTarget = string.IsNullOrWhiteSpace(info.VerificationUriComplete)
                    ? info.VerificationUri
                    : info.VerificationUriComplete;
                if (string.IsNullOrWhiteSpace(openTarget))
                {
                    return;
                }

                try
                {
                    Process.Start(new ProcessStartInfo(openTarget) { UseShellExecute = true });
                    Log("browser", "opened " + openTarget);
                }
                catch (Exception ex)
                {
                    Log("browser", $"open failed {ex.GetType().Name}: {ex.Message}");
                }
            });

            var signedIn = await AppServices.Default.MicrosoftAuth
                .LoginAsync(clientId, progress, CancellationToken.None)
                .ConfigureAwait(false);
            SaveMicrosoftAccount(signedIn);
            Log("ok", DescribeAccount(signedIn.Account) + " via=devicecode");
            Finish(0);
        }
        catch (Exception ex)
        {
            Log("fail", $"{ex.GetType().Name}: {ex.Message}");
            Finish(2);
        }
    }

    /// <summary>把正版登录结果写进本机配置：账户切到正版，令牌只落本机 gnncfg。</summary>
    private static void SaveMicrosoftAccount(MicrosoftAuthResult result)
    {
        var account = result.Account;
        var config = LauncherConfig.Load();
        config = config with
        {
            AccountType = "microsoft",
            MojangEmail = "",
            MsUsername = account.Username,
            MsUuid = account.Uuid,
            MsXuid = account.Xuid,
            MsAccessToken = account.AccessToken,
            MsProfileExpiresAt = account.ExpiresAt?.ToString("o") ?? "",
            MsRefreshToken = result.RefreshToken,
        };
        config.Save();
    }

    private static string DescribeAccount(GameAccount account) =>
        $"account={account.Username} uuid={account.Uuid} xuid={account.Xuid} "
        + $"expires={account.ExpiresAt?.ToString("yyyy-MM-dd HH:mm:ss") ?? "unknown"} usertype={account.UserType}";

    private void RunUiCheck(MainWindow window, string arg, bool demo, int page, int work, int lib, bool rules, bool tryFilters, bool tryMods, int tryTheme, int tryGrad, bool tryColors, bool tryFonts, bool trySites, bool tryLaunchLink, bool tryDownload, bool tryExport, string? exportShot, bool tryReset, bool tryNewFeatures, bool tryBg, string? uiImport, bool tryScale = false, bool tryLocal = false, int waitScan = 0, bool tryTrans = false, bool tryTransUi = false, bool tryWork = false, bool tryExitDialog = false, bool tryMsDialog = false, bool tryAgreement = false, bool tryLegalCard = false, bool trySponsor = false)
    {
        var target = arg.Contains('=')
            ? arg[(arg.IndexOf('=') + 1)..]
            : Path.Combine(AppPaths.ConfigDir, "ui-check.png");

        window.WindowStartupLocation = WindowStartupLocation.Manual;
        window.Left = -8000;
        window.Top = 0;
        window.ShowInTaskbar = false;
        window.Show();

        if (uiImport is not null)
        {
            var count = window.ImportPclFolder(uiImport);
            WriteSmokeLog($"ui import {count} versions");
        }

        if (demo)
        {
            window.ShowDemoAnalysis(DemoLog);
        }
        else if (rules)
        {
            window.ShowRulesDrawer();
        }
        else if (work >= 0)
        {
            window.ShowWorkTab(work);
        }
        else if (lib >= 0)
        {
            window.ShowLibraryTab(lib);
        }
        else if (page >= 0)
        {
            window.NavigateTo(page);
        }

        if (tryFilters)
        {
            window.ShowFilterDemo();
        }

        if (tryMods)
        {
            window.ShowModQueryDemo();
        }

        if (tryTheme >= 0)
        {
            window.ShowThemeDemo(tryTheme, tryGrad);
        }

        if (tryColors)
        {
            WriteSmokeLog("colors check " + window.SelfCheckColors());
        }

        if (tryFonts)
        {
            WriteSmokeLog("fonts check " + window.SelfCheckFonts());
        }

        if (tryScale)
        {
            WriteSmokeLog("font scale check " + window.SelfCheckFontScale());
        }

        if (tryLocal)
        {
            WriteSmokeLog("local scan check " + window.SelfCheckLocalScan());
        }

        if (tryTrans)
        {
            _ = window.RunTranslationCheckAsync();
        }

        if (tryTransUi)
        {
            _ = window.RunTranslateUiCheckAsync();
        }

        if (tryWork)
        {
            _ = window.SelfCheckWorkbenchAsync();
        }

        if (trySites)
        {
            WriteSmokeLog("sites check " + window.SelfCheckSites());
        }

        if (tryLaunchLink)
        {
            WriteSmokeLog("launch link check " + window.SelfCheckLaunchLink());
        }

        if (tryDownload)
        {
            WriteSmokeLog("download check " + window.SelfCheckDownload());
        }

        if (tryExport)
        {
            WriteSmokeLog("export check " + window.SelfCheckExport());
        }

        if (tryReset)
        {
            WriteSmokeLog("reset check " + window.SelfCheckReset());
        }

        if (tryNewFeatures)
        {
            WriteSmokeLog("new features check " + window.SelfCheckNewFeatures());
        }

        if (tryBg)
        {
            WriteSmokeLog("background check " + window.SelfCheckBackground());
        }

        if (exportShot is not null)
        {
            WriteSmokeLog("export dialog shot " + (window.ShowExportDialogShot(exportShot) ? "ok" : "skip"));
        }

        if (tryExitDialog)
        {
            // 用假结论驱动一次异常退出弹窗自检，只截图核对版式与三个按钮，不写任何配置文件。
            var diagnosis = GameExitDiagnosis.Evaluate(
                false,
                1,
                Path.Combine(AppPaths.ConfigDir, "crash-2026-12-18_18.02.11-client.txt"),
                Path.Combine(AppPaths.LogDir, "latest.log"));
            var shotDir = Path.GetDirectoryName(target) ?? AppPaths.ConfigDir;
            var shot = Path.Combine(shotDir, "exit-dialog.png");
            var dialog = new GameExitDialog(diagnosis, "1.20.1-Forge 自检实例")
            {
                WindowStartupLocation = WindowStartupLocation.Manual,
                Left = -4200,
                Top = 40,
                ShowInTaskbar = false,
            };
            dialog.Show();
            dialog.UpdateLayout();
            Capture(dialog, shot);
            WriteSmokeLog("exit dialog shot " + shot);
            dialog.Close();
        }

        if (tryMsDialog)
        {
            // 用假设备码驱动一次正版登录引导弹窗自检，只截图核对版式与按钮，不联网、不写配置。
            var shotDir = Path.GetDirectoryName(target) ?? AppPaths.ConfigDir;
            var shot = Path.Combine(shotDir, "ms-login-dialog.png");
            var info = new MicrosoftLoginProgress(
                "自检设备码",
                "https://www.microsoft.com/link",
                "ABCD-EFGH",
                "https://www.microsoft.com/link?otc=ABCD-EFGH");
            var msDialog = new MicrosoftLoginDialog(info)
            {
                WindowStartupLocation = WindowStartupLocation.Manual,
                Left = -4200,
                Top = 40,
                ShowInTaskbar = false,
            };
            msDialog.Show();
            msDialog.UpdateLayout();
            Capture(msDialog, shot);
            WriteSmokeLog($"ms dialog shot {shot} open={msDialog.OpenUrl.Length > 0} code={msDialog.UserCode}");
            msDialog.Close();
        }

        if (tryAgreement)
        {
            // 协议确认弹窗 + 协议全文查看窗自检：中英两种语言各截一遍，核对版式、勾选联动与单语文本，不写配置。
            var shotDir = Path.GetDirectoryName(target) ?? AppPaths.ConfigDir;
            foreach (var lang in new[] { LegalDocuments.Chinese, LegalDocuments.English })
            {
                var suffix = LegalDocuments.IsChinese(lang) ? "" : "-en";
                var agreementDialog = new AgreementDialog(lang)
                {
                    WindowStartupLocation = WindowStartupLocation.Manual,
                    Left = -4200,
                    Top = 40,
                    ShowInTaskbar = false,
                };
                agreementDialog.Show();
                agreementDialog.UpdateLayout();
                var agreementShot = Path.Combine(shotDir, $"agreement-dialog{suffix}.png");
                Capture(agreementDialog, agreementShot);
                var enabledBefore = agreementDialog.ContinueButton.IsEnabled;
                agreementDialog.IsAgreed = true;
                agreementDialog.UpdateLayout();
                var checkedShot = Path.Combine(shotDir, $"agreement-dialog{suffix}-checked.png");
                Capture(agreementDialog, checkedShot);
                var enabledAfter = agreementDialog.ContinueButton.IsEnabled;
                WriteSmokeLog($"agreement dialog{suffix} shots {agreementShot} | {checkedShot} lang={agreementDialog.DocLanguage} continue {enabledBefore}->{enabledAfter} user={LegalDocuments.UserAgreementFor(lang).Length} license={LegalDocuments.SoftwareLicenseFor(lang).Length}");
                agreementDialog.Close();

                var userDoc = new LegalDocumentDialog(
                    LegalDocuments.UserAgreementTitle(lang),
                    LegalDocuments.UserAgreementFor(lang),
                    lang)
                {
                    WindowStartupLocation = WindowStartupLocation.Manual,
                    Left = -4200,
                    Top = 40,
                    ShowInTaskbar = false,
                };
                userDoc.Show();
                userDoc.UpdateLayout();
                var userShot = Path.Combine(shotDir, $"agreement-user-doc{suffix}.png");
                Capture(userDoc, userShot);
                WriteSmokeLog($"agreement user doc{suffix} shot {userShot}");
                userDoc.Close();

                var licenseDoc = new LegalDocumentDialog(
                    LegalDocuments.SoftwareLicenseTitle(lang),
                    LegalDocuments.SoftwareLicenseFor(lang),
                    lang)
                {
                    WindowStartupLocation = WindowStartupLocation.Manual,
                    Left = -4200,
                    Top = 40,
                    ShowInTaskbar = false,
                };
                licenseDoc.Show();
                licenseDoc.UpdateLayout();
                var licenseShot = Path.Combine(shotDir, $"agreement-license-doc{suffix}.png");
                Capture(licenseDoc, licenseShot);
                WriteSmokeLog($"agreement license doc{suffix} shot {licenseShot}");
                licenseDoc.Close();
            }
        }

        if (trySponsor)
        {
            // 赞助弹窗自检：示例渠道版式（链接）与空渠道提示版式各截一张，不发请求、不写配置。
            var shotDir = Path.GetDirectoryName(target) ?? AppPaths.ConfigDir;
            var sample = new SponsorConfig
            {
                Channels =
                {
                    new SponsorChannel { Name = "爱发电", Description = "一次性或按月支持，适合持续赞助", Url = "https://afdian.com/" },
                    new SponsorChannel { Name = "GitHub Sponsors", Description = "面向海外开发者的订阅式赞助", Url = "https://github.com/sponsors" },
                },
            };
            var demoDialog = new SponsorDialog(sample)
            {
                WindowStartupLocation = WindowStartupLocation.Manual,
                Left = -4200,
                Top = 40,
                ShowInTaskbar = false,
            };
            demoDialog.Show();
            demoDialog.UpdateLayout();
            var demoShot = Path.Combine(shotDir, "sponsor-dialog.png");
            Capture(demoDialog, demoShot);
            WriteSmokeLog($"sponsor dialog shot {demoShot} channels={demoDialog.VisibleChannelCount}");
            demoDialog.Close();

            var emptyDialog = new SponsorDialog(new SponsorConfig())
            {
                WindowStartupLocation = WindowStartupLocation.Manual,
                Left = -4200,
                Top = 40,
                ShowInTaskbar = false,
            };
            emptyDialog.Show();
            emptyDialog.UpdateLayout();
            var emptyShot = Path.Combine(shotDir, "sponsor-dialog-empty.png");
            Capture(emptyDialog, emptyShot);
            WriteSmokeLog($"sponsor dialog empty shot {emptyShot} channels={emptyDialog.VisibleChannelCount}");
            emptyDialog.Close();

            var configured = SponsorConfig.Load();
            WriteSmokeLog($"sponsor config visible={configured.VisibleChannels().Count} path={SponsorConfig.DefaultPath}");

            // 设置页「捐助渠道」版式自检：临时用示例渠道渲染（不写配置），随后由 legal-card 截图核对。
            window.PreviewSettingsSponsorChannels(sample);
            window.UpdateLayout();
            WriteSmokeLog($"settings sponsor preview channels={window.SettingsSponsorChannelCount}");
        }

        var legalScrollDone = false;
        void ScrollToLegalCard()
        {
            // 设置页滚动到「协议与声明」卡片，等下一次布局渲染后再截图核对版式。
            var anchor = window.LegalLanguageAnchor as FrameworkElement;
            var scroller = anchor is null ? null : VisualTreeHelper.GetParent(anchor);
            while (scroller is not null && scroller is not ScrollViewer)
            {
                scroller = VisualTreeHelper.GetParent(scroller);
            }
            if (anchor is not null && scroller is ScrollViewer sv)
            {
                // 滚到底部，保证「协议与声明」尾部与「赞助支持 / 捐助渠道」整张卡片都进入截图。
                sv.ScrollToVerticalOffset(sv.ScrollableHeight);
                sv.UpdateLayout();
                window.UpdateLayout();
                WriteSmokeLog($"legal card scrolled offset={sv.VerticalOffset:F0} scrollable={sv.ScrollableHeight:F0}");
            }
            else
            {
                WriteSmokeLog($"legal card anchor missing anchor={(anchor is null ? "null" : anchor.GetType().Name)} parent={(scroller is null ? "null" : scroller.GetType().Name)}");
            }
        }

        void Finish()
        {
            try
            {
                if (tryLegalCard && !legalScrollDone)
                {
                    legalScrollDone = true;
                    ScrollToLegalCard();
                    window.Dispatcher.BeginInvoke(new Action(Finish), DispatcherPriority.ApplicationIdle);
                    return;
                }
                if (tryLegalCard)
                {
                    var legalShot = Path.Combine(Path.GetDirectoryName(target) ?? AppPaths.ConfigDir, "legal-card.png");
                    Capture(window, legalShot);
                    WriteSmokeLog($"legal card shot {legalShot}");
                }
                Capture(window, target);
                WriteSmokeLog($"uicheck ok {target}");
                Shutdown(0);
            }
            catch (Exception ex)
            {
                WriteSmokeLog($"uicheck fail {ex.GetType().Name}: {ex.Message}");
                Shutdown(2);
            }
        }

        if (waitScan > 0)
        {
            // 等后台扫描/绑定落地再截图，用于核对列表首屏而不是"扫描中"。
            var timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(waitScan) };
            timer.Tick += (_, _) =>
            {
                timer.Stop();
                Finish();
            };
            timer.Start();
            return;
        }

        window.Dispatcher.BeginInvoke(new Action(Finish), DispatcherPriority.ApplicationIdle);
    }

    public static void CaptureWindow(Window window, string target) => Capture(window, target);

    /// <summary>隐藏窗口自检：窗口挪到屏幕外渲染成 PNG，不动用户的鼠标键盘；用于界面改版的交付核验，替代抢占主桌面的肉眼截图。</summary>
    private static void Capture(Window window, string target)
    {
        window.UpdateLayout();
        var dpi = VisualTreeHelper.GetDpi(window);
        var width = Math.Max(1, (int)Math.Round(window.ActualWidth * dpi.DpiScaleX));
        var height = Math.Max(1, (int)Math.Round(window.ActualHeight * dpi.DpiScaleY));

        var bitmap = new RenderTargetBitmap(
            width, height, 96 * dpi.DpiScaleX, 96 * dpi.DpiScaleY, PixelFormats.Pbgra32);
        bitmap.Render(window);

        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(bitmap));

        var dir = Path.GetDirectoryName(target);
        if (!string.IsNullOrEmpty(dir))
        {
            Directory.CreateDirectory(dir);
        }

        using var stream = File.Create(target);
        encoder.Save(stream);
    }

    private static void WriteSmokeLog(string line)
    {
        try
        {
            AppPaths.EnsureConfigDir();
            File.AppendAllText(
                Path.Combine(AppPaths.LogDir, "smoke.log"),
                $"{DateTime.Now:yyyy-MM-dd HH:mm:ss} {line}{Environment.NewLine}");
        }
        catch
        {
            // 冒烟日志失败不影响启动
        }
    }
}
