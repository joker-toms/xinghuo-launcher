using GNN.Core;
using Xunit;

namespace GNN.Tests;

public class UiFontTests
{
    [Fact]
    public void Options_StartWithSystemDefaultAndStayDistinct()
    {
        Assert.NotEmpty(UiFont.Options);
        Assert.Equal(UiFont.DefaultStack, UiFont.Options[0].Stack);
        Assert.Equal(8, UiFont.Options.Count);
        Assert.Equal(8, UiFont.Options.Select(o => o.Stack).Distinct().Count());
        Assert.All(UiFont.Options, option =>
        {
            Assert.False(string.IsNullOrWhiteSpace(option.Name));
            Assert.Contains("Microsoft YaHei UI", option.Stack);
        });
    }

    [Fact]
    public void Normalize_EmptyFallsBackToSystemDefault()
    {
        Assert.Equal(UiFont.DefaultStack, UiFont.Normalize(null));
        Assert.Equal(UiFont.DefaultStack, UiFont.Normalize("   "));
        Assert.Equal("KaiTi, Microsoft YaHei UI", UiFont.Normalize("  KaiTi, Microsoft YaHei UI  "));
    }

    [Fact]
    public void NameOf_RecognisesPresetAndFallsBackToCustom()
    {
        Assert.Equal("系统默认", UiFont.NameOf(""));
        Assert.Equal("楷体", UiFont.NameOf("KaiTi, Microsoft YaHei UI"));
        Assert.Equal("自定义", UiFont.NameOf("HarmonyOS Sans SC"));
    }

    [Fact]
    public void ScaleOptions_OfferFourOrderedPresetsIncludingStandard()
    {
        Assert.Equal(4, UiFont.ScaleOptions.Count);
        Assert.Equal(UiFont.ScaleOptions.OrderBy(o => o.Value), UiFont.ScaleOptions);
        Assert.Contains(UiFont.ScaleOptions, o => Math.Abs(o.Value - UiFont.DefaultScale) < 0.001);
        Assert.All(UiFont.ScaleOptions, option => Assert.Contains("%", option.Name));
    }

    [Theory]
    [InlineData(0, 1.0)]
    [InlineData(-1, 1.0)]
    [InlineData(double.NaN, 1.0)]
    [InlineData(0.5, 0.85)]
    [InlineData(1.1, 1.1)]
    [InlineData(9, 1.35)]
    public void NormalizeScale_ClampsOutliersToSafeRange(double input, double expected)
    {
        Assert.Equal(expected, UiFont.NormalizeScale(input), 3);
    }

    [Fact]
    public void ScaleName_ReturnsPresetNameOrPercent()
    {
        Assert.Equal("标准 100%", UiFont.ScaleName(1.0));
        Assert.Equal("大 110%", UiFont.ScaleName(1.1));
        Assert.Equal("115%", UiFont.ScaleName(1.15));
    }
}
