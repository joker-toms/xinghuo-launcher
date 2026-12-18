// 星火启动器 · 主题：强调色 / 渐变 / 背景基调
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
    // ── 个性化：强调色 / 背景基调 ─────────────────────────────────
    private void InitThemeUi()
    {
        foreach (var option in Theme.Accents)
        {
            _accentSwatches.Add(AddSwatch(AccentSwatches, option, "SwatchRadio"));
        }

        foreach (var option in Theme.Gradients)
        {
            _gradientSwatches.Add(AddSwatch(GradientSwatches, option, "GradientSwatch"));
        }

        foreach (var tone in Theme.Tones)
        {
            var button = new RadioButton
            {
                Style = (Style)FindResource("SegmentStyle"),
                Content = tone.Name,
                Tag = tone.Key,
                GroupName = "themeTone",
                FontSize = 11.5,
            };
            button.Checked += Tone_Checked;
            (tone.Surfaces.IsLight ? LightTonePanel : DarkTonePanel).Children.Add(button);
            _toneButtons.Add(button);
        }

        foreach (var option in Theme.BgGradients)
        {
            _bgGradientSwatches.Add(AddBgSwatch(option));
        }
    }

    private RadioButton AddBgSwatch(Theme.BgGradientOption option)
    {
        var swatch = new RadioButton
        {
            Style = (Style)FindResource("BgGradientSwatch"),
            Background = ThemeBrushes.MakeFill(Theme.BgFill(_config.ThemeTone, option.Id)),
            Tag = option.Id,
            ToolTip = option.Id.Length == 0
                ? "纯色：跟随背景基调"
                : $"背景渐变·{option.Name}（随背景基调自动适配）",
            GroupName = "bgGradient",
        };
        swatch.Checked += BgGradient_Checked;
        BgGradientPanel.Children.Add(swatch);
        return swatch;
    }

    private RadioButton AddSwatch(Panel host, Theme.AccentOption option, string styleKey)
    {
        var swatch = new RadioButton
        {
            Style = (Style)FindResource(styleKey),
            Background = ThemeBrushes.MakeFill(Theme.Fill(option.Id)),
            Tag = option.Id,
            ToolTip = option.Stops.Count > 1
                ? $"{option.Name}（渐变 {string.Join(" → ", option.Stops.Select(s => "#" + s))}）"
                : $"{option.Name} #{option.Id}",
            GroupName = "themeAccent",
        };
        swatch.Checked += AccentSwatch_Checked;
        host.Children.Add(swatch);
        return swatch;
    }

    /// <summary>换主题 = 整批替换 Application 里的画刷条目，XAML 的 DynamicResource 会自己重取。</summary>
    private void ApplyTheme() => ThemeBrushes.Install(_config);

    private void SyncThemeUi()
    {
        _syncingTheme = true;
        var id = Theme.NormalizeAccentId(_config.AccentColor);
        var tone = Theme.NormalizeTone(_config.ThemeTone);

        foreach (var swatch in _accentSwatches.Concat(_gradientSwatches))
        {
            swatch.IsChecked = swatch.Tag?.ToString() == id;
        }

        foreach (var button in _toneButtons)
        {
            button.IsChecked = button.Tag?.ToString() == tone;
        }

        var bgGradient = Theme.NormalizeBgGradient(_config.BgGradient);
        foreach (var swatch in _bgGradientSwatches)
        {
            var optionId = swatch.Tag?.ToString() ?? "";
            swatch.Background = ThemeBrushes.MakeFill(Theme.BgFill(tone, optionId));
            swatch.IsChecked = optionId == bgGradient;
        }

        AccentHexBox.Text = Theme.IsHex(id) ? id : Theme.BaseHex(id);
        AccentHexHint.Text = Theme.IsHex(id)
            ? "填 6 位十六进制，比如 46A8FF"
            : "当前是渐变；填色值并应用会换成纯色";

        var plan = Theme.Plan(_config.AccentColor, _config.ThemeTone, ThemeBrushes.OverridesOf(_config));
        TextColorBox.Text = plan.Solid["TextBrush"];
        DimColorBox.Text = plan.Solid["DimBrush"];
        ButtonColorBox.Text = plan.ButtonFill.Stops[0];
        ButtonInkBox.Text = plan.Solid["ButtonInkBrush"];

        var mode = Theme.IsLightTone(tone) ? "浅色" : "深色";
        var textState = Theme.OptionalHex(_config.TextColor) is null ? "文字跟随基调" : "文字已自定义";
        var buttonState = Theme.OptionalHex(_config.ButtonColor) is null ? "按钮跟随强调" : "按钮已自定义";
        var bgState = bgGradient.Length == 0 ? "背景纯色" : $"背景渐变·{Theme.BgGradientName(bgGradient)}";
        ThemeSummary.Text =
            $"当前：{Theme.AccentName(id)} · {DescribeAccent(id)} · {Theme.ToneName(tone)}（{mode}） · {bgState} · {UiFont.NameOf(_config.FontFamily)} · 字号{UiFont.ScaleName(_config.FontScale)} · {textState} · {buttonState}";
        SyncFontUi();
        _syncingTheme = false;
    }

    /// <summary>一键还原：强调色回琥珀、基调回石墨、清掉文字/按钮覆盖、字体回系统雅黑，其余设置不动。</summary>
    private void ResetTheme_Click(object sender, RoutedEventArgs e)
    {
        _config = _config with
        {
            AccentColor = "FF8A3D",
            ThemeTone = "graphite",
            BgGradient = "",
            TextColor = "",
            DimColor = "",
            ButtonColor = "",
            ButtonTextColor = "",
            FontFamily = "",
            FontScale = UiFont.DefaultScale,
        };
        ApplyTheme();
        ApplyFont();
        SyncThemeUi();
        SaveConfig(silent: true);
        StatusText.Text = "已还原为初版预设：琥珀 · 石墨 · 系统雅黑 · 标准字号";
    }

    private void ResetThemeField_Click(object sender, RoutedEventArgs e)
    {
        var field = (sender as FrameworkElement)?.Tag?.ToString() ?? "";
        _config = field switch
        {
            "accent" => _config with { AccentColor = Theme.DefaultAccent },
            "tone" => _config with { ThemeTone = Theme.DefaultTone },
            "bg" => _config with { BgGradient = "" },
            "font" => _config with { FontFamily = "", FontScale = UiFont.DefaultScale },
            _ => _config,
        };

        ApplyTheme();
        ApplyFont();
        SyncThemeUi();
        SaveConfig(silent: true);
        StatusText.Text = field switch
        {
            "accent" => "强调色已还原为默认琥珀",
            "tone" => "背景基调已还原为石墨",
            "bg" => "背景渐变已还原为纯色",
            "font" => "界面字体与字号已还原为系统雅黑 · 标准",
            _ => "个性化项已还原",
        };
    }

    internal static Func<string?, string?>? ColorPickerHook;

    private void PickAccentColor_Click(object sender, RoutedEventArgs e)
    {
        var picked = ColorPickerHook is not null
            ? ColorPickerHook(AccentHexBox.Text)
            : OpenSystemColorDialog();

        if (string.IsNullOrWhiteSpace(picked))
        {
            return;
        }

        AccentHexBox.Text = picked.TrimStart('#');
        ApplyAccentHex_Click(sender, e);
    }

    private string? OpenSystemColorDialog()
    {
        var colors = new int[16];
        var handle = GCHandle.Alloc(colors, GCHandleType.Pinned);
        try
        {
            var dialog = new Win32ChooseColor
            {
                lStructSize = Marshal.SizeOf<Win32ChooseColor>(),
                hwndOwner = new System.Windows.Interop.WindowInteropHelper(this).Handle,
                lpCustColors = handle.AddrOfPinnedObject(),
                Flags = ChooseColorFlags.RgbInit,
            };

            var current = AccentHexBox.Text.Trim().TrimStart('#');
            if (Theme.IsHex(current))
            {
                var r = Convert.ToInt32(current[..2], 16);
                var g = Convert.ToInt32(current[2..4], 16);
                var b = Convert.ToInt32(current[4..6], 16);
                dialog.rgbResult = r | (g << 8) | (b << 16);
            }

            if (!ChooseColorDialog(ref dialog))
            {
                return null;
            }

            var red = dialog.rgbResult & 0xFF;
            var green = (dialog.rgbResult >> 8) & 0xFF;
            var blue = (dialog.rgbResult >> 16) & 0xFF;
            return $"{red:X2}{green:X2}{blue:X2}";
        }
        finally
        {
            handle.Free();
        }
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Auto)]
    private struct Win32ChooseColor
    {
        public int lStructSize;
        public IntPtr hwndOwner;
        public IntPtr hInstance;
        public int rgbResult;
        public IntPtr lpCustColors;
        public int Flags;
        public IntPtr lCustData;
        public IntPtr lpfnHook;
        public IntPtr lpTemplateName;
    }

    private static class ChooseColorFlags
    {
        public const int RgbInit = 0x00000001;
        public const int FullOpen = 0x00000002;
    }

    [DllImport("comdlg32.dll", CharSet = CharSet.Auto, EntryPoint = "ChooseColorW")]
    private static extern bool ChooseColorDialog(ref Win32ChooseColor lpcc);

    private static string DescribeAccent(string id)
    {
        var option = Theme.Option(id);
        return option.Stops.Count > 1
            ? $"渐变 {string.Join(" → ", option.Stops.Select(s => "#" + s))}"
            : $"#{id}";
    }

    private void AccentSwatch_Checked(object sender, RoutedEventArgs e)
    {
        if (!_ready || _syncingTheme)
        {
            return;
        }

        var id = Theme.NormalizeAccentId((sender as FrameworkElement)?.Tag?.ToString());
        if (id == Theme.NormalizeAccentId(_config.AccentColor))
        {
            return;
        }

        _config = _config with { AccentColor = id };
        ApplyTheme();
        SyncThemeUi();
        SaveConfig(silent: true);
        StatusText.Text = $"强调色已换成{Theme.AccentName(id)}（{DescribeAccent(id)}）";
    }

    private void Tone_Checked(object sender, RoutedEventArgs e)
    {
        if (!_ready || _syncingTheme)
        {
            return;
        }

        var tone = Theme.NormalizeTone((sender as FrameworkElement)?.Tag?.ToString());
        if (tone == Theme.NormalizeTone(_config.ThemeTone))
        {
            return;
        }

        _config = _config with { ThemeTone = tone };
        ApplyTheme();
        SyncThemeUi();
        SaveConfig(silent: true);
        StatusText.Text = $"背景基调已换成{Theme.ToneName(tone)}";
    }

    private void BgGradient_Checked(object sender, RoutedEventArgs e)
    {
        if (!_ready || _syncingTheme)
        {
            return;
        }

        var id = Theme.NormalizeBgGradient((sender as FrameworkElement)?.Tag?.ToString());
        if (id == Theme.NormalizeBgGradient(_config.BgGradient))
        {
            return;
        }

        _config = _config with { BgGradient = id };
        ApplyTheme();
        SyncThemeUi();
        SaveConfig(silent: true);
        StatusText.Text = id.Length == 0
            ? "背景已恢复纯色（跟随当前基调）"
            : $"背景渐变已换成{Theme.BgGradientName(id)}（随基调自动适配）";
    }

    private void ApplyAccentHex_Click(object sender, RoutedEventArgs e)
    {
        var raw = AccentHexBox.Text.Trim().TrimStart('#');
        if (!Theme.IsHex(raw))
        {
            AccentHexHint.Text = "色值不合法：要 6 位十六进制，比如 46A8FF";
            AccentHexHint.Foreground = Brushes.Salmon;
            StatusText.Text = "强调色没改：色值格式不对";
            return;
        }

        AccentHexHint.Text = "填 6 位十六进制，比如 46A8FF";
        AccentHexHint.Foreground = (Brush)Application.Current.Resources["MutedBrush"];
        var hex = Theme.NormalizeAccent(raw);
        _config = _config with { AccentColor = hex };
        ApplyTheme();
        SyncThemeUi();
        SaveConfig(silent: true);
        StatusText.Text = $"强调色已应用到 #{hex}";
    }

    /// <summary>文字色 / 按钮色共用：Tag 指定字段，空输入等于「清空覆盖回到跟随」。</summary>
    private void ApplyTextHex_Click(object sender, RoutedEventArgs e)
    {
        var field = (sender as FrameworkElement)?.Tag?.ToString() ?? "text";
        var box = field switch
        {
            "text" => TextColorBox,
            "dim" => DimColorBox,
            "button" => ButtonColorBox,
            _ => ButtonInkBox,
        };

        var raw = box.Text.Trim().TrimStart('#');
        if (raw.Length == 0)
        {
            _config = field switch
            {
                "text" => _config with { TextColor = "" },
                "dim" => _config with { DimColor = "" },
                "button" => _config with { ButtonColor = "" },
                _ => _config with { ButtonTextColor = "" },
            };
            AfterThemeChange("已清空覆盖，回到跟随");
            return;
        }

        if (!Theme.IsHex(raw))
        {
            StatusText.Text = $"{FieldName(field)}色值不合法：要 6 位十六进制，比如 1F2026";
            box.Focus();
            box.SelectAll();
            return;
        }

        var hex = Theme.NormalizeAccent(raw);
        _config = field switch
        {
            "text" => _config with { TextColor = hex },
            "dim" => _config with { DimColor = hex },
            "button" => _config with { ButtonColor = hex },
            _ => _config with { ButtonTextColor = hex },
        };
        AfterThemeChange($"{FieldName(field)}已设为 #{hex}");
    }

    private static string FieldName(string field) => field switch
    {
        "text" => "主文字",
        "dim" => "次要文字",
        "button" => "按钮填充",
        _ => "按钮文字",
    };

    private void FollowTone_Click(object sender, RoutedEventArgs e)
    {
        _config = _config with { TextColor = "", DimColor = "" };
        AfterThemeChange("文字色已回到基调默认");
    }

    private void FollowAccent_Click(object sender, RoutedEventArgs e)
    {
        _config = _config with { ButtonColor = "", ButtonTextColor = "" };
        AfterThemeChange("按钮色已回到跟随强调");
    }

    private void AfterThemeChange(string status)
    {
        ApplyTheme();
        SyncThemeUi();
        SaveConfig(silent: true);
        StatusText.Text = status;
    }

    /// <summary>自检：点字体按钮，核对真实 FontFamily、落盘，再切回系统默认。</summary>
    public string SelfCheckFonts()
    {
        var problems = new List<string>();
        try
        {
            var kaiti = UiFont.Options.First(o => o.Name == "楷体");
            var kaitiButton = _fontButtons.First(b => b.Tag?.ToString() == kaiti.Stack);
            kaitiButton.IsChecked = true;

            if (!FontFamily.Source.Contains("KaiTi", StringComparison.OrdinalIgnoreCase))
            {
                problems.Add($"窗口字体={FontFamily.Source} 期望含 KaiTi");
            }

            if (LauncherConfig.Load().FontFamily != kaiti.Stack)
            {
                problems.Add($"落盘字体={LauncherConfig.Load().FontFamily} 期望 {kaiti.Stack}");
            }

            _fontButtons.First(b => b.Tag?.ToString() == UiFont.DefaultStack).IsChecked = true;
            if (!FontFamily.Source.Contains("Microsoft YaHei", StringComparison.OrdinalIgnoreCase))
            {
                problems.Add($"复位后字体={FontFamily.Source} 期望雅黑");
            }

            if (LauncherConfig.Load().FontFamily != "")
            {
                problems.Add("复位后配置字体应为空（跟随系统）");
            }
        }
        catch (Exception ex)
        {
            problems.Add($"{ex.GetType().Name}: {ex.Message}");
        }

        return problems.Count == 0 ? "ok" : "fail: " + string.Join(" / ", problems);
    }

    /// <summary>取资源里画刷的 RRGGBB（Color.ToString 带 alpha，比色时剥掉）。</summary>
    private static string ResourceHex(string key)
    {
        if (Application.Current.Resources[key] is not Brush brush)
        {
            return "?";
        }

        var color = brush switch
        {
            SolidColorBrush solid => solid.Color,
            LinearGradientBrush { GradientStops.Count: > 0 } gradient => gradient.GradientStops[0].Color,
            _ => default,
        };
        return color == default ? "?" : "#" + color.ToString().TrimStart('#')[2..];
    }

    /// <summary>
    /// 自检：走真实点击路径改文字/按钮色'，核对画刷、配置与落盘，再复位。
    /// 返回 "ok" 或 "fail: 原因"。
    /// </summary>
    public string SelfCheckColors()
    {
        var problems = new List<string>();

        void Apply(string tag, TextBox box, string hex, string solidKey, Func<string> expected)
        {
            box.Text = hex;
            ApplyTextHex_Click(new Border { Tag = tag }, new RoutedEventArgs());
            var brushHex = ResourceHex(solidKey);
            var wantHex = "#" + expected().TrimStart('#');
            if (!brushHex.Equals(wantHex, StringComparison.OrdinalIgnoreCase))
            {
                problems.Add($"{solidKey}={brushHex} 期望 {wantHex}");
            }
        }

        try
        {
            Apply("text", TextColorBox, "1F2A44", "TextBrush", () => _config.TextColor);
            Apply("dim", DimColorBox, "445566", "DimBrush", () => _config.DimColor);
            Apply("button", ButtonColorBox, "2E7D5B", "ButtonFillBrush", () => _config.ButtonColor);
            Apply("buttonink", ButtonInkBox, "FFFFFF", "ButtonInkBrush", () => _config.ButtonTextColor);

            var saved = LauncherConfig.Load();
            if (saved.TextColor != "1F2A44" || saved.DimColor != "445566"
                || saved.ButtonColor != "2E7D5B" || saved.ButtonTextColor != "FFFFFF")
            {
                problems.Add("落盘不一致：" +
                    $"{saved.TextColor}/{saved.DimColor}/{saved.ButtonColor}/{saved.ButtonTextColor}");
            }

            FollowTone_Click(this, new RoutedEventArgs());
            FollowAccent_Click(this, new RoutedEventArgs());

            var surfaces = Theme.Surfaces(_config.ThemeTone);
            var restoreText = ResourceHex("TextBrush");
            if (!restoreText.Equals("#" + surfaces.Text, StringComparison.OrdinalIgnoreCase))
            {
                problems.Add($"复位后 TextBrush={restoreText} 期望 #{surfaces.Text}");
            }

            var restoreButton = ResourceHex("ButtonFillBrush");
            if (!restoreButton.Equals("#" + Theme.BaseHex(_config.AccentColor), StringComparison.OrdinalIgnoreCase))
            {
                problems.Add($"复位后 ButtonFillBrush={restoreButton} 期望 #{Theme.BaseHex(_config.AccentColor)}");
            }

            if (_config.TextColor != "" || _config.DimColor != ""
                || _config.ButtonColor != "" || _config.ButtonTextColor != "")
            {
                problems.Add("复位后配置里仍有覆盖值");
            }
        }
        catch (Exception ex)
        {
            problems.Add($"{ex.GetType().Name}: {ex.Message}");
        }

        return problems.Count == 0 ? "ok" : "fail: " + string.Join(" / ", problems);
    }

    /// <summary>自检一键还原：先改成渐变极光+纸白+楷体+自定义色，再点还原，核对配置、画刷、字体与落盘。</summary>
    public string SelfCheckReset()
    {
        var problems = new List<string>();
        var backup = _config;
        try
        {
            _config = _config with
            {
                AccentColor = "grad:aurora",
                ThemeTone = "paper",
                BgGradient = "bg:jade",
                TextColor = "1F2A44",
                DimColor = "445566",
                ButtonColor = "2E7D5B",
                ButtonTextColor = "FFFFFF",
                FontFamily = "KaiTi",
            };
            ApplyTheme();
            ApplyFont();
            SyncThemeUi();

            ResetTheme_Click(this, new RoutedEventArgs());

            if (_config.AccentColor != "FF8A3D")
            {
                problems.Add($"强调色未还原：{_config.AccentColor}");
            }

            if (_config.ThemeTone != "graphite")
            {
                problems.Add($"基调未还原：{_config.ThemeTone}");
            }

            if (_config.BgGradient != "")
            {
                problems.Add($"背景渐变未清空：{_config.BgGradient}");
            }

            if (_config.TextColor != "" || _config.DimColor != ""
                || _config.ButtonColor != "" || _config.ButtonTextColor != "")
            {
                problems.Add("文字/按钮覆盖未清空");
            }

            if (_config.FontFamily != "")
            {
                problems.Add($"字体未还原：{_config.FontFamily}");
            }

            var accent = ResourceHex("AccentBrush");
            if (!accent.Equals("#FF8A3D", StringComparison.OrdinalIgnoreCase))
            {
                problems.Add($"AccentBrush={accent} 期望 #FF8A3D");
            }

            if (!FontFamily.Source.Contains("YaHei", StringComparison.OrdinalIgnoreCase))
            {
                problems.Add($"窗口字体未回雅黑：{FontFamily.Source}");
            }

            var saved = LauncherConfig.Load();
            if (saved.AccentColor != "FF8A3D" || saved.ThemeTone != "graphite"
                || saved.BgGradient != ""
                || saved.TextColor != "" || saved.FontFamily != "")
            {
                problems.Add($"落盘不是初版：{saved.AccentColor}/{saved.ThemeTone}/{saved.BgGradient}/{saved.TextColor}/{saved.FontFamily}");
            }
        }
        catch (Exception ex)
        {
            problems.Add($"{ex.GetType().Name}: {ex.Message}");
        }
        finally
        {
            _config = backup;
            ApplyTheme();
            ApplyFont();
            SyncThemeUi();
            SaveConfig(silent: true);
            StatusText.Text = "一键还原自检完成：原主题已恢复";
        }

        return problems.Count == 0 ? "ok" : "fail: " + string.Join(" / ", problems);
    }

    /// <summary>自检本轮新增入口：分项还原、拖拽导入落点；不触发联网安装。</summary>
    public string SelfCheckNewFeatures()
    {
        var problems = new List<string>();
        var backup = _config;
        var importedFiles = new List<string>();
        try
        {
            _config = _config with
            {
                AccentColor = "46A8FF",
                ThemeTone = "navy",
                BgGradient = "bg:blue",
                FontFamily = "KaiTi",
            };
            ApplyTheme();
            ApplyFont();
            SyncThemeUi();

            var navPanel = (Panel)NavLibrary.Parent;
            var libraryIndex = navPanel.Children.IndexOf(NavLibrary);
            var workbenchIndex = navPanel.Children.IndexOf(NavWorkbench);
            if (libraryIndex < 0 || workbenchIndex < 0 || libraryIndex > workbenchIndex)
            {
                problems.Add($"导航顺序未互换：资源库={libraryIndex} 工作台={workbenchIndex}");
            }

            ColorPickerHook = _ => "46A8FF";
            PickAccentColor_Click(this, new RoutedEventArgs());
            if (_config.AccentColor != "46A8FF" || AccentHexBox.Text != "46A8FF")
            {
                problems.Add($"调色盘选色未回写：{_config.AccentColor}/{AccentHexBox.Text}");
            }

            ResetThemeField_Click(new Border { Tag = "accent" }, new RoutedEventArgs());
            if (_config.AccentColor != Theme.DefaultAccent)
            {
                problems.Add($"强调色分项还原失败：{_config.AccentColor}");
            }

            ResetThemeField_Click(new Border { Tag = "tone" }, new RoutedEventArgs());
            if (_config.ThemeTone != Theme.DefaultTone)
            {
                problems.Add($"基调分项还原失败：{_config.ThemeTone}");
            }

            ResetThemeField_Click(new Border { Tag = "bg" }, new RoutedEventArgs());
            if (_config.BgGradient != "")
            {
                problems.Add($"背景渐变分项还原失败：{_config.BgGradient}");
            }

            ResetThemeField_Click(new Border { Tag = "font" }, new RoutedEventArgs());
            if (_config.FontFamily != "")
            {
                problems.Add($"字体分项还原失败：{_config.FontFamily}");
            }

            var shaderFile = Path.Combine(AppPaths.ConfigDir, "gnn-newfeature-check-shader.txt");
            var transFile = Path.Combine(AppPaths.ConfigDir, "gnn-newfeature-check-trans.txt");
            File.WriteAllText(shaderFile, "shader drag import check");
            File.WriteAllText(transFile, "translation drag import check");

            var importRoot = Path.Combine(AppPaths.EnsureConfigDir(), "imports");
            var shaderDir = Path.Combine(importRoot, "shaders");
            var transDir = Path.Combine(importRoot, "translation");

            ImportFilesForCheck(0, false, shaderFile);
            var shaderFeedback = StatusChipText.Text + " / " + StatusText.Text;
            importedFiles.AddRange(Directory.Exists(shaderDir) ? Directory.GetFiles(shaderDir) : Array.Empty<string>());

            if (!shaderFeedback.Contains("拖拽导入完成", StringComparison.Ordinal)
                || !shaderFeedback.Contains("已导入", StringComparison.Ordinal)
                || importedFiles.Count == 0)
            {
                problems.Add($"资源面板拖拽导入反馈缺失：{shaderFeedback}");
            }

            ImportFilesForCheck(5, true, transFile);
            var transFeedback = StatusChipText.Text + " / " + StatusText.Text;
            importedFiles.AddRange(Directory.Exists(transDir) ? Directory.GetFiles(transDir) : Array.Empty<string>());

            if (!transFeedback.Contains("拖拽导入完成", StringComparison.Ordinal)
                || !transFeedback.Contains("已导入", StringComparison.Ordinal)
                || TransModList.SelectedIndex != 0)
            {
                problems.Add($"翻译面板拖拽导入反馈缺失：{transFeedback}");
            }

            File.Delete(shaderFile);
            File.Delete(transFile);
        }
        catch (Exception ex)
        {
            problems.Add($"{ex.GetType().Name}: {ex.Message}");
        }
        finally
        {
            ColorPickerHook = null;
            foreach (var file in importedFiles.Distinct())
            {
                try
                {
                    File.Delete(file);
                }
                catch
                {
                    // 测试残留删除失败不覆盖主结论。
                }
            }

            _config = backup;
            ApplyTheme();
            ApplyFont();
            SyncThemeUi();
            SaveConfig(silent: true);
            StatusText.Text = "新功能自检完成：原配置已恢复";
        }

        return problems.Count == 0 ? "ok" : "fail: " + string.Join(" / ", problems);
    }

    /// <summary>自检背景渐变：走真实色板点击，核对渐变画刷、配置落盘，再切回纯色。</summary>
    public string SelfCheckBackground()
    {
        var problems = new List<string>();
        var backup = _config;
        try
        {
            var pure = _bgGradientSwatches.First(s => (s.Tag?.ToString() ?? "") == "");
            var jade = _bgGradientSwatches.First(s => s.Tag?.ToString() == "bg:jade");

            if (Theme.NormalizeBgGradient(_config.BgGradient) == "bg:jade")
            {
                pure.IsChecked = true;
            }

            jade.IsChecked = true;
            if (_config.BgGradient != "bg:jade")
            {
                problems.Add($"配置未写入 bg:jade：{_config.BgGradient}");
            }

            if (Application.Current.Resources["BgBrush"] is not LinearGradientBrush gradient
                || gradient.GradientStops.Count < 2)
            {
                problems.Add("BgBrush 不是多色标渐变");
            }
            else if (gradient.GradientStops[0].Color == gradient.GradientStops[^1].Color)
            {
                problems.Add("BgBrush 渐变两端颜色相同");
            }

            var saved = LauncherConfig.Load();
            if (saved.BgGradient != "bg:jade")
            {
                problems.Add($"落盘背景渐变={saved.BgGradient} 期望 bg:jade");
            }

            pure.IsChecked = true;
            if (_config.BgGradient != "")
            {
                problems.Add($"切回纯色后配置={_config.BgGradient}");
            }

            var pureHex = ResourceHex("BgBrush");
            var toneBg = "#" + Theme.Surfaces(_config.ThemeTone).Bg;
            if (!pureHex.Equals(toneBg, StringComparison.OrdinalIgnoreCase))
            {
                problems.Add($"纯色背景={pureHex} 期望 {toneBg}");
            }
        }
        catch (Exception ex)
        {
            problems.Add($"{ex.GetType().Name}: {ex.Message}");
        }
        finally
        {
            _config = backup;
            ApplyTheme();
            SyncThemeUi();
            SaveConfig(silent: true);
            StatusText.Text = "背景渐变自检完成：原背景已恢复";
        }

        return problems.Count == 0 ? "ok" : "fail: " + string.Join(" / ", problems);
    }

    /// <summary>自检用：不落盘，直接套一套配色用于截图。</summary>
    public void ApplyThemeOverride(string accentHex, string tone, string? bgGradient = null)
    {
        _config = _config with
        {
            AccentColor = Theme.NormalizeAccentId(accentHex),
            ThemeTone = Theme.NormalizeTone(tone),
            BgGradient = bgGradient is null ? _config.BgGradient : Theme.NormalizeBgGradient(bgGradient),
        };
        ApplyTheme();
        SyncThemeUi();
    }

    /// <summary>自检用：只换背景渐变用于截图，不落盘。</summary>
    public void ApplyBackgroundOverride(string bgGradient)
    {
        _config = _config with { BgGradient = Theme.NormalizeBgGradient(bgGradient) };
        ApplyTheme();
        SyncThemeUi();
    }

    /// <summary>自检用：像用户那样点第 index 个色板 + 第 index 个基调，走真实事件与保存路径。</summary>
    public void ShowThemeDemo(int index, int gradientIndex = -1)
    {
        if (gradientIndex >= 0 && gradientIndex < _gradientSwatches.Count)
        {
            _gradientSwatches[gradientIndex].IsChecked = true;
        }
        else if (index >= 0 && index < _accentSwatches.Count)
        {
            _accentSwatches[index].IsChecked = true;
        }

        if (index >= 0 && index < _toneButtons.Count)
        {
            _toneButtons[index].IsChecked = true;
        }
    }
}
