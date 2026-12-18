using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Media;

namespace GNN.App;

/// <summary>
/// 界面字号缩放：只按比例改文字大小，不动窗口尺寸、控件高度与页面布局。
/// 每处字号第一次出现时记下原始值（存附加属性），之后按倍率换算；
/// 之后新建的控件（列表虚拟化、动态生成的卡片）在 Loaded 时补算，滚动出来也不会回到原字号。
/// </summary>
public static class UiFontScale
{
    private static readonly DependencyProperty BaseFontSizeProperty = DependencyProperty.RegisterAttached(
        "BaseFontSize",
        typeof(double),
        typeof(UiFontScale),
        new PropertyMetadata(double.NaN));

    private static double _scale = 1.0;
    private static bool _hooked;

    /// <summary>挂一次 Loaded 钩子，覆盖后续延迟生成的可视元素。</summary>
    public static void Attach()
    {
        if (_hooked)
        {
            return;
        }

        _hooked = true;
        EventManager.RegisterClassHandler(
            typeof(FrameworkElement),
            FrameworkElement.LoadedEvent,
            new RoutedEventHandler(OnLoaded),
            true);
    }

    public static void Apply(FrameworkElement root, double scale)
    {
        _scale = scale;
        ApplyElement(root);
        if (!ReferenceEquals(root, null))
        {
            foreach (var child in Descendants(root))
            {
                ApplyElement(child);
            }
        }
    }

    private static void OnLoaded(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement element)
        {
            ApplyElement(element);
        }
    }

    private static void ApplyElement(FrameworkElement element)
    {
        if (element is not Control && element is not TextBlock)
        {
            return;
        }

        var stored = (double)element.GetValue(BaseFontSizeProperty);
        double baseSize;
        if (!double.IsNaN(stored))
        {
            baseSize = stored;
        }
        else
        {
            var source = DependencyPropertyHelper.GetValueSource(element, TextElement.FontSizeProperty).BaseValueSource;
            if (source is BaseValueSource.Inherited or BaseValueSource.Default or BaseValueSource.Unknown)
            {
                return;
            }

            baseSize = (double)element.GetValue(TextElement.FontSizeProperty);
            if (double.IsNaN(baseSize) || baseSize <= 0)
            {
                return;
            }

            element.SetValue(BaseFontSizeProperty, baseSize);
        }

        var target = Math.Round(baseSize * _scale, 2);
        if (Math.Abs((double)element.GetValue(TextElement.FontSizeProperty) - target) > 0.001)
        {
            element.SetValue(TextElement.FontSizeProperty, target);
        }
    }

    private static IEnumerable<FrameworkElement> Descendants(DependencyObject root)
    {
        var count = VisualTreeHelper.GetChildrenCount(root);
        for (var i = 0; i < count; i++)
        {
            var child = VisualTreeHelper.GetChild(root, i);
            if (child is FrameworkElement element)
            {
                yield return element;
            }

            foreach (var nested in Descendants(child))
            {
                yield return nested;
            }
        }
    }
}