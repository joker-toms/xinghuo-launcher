using GNN.Core;
using Xunit;

namespace GNN.Tests;

public class ThemeTests
{
    [Theory]
    [InlineData("46a8ff", "46A8FF")]
    [InlineData("#FF8A3D", "FF8A3D")]
    [InlineData("  #a780ff  ", "A780FF")]
    [InlineData("", Theme.DefaultAccent)]
    [InlineData("12345", Theme.DefaultAccent)]
    [InlineData("ZZZZZZ", Theme.DefaultAccent)]
    public void NormalizeAccent_FallsBackToDefaultOnGarbage(string input, string expected)
    {
        Assert.Equal(expected, Theme.NormalizeAccent(input));
    }

    [Theory]
    [InlineData("46A8FF", true)]
    [InlineData("#46A8FF", true)]
    [InlineData("46A8", false)]
    [InlineData("GGGGGG", false)]
    [InlineData("", false)]
    public void IsHex_OnlyAcceptsSixDigits(string input, bool expected)
    {
        Assert.Equal(expected, Theme.IsHex(input));
    }

    [Fact]
    public void OptionalHex_TreatsEmptyOrGarbageAsFollowTone()
    {
        Assert.Null(Theme.OptionalHex(""));
        Assert.Null(Theme.OptionalHex("   "));
        Assert.Null(Theme.OptionalHex("abc"));
        Assert.Equal("1F2026", Theme.OptionalHex("#1f2026"));
    }

    [Fact]
    public void Tones_ContainFourDarkAndFourLightPalettes()
    {
        Assert.Equal(8, Theme.Tones.Count);
        Assert.Equal(4, Theme.Tones.Count(t => !t.Surfaces.IsLight));
        Assert.Equal(4, Theme.Tones.Count(t => t.Surfaces.IsLight));

        foreach (var tone in Theme.Tones)
        {
            Assert.All(
                new[]
                {
                    tone.Surfaces.Bg, tone.Surfaces.Sunken, tone.Surfaces.Panel,
                    tone.Surfaces.Card, tone.Surfaces.Row, tone.Surfaces.Control,
                    tone.Surfaces.Line, tone.Surfaces.Text, tone.Surfaces.Dim, tone.Surfaces.Muted,
                },
                value => Assert.True(Theme.IsHex(value), $"{tone.Key} 里有非法色值 {value}"));
            Assert.NotEqual(tone.Surfaces.Bg, tone.Surfaces.Card);
        }
    }

    [Fact]
    public void LightTones_DarkenTextAndKeepContrastAgainstCard()
    {
        var paper = Theme.Surfaces("paper");
        Assert.True(paper.IsLight);
        Assert.True(Lum(paper.Text) < 90, "浅色基调正文应是深色字");
        Assert.True(Lum(paper.Bg) > 230, "纸白底色应接近白");
        Assert.True(Lum(paper.Dim) > Lum(paper.Text), "次要文字应比正文浅一档");
    }

    [Fact]
    public void Accents_AreTenDistinctSolidColors()
    {
        Assert.Equal(10, Theme.Accents.Count);
        Assert.Equal(10, Theme.Accents.Select(a => a.Id).Distinct().Count());
        Assert.All(Theme.Accents, accent =>
        {
            Assert.True(Theme.IsHex(accent.Id));
            Assert.Single(accent.Stops);
        });
    }

    [Fact]
    public void Gradients_AreFiveTwoStopPresetsWithHexStops()
    {
        Assert.Equal(5, Theme.Gradients.Count);
        Assert.All(Theme.Gradients, gradient =>
        {
            Assert.StartsWith(Theme.GradientPrefix, gradient.Id);
            Assert.Equal(2, gradient.Stops.Count);
            Assert.All(gradient.Stops, stop => Assert.True(Theme.IsHex(stop)));
        });
    }

    [Fact]
    public void AccentText_IsDarkenedOnLightTonesAndKeptOnDark()
    {
        var dark = Theme.AccentText("FF8A3D", "graphite");
        var light = Theme.AccentText("FF8A3D", "paper");
        Assert.Equal("FF8A3D", dark);
        Assert.True(Lum(light) < Lum(dark), "浅色基调下强调文字要压暗");
    }

