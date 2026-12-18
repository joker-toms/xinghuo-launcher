// 星火启动器 · 界面字体缩放与启动动画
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
    // ── 个性化：界面字体 ─────────────────────────────────────────
    private void InitFontUi()
    {
        foreach (var option in UiFont.Options)
        {
            var button = new RadioButton
            {
                Style = (Style)FindResource("SegmentStyle"),
                Content = option.Name,
                Tag = option.Stack,
                GroupName = "uiFont",
                FontSize = 11.5,
            };
            button.Checked += Font_Checked;
            FontPanel.Children.Add(button);
            _fontButtons.Add(button);
        }

        foreach (var option in UiFont.ScaleOptions)
        {
            var button = new RadioButton
            {
                Style = (Style)FindResource("SegmentStyle"),
                Content = option.Name,
                Tag = option.Value,
                GroupName = "uiFontScale",
                FontSize = 11.5,
            };
            button.Checked += FontScale_Checked;
            FontScalePanel.Children.Add(button);
            _scaleButtons.Add(button);
        }
    }

    /// <summary>字体挂在窗口上靠属性继承下发；路径/日志/色值框仍保持等宽字体。</summary>
    private void ApplyFont()
    {
        FontFamily = new FontFamily(UiFont.Normalize(_config.FontFamily));
        UiFontScale.Apply(this, UiFont.NormalizeScale(_config.FontScale));
    }

    /// <summary>仅供截图自检：临时套用字号，不写配置。</summary>
    public void PreviewFontScale(double scale)
    {
        _previewScale = UiFont.NormalizeScale(scale);
        UiFontScale.Apply(this, _previewScale);
    }

    protected override void OnContentRendered(EventArgs e)
    {
        base.OnContentRendered(e);
        if (_previewScale > 0)
        {
            UiFontScale.Apply(this, _previewScale);
        }
    }

    /// <summary>自检：字号只改文字尺寸，窗口宽度与落盘值应可还原。</summary>
    public string SelfCheckFontScale()
    {
        var problems = new List<string>();
        try
        {
            var original = PageTitle.FontSize;
            var width = ActualWidth;

            _scaleAppliedAt = DateTime.MinValue;
            _scaleButtons.First(b => b.Tag is double v && Math.Abs(v - 1.1) < 0.001).IsChecked = true;
            if (Math.Abs(PageTitle.FontSize - Math.Round(original * 1.1, 2)) > 0.05)
            {
                problems.Add($"110% 后标题字号={PageTitle.FontSize} 期望 {Math.Round(original * 1.1, 2)}");
            }

            if (Math.Abs(ActualWidth - width) > 0.5)
            {
                problems.Add($"窗口宽度从 {width} 变成 {ActualWidth}，字号不该改窗口");
            }

            if (Math.Abs(LauncherConfig.Load().FontScale - 1.1) > 0.001)
            {
                problems.Add($"落盘字号={LauncherConfig.Load().FontScale} 期望 1.1");
            }

            _scaleAppliedAt = DateTime.MinValue;
            _scaleButtons.First(b => b.Tag is double v && Math.Abs(v - 1.0) < 0.001).IsChecked = true;
            if (Math.Abs(PageTitle.FontSize - original) > 0.05)
            {
                problems.Add($"还原后标题字号={PageTitle.FontSize} 期望 {original}");
            }

            if (Math.Abs(LauncherConfig.Load().FontScale - 1.0) > 0.001)
            {
                problems.Add("还原后配置字号应为 1.0");
            }
        }
        catch (Exception ex)
        {
            problems.Add($"{ex.GetType().Name}: {ex.Message}");
        }

        return problems.Count == 0 ? "ok" : "fail: " + string.Join(" / ", problems);
    }

    private void SyncFontUi()
    {
        var stack = UiFont.Normalize(_config.FontFamily);
        foreach (var button in _fontButtons)
        {
            button.IsChecked = string.Equals(button.Tag?.ToString(), stack, StringComparison.OrdinalIgnoreCase);
        }

        var scale = UiFont.NormalizeScale(_config.FontScale);
        foreach (var button in _scaleButtons)
        {
            button.IsChecked = button.Tag is double value && Math.Abs(value - scale) < 0.001;
        }

        var fontText = string.IsNullOrWhiteSpace(_config.FontFamily)
            ? "当前跟随系统：微软雅黑"
            : $"当前：{UiFont.NameOf(stack)}（{stack}）";
        FontHint.Text = $"{fontText}；字号 {UiFont.ScaleName(scale)}（只放大文字，窗口与布局不变）；路径、日志、色值框保持等宽字体";
    }

    private void Font_Checked(object sender, RoutedEventArgs e)
    {
        if (!_ready || _syncingTheme)
        {
            return;
        }

        var stack = (sender as FrameworkElement)?.Tag?.ToString() ?? "";
        if (stack.Equals(UiFont.Normalize(_config.FontFamily), StringComparison.OrdinalIgnoreCase))
        {
            return;
        }

        _config = _config with { FontFamily = stack == UiFont.DefaultStack ? "" : stack };
        ApplyFont();
        SyncFontUi();
        SaveConfig(silent: true);
        StatusText.Text = $"界面字体已换成{UiFont.NameOf(stack)}";
    }

    private void FontScale_Checked(object sender, RoutedEventArgs e)
    {
        if (!_ready || _syncingTheme)
        {
            return;
        }

        // 缩放会立刻改变窗口尺寸、按钮随布局移动；紧接着落下的同一次点击要忽略，避免跳到相邻档位。
        if ((DateTime.UtcNow - _scaleAppliedAt).TotalMilliseconds < 350)
        {
            SyncFontUi();
            return;
        }

        var scale = (sender as FrameworkElement)?.Tag is double value
            ? UiFont.NormalizeScale(value)
            : UiFont.DefaultScale;
        if (Math.Abs(scale - UiFont.NormalizeScale(_config.FontScale)) < 0.001)
        {
            SyncFontUi();
            return;
        }

        _config = _config with { FontScale = scale };
        ApplyFont();
        _scaleAppliedAt = DateTime.UtcNow;
        SyncFontUi();
        SaveConfig(silent: true);
        StatusText.Text = $"界面字号已调为{UiFont.ScaleName(scale)}";
    }

    // ── 个性化：启动动画 ─────────────────────────────────────────
    private void InitSplashUi()
    {
        foreach (var (label, value) in new[] { ("开启动画", true), ("关闭动画", false) })
        {
            var button = new RadioButton
            {
                Style = (Style)FindResource("SegmentStyle"),
                Content = label,
                Tag = value,
                GroupName = "splashEnabled",
                FontSize = 11.5,
            };
            button.Checked += SplashToggle_Checked;
            SplashTogglePanel.Children.Add(button);
            _splashButtons.Add(button);
        }

        SyncSplashUi();
    }

    private void SyncSplashUi()
    {
        _syncingTheme = true;
        try
        {
            foreach (var button in _splashButtons)
            {
                button.IsChecked = button.Tag is bool enabled && enabled == _config.SplashEnabled;
            }
        }
        finally
        {
            _syncingTheme = false;
        }

        SplashPathHint.Text = string.IsNullOrWhiteSpace(_config.SplashCustomImage)
            ? "当前：内置动画（铁镐与铁锄相击打火星、汇聚成徽章）· 自定义可选图片或视频"
            : "当前自定义：" + _config.SplashCustomImage;
        SplashResetButton.IsEnabled = !string.IsNullOrWhiteSpace(_config.SplashCustomImage);
    }

    private void SplashToggle_Checked(object sender, RoutedEventArgs e)
    {
        if (!_ready || _syncingTheme)
        {
            return;
        }

        var enabled = (sender as FrameworkElement)?.Tag is bool flag && flag;
        if (enabled == _config.SplashEnabled)
        {
            SyncSplashUi();
            return;
        }

        _config = _config with { SplashEnabled = enabled };
        SyncSplashUi();
        SaveConfig(silent: true);
        StatusText.Text = enabled ? "已开启启动动画" : "已关闭启动动画";
    }

    private void PickSplashImage_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new Microsoft.Win32.OpenFileDialog
        {
            Title = "选择启动动画图片或视频",
            Filter = "图片或视频|*.png;*.jpg;*.jpeg;*.gif;*.webp;*.bmp;*.mp4;*.m4v;*.wmv;*.avi;*.mov;*.mkv;*.webm"
                     + "|图片|*.png;*.jpg;*.jpeg;*.gif;*.webp;*.bmp"
                     + "|视频|*.mp4;*.m4v;*.wmv;*.avi;*.mov;*.mkv;*.webm"
                     + "|所有文件|*.*",
            CheckFileExists = true,
        };

        if (dialog.ShowDialog(this) != true)
        {
            return;
        }

        var path = dialog.FileName;
        var isVideo = IsSplashVideo(path);
        if (isVideo)
        {
            // 视频不做解码探测（会拉起播放器），只挡明显是空文件的情况。
            if (new FileInfo(path).Length == 0)
            {
                StatusText.Text = "这个视频是空文件，换一个再试";
                return;
            }
        }
        else
        {
            try
            {
                // 先试解码，坏图不写进配置，免得每次启动都回落到内置图还不明原因。
                var probe = new System.Windows.Media.Imaging.BitmapImage();
                probe.BeginInit();
                probe.CacheOption = System.Windows.Media.Imaging.BitmapCacheOption.OnLoad;
                probe.UriSource = new Uri(path, UriKind.Absolute);
                probe.EndInit();
                probe.Freeze();
            }
            catch (Exception ex) when (ex is NotSupportedException or ArgumentException or IOException or UriFormatException)
            {
                StatusText.Text = "这个文件读不出来，换 PNG / JPG / MP4 再试";
                return;
            }
        }

        _config = _config with { SplashCustomImage = path, SplashEnabled = true };
        SyncSplashUi();
        SaveConfig(silent: true);
        StatusText.Text = isVideo ? "自定义启动视频已保存（整段视频当作启动动画）" : "自定义启动图片已保存（作为定型徽章）";
    }

    /// <summary>按扩展名判断自定义动画是视频还是图片。</summary>
    private static bool IsSplashVideo(string path) =>
        Path.GetExtension(path).ToLowerInvariant() is ".mp4" or ".m4v" or ".wmv" or ".avi" or ".mov" or ".mkv" or ".webm";

    private void ResetSplashImage_Click(object sender, RoutedEventArgs e)
    {
        if (string.IsNullOrWhiteSpace(_config.SplashCustomImage))
        {
            return;
        }

        _config = _config with { SplashCustomImage = "" };
        SyncSplashUi();
        SaveConfig(silent: true);
        StatusText.Text = "已恢复内置星火动画";
    }

    private void PreviewSplash_Click(object sender, RoutedEventArgs e)
    {
        new SplashWindow(_config).ShowDialog();
        StatusText.Text = "动画预览结束";
    }
}
