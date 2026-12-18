using System.Globalization;
using System.Windows.Data;

namespace GNN.App;

/// <summary>把规则分类英文键翻成中文标签，界面不显示内部键名。</summary>
public sealed class CategoryNameConverter : IValueConverter
{
    private static readonly Dictionary<string, string> Names = new(StringComparer.OrdinalIgnoreCase)
    {
        ["memory"] = "内存",
        ["dependency"] = "依赖",
        ["version"] = "版本",
        ["java"] = "Java",
        ["mixin"] = "Mixin",
        ["duplicate"] = "重复模组",
        ["graphics"] = "显卡",
        ["access"] = "权限",
        ["world"] = "存档",
        ["stack"] = "栈溢出",
        ["driver"] = "驱动",
        ["forge"] = "加载器",
    };

    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        return NameOf(value as string ?? "");
    }

    public static string NameOf(string key) =>
        Names.TryGetValue(key, out var name) ? name : key;

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        throw new NotSupportedException();
}

/// <summary>0–1 置信度显示成百分比整数。</summary>
public sealed class PercentConverter : IValueConverter
{
    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        value is double d ? d.ToString("P0", culture) : "—";

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        throw new NotSupportedException();
}