    [Fact]
    public void Plan_ShipsEveryBrushKeyIncludingTextAndButtonInk()
    {
        var plan = Theme.Plan("FF5C8A", "warm");
        foreach (var key in new[]
                 {
                     "BgBrush", "SunkenBrush", "PanelBrush", "CardBrush", "RowBrush", "ControlBrush",
                     "LineBrush", "TextBrush", "DimBrush", "MutedBrush", "AccentBrush", "AccentTextBrush",
                     "AccentSoftBrush", "AccentEdgeBrush", "AccentInkBrush", "ButtonInkBrush",
                     "OkSoftBrush", "OkEdgeBrush", "OkTextBrush", "OkDotBrush",
                 })
        {
            Assert.True(plan.Solid.ContainsKey(key), $"缺画刷 {key}");
            Assert.True(Theme.IsHex(plan.Solid[key]), $"{key} 色值不合法");
        }

        Assert.False(plan.ButtonFill.IsGradient);
        Assert.Equal("FF5C8A", plan.ButtonFill.Stops[0]);
        Assert.Equal(Theme.Surfaces("warm").Text, plan.Solid["TextBrush"]);
    }


    [Fact]
    public void Plan_OverridesSwitchTextAndButtonColours()
    {
        var overrides = new Theme.ThemeOverrides(
            TextHex: "123456", DimHex: "345678", ButtonHex: "00AA88", ButtonInkHex: "FFFFFF");
        var plan = Theme.Plan("grad:sunset", "paper", overrides);

        Assert.Equal("123456", plan.Solid["TextBrush"]);
        Assert.Equal("345678", plan.Solid["DimBrush"]);
        Assert.False(plan.ButtonFill.IsGradient);
        Assert.Equal("00AA88", plan.ButtonFill.Stops[0]);
        Assert.Equal("FFFFFF", plan.Solid["ButtonInkBrush"]);
    }

    [Fact]
    public void Plan_WithoutButtonOverrideFollowsAccentGradient()
    {
        var plan = Theme.Plan("grad:aurora", "black");
        Assert.True(plan.ButtonFill.IsGradient);
        Assert.True(plan.ButtonHoverFill.IsGradient);
        Assert.Equal(Theme.Option("grad:aurora").Stops[0], plan.ButtonFill.Stops[0]);
        Assert.Equal(plan.ButtonFill.Angle, plan.ButtonHoverFill.Angle);
    }

    [Fact]
    public void Plan_LightToneUsesLightOkPillAndDarkText()
    {
        var light = Theme.Plan("46A8FF", "paper");
        var dark = Theme.Plan("46A8FF", "graphite");

        Assert.Equal("E8EDE3", light.Solid["OkSoftBrush"]);
        Assert.Equal("1C231C", dark.Solid["OkSoftBrush"]);
        Assert.True(Lum(light.Solid["TextBrush"]) < Lum(dark.Solid["TextBrush"]));
    }

    [Theory]
    [InlineData("D9B36B", "141018")]
    [InlineData("161616", "FFFFFF")]
    public void Ink_FlipsByLuminance(string accent, string expected)
    {
        Assert.Equal(expected, Theme.Ink(accent));
    }

    [Fact]
    public void BaseHex_TakesFirstStopOfGradient()
    {
        Assert.Equal("B6E05A", Theme.BaseHex("grad:forest"));
        Assert.Equal("A780FF", Theme.BaseHex("A780FF"));
    }

    [Fact]
    public void BgFill_PureFollowsToneBackground()
    {
        var paper = Theme.BgFill("paper", "");
        var graphite = Theme.BgFill("graphite", null);

        Assert.False(paper.IsGradient);
        Assert.Equal(Theme.Surfaces("paper").Bg, paper.Stops[0]);
        Assert.Equal(Theme.Surfaces("graphite").Bg, graphite.Stops[0]);
    }

    [Fact]
    public void BgFill_GradientStartsFromToneAndStaysLowKey()
    {
        var light = Theme.BgFill("mist", "bg:jade");
        var dark = Theme.BgFill("navy", "bg:jade");

        Assert.True(light.IsGradient);
        Assert.True(dark.IsGradient);
        Assert.Equal(Theme.Surfaces("mist").Bg, light.Stops[0]);
        Assert.Equal(Theme.Surfaces("navy").Bg, dark.Stops[0]);
        Assert.NotEqual(light.Stops[0], light.Stops[1]);
        Assert.NotEqual(dark.Stops[0], dark.Stops[1]);
        Assert.NotEqual(light.Stops[1], dark.Stops[1]);
    }

    [Fact]
    public void BgGradient_NormalizesAndNames()
    {
        Assert.Equal("bg:jade", Theme.NormalizeBgGradient("BG:JADE"));
        Assert.Equal("", Theme.NormalizeBgGradient("bg:unknown"));
        Assert.Equal("纯色", Theme.BgGradientName(""));
        Assert.Equal("青岚", Theme.BgGradientName("bg:jade"));
        Assert.Equal(6, Theme.BgGradients.Count);
    }

    private static double Lum(string hex)
    {
        var r = Convert.ToInt32(hex[..2], 16);
        var g = Convert.ToInt32(hex[2..4], 16);
        var b = Convert.ToInt32(hex[4..], 16);
        return (0.299 * r) + (0.587 * g) + (0.114 * b);
    }
}
