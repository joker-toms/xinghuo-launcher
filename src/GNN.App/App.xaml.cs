using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Text;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using GNN.Core;
using GNN.App.Services;

namespace GNN.App;

public partial class App : Application
{
    private const string DemoLog = """
        [10:21:03] [main/INFO]: Loading Minecraft 1.20.1 with Forge 47.2.0
        [10:21:04] [main/INFO]: Loading 214 mods
        [10:21:19] [main/ERROR]: Mixin apply failed create.mixins.json:BlockEntityMixin -> net.minecraft.world.level.block.entity.BlockEntity
        [10:21:19] [main/ERROR]: java.lang.NoClassDefFoundError: com/simibubi/create/foundation/utility/BlockEntityUtil
        [10:21:20] [main/ERROR]: java.lang.UnsupportedClassVersionError: mod/xxx/Entry has been compiled by a more recent version of the Java Runtime (class file version 65.0)
        [10:21:21] [main/ERROR]: GLFW error 65542: WGL: The driver does not appear to support OpenGL
        [10:21:23] [main/ERROR]: java.lang.OutOfMemoryError: Java heap space
        [10:21:23] [main/ERROR]:   at java.util.Arrays.copyOf(Arrays.java:3512)
        [10:21:24] [main/ERROR]: Failed to create window
        """;

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);

        // 必须在任何 LauncherConfig.Load 之前注入：正版/外置令牌与 CurseForge Key 落盘即密文。
        LauncherConfig.SecretProtector ??= new DpapiConfigSecretProtector();

        DispatcherUnhandledException += (_, args) =>
        {
            // 记完整堆栈：只有类型+消息时，事后无法定位到具体行。
            WriteSmokeLog($"ui exception {args.Exception.GetType().Name}: {args.Exception.Message}{Environment.NewLine}{args.Exception.StackTrace}");
            args.Handled = true;
            Shutdown(3);
        };
        AppDomain.CurrentDomain.UnhandledException += (_, args) =>
            WriteSmokeLog($"domain exception {(args.ExceptionObject as Exception)?.ToString() ?? "unknown"}");

        var smoke = e.Args.Any(a => a.Equals("--smoke", StringComparison.OrdinalIgnoreCase));
        var uiCheck = e.Args.FirstOrDefault(a => a.StartsWith("--uicheck", StringComparison.OrdinalIgnoreCase));
        var demo = e.Args.Any(a => a.Equals("--demo", StringComparison.OrdinalIgnoreCase));
        var pageArg = e.Args.FirstOrDefault(a => a.StartsWith("--page=", StringComparison.OrdinalIgnoreCase));
        var page = pageArg is not null && int.TryParse(pageArg[7..], out var p) ? p : -1;
        var workArg = e.Args.FirstOrDefault(a => a.StartsWith("--work=", StringComparison.OrdinalIgnoreCase));
        var work = workArg is not null && int.TryParse(workArg[7..], out var w) ? w : -1;
        var libArg = e.Args.FirstOrDefault(a => a.StartsWith("--lib=", StringComparison.OrdinalIgnoreCase));
        var lib = libArg is not null && int.TryParse(libArg[6..], out var l) ? l : -1;
        var rules = e.Args.Any(a => a.Equals("--rules", StringComparison.OrdinalIgnoreCase));
        var tryFilters = e.Args.Any(a => a.Equals("--tryfilters", StringComparison.OrdinalIgnoreCase));
        var tryMods = e.Args.Any(a => a.Equals("--trymods", StringComparison.OrdinalIgnoreCase));
        var tryThemeArg = e.Args.FirstOrDefault(a => a.StartsWith("--trytheme=", StringComparison.OrdinalIgnoreCase));
        var tryTheme = tryThemeArg is not null && int.TryParse(tryThemeArg[11..], out var th) ? th : -1;
        var tryGradArg = e.Args.FirstOrDefault(a => a.StartsWith("--trygrad=", StringComparison.OrdinalIgnoreCase));
        var tryGrad = tryGradArg is not null && int.TryParse(tryGradArg[10..], out var tg) ? tg : -1;
        var tryColors = e.Args.Any(a => a.Equals("--trycolors", StringComparison.OrdinalIgnoreCase));
        var tryFonts = e.Args.Any(a => a.Equals("--tryfonts", StringComparison.OrdinalIgnoreCase));
        var trySites = e.Args.Any(a => a.Equals("--trysites", StringComparison.OrdinalIgnoreCase));
        var tryLaunchLink = e.Args.Any(a => a.Equals("--trylaunch", StringComparison.OrdinalIgnoreCase));
        var tryDownload = e.Args.Any(a => a.Equals("--trydownload", StringComparison.OrdinalIgnoreCase));
        var tryExport = e.Args.Any(a => a.Equals("--tryexport", StringComparison.OrdinalIgnoreCase));
        var tryReset = e.Args.Any(a => a.Equals("--tryreset", StringComparison.OrdinalIgnoreCase));
        var tryScale = e.Args.Any(a => a.Equals("--tryscale", StringComparison.OrdinalIgnoreCase));
        var tryLocal = e.Args.Any(a => a.Equals("--trylocal", StringComparison.OrdinalIgnoreCase));
        var tryTrans = e.Args.Any(a => a.Equals("--trytrans", StringComparison.OrdinalIgnoreCase));
        var tryTransUi = e.Args.Any(a => a.Equals("--trytransui", StringComparison.OrdinalIgnoreCase));
        var tryWork = e.Args.Any(a => a.Equals("--trywork", StringComparison.OrdinalIgnoreCase));
        var tryExitDialog = e.Args.Any(a => a.Equals("--tryexitdialog", StringComparison.OrdinalIgnoreCase));
        var tryMsDialog = e.Args.Any(a => a.Equals("--trymsdialog", StringComparison.OrdinalIgnoreCase));
        var tryAgreement = e.Args.Any(a => a.Equals("--tryagreement", StringComparison.OrdinalIgnoreCase));
        var tryLegalCard = e.Args.Any(a => a.Equals("--trylegalcard", StringComparison.OrdinalIgnoreCase));
        var trySponsor = e.Args.Any(a => a.Equals("--trysponsor", StringComparison.OrdinalIgnoreCase));
        var tryNewFeatures = e.Args.Any(a => a.Equals("--trynewfeatures", StringComparison.OrdinalIgnoreCase));
        var waitScanArg = e.Args.FirstOrDefault(a => a.StartsWith("--waitscan=", StringComparison.OrdinalIgnoreCase));
        var waitScan = waitScanArg is not null && int.TryParse(waitScanArg[11..], out var ws) ? ws : 0;
        var tryBg = e.Args.Any(a => a.Equals("--trybg", StringComparison.OrdinalIgnoreCase));
        var bgArg = e.Args.FirstOrDefault(a => a.StartsWith("--bg=", StringComparison.OrdinalIgnoreCase));
        var exportShotArg = e.Args.FirstOrDefault(a => a.StartsWith("--exportdialog=", StringComparison.OrdinalIgnoreCase));
        var exportShot = exportShotArg is not null ? exportShotArg[15..] : null;
        var importArg = e.Args.FirstOrDefault(a => a.StartsWith("--import=", StringComparison.OrdinalIgnoreCase));
        var launchTestArg = e.Args.FirstOrDefault(a => a.StartsWith("--launchtest=", StringComparison.OrdinalIgnoreCase));
        var javaArg = e.Args.FirstOrDefault(a => a.StartsWith("--java=", StringComparison.OrdinalIgnoreCase));
        var minecraftArg = e.Args.FirstOrDefault(a => a.StartsWith("--minecraft=", StringComparison.OrdinalIgnoreCase));
        var uiImportArg = e.Args.FirstOrDefault(a => a.StartsWith("--uiimport=", StringComparison.OrdinalIgnoreCase));
        var uiImport = uiImportArg is not null ? uiImportArg[11..] : null;
        var uiLaunchTestArg = e.Args.FirstOrDefault(a => a.StartsWith("--uilaunchtest=", StringComparison.OrdinalIgnoreCase));
        var regressionArg = e.Args.FirstOrDefault(a => a.StartsWith("--realregression=", StringComparison.OrdinalIgnoreCase));
        var msLoginArg = e.Args.FirstOrDefault(a => a.StartsWith("--mslogin", StringComparison.OrdinalIgnoreCase));
        var msRefresh = e.Args.Any(a => a.Equals("--msrefresh", StringComparison.OrdinalIgnoreCase));

        WriteSmokeLog(smoke ? "start smoke" : uiCheck is not null ? "start uicheck" : "start");

        if (regressionArg is not null)
        {
            string? RegressionArg(string prefix) =>
                e.Args.FirstOrDefault(a => a.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))?[prefix.Length..];

            var version = regressionArg["--realregression=".Length..];
            var mirror = RegressionArg("--mirror=") ?? "bmclapi";
            var java = RegressionArg("--java=") ?? JavaLocator.Detect() ?? "";
            var instanceName = RegressionArg("--instance-name=") ?? $"GNN-Regression-{version}";
            var instanceDir = RegressionArg("--instance-dir=");
            var evidenceDir = RegressionArg("--evidence-dir=");
            var timeoutText = RegressionArg("--timeout=") ?? "300";
            var timeout = int.TryParse(timeoutText, out var parsedTimeout) && parsedTimeout > 0 ? parsedTimeout : 300;
            var secondInstall = !e.Args.Any(a => a.Equals("--no-second-install", StringComparison.OrdinalIgnoreCase));
            var keepRunning = !e.Args.Any(a => a.Equals("--stop-after-main-menu", StringComparison.OrdinalIgnoreCase));
            _ = RunRealRegressionAsync(version, mirror, java, instanceName, instanceDir, evidenceDir, timeout, secondInstall, keepRunning);
            return;
        }

        if (importArg is not null)
        {
            var result = ImportInstances(importArg[9..]);
            WriteLaunchTestLog("import", result);
            if (launchTestArg is null)
            {
                Shutdown(result.StartsWith("ok") ? 0 : 2);
                return;
            }
        }

        if (launchTestArg is not null)
        {
            var version = launchTestArg[13..];
            var java = javaArg is not null ? javaArg[7..] : "";
            var mcDir = minecraftArg is not null ? minecraftArg[12..] : "";
            _ = RunLaunchTestAsync(version, java, mcDir);
            return;
        }

        if (msLoginArg is not null || msRefresh)
        {
            var clientIdOverride = msLoginArg is not null && msLoginArg.Contains('=')
                ? msLoginArg[(msLoginArg.IndexOf('=') + 1)..]
                : null;
            _ = RunMicrosoftAccountSelfTestAsync(clientIdOverride, msRefresh);
            return;
        }

        var startupConfig = LauncherConfig.Load();
        MaterializeDefaultConfig(startupConfig);
        ThemeBrushes.Install(startupConfig);

        // 首次启动或协议版本更新时先确认《用户协议》与《软件许可协议》；不同意即退出。
        // 自检入口（--uicheck 等）在下方各分支提前返回或跳过，不拦截。
        if (uiCheck is null
            && !string.Equals(startupConfig.AgreementVersion, LegalDocuments.CurrentVersion, StringComparison.Ordinal))
        {
            var agreement = new AgreementDialog(LegalDocuments.ResolveLanguage(startupConfig.Language))
            {
                WindowStartupLocation = WindowStartupLocation.CenterScreen,
            };
            if (agreement.ShowDialog() != true)
            {
                Shutdown(0);
                return;
            }

            startupConfig = startupConfig with { AgreementVersion = LegalDocuments.CurrentVersion };
            try
            {
                startupConfig.Save();
            }
            catch
            {
                // 配置目录只读时本次仍放行，下次启动会再次确认。
            }
        }

        var window = new MainWindow
        {
            Title = GNNInfo.FullTitle,
        };

        // 自检可用 --theme=46A8FF,navy 覆盖配色，只影响本次渲染，不写配置
        var themeArg = e.Args.FirstOrDefault(a => a.StartsWith("--theme=", StringComparison.OrdinalIgnoreCase));
        if (themeArg is not null)
        {
            var parts = themeArg[8..].Split(',');
            window.ApplyThemeOverride(
                parts[0],
                parts.Length > 1 ? parts[1] : Theme.DefaultTone,
                bgArg is not null ? bgArg[5..] : null);
        }
        else if (bgArg is not null)
        {
            window.ApplyBackgroundOverride(bgArg[5..]);
        }

        // 自检可用 --uiscale=1.1 临时放大字号，只影响本次渲染，不写配置
        var uiScaleArg = e.Args.FirstOrDefault(a => a.StartsWith("--uiscale=", StringComparison.OrdinalIgnoreCase));
        if (uiScaleArg is not null
            && double.TryParse(uiScaleArg[10..], NumberStyles.Float, CultureInfo.InvariantCulture, out var previewScale))
        {
            window.PreviewFontScale(previewScale);
        }

        if (uiLaunchTestArg is not null)
        {
            var version = uiLaunchTestArg[15..];
            var java = javaArg is not null ? javaArg[7..] : "";
            _ = RunUiLaunchTestAsync(window, version, uiImport, java);
            return;
        }

        if (uiCheck is not null)
        {
            RunUiCheck(window, uiCheck, demo, page, work, lib, rules, tryFilters, tryMods, tryTheme, tryGrad, tryColors, tryFonts, trySites, tryLaunchLink, tryDownload, tryExport, exportShot, tryReset, tryNewFeatures, tryBg, uiImport, tryScale, tryLocal, waitScan, tryTrans, tryTransUi, tryWork, tryExitDialog, tryMsDialog, tryAgreement, tryLegalCard, trySponsor);
            return;
        }

        // 启动动画：正常启动才播；--smoke、--nosplash 与设置里关闭动画时直接进主界面。
        var skipSplash = smoke || !startupConfig.SplashEnabled
                         || e.Args.Any(a => a.Equals("--nosplash", StringComparison.OrdinalIgnoreCase));
        if (!skipSplash)
        {
            new SplashWindow(startupConfig).ShowDialog();
        }

        window.Show();

        if (smoke)
        {
            var timer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(2) };
            timer.Tick += (_, _) =>
            {
                timer.Stop();
                WriteSmokeLog("smoke ok");
                Shutdown(0);
            };
            timer.Start();
        }
    }

    /// <summary>
    /// 首次运行（还没有 gnncfg\config.json）时把默认值落盘一次，兑现分发说明里「第一次启动自动生成配置」的口径，
    /// 也方便用户直接打开文件改；目录只读或磁盘满时静默跳过，不阻断启动。
    /// </summary>
    private static void MaterializeDefaultConfig(LauncherConfig config)
    {
        if (File.Exists(LauncherConfig.DefaultPath))
        {
            return;
        }

        try
        {
            config.Save();
        }
        catch
        {
            // 写不了就继续用内存里的默认值
        }
    }
}
