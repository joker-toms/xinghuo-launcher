// 星火启动器 · 微软正版登录设备码弹窗
using System.Diagnostics;
using System.Windows;
using GNN.App.Services;

namespace GNN.App;

/// <summary>
/// 点击「一键登录微软账户」后弹出的设备码引导窗：只说明操作流程，提供重新打开登录页与重新复制设备码两个动作。
/// 关闭窗口时通过 <see cref="CancelRequested"/> 通知主窗口取消等待中的登录。
/// </summary>
public partial class MicrosoftLoginDialog : Window
{
    private readonly string _openUrl;
    private readonly string _userCode;

    public event Action? CancelRequested;

    public MicrosoftLoginDialog(MicrosoftLoginProgress info)
    {
        InitializeComponent();
        _openUrl = PickOpenUrl(info);
        _userCode = (info.UserCode ?? "").Trim();
        CodeText.Text = string.IsNullOrEmpty(_userCode) ? "—" : _userCode;
        OpenPageButton.IsEnabled = _openUrl.Length > 0;
        CopyButton.IsEnabled = _userCode.Length > 0;
        Closed += (_, _) => CancelRequested?.Invoke();
    }

    /// <summary>供自检/单测核对：当前要打开的设备码授权地址。</summary>
    public string OpenUrl => _openUrl;

    public string UserCode => _userCode;

    private static string PickOpenUrl(MicrosoftLoginProgress info)
    {
        var candidate = string.IsNullOrWhiteSpace(info.VerificationUriComplete)
            ? info.VerificationUri
            : info.VerificationUriComplete;
        return Uri.TryCreate(candidate, UriKind.Absolute, out var uri) && uri.Scheme is "http" or "https"
            ? uri.ToString()
            : "";
    }

    /// <summary>重新调用默认浏览器打开设备码登录授权页；失败时保留可手动复制的链接提示。</summary>
    public bool OpenAuthorizationPage()
    {
        if (_openUrl.Length == 0)
        {
            ActionFeedback.Text = "没有可打开的授权链接，请回到主窗口重新点击登录。";
            return false;
        }

        try
        {
            Process.Start(new ProcessStartInfo(_openUrl) { UseShellExecute = true });
            ActionFeedback.Text = "已在浏览器中打开登录授权页，输入设备码并同意授权即可。";
            return true;
        }
        catch
        {
            ActionFeedback.Text = $"浏览器打开失败，请手动访问：{_openUrl}";
            return false;
        }
    }

    /// <summary>重新把设备码写入剪贴板。</summary>
    public bool CopyUserCode()
    {
        if (_userCode.Length == 0)
        {
            ActionFeedback.Text = "当前没有设备码，请关闭后重新点击登录。";
            return false;
        }

        try
        {
            Clipboard.SetText(_userCode, TextDataFormat.Text);
            ActionFeedback.Text = $"设备码 {_userCode} 已复制到剪贴板，可直接粘贴到浏览器。";
            return true;
        }
        catch
        {
            ActionFeedback.Text = $"剪贴板不可用，请手动选中设备码 {_userCode} 复制。";
            return false;
        }
    }

    private void OpenPage_Click(object sender, RoutedEventArgs e) => OpenAuthorizationPage();

    private void CopyCode_Click(object sender, RoutedEventArgs e) => CopyUserCode();

    private void Close_Click(object sender, RoutedEventArgs e) => Close();
}