// 星火启动器 · 日志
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
    // ── 日志 ─────────────────────────────────────────────────────
    private void RefreshLogs_Click(object sender, RoutedEventArgs e) => RefreshLogs();

    private void RefreshLogs()
    {
        if (LogFilesList is null)
        {
            return;
        }

        AppPaths.EnsureConfigDir();
        var files = new DirectoryInfo(AppPaths.LogDir)
            .GetFiles("*.*", SearchOption.TopDirectoryOnly)
            .OrderByDescending(f => f.LastWriteTime)
            .Select(f => new LogFileVm(f))
            .ToList();

        LogFilesList.ItemsSource = files;
        if (files.Count == 0)
        {
            LogName.Text = "还没有日志";
            LogText.Text = "";
        }
        else if (LogFilesList.SelectedIndex < 0)
        {
            LogFilesList.SelectedIndex = 0;
        }
    }

    private void LogFiles_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (LogFilesList.SelectedItem is not LogFileVm file)
        {
            return;
        }

        try
        {
            var lines = File.ReadAllLines(file.FilePath);
            var tail = lines.Length <= 400 ? lines : lines[^400..];
            LogName.Text = $"{file.Name} · {lines.Length} 行";
            LogText.Text = string.Join(Environment.NewLine, tail);
            LogText.ScrollToEnd();
        }
        catch (Exception ex)
        {
            LogName.Text = file.Name;
            LogText.Text = $"读取失败：{ex.Message}";
        }
    }

    private void OpenLogDir_Click(object sender, RoutedEventArgs e) => OpenFolder(AppPaths.LogDir);
}
