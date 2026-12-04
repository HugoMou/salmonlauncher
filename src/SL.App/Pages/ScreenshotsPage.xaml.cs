using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media.Imaging;
using SL.App.Infrastructure;
using SL.Core.Instances;
using SL.Core.Logging;
using SL.App.Localization;
using SL.Core.Text;

namespace SL.App.Pages;

/// <summary>
/// 截图管理：列出 instances\&lt;id&gt;\screenshots 下的 PNG，缩略图预览、点开原图、删除、清空。
/// </summary>
public sealed partial class ScreenshotsPage : Page
{
    private static readonly string[] Extensions = [".png", ".jpg", ".jpeg"];

    private readonly ObservableCollection<ShotRow> _rows = new();
    private string _instanceId = "";

    public ScreenshotsPage()
    {
        InitializeComponent();
        ShotList.ItemsSource = _rows;
        Loaded += (_, _) => LoadInstances();
    }

    private void LoadInstances()
    {
        InstanceBox.SelectionChanged -= OnInstanceChanged;

        var instances = InstanceRegistry.List();
        InstanceBox.Items.Clear();
        foreach (var instance in instances)
            InstanceBox.Items.Add(instance.InstanceId);

        if (instances.Count == 0)
        {
            CountText.Text = Loc.T("还没有安装任何实例");
            EmptyState.Visibility = Visibility.Visible;
            _rows.Clear();
            InstanceBox.SelectionChanged += OnInstanceChanged;
            return;
        }

        var active = AppServices.Settings?.Current?.ActiveInstanceId;
        var index = instances.ToList().FindIndex(i => i.InstanceId == active);
        InstanceBox.SelectedIndex = index >= 0 ? index : 0;
        InstanceBox.SelectionChanged += OnInstanceChanged;
        _instanceId = InstanceBox.SelectedItem as string ?? "";
        Reload();
    }

    private void OnInstanceChanged(object sender, SelectionChangedEventArgs e)
    {
        _instanceId = InstanceBox.SelectedItem as string ?? "";
        Reload();
    }

    private string ShotsDir()
    {
        if (string.IsNullOrWhiteSpace(_instanceId))
            return "";
        return Path.Combine(InstanceRegistry.InstanceDirOf(_instanceId), "screenshots");
    }

    private void Reload()
    {
        _rows.Clear();
        var dir = ShotsDir();
        if (dir.Length == 0)
        {
            CountText.Text = Loc.T("还没有安装任何实例");
            EmptyState.Visibility = Visibility.Visible;
            return;
        }

        if (!Directory.Exists(dir))
        {
            CountText.Text = Loc.T("这个实例还没有截图");
            EmptyState.Visibility = Visibility.Visible;
            return;
        }

        List<FileInfo> files;
        try
        {
            files = new DirectoryInfo(dir)
                .EnumerateFiles("*", SearchOption.TopDirectoryOnly)
                .Where(f => Extensions.Contains(f.Extension.ToLowerInvariant()))
                .OrderByDescending(f => f.LastWriteTime)
                .ToList();
        }
        catch (Exception ex)
        {
            AppLog.Warn("Shots", "枚举截图失败:" + ex.Message);
            CountText.Text = Loc.T("读取截图目录失败");
            EmptyState.Visibility = Visibility.Visible;
            return;
        }

        foreach (var file in files)
            _rows.Add(new ShotRow(file));

        EmptyState.Visibility = _rows.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        CountText.Text = _rows.Count == 0
            ? Loc.T("这个实例还没有截图")
            : string.Format(Loc.T("共 {0} 张截图 · 合计 {1}"), _rows.Count, Human(_rows.Sum(r => r.SizeBytes)));
    }

    private void OnRefresh(object sender, RoutedEventArgs e) => Reload();

    private void OnOpenFolder(object sender, RoutedEventArgs e)
    {
        var dir = ShotsDir();
        if (dir.Length == 0)
            return;
        try
        {
            Directory.CreateDirectory(dir);
            Process.Start(new ProcessStartInfo("explorer.exe", "\"" + dir + "\"") { UseShellExecute = true });
        }
        catch (Exception ex)
        {
            AppLog.Error("Shots", ex);
            AppServices.Notify.Publish(SL.App.Notify.NotifyKind.Error, string.Format(Loc.T("打开截图目录失败：{0}"), ex.Message));
        }
    }

    private void OnOpenShot(object sender, RoutedEventArgs e)
    {
        if (sender is not FrameworkElement { Tag: ShotRow row })
            return;
        try
        {
            Process.Start(new ProcessStartInfo(row.FullPath) { UseShellExecute = true });
        }
        catch (Exception ex)
        {
            AppLog.Error("Shots", ex);
            AppServices.Notify.Publish(SL.App.Notify.NotifyKind.Error, string.Format(Loc.T("打开截图失败：{0}"), ex.Message));
        }
    }

    private void OnDeleteShot(object sender, RoutedEventArgs e)
    {
        if (sender is not FrameworkElement { Tag: ShotRow row })
            return;
        try
        {
            File.Delete(row.FullPath);
            _rows.Remove(row);
            EmptyState.Visibility = _rows.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
            CountText.Text = _rows.Count == 0
                ? Loc.T("这个实例还没有截图")
                : string.Format(Loc.T("共 {0} 张截图 · 合计 {1}"), _rows.Count, Human(_rows.Sum(r => r.SizeBytes)));
        }
        catch (Exception ex)
        {
            AppLog.Error("Shots", ex);
            AppServices.Notify.Publish(SL.App.Notify.NotifyKind.Error, string.Format(Loc.T("删除失败：{0}"), ex.Message));
        }
    }

    private async void OnClearAll(object sender, RoutedEventArgs e)
    {
        if (_rows.Count == 0)
            return;

        var dialog = new ContentDialog
        {
            XamlRoot = XamlRoot,
            Title = Loc.T("清空截图"),
            Content = string.Format(Loc.T("将删除实例「{0}」下的全部 {1} 张截图，无法恢复。"), _instanceId, _rows.Count),
            PrimaryButtonText = Loc.T("全部删除"),
            CloseButtonText = Loc.T("取消"),
            DefaultButton = ContentDialogButton.Close,
        };

        if (await dialog.ShowAsync() != ContentDialogResult.Primary)
            return;

        var failed = 0;
        foreach (var row in _rows.ToList())
        {
            try
            {
                File.Delete(row.FullPath);
            }
            catch
            {
                failed++;
            }
        }

        Reload();
        AppServices.Notify.Publish(
            failed == 0 ? SL.App.Notify.NotifyKind.Success : SL.App.Notify.NotifyKind.Info,
            failed == 0 ? Loc.T("截图已清空") : string.Format(Loc.T("有 {0} 张没能删除"), failed));
    }

    private static string Human(long bytes)
    {
        if (bytes < 1024)
            return bytes + " B";
        if (bytes < 1024 * 1024)
            return (bytes / 1024.0).ToString("0.0") + " KB";
        return (bytes / 1024.0 / 1024.0).ToString("0.0") + " MB";
    }
}

/// <summary>一张截图的展示行。</summary>
public sealed class ShotRow
{
    public ShotRow(FileInfo file)
    {
        FullPath = file.FullName;
        Name = file.Name;
        SizeBytes = file.Length;
        Detail = DateText.Short(file.LastWriteTime) + " · " + Human(file.Length);
        Thumb = Load(file.FullName);
    }

    public string FullPath { get; }

    public string Name { get; }

    public long SizeBytes { get; }

    public string Detail { get; }

    public BitmapImage? Thumb { get; }

    private static BitmapImage? Load(string path)
    {
        try
        {
            var image = new BitmapImage { DecodePixelWidth = 320 };
            image.UriSource = new Uri(path);
            return image;
        }
        catch (Exception ex)
        {
            AppLog.Warn("Shots", "缩略图加载失败(" + path + "):" + ex.Message);
            return null;
        }
    }

    private static string Human(long bytes)
    {
        if (bytes < 1024)
            return bytes + " B";
        if (bytes < 1024 * 1024)
            return (bytes / 1024.0).ToString("0.0") + " KB";
        return (bytes / 1024.0 / 1024.0).ToString("0.0") + " MB";
    }
}
