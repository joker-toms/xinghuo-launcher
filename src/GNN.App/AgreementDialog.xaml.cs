// 星火启动器 · 首次启动/协议更新确认窗（按语言显示中文或英文协议）
using System.Windows;

namespace GNN.App;

/// <summary>
/// 协议确认弹窗：按当前语言（中文 / English）显示对应语言的协议入口与按钮文案，
/// 勾选同意后才能继续；ShowDialog 返回 true 表示同意。
/// </summary>
public partial class AgreementDialog : Window
{
    private readonly string _language;

    public AgreementDialog(string language)
    {
        InitializeComponent();
        _language = LegalDocuments.ResolveLanguage(language);
        ApplyLanguage();
    }

    public string DocLanguage => _language;

    /// <summary>供自检/测试直接设置勾选状态。</summary>
    public bool IsAgreed
    {
        get => AgreeBox.IsChecked == true;
        set => AgreeBox.IsChecked = value;
    }

    private void ApplyLanguage()
    {
        if (LegalDocuments.IsChinese(_language))
        {
            Title = "用户协议与软件许可协议";
            HeaderTitle.Text = "用户协议与软件许可协议";
            HeaderSub.Text = "首次使用前请阅读并同意以下协议";
            IntroText.Text = "协议说明本软件的第三方工具性质、与 Mojang / Microsoft 等权利人无关联、离线模式与账户使用规范、第三方服务风险以及免责与责任限制条款。请点击查看全文后再选择是否同意。";
            UserTitleText.Text = "《用户协议》";
            UserDescText.Text = "账户与使用规范 · 第三方服务 · 免责声明";
            LicenseTitleText.Text = "《软件许可协议》";
            LicenseDescText.Text = "许可范围 · 知识产权 · 第三方组件声明";
            ViewUserButton.Content = "查看";
            ViewLicenseButton.Content = "查看";
            AgreeBoxText.Text = "我已阅读并同意《用户协议》与《软件许可协议》";
            DeclineButton.Content = "不同意并退出";
            ContinueButton.Content = "同意并继续";
            UpdateAgreeHint();
            return;
        }

        Title = "User Agreement & Software License Agreement";
        HeaderTitle.Text = "User Agreement & Software License Agreement";
        HeaderSub.Text = "Please read and agree before first use";
        IntroText.Text = "These agreements explain that this is an independent third-party tool with no affiliation to Mojang / Microsoft, the rules for offline mode and accounts, third-party service risks, and the disclaimer and limitation of liability. Open the full text before choosing.";
        UserTitleText.Text = "User Agreement";
        UserDescText.Text = "Accounts & acceptable use · Third-party services · Disclaimer";
        LicenseTitleText.Text = "Software License Agreement";
        LicenseDescText.Text = "License scope · Intellectual property · Third-party notices";
        ViewUserButton.Content = "View";
        ViewLicenseButton.Content = "View";
        AgreeBoxText.Text = "I have read and agree to the User Agreement and Software License Agreement";
        DeclineButton.Content = "Decline & Exit";
        ContinueButton.Content = "Agree & Continue";
        UpdateAgreeHint();
    }

    private void UpdateAgreeHint()
    {
        var chinese = LegalDocuments.IsChinese(_language);
        if (AgreeBox.IsChecked == true)
        {
            AgreeHint.Text = chinese
                ? "已同意；点击「同意并继续」开始使用星火启动器。"
                : "Agreed. Click \"Agree & Continue\" to start GNN Spark Launcher.";
        }
        else
        {
            AgreeHint.Text = chinese
                ? "勾选后才能继续；同意记录仅保存在本机 gnncfg\\config.json。"
                : "Check the box to continue. Your consent is stored only in local gnncfg\\config.json.";
        }
    }

    private void ViewDocument_Click(object sender, RoutedEventArgs e)
    {
        var tag = (sender as FrameworkElement)?.Tag?.ToString();
        var isLicense = string.Equals(tag, "license", StringComparison.Ordinal);
        var viewer = new LegalDocumentDialog(
            isLicense
                ? LegalDocuments.SoftwareLicenseTitle(_language)
                : LegalDocuments.UserAgreementTitle(_language),
            isLicense
                ? LegalDocuments.SoftwareLicenseFor(_language)
                : LegalDocuments.UserAgreementFor(_language),
            _language)
        {
            Owner = this,
        };
        viewer.ShowDialog();
    }

    private void AgreeBox_Changed(object sender, RoutedEventArgs e)
    {
        if (ContinueButton is null)
        {
            return;
        }

        ContinueButton.IsEnabled = AgreeBox.IsChecked == true;
        UpdateAgreeHint();
    }

    private void Continue_Click(object sender, RoutedEventArgs e)
    {
        if (AgreeBox.IsChecked != true)
        {
            return;
        }

        DialogResult = true;
    }

    private void Decline_Click(object sender, RoutedEventArgs e)
    {
        DialogResult = false;
    }
}