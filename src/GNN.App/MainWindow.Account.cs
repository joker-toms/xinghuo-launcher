// 星火启动器 · 账户与版本设置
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
    // ── 账户与版本设置 ───────────────────────────────────────────
    private void ApplyConfigToUi()
    {
        OfflineNameBox.Text = _config.OfflineName;
        var languageMode = (_config.Language ?? "").Trim().ToLowerInvariant();
        if (LegalLangSystem is not null)
        {
            LegalLangSystem.IsChecked = languageMode.Length == 0;
            LegalLangZh.IsChecked = languageMode.StartsWith("zh");
            LegalLangEn.IsChecked = languageMode.StartsWith("en");
        }
        if (CurseForgeKeyBox is not null)
        {
            CurseForgeKeyBox.Text = _config.CurseForgeApiKey;
        }
        JvmArgsBox.Text = _config.JvmArgs;
        if (_splashButtons.Count > 0)
        {
            SyncSplashUi();
        }
        JavaPathBox.Text = string.IsNullOrWhiteSpace(_config.JavaPath)
            ? "未检测到 Java，点右侧自动检测"
            : _config.JavaPath;

        var mem = _config.MemoryMb;
        var mode = _config.MemoryMode;
        MemAuto.IsChecked = mode == "auto";
        MemCustom.IsChecked = mode == "custom";
        Mem2G.IsChecked = mode == "fixed" && mem <= 2048;
        Mem4G.IsChecked = mode == "fixed" && mem is > 2048 and <= 4096;
        Mem6G.IsChecked = mode == "fixed" && mem is > 4096 and <= 6144;
        Mem8G.IsChecked = mode == "fixed" && mem > 6144;
        if (mode is not ("auto" or "fixed" or "custom"))
        {
            Mem4G.IsChecked = true;
        }

        MemCustomRow.Visibility = mode == "custom" ? Visibility.Visible : Visibility.Collapsed;
        MemCustomBox.Text = MemoryAdvisor.FormatGb(mem).Replace(" GB", "");
        MemHint.Text = mode == "auto"
            ? $"自动：按物理内存一半取值，本机约 {MemoryAdvisor.FormatGb(MemoryAdvisor.AutoMb())}（上限 8 GB）"
            : mode == "custom"
                ? $"自定义：{MemoryAdvisor.FormatGb(mem)}，按 512 MB 取整"
                : $"手动档位：{MemoryAdvisor.FormatGb(mem)}，需要更细的数值用「自定义」";

        var microsoftAccount = _config.AccountType.Equals("microsoft", StringComparison.OrdinalIgnoreCase)
            || _config.AccountType.Equals("mojang", StringComparison.OrdinalIgnoreCase);
        AccMojang.IsChecked = microsoftAccount;
        AccOffline.IsChecked = !microsoftAccount;
        PanelMojang.Visibility = microsoftAccount ? Visibility.Visible : Visibility.Collapsed;
        PanelOffline.Visibility = microsoftAccount ? Visibility.Collapsed : Visibility.Visible;
    }

    private void Account_Checked(object sender, RoutedEventArgs e)
    {
        if (!_ready)
        {
            return;
        }

        var mojang = AccMojang.IsChecked == true;
        PanelMojang.Visibility = mojang ? Visibility.Visible : Visibility.Collapsed;
        PanelOffline.Visibility = mojang ? Visibility.Collapsed : Visibility.Visible;
        _config = _config with { AccountType = mojang ? "microsoft" : "offline" };
        SaveConfig(silent: true);
        UpdateAccountUi();
    }

    private void AccountInput_Changed(object sender, TextChangedEventArgs e)
    {
        if (!_ready)
        {
            return;
        }

        _config = _config with { OfflineName = OfflineNameBox.Text.Trim() };
        UpdateAccountUi();
    }

    private void UpdateAccountUi()
    {
        var signedIn = _config.AccountType.Equals("microsoft", StringComparison.OrdinalIgnoreCase)
            && !string.IsNullOrWhiteSpace(_config.MsUsername)
            && !string.IsNullOrWhiteSpace(_config.MsUuid)
            && !string.IsNullOrWhiteSpace(_config.MsAccessToken);
        var text = signedIn
            ? $"当前账户：正版 · {_config.MsUsername}"
            : _config.AccountType.Equals("microsoft", StringComparison.OrdinalIgnoreCase)
                ? "当前账户：正版 · 未登录"
                : $"当前账户：离线 · {OfflineIdentity.NormalizeName(_config.OfflineName)}";
        AccountStatus.Text = text;
        NavAccountText.Text = text;
        MicrosoftSignOutButton.Visibility = signedIn ? Visibility.Visible : Visibility.Collapsed;
    }

    private async Task RefreshMicrosoftAccountAsync()
    {
        if (!_config.AccountType.Equals("microsoft", StringComparison.OrdinalIgnoreCase))
        {
            return;
        }

        if (string.IsNullOrWhiteSpace(_config.MsRefreshToken))
        {
            return;
        }

        var needsRefresh = !DateTimeOffset.TryParse(_config.MsProfileExpiresAt, out var expiresAt)
            || expiresAt <= DateTimeOffset.Now.AddMinutes(2);
        if (!needsRefresh)
        {
            return;
        }

        StatusText.Text = "正在刷新微软正版登录…";
        AccountStatus.Text = "正版令牌已接近过期，正在通过刷新令牌续期…";
        var refreshed = await _services.MicrosoftAuth.RefreshAsync(
            LauncherConfig.BundledMsClientId,
            _config.MsRefreshToken,
            _config.MsUuid,
            CancellationToken.None);
        var account = refreshed.Account;

        _config = _config with
        {
            MsUsername = account.Username,
            MsUuid = account.Uuid,
            MsXuid = account.Xuid,
            MsAccessToken = account.AccessToken,
            MsProfileExpiresAt = account.ExpiresAt?.ToString("o") ?? "",
            MsRefreshToken = refreshed.RefreshToken,
        };
        SaveConfig(silent: true);
        UpdateAccountUi();
    }

    // 设备码登录进行中的引导弹窗与取消令牌。
    private MicrosoftLoginDialog? _loginDialog;
    private CancellationTokenSource? _loginCts;

    private void OnMicrosoftLoginProgress(MicrosoftLoginProgress info)
    {
        // 操作说明统一放进设备码弹窗，主界面只保留状态文字。
        ShowMicrosoftLoginDialog(info);
        if (_loginDialog is not null)
        {
            _loginDialog.OpenAuthorizationPage();
            _loginDialog.CopyUserCode();
        }
        else
        {
            OpenDeviceCodePage(info);
            CopyDeviceCodeToClipboard(info);
        }

        AccountStatus.Text = string.IsNullOrWhiteSpace(info.UserCode)
            ? "正在等待浏览器中完成授权…"
            : $"等待授权：设备码 {info.UserCode.Trim()}（已在弹窗中显示）";
    }

    private void ShowMicrosoftLoginDialog(MicrosoftLoginProgress info)
    {
        if (_loginDialog is not null)
        {
            return;
        }

        var cts = _loginCts;
        MicrosoftLoginDialog? dialog = null;
        try
        {
            dialog = new MicrosoftLoginDialog(info) { Owner = this };
            dialog.CancelRequested += () => cts?.Cancel();
            dialog.Closed += (_, _) =>
            {
                if (ReferenceEquals(_loginDialog, dialog))
                {
                    _loginDialog = null;
                }
            };
            _loginDialog = dialog;
            dialog.Show();
        }
        catch
        {
            _loginDialog = null;
        }
    }

    private void CloseMicrosoftLoginDialog()
    {
        var dialog = _loginDialog;
        _loginDialog = null;
        if (dialog is null)
        {
            return;
        }

        try
        {
            dialog.Close();
        }
        catch
        {
            // 弹窗已关闭或尚未加载完成时忽略。
        }
    }

    private static void OpenDeviceCodePage(MicrosoftLoginProgress info)
    {
        // 优先用带 otc 的完整链接：打开即自动填好设备码，用户只需点「继续」并同意。
        var openTarget = string.IsNullOrWhiteSpace(info.VerificationUriComplete)
            ? info.VerificationUri
            : info.VerificationUriComplete;

        if (string.IsNullOrWhiteSpace(openTarget)
            || !Uri.TryCreate(openTarget, UriKind.Absolute, out var uri)
            || uri.Scheme is not ("http" or "https"))
        {
            return;
        }

        try
        {
            Process.Start(new ProcessStartInfo(uri.ToString()) { UseShellExecute = true });
        }
        catch
        {
            // 默认浏览器打开失败时，界面状态文字仍保留可手动复制的链接与代码。
        }
    }

    private static bool CopyDeviceCodeToClipboard(MicrosoftLoginProgress info)
    {
        if (string.IsNullOrWhiteSpace(info.UserCode))
        {
            return false;
        }

        try
        {
            Clipboard.SetText(info.UserCode.Trim(), TextDataFormat.Text);
            return true;
        }
        catch
        {
            // 剪贴板不可用时保留弹窗上的设备码，用户仍可手动复制。
            return false;
        }
    }

    private async void MicrosoftLogin_Click(object sender, RoutedEventArgs e)
    {
        if (_accountBusy)
        {
            return;
        }

        _accountBusy = true;
        _accountFailureMessage = null;
        MicrosoftLoginButton.IsEnabled = false;
        StatusText.Text = "正在登录微软正版账户…";
        _loginCts?.Dispose();
        _loginCts = new CancellationTokenSource();
        var token = _loginCts.Token;
        var cancelled = false;
        try
        {
            // 公共 Azure 客户端 ID 固定使用随包内置的已批准 ID，界面不再提供自定义输入。
            var clientId = LauncherConfig.BundledMsClientId;
            AccountStatus.Text = "正在向微软申请设备码…";
            var progress = new Progress<MicrosoftLoginProgress>(OnMicrosoftLoginProgress);
            var signedIn = await _services.MicrosoftAuth.LoginAsync(clientId, progress, token);
            var account = signedIn.Account;
            _config = _config with
            {
                AccountType = "microsoft",
                MojangEmail = "",
                MsUsername = account.Username,
                MsUuid = account.Uuid,
                MsXuid = account.Xuid,
                MsAccessToken = account.AccessToken,
                MsProfileExpiresAt = account.ExpiresAt?.ToString("o") ?? "",
                MsRefreshToken = signedIn.RefreshToken,
            };
            _config.Save();
            UpdateAccountUi();
            StatusText.Text = "微软正版账户已登录";
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested)
        {
            cancelled = true;
            AccountStatus.Text = "已取消正版登录";
            StatusText.Text = "正版登录已取消";
        }
        catch (Exception ex)
        {
            _accountFailureMessage = ex.Message;
            AccountStatus.Text = $"正版登录失败：{TruncateForStatus(ex.Message, 240)}";
            StatusText.Text = "正版登录未完成";
        }
        finally
        {
            _accountBusy = false;
            CloseMicrosoftLoginDialog();
            _loginCts?.Dispose();
            _loginCts = null;
            MicrosoftLoginButton.IsEnabled = true;
            if (!cancelled && string.IsNullOrEmpty(_accountFailureMessage))
            {
                UpdateAccountUi();
            }
        }
    }

    /// <summary>状态栏只放单行短提示，避免异常原文撑爆界面。</summary>
    private static string TruncateForStatus(string value, int max = 120)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return "";
        }

        var text = value.Replace("\r", " ", StringComparison.Ordinal).Replace("\n", " ", StringComparison.Ordinal).Trim();
        return text.Length <= max ? text : string.Concat(text.AsSpan(0, max), "…");
    }

    private void MicrosoftSignOut_Click(object sender, RoutedEventArgs e)
    {
        _config = _config with
        {
            AccountType = "offline",
            MojangEmail = "",
            MsUsername = "",
            MsUuid = "",
            MsXuid = "",
            MsAccessToken = "",
            MsProfileExpiresAt = "",
            MsRefreshToken = "",
        };
        _config.Save();
        AccOffline.IsChecked = true;
        UpdateAccountUi();
        StatusText.Text = "已退出正版账户，当前使用离线身份";
    }

    private void Mem_Checked(object sender, RoutedEventArgs e)
    {
        if (!_ready)
        {
            return;
        }

        var tag = (sender as FrameworkElement)?.Tag?.ToString();
        switch (tag)
        {
            case "auto":
                _config = _config with { MemoryMode = "auto", MemoryMb = MemoryAdvisor.AutoMb() };
                MemCustomRow.Visibility = Visibility.Collapsed;
                MemHint.Text = $"自动：按物理内存一半取值，本机约 {MemoryAdvisor.FormatGb(_config.MemoryMb)}（上限 8 GB）";
                break;
            case "custom":
                _config = _config with { MemoryMode = "custom" };
                MemCustomRow.Visibility = Visibility.Visible;
                MemCustomBox.Text = MemoryAdvisor.FormatGb(_config.MemoryMb).Replace(" GB", "");
                MemHint.Text = "自定义：按填入的 GB 值写入，范围 1–32 GB";
                MemCustomBox.Focus();
                break;
            default:
                if (int.TryParse(tag, out var mb))
                {
                    _config = _config with { MemoryMode = "fixed", MemoryMb = mb };
                    MemCustomRow.Visibility = Visibility.Collapsed;
                    MemHint.Text = $"手动档位：{MemoryAdvisor.FormatGb(mb)}，需要更细的数值用「自定义」";
                }
                break;
        }

        SaveConfig(silent: true);
    }

    private void MemCustom_Changed(object sender, TextChangedEventArgs e)
    {
        if (!_ready || MemCustom.IsChecked != true)
        {
            return;
        }

        var raw = MemCustomBox.Text.Replace("GB", "").Trim();
        if (!double.TryParse(raw, out var gb) || gb <= 0)
        {
            MemCustomHint.Text = "请填数字，例如 3.5";
            return;
        }

        var mb = MemoryAdvisor.ClampCustom((int)Math.Round(gb * 1024));
        MemCustomHint.Text = $"将写入 {MemoryAdvisor.FormatGb(mb)}（按 512 MB 取整，范围 1–32 GB）";
        _config = _config with { MemoryMode = "custom", MemoryMb = mb };
        SaveConfig(silent: true);
    }

    private void SaveSettings_Click(object sender, RoutedEventArgs e) => SaveConfig();

    private void SaveConfig(bool silent = false)
    {
        try
        {
            _config = _config with
            {
                OfflineName = OfflineNameBox.Text.Trim(),
                MsClientId = LauncherConfig.BundledMsClientId,
                JvmArgs = JvmArgsBox.Text.Trim(),
                JavaPath = JavaPathBox.Text.StartsWith("未检测到") ? "" : JavaPathBox.Text.Trim(),
                LastVersion = GetSelectedVersion()?.Name ?? _config.LastVersion,
            };
            _config.Save();
            if (!silent)
            {
                SaveHint.Text = $"已保存 · {DateTime.Now:HH:mm:ss}";
                StatusText.Text = "设置已保存到 gnncfg\\config.json";
            }
        }
        catch (Exception ex)
        {
            SaveHint.Text = "保存失败";
            StatusText.Text = $"保存失败：{ex.Message}";
        }
    }

    private void DetectJava_Click(object sender, RoutedEventArgs e)
    {
        var found = JavaLocator.FindAll();
        if (found.Count == 0)
        {
            JavaPathBox.Text = "未检测到 Java，可手动放到 Program Files\\Java 后重试";
            StatusText.Text = "没有检测到本机 Java";
            return;
        }

        JavaPathBox.Text = found[0].Path;
        _config = _config with { JavaPath = found[0].Path };
        SaveConfig(silent: true);
        StatusText.Text = $"已检测到 {found.Count} 个 Java，选用最新：{System.IO.Path.GetFileName(System.IO.Path.GetDirectoryName(System.IO.Path.GetDirectoryName(found[0].Path)))}";
        SaveHint.Text = "Java 路径已更新并保存";
    }
}
