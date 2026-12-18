using System.Windows;
using System.Windows.Media;
using GNN.Core;

namespace GNN.App;

/// <summary>
/// 把 Theme.Plan 装成 WPF 画刷放到 Application.Resources。
/// XAML 侧统一用 DynamicResource 引用，换主题时整批替换条目即可刷新全界面。
/// </summary>
internal static class ThemeBrushes
{
    public static void Install(string? accentId, string? tone, Theme.ThemeOverrides? overrides = null, string? bgGradient = null)
    {
        var plan = Theme.Plan(accentId, tone, overrides);
        var resources = Application.Current.Resources;

        foreach (var pair in plan.Solid)
        {
            resources[pair.Key] = Solid(pair.Value);
        }

        resources["BgBrush"] = MakeFill(Theme.BgFill(tone, bgGradient));
        resources["AccentFillBrush"] = MakeFill(plan.Fill);
        resources["AccentHoverFillBrush"] = MakeFill(plan.HoverFill);
        resources["AccentSoftFillBrush"] = MakeFill(plan.SoftFill);
        resources["ButtonFillBrush"] = MakeFill(plan.ButtonFill);
        resources["ButtonHoverFillBrush"] = MakeFill(plan.ButtonHoverFill);
    }

    public static void Install(LauncherConfig config) =>
        Install(config.AccentColor, config.ThemeTone, OverridesOf(config), config.BgGradient);

    public static Theme.ThemeOverrides OverridesOf(LauncherConfig config) =>
        new(config.TextColor, config.DimColor, config.ButtonColor, config.ButtonTextColor);

    public static Brush MakeFill(Theme.FillSpec spec)
    {
        if (!spec.IsGradient)
        {
            return Solid(spec.Stops.Count > 0 ? spec.Stops[0] : Theme.DefaultAccent);
        }

        var radians = spec.Angle * Math.PI / 180;
        var dx = Math.Cos(radians) / 2;
        var dy = Math.Sin(radians) / 2;

        var brush = new LinearGradientBrush
        {
            MappingMode = BrushMappingMode.RelativeToBoundingBox,
            StartPoint = new Point(0.5 - dx, 0.5 + dy),
            EndPoint = new Point(0.5 + dx, 0.5 - dy),
        };

        for (var i = 0; i < spec.Stops.Count; i++)
        {
            var offset = spec.Stops.Count == 1 ? 0 : (double)i / (spec.Stops.Count - 1);
            brush.GradientStops.Add(new GradientStop(Parse(spec.Stops[i]), offset));
        }

        brush.Freeze();
        return brush;
    }

    private static SolidColorBrush Solid(string hex)
    {
        var brush = new SolidColorBrush(Parse(hex));
        brush.Freeze();
        return brush;
    }

    private static Color Parse(string hex) =>
        (Color)ColorConverter.ConvertFromString("#" + Theme.NormalizeAccent(hex));
}
