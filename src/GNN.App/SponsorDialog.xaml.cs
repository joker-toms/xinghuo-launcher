// 星火启动器 · 赞助/捐赠入口弹窗（渠道来自 assets\sponsor.json）
using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using GNN.Core;

namespace GNN.App;

/// <summary>赞助弹窗：展示说明、注意事项和配置好的赞助渠道（外部链接或本地收款码图片）。</summary>
public partial class SponsorDialog : Window
{
    private readonly SponsorConfig _config;

    public SponsorDialog() : this(SponsorConfig.Load())
    {
    }

    public SponsorDialog(SponsorConfig config)
    {
        InitializeComponent();
        _config = config ?? new SponsorConfig();
        Render();
    }

    public int VisibleChannelCount => ChannelPanel.Children.Count;

    private void Render()
    {
        Title = "赞助星火启动器";
        HeaderTitle.Text = "赞助星火启动器";
        HeaderSub.Text = "自愿赞助 · 不提供付费特权";
        IntroText.Text = string.IsNullOrWhiteSpace(_config.Intro) ? new SponsorConfig().Intro : _config.Intro;
        NoteText.Text = _config.Note ?? "";
        EmptyText.Text = string.IsNullOrWhiteSpace(_config.EmptyHint) ? new SponsorConfig().EmptyHint : _config.EmptyHint;

        ChannelPanel.Children.Clear();
        foreach (var channel in _config.VisibleChannels())
        {
            ChannelPanel.Children.Add(BuildChannelCard(channel));
        }

        var count = ChannelPanel.Children.Count;
        EmptyBox.Visibility = count == 0 ? Visibility.Visible : Visibility.Collapsed;
        ChannelScroller.Visibility = count == 0 ? Visibility.Collapsed : Visibility.Visible;
    }

    private Border BuildChannelCard(SponsorChannel channel)
    {
        var text = FindBrush("TextBrush", Brushes.White);
        var muted = FindBrush("MutedBrush", Brushes.Gray);
        var dim = FindBrush("DimBrush", Brushes.Gray);
        var sunken = FindBrush("SunkenBrush", Brushes.Black);
        var line = FindBrush("LineBrush", Brushes.DimGray);

        var panel = new StackPanel();
        panel.Children.Add(new TextBlock
        {
            Text = string.IsNullOrWhiteSpace(channel.Name) ? "赞助渠道" : channel.Name,
            Foreground = text,
            FontSize = 13,
            FontWeight = FontWeights.SemiBold,
        });
        if (!string.IsNullOrWhiteSpace(channel.Description))
        {
            panel.Children.Add(new TextBlock
            {
                Text = channel.Description,
                Foreground = muted,
                FontSize = 11,
                TextWrapping = TextWrapping.Wrap,
                Margin = new Thickness(0, 4, 0, 0),
            });
        }

        if (SponsorConfig.TryGetHttpUri(channel.Url, out var uri))
        {
            panel.Children.Add(new TextBlock
            {
                Text = uri.AbsoluteUri,
                Foreground = dim,
                FontSize = 10.5,
                TextTrimming = TextTrimming.CharacterEllipsis,
                Margin = new Thickness(0, 6, 0, 0),
            });
            var open = new Button
            {
                Content = "打开链接",
                Style = (Style)FindResource("PrimaryButton"),
                Height = 30,
                Padding = new Thickness(14, 0, 14, 0),
                FontSize = 11.5,
                HorizontalAlignment = HorizontalAlignment.Left,
                Margin = new Thickness(0, 8, 0, 0),
                Tag = uri.AbsoluteUri,
            };
            open.Click += OpenLink_Click;
            panel.Children.Add(open);
        }

        var qr = (channel.Qr ?? "").Trim();
        if (qr.Length > 0)
        {
            var fullPath = SponsorConfig.ResolveQrPath(qr);
            if (fullPath is not null && File.Exists(fullPath))
            {
                try
                {
                    var bitmap = new BitmapImage();
                    bitmap.BeginInit();
                    bitmap.CacheOption = BitmapCacheOption.OnLoad;
                    bitmap.UriSource = new Uri(fullPath, UriKind.Absolute);
                    bitmap.EndInit();
                    bitmap.Freeze();
                    panel.Children.Add(new Image
                    {
                        Source = bitmap,
                        Width = 190,
                        MaxHeight = 240,
                        Stretch = Stretch.Uniform,
                        HorizontalAlignment = HorizontalAlignment.Left,
                        Margin = new Thickness(0, 8, 0, 0),
                    });
                }
                catch (Exception ex)
                {
                    panel.Children.Add(new TextBlock
                    {
                        Text = "收款码图片无法加载：" + ex.Message,
                        Foreground = muted,
                        FontSize = 10.5,
                        Margin = new Thickness(0, 6, 0, 0),
                    });
                }
            }
            else
            {
                panel.Children.Add(new TextBlock
                {
                    Text = "收款码图片缺失：" + qr,
                    Foreground = muted,
                    FontSize = 10.5,
                    Margin = new Thickness(0, 6, 0, 0),
                });
            }
        }

        return new Border
        {
            Background = sunken,
            BorderBrush = line,
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(10),
            Padding = new Thickness(12, 10, 12, 10),
            Margin = new Thickness(0, 0, 0, 8),
            Child = panel,
        };
    }

    private Brush FindBrush(string key, Brush fallback) => TryFindResource(key) as Brush ?? fallback;

    private void OpenLink_Click(object sender, RoutedEventArgs e)
    {
        var url = (sender as FrameworkElement)?.Tag?.ToString();
        if (string.IsNullOrWhiteSpace(url))
        {
            return;
        }

        try
        {
            Process.Start(new ProcessStartInfo(url) { UseShellExecute = true });
            TipText.Text = "已在默认浏览器中打开赞助页面。";
            TipText.Visibility = Visibility.Visible;
        }
        catch (Exception ex)
        {
            TipText.Text = "无法打开浏览器：" + ex.Message;
            TipText.Visibility = Visibility.Visible;
        }
    }

    private void Close_Click(object sender, RoutedEventArgs e) => Close();
}