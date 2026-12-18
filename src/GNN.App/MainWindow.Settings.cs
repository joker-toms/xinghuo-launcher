// 星火启动器 · 设置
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
    // ── 设置 ─────────────────────────────────────────────────────
    private void OpenPath_Click(object sender, RoutedEventArgs e)
    {
        var tag = (sender as FrameworkElement)?.Tag?.ToString();
        var path = tag switch
        {
            "config" => AppPaths.EnsureConfigDir(),
            "logs" => AppPaths.LogDir,
            "rules" => AppPaths.RulesDir,
            _ => AppPaths.BaseDir,
        };
        OpenFolder(path);
    }

    private void OpenFolder(string path)
    {
        try
        {
            if (Directory.Exists(path))
            {
                Process.Start(new ProcessStartInfo("explorer.exe", $"\"{path}\"") { UseShellExecute = true });
            }
        }
        catch (Exception ex)
        {
            StatusText.Text = $"打开目录失败：{ex.Message}";
        }
    }

    internal FrameworkElement LegalLanguageAnchor => LegalLangSystem;

    internal FrameworkElement SponsorChannelAnchor => SettingsSponsorChannels;

    internal int SettingsSponsorChannelCount => SettingsSponsorChannels.Children.Count;

    private SponsorConfig _settingsSponsorConfig = new();

    /// <summary>设置页「捐助渠道」列表：从 assets\sponsor.json 读取，支持链接与收款码两类渠道。</summary>
    private void InitSponsorUi()
    {
        RefreshSettingsSponsorChannels();
    }

    internal void RefreshSettingsSponsorChannels()
    {
        _settingsSponsorConfig = SponsorConfig.Load();
        RenderSettingsSponsorChannels(_settingsSponsorConfig);
    }

    internal void PreviewSettingsSponsorChannels(SponsorConfig config) => RenderSettingsSponsorChannels(config);

    private void RenderSettingsSponsorChannels(SponsorConfig config)
    {
        if (SettingsSponsorChannels is null)
        {
            return;
        }

        SettingsSponsorChannels.Children.Clear();
        foreach (var channel in config.VisibleChannels())
        {
            SettingsSponsorChannels.Children.Add(BuildSettingsSponsorRow(channel));
        }

        var empty = SettingsSponsorChannels.Children.Count == 0;
        SettingsSponsorEmpty.Visibility = empty ? Visibility.Visible : Visibility.Collapsed;
        SettingsSponsorEmptyText.Text = string.IsNullOrWhiteSpace(config.EmptyHint)
            ? new SponsorConfig().EmptyHint
            : config.EmptyHint;
    }

    private Border BuildSettingsSponsorRow(SponsorChannel channel)
    {
        var text = TryFindResource("TextBrush") as Brush ?? Brushes.White;
        var muted = TryFindResource("MutedBrush") as Brush ?? Brushes.Gray;
        var sunken = TryFindResource("SunkenBrush") as Brush ?? Brushes.Black;
        var line = TryFindResource("LineBrush") as Brush ?? Brushes.DimGray;

        var grid = new Grid();
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

        var info = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 12, 0) };
        info.Children.Add(new TextBlock
        {
            Text = string.IsNullOrWhiteSpace(channel.Name) ? "捐助渠道" : channel.Name,
            Foreground = text,
            FontSize = 12,
            FontWeight = FontWeights.SemiBold,
        });
        if (!string.IsNullOrWhiteSpace(channel.Description))
        {
            info.Children.Add(new TextBlock
            {
                Text = channel.Description,
                Foreground = muted,
                FontSize = 11,
                TextWrapping = TextWrapping.Wrap,
                Margin = new Thickness(0, 4, 0, 0),
            });
        }

        grid.Children.Add(info);

        var actions = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        Grid.SetColumn(actions, 1);
        if (SponsorConfig.TryGetHttpUri(channel.Url, out var uri))
        {
            var open = new Button
            {
                Content = "打开链接",
                Tag = uri.AbsoluteUri,
                Height = 28,
                Padding = new Thickness(12, 0, 12, 0),
                FontSize = 11,
                Cursor = Cursors.Hand,
                Style = TryFindResource("GhostButton") as Style,
            };
            open.Click += OpenSponsorLink_Click;
            actions.Children.Add(open);
        }

        if (!string.IsNullOrWhiteSpace(channel.Qr))
        {
            var qr = new Button
            {
                Content = "查看收款码",
                Tag = channel,
                Height = 28,
                Padding = new Thickness(12, 0, 12, 0),
                FontSize = 11,
                Cursor = Cursors.Hand,
                Margin = new Thickness(actions.Children.Count > 0 ? 8 : 0, 0, 0, 0),
                Style = TryFindResource("GhostButton") as Style,
            };
            qr.Click += ShowSponsorQr_Click;
            actions.Children.Add(qr);
        }

        grid.Children.Add(actions);
        return new Border
        {
            Background = sunken,
            BorderBrush = line,
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(8),
            Padding = new Thickness(12, 8, 12, 8),
            Margin = new Thickness(0, 0, 0, 8),
            Child = grid,
        };
    }

    private void OpenSponsorLink_Click(object sender, RoutedEventArgs e)
    {
        var url = (sender as FrameworkElement)?.Tag?.ToString();
        if (!SponsorConfig.TryGetHttpUri(url, out var uri))
        {
            StatusText.Text = "赞助链接无效，请检查 assets\\sponsor.json";
            return;
        }

        try
        {
            Process.Start(new ProcessStartInfo(uri.AbsoluteUri) { UseShellExecute = true });
            StatusText.Text = "已在默认浏览器中打开赞助页面。";
        }
        catch (Exception ex)
        {
            StatusText.Text = $"无法打开浏览器：{ex.Message}";
        }
    }

    private void ShowSponsorQr_Click(object sender, RoutedEventArgs e)
    {
        new SponsorDialog(_settingsSponsorConfig) { Owner = this }.ShowDialog();
    }

    private void ShowSponsor_Click(object sender, RoutedEventArgs e)
    {
        RefreshSettingsSponsorChannels();
        new SponsorDialog(_settingsSponsorConfig) { Owner = this }.ShowDialog();
    }

    private void ShowUserAgreement_Click(object sender, RoutedEventArgs e)
    {
        var language = LegalDocuments.ResolveLanguage(_config.Language);
        new LegalDocumentDialog(
            LegalDocuments.UserAgreementTitle(language),
            LegalDocuments.UserAgreementFor(language),
            language) { Owner = this }.ShowDialog();
    }

    private void ShowSoftwareLicense_Click(object sender, RoutedEventArgs e)
    {
        var language = LegalDocuments.ResolveLanguage(_config.Language);
        new LegalDocumentDialog(
            LegalDocuments.SoftwareLicenseTitle(language),
            LegalDocuments.SoftwareLicenseFor(language),
            language) { Owner = this }.ShowDialog();
    }

    private void LegalLanguage_Checked(object sender, RoutedEventArgs e)
    {
        if (!_ready)
        {
            return;
        }

        var tag = (sender as FrameworkElement)?.Tag?.ToString();
        var value = tag is LegalDocuments.Chinese or LegalDocuments.English ? tag : "";
        _config = _config with { Language = value };
        SaveConfig(silent: true);
        var language = LegalDocuments.ResolveLanguage(_config.Language);
        StatusText.Text = LegalDocuments.IsChinese(language) ? "协议语言：中文" : "协议语言：English";
    }
}
