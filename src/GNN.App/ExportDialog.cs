using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using GNN.Core;
using Microsoft.Win32;

namespace GNN.App;

/// <summary>
/// 导出整合包对话框：选包名、勾要带上的内容、选保存位置，生成 zip。
/// CurseForge/Modrinth 的 manifest 依赖 mod 元数据，留到 M4；这里导出的是可直接解压的整包。
/// </summary>
public sealed class ExportDialog : Window
{
    private readonly VersionVm _version;
    private readonly TextBox _nameBox = new();
    private readonly TextBox _pathBox = new();
    private readonly CheckBox _mods = new();
    private readonly CheckBox _config = new();
    private readonly CheckBox _resourcePacks = new();
    private readonly CheckBox _shaderPacks = new();
    private readonly CheckBox _saves = new();
    private readonly TextBlock _hint = new();

    public ExportResult? Result { get; private set; }

    public ExportDialog(VersionVm version, string? defaultZipPath = null)
    {
        _version = version;
        Title = "导出整合包";
        Width = 540;
        SizeToContent = SizeToContent.Height;
        ResizeMode = ResizeMode.NoResize;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        ShowInTaskbar = false;
        Background = Brush("BgBrush");
        Foreground = Brush("TextBrush");
        FontSize = 12;

        var root = new Border
        {
            Background = Brush("CardBrush"),
            BorderBrush = Brush("LineBrush"),
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(12),
            Padding = new Thickness(22, 18, 22, 18),
            Margin = new Thickness(12),
        };
        Content = root;

        var panel = new StackPanel();
        root.Child = panel;

        panel.Children.Add(new TextBlock
        {
            Text = "导出整合包",
            FontSize = 16,
            FontWeight = FontWeights.SemiBold,
            Foreground = Brush("TextBrush"),
        });
        panel.Children.Add(Muted("把实例目录原样打包成 zip；CurseForge / Modrinth 清单依赖 mod 元数据，M4 接入。", 11, new Thickness(0, 5, 0, 14)));

        panel.Children.Add(Label("整合包名称"));
        _nameBox.Text = version.Name;
        panel.Children.Add(Field(_nameBox, new Thickness(0, 5, 0, 12)));

        panel.Children.Add(Label("包含内容"));
        var checks = new WrapPanel { Margin = new Thickness(0, 4, 0, 12) };
        foreach (var (box, dir, label, isChecked) in new (CheckBox, string, string, bool)[]
                 {
                     (_mods, "mods", "模组", true),
                     (_config, "config", "配置", true),
                     (_resourcePacks, "resourcepacks", "资源包", true),
                     (_shaderPacks, "shaderpacks", "光影", true),
                     (_saves, "saves", "存档", false),
                 })
        {
            var full = Path.Combine(version.Path, dir);
            var count = Directory.Exists(full) ? Directory.EnumerateFiles(full, "*", SearchOption.AllDirectories).Count() : 0;
            box.Content = count > 0 ? $"{label} {count}" : $"{label}（无）";
            box.IsChecked = isChecked && count > 0;
            box.IsEnabled = count > 0;
            box.Foreground = Brush("TextBrush");
            box.FontSize = 11.5;
            box.Margin = new Thickness(0, 0, 18, 6);
            checks.Children.Add(box);
        }

        panel.Children.Add(checks);

        panel.Children.Add(Label("保存到"));
        var pathRow = new Grid { Margin = new Thickness(0, 5, 0, 0) };
        pathRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        pathRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(8) });
        pathRow.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

        var defaultPath = defaultZipPath ?? Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory),
            SafeName(version.Name) + "-整合包.zip");
        _pathBox.Text = defaultPath;
        var pathField = Field(_pathBox, new Thickness(0));
        Grid.SetColumn(pathField, 0);
        pathRow.Children.Add(pathField);

        var browse = new Button
        {
            Content = "浏览",
            Height = 34,
            Padding = new Thickness(14, 0, 14, 0),
            Margin = new Thickness(8, 0, 0, 0),
        };
        browse.Click += (_, _) =>
        {
            var dialog = new SaveFileDialog
            {
                Title = "保存整合包",
                Filter = "整合包 (*.zip)|*.zip",
                FileName = SafeName(_nameBox.Text.Trim()) + "-整合包.zip",
                InitialDirectory = Path.GetDirectoryName(_pathBox.Text),
                OverwritePrompt = true,
            };
            if (dialog.ShowDialog(this) == true)
            {
                _pathBox.Text = dialog.FileName;
            }
        };
        SkinButton(browse, primary: false);
        Grid.SetColumn(browse, 2);
        pathRow.Children.Add(browse);
        panel.Children.Add(pathRow);

        _hint.Text = "勾选的内容会保持目录结构写入 zip，根目录附 gnn-pack.json（包名、包含项、导出时间）。";
        _hint.Foreground = Brush("MutedBrush");
        _hint.FontSize = 10.5;
        _hint.TextWrapping = TextWrapping.Wrap;
        _hint.Margin = new Thickness(0, 8, 0, 14);
        panel.Children.Add(_hint);

        var actions = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            HorizontalAlignment = HorizontalAlignment.Right,
        };
        var cancel = new Button
        {
            Content = "取消",
            Height = 34,
            Padding = new Thickness(18, 0, 18, 0),
        };
        cancel.Click += (_, _) =>
        {
            DialogResult = false;
            Close();
        };
        SkinButton(cancel, primary: false);
        actions.Children.Add(cancel);

        var export = new Button
        {
            Content = "开始导出",
            Height = 34,
            Padding = new Thickness(20, 0, 20, 0),
            Margin = new Thickness(10, 0, 0, 0),
            IsDefault = true,
        };
        export.Click += (_, _) => DoExport();
        SkinButton(export, primary: true);
        actions.Children.Add(export);
        panel.Children.Add(actions);
    }

    private void DoExport()
    {
        try
        {
            var name = _nameBox.Text.Trim();
            if (name.Length == 0)
            {
                name = "整合包";
            }

            var path = _pathBox.Text.Trim().Trim('"');
            if (path.Length == 0)
            {
                _hint.Text = "先选一个保存位置。";
                return;
            }

            if (!path.EndsWith(".zip", StringComparison.OrdinalIgnoreCase))
            {
                path += ".zip";
                _pathBox.Text = path;
            }

            var options = new ExportOptions(
                _mods.IsChecked == true,
                _config.IsChecked == true,
                _resourcePacks.IsChecked == true,
                _shaderPacks.IsChecked == true,
                _saves.IsChecked == true);

            Result = ModpackExporter.Export(_version.Path, path, name, options, _version.Loader);
            DialogResult = true;
            Close();
        }
        catch (Exception ex)
        {
            _hint.Text = $"导出失败：{ex.GetType().Name} · {ex.Message}";
            _hint.Foreground = Brush("AccentTextBrush");
        }
    }

    private static void SkinButton(Button button, bool primary)
    {
        button.Background = Brush(primary ? "ButtonFillBrush" : "ControlBrush");
        button.Foreground = Brush(primary ? "ButtonInkBrush" : "TextBrush");
        button.BorderBrush = Brush(primary ? "ButtonFillBrush" : "LineBrush");
        button.BorderThickness = new Thickness(primary ? 0 : 1);
        button.FontSize = 11.5;
        button.Cursor = System.Windows.Input.Cursors.Hand;
        button.HorizontalContentAlignment = HorizontalAlignment.Center;
    }

    private static Brush Brush(string key) => (Brush)Application.Current.Resources[key];

    private static TextBlock Label(string text) => new()
    {
        Text = text,
        Foreground = Brush("MutedBrush"),
        FontSize = 10.5,
    };

    private static TextBlock Muted(string text, double size, Thickness margin) => new()
    {
        Text = text,
        Foreground = Brush("MutedBrush"),
        FontSize = size,
        TextWrapping = TextWrapping.Wrap,
        Margin = margin,
    };

    private static Control Field(TextBox box, Thickness margin)
    {
        box.Background = Brush("RowBrush");
        box.Foreground = Brush("TextBrush");
        box.BorderBrush = Brush("LineBrush");
        box.BorderThickness = new Thickness(1);
        box.FontSize = 11.5;
        box.Height = 34;
        box.VerticalContentAlignment = VerticalAlignment.Center;
        box.Padding = new Thickness(10, 0, 10, 0);
        box.Margin = margin;
        return box;
    }

    private static string SafeName(string raw)
    {
        var text = (raw ?? "").Trim();
        if (text.Length == 0)
        {
            return "整合包";
        }

        foreach (var ch in Path.GetInvalidFileNameChars())
        {
            text = text.Replace(ch, '_');
        }

        return text;
    }
}
