using Fold11Next.Helpers;
using Fold11Next.ViewModels;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;

namespace Fold11Next.Views;

public sealed partial class SettingsPage : Page
{
    public MainViewModel ViewModel => App.MainVm;

    public SettingsPage()
    {
        InitializeComponent();
        SettingsDepthBox.Value = ViewModel.RecursionDepth;
        Loaded += (_, _) =>
        {
            if (!string.IsNullOrEmpty(ViewModel.SettingsSvc.Settings.GetLlmApiKey()))
                ApiKeyBox.PlaceholderText = "••••••••（已保存密钥，输入新值可覆盖）";
        };
    }

    private void SettingsDepthBox_ValueChanged(NumberBox sender, NumberBoxValueChangedEventArgs args)
    {
        if (double.IsNaN(args.NewValue)) return;
        int depth = Math.Clamp((int)args.NewValue, 0, 20);
        if (depth != ViewModel.RecursionDepth)
            ViewModel.RecursionDepth = depth;
    }

    private void SaveKey_Click(object sender, RoutedEventArgs e)
    {
        var key = ApiKeyBox.Password?.Trim() ?? string.Empty;
        if (string.IsNullOrEmpty(key))
        {
            ViewModel.ShowInfo("未输入密钥", "请在输入框中填写 API Key 后点击保存。", InfoBarSeverity.Warning);
            return;
        }
        ViewModel.SaveLlmApiKeyFromPassword(key);
        ApiKeyBox.Password = string.Empty;
        ApiKeyBox.PlaceholderText = "••••••••（已保存密钥，输入新值可覆盖）";
        ViewModel.ShowInfo("密钥已保存", "API Key 已使用 Windows DPAPI 加密保存到本地。", InfoBarSeverity.Success);
    }

    private void ApiKeyBox_KeyDown(object sender, KeyRoutedEventArgs e)
    {
        if (e.Key == Windows.System.VirtualKey.Enter) SaveKey_Click(sender, e);
    }

    private async void TestLlm_Click(object sender, RoutedEventArgs e)
    {
        TestLlmButton.IsEnabled = false;
        TestLlmButton.Content = "正在测试…";
        try
        {
            var result = await ViewModel.TestLlmAsync();
            ViewModel.ShowInfo(result.Ok ? "连接成功" : "连接失败", result.Message,
                result.Ok ? InfoBarSeverity.Success : InfoBarSeverity.Error);
        }
        finally
        {
            TestLlmButton.IsEnabled = true;
            TestLlmButton.Content = "测试连接";
        }
    }

    private async void PrefetchAll_Click(object sender, RoutedEventArgs e) =>
        await ViewModel.PrefetchAllAsync();

    private void CancelPrefetch_Click(object sender, RoutedEventArgs e) =>
        ViewModel.CancelPrefetch();

    private void ClearCache_Click(object sender, RoutedEventArgs e) =>
        ViewModel.ClearUnusedCache();

    private async void RefreshCatalog_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            ViewModel.ShowInfo("正在更新", "正在拉取最新图标目录…", InfoBarSeverity.Informational);
            int count = await ViewModel.RefreshCatalogAndIndexAsync();
            ViewModel.ShowInfo("更新完成", $"图标目录已更新至 {count} 个图标。", InfoBarSeverity.Success);
        }
        catch (Exception ex)
        {
            ViewModel.ShowInfo("更新失败", ex.Message, InfoBarSeverity.Error);
        }
    }

    private async void AddWatchFolder_Click(object sender, RoutedEventArgs e)
    {
        var hwnd = WinRT.Interop.WindowNative.GetWindowHandle(App.WindowInstance!);
        var paths = await Task.Run(() => FolderDialog.PickFolders(hwnd, "选择要自动监控的目录（可多选）"));
        if (paths.Count > 0) ViewModel.AddWatchFolders(paths);
    }

    private void RemoveWatchFolder_Click(object sender, RoutedEventArgs e)
    {
        if (WatchListView.SelectedItem is string selected) ViewModel.RemoveWatchFolder(selected);
    }

    private async void ExportPreset_Click(object sender, RoutedEventArgs e)
    {
        var hwnd = WinRT.Interop.WindowNative.GetWindowHandle(App.WindowInstance!);
        string defaultName = "Fold11Next图标方案_" + DateTime.Now.ToString("yyyyMMdd") + ".json";
        var path = await Task.Run(() => FolderDialog.SaveJsonFile(hwnd, defaultName));
        if (!string.IsNullOrWhiteSpace(path))
        {
            try { ViewModel.ExportPresetToFile(path); }
            catch (Exception ex) { ViewModel.ShowInfo("导出失败", ex.Message, InfoBarSeverity.Error); }
        }
    }

    private async void ImportPreset_Click(object sender, RoutedEventArgs e)
    {
        var hwnd = WinRT.Interop.WindowNative.GetWindowHandle(App.WindowInstance!);
        var files = await Task.Run(() => FolderDialog.PickFiles(hwnd, "选择要导入的图标方案 JSON 文件"));
        var json = files.FirstOrDefault(f => f.EndsWith(".json", StringComparison.OrdinalIgnoreCase));
        if (json != null) await ViewModel.ImportPresetFromFileAsync(json);
    }
}
