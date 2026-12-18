// 星火启动器 · 协议文本查看窗（按当前语言显示单语全文）
using System.Windows;

namespace GNN.App;

/// <summary>只读显示一份内置协议全文（按语言显示中文版或英文版），支持滚动与选中复制。</summary>
public partial class LegalDocumentDialog : Window
{
    private readonly string _language;

    public LegalDocumentDialog(string title, string content, string language)
    {
        InitializeComponent();
        _language = LegalDocuments.ResolveLanguage(language);
        var chinese = LegalDocuments.IsChinese(_language);
        Title = title;
        TitleText.Text = title;
        MetaText.Text = chinese
            ? $"中文 · 版本 {LegalDocuments.CurrentVersion}"
            : $"English · Version {LegalDocuments.CurrentVersion}";
        HintText.Text = chinese ? "文本可滚动查看并选中复制" : "Scrollable read-only text; select to copy";
        CloseButton.Content = chinese ? "关闭" : "Close";
        BodyText.Text = content ?? "";
    }

    private void Close_Click(object sender, RoutedEventArgs e) => Close();
}