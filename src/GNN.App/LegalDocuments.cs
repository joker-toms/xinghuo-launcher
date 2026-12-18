// 星火启动器 · 内置协议文本（随单文件 exe 嵌入，运行时不依赖外部文档；中英双语按当前语言拆分显示）
using System.Globalization;
using System.IO;
using System.Reflection;
using System.Text;

namespace GNN.App;

public static class LegalDocuments
{
    /// <summary>协议当前版本：与 docs\用户协议.txt、docs\软件许可协议.txt 顶部版本号一致；变更协议文本时同步修改。</summary>
    public const string CurrentVersion = "2026-12-18";

    public const string Chinese = "zh-CN";
    public const string English = "en-US";

    public const string UserAgreementTitleZh = "用户协议";
    public const string UserAgreementTitleEn = "User Agreement";
    public const string SoftwareLicenseTitleZh = "软件许可协议";
    public const string SoftwareLicenseTitleEn = "Software License Agreement";

    public static string UserAgreement => Load("GNN.App.Legal.UserAgreement.txt");

    public static string SoftwareLicense => Load("GNN.App.Legal.SoftwareLicense.txt");

    /// <summary>把配置里的语言（空/未知 = 跟随系统）解析为 zh-CN 或 en-US。</summary>
    public static string ResolveLanguage(string? configured)
    {
        if (!string.IsNullOrWhiteSpace(configured))
        {
            var value = configured.Trim();
            if (value.StartsWith("zh", StringComparison.OrdinalIgnoreCase))
            {
                return Chinese;
            }

            if (value.StartsWith("en", StringComparison.OrdinalIgnoreCase))
            {
                return English;
            }
        }

        var ui = CultureInfo.CurrentUICulture.TwoLetterISOLanguageName;
        return string.Equals(ui, "zh", StringComparison.OrdinalIgnoreCase) ? Chinese : English;
    }

    public static bool IsChinese(string language) =>
        string.Equals(language, Chinese, StringComparison.OrdinalIgnoreCase)
        || language.StartsWith("zh", StringComparison.OrdinalIgnoreCase);

    public static string UserAgreementTitle(string language) =>
        IsChinese(language) ? UserAgreementTitleZh : UserAgreementTitleEn;

    public static string SoftwareLicenseTitle(string language) =>
        IsChinese(language) ? SoftwareLicenseTitleZh : SoftwareLicenseTitleEn;

    /// <summary>按语言返回《用户协议》单语全文（含标题与版本头）。</summary>
    public static string UserAgreementFor(string language) => BuildUserAgreement(ResolveLanguage(language));

    /// <summary>按语言返回《软件许可协议》单语全文（含标题、版本头与第三方 MIT 声明）。</summary>
    public static string SoftwareLicenseFor(string language) => BuildSoftwareLicense(ResolveLanguage(language));

    private static string BuildUserAgreement(string language)
    {
        var (zh, en) = SplitBilingual(UserAgreement);
        if (IsChinese(language))
        {
            return $"星火启动器 GNN 用户协议\n\n版本：{CurrentVersion}\n适用软件：星火启动器 GNN 0.0.7（Windows 版）\n\n{zh}";
        }

        return $"GNN Spark Launcher User Agreement\n\nVersion: {CurrentVersion}\nSoftware: GNN Spark Launcher 0.0.7 (Windows Edition)\n\n{en}";
    }

    private static string BuildSoftwareLicense(string language)
    {
        var (zh, en) = SplitBilingual(SoftwareLicense);
        if (IsChinese(language))
        {
            return $"星火启动器 GNN 软件许可协议（含第三方组件声明）\n\n版本：{CurrentVersion}\n适用软件：星火启动器 GNN 0.0.7（Windows 版）\n\n{zh}";
        }

        return $"GNN Spark Launcher Software License Agreement (with Third-Party Notices)\n\nVersion: {CurrentVersion}\nSoftware: GNN Spark Launcher 0.0.7 (Windows Edition)\n\n{en}";
    }

    /// <summary>把双语原文按「中文版 / English Version」标记拆成中、英两段，并去掉分隔线。</summary>
    private static (string Chinese, string English) SplitBilingual(string text)
    {
        var lines = text.Replace("\r\n", "\n", StringComparison.Ordinal).Split('\n');
        var zhStart = Array.FindIndex(lines, l => l.Trim() == "中文版");
        var enStart = Array.FindIndex(lines, l => l.Trim() == "English Version");
        if (zhStart < 0 || enStart < 0 || enStart <= zhStart)
        {
            return (text.Trim(), text.Trim());
        }

        var zh = CleanSection(lines, zhStart + 1, enStart - 1);
        var en = CleanSection(lines, enStart + 1, lines.Length - 1);
        return (zh, en);
    }

    private static string CleanSection(string[] lines, int start, int end)
    {
        while (start <= end && IsSeparator(lines[start]))
        {
            start++;
        }

        while (end >= start && IsSeparator(lines[end]))
        {
            end--;
        }

        return string.Join('\n', lines[start..(end + 1)]).Trim();
    }

    private static bool IsSeparator(string line)
    {
        var t = line.Trim();
        return t.Length == 0 || t.All(c => c is '=' or '-');
    }

    private static string Load(string resourceName)
    {
        using var stream = Assembly.GetExecutingAssembly().GetManifestResourceStream(resourceName);
        if (stream is null)
        {
            return "（协议文本缺失：请重新获取完整分发包）";
        }

        using var reader = new StreamReader(stream, Encoding.UTF8, detectEncodingFromByteOrderMarks: true);
        return reader.ReadToEnd().Replace("\r\n", "\n", StringComparison.Ordinal).Trim();
    }
}