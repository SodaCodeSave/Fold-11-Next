using Fold11Next.Helpers;
using Fold11Next.Services;
using Fold11Next.ViewModels;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;

namespace Fold11Next.Views;

public sealed partial class SettingsPage : Page
{
    public MainViewModel ViewModel => App.MainVm;
    public I18nService I18n => I18nService.Instance;

    public SettingsPage()
    {
        InitializeComponent();
        SettingsDepthBox.Value = ViewModel.RecursionDepth;
        Loaded += (_, _) => RefreshPlaceholders();
        I18n.PropertyChanged += (_, _) => DispatcherQueue.TryEnqueue(RefreshPlaceholders);
    }

    private void RefreshPlaceholders()
    {
        ApiKeyBox.PlaceholderText = string.IsNullOrEmpty(ViewModel.SettingsSvc.Settings.GetLlmApiKey())
            ? I18nService.Text("ApiKeyPlaceholder")
            : I18nService.Text("ApiKeySavedPlaceholder");
        if (TestLlmButton.IsEnabled)
            TestLlmButton.Content = I18nService.Text("BtnTestLlm");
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
            ViewModel.ShowInfo(I18nService.Text("KeyMissingTitle"), I18nService.Text("KeyMissingMsg"), InfoBarSeverity.Warning);
            return;
        }
        ViewModel.SaveLlmApiKeyFromPassword(key);
        ApiKeyBox.Password = string.Empty;
        ApiKeyBox.PlaceholderText = I18nService.Text("ApiKeySavedPlaceholder");
        ViewModel.ShowInfo(I18nService.Text("KeySavedTitle"), I18nService.Text("KeySavedMsg"), InfoBarSeverity.Success);
    }

    private void ApiKeyBox_KeyDown(object sender, KeyRoutedEventArgs e)
    {
        if (e.Key == Windows.System.VirtualKey.Enter) SaveKey_Click(sender, e);
    }

    private async void TestLlm_Click(object sender, RoutedEventArgs e)
    {
        TestLlmButton.IsEnabled = false;
        TestLlmButton.Content = I18nService.Text("BtnTesting");
        try
        {
            var result = await ViewModel.TestLlmAsync();
            ViewModel.ShowInfo(I18nService.Text(result.Ok ? "ConnectionSuccessTitle" : "ConnectionFailedTitle"), result.Message,
                result.Ok ? InfoBarSeverity.Success : InfoBarSeverity.Error);
        }
        finally
        {
            TestLlmButton.IsEnabled = true;
            TestLlmButton.Content = I18nService.Text("BtnTestLlm");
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
            ViewModel.ShowInfo(I18nService.Text("SettingsUpdatingTitle"), I18nService.Text("SettingsUpdatingMsg"), InfoBarSeverity.Informational);
            int count = await ViewModel.RefreshCatalogAndIndexAsync();
            ViewModel.ShowInfo(I18nService.Text("SettingsUpdatedTitle"), I18nService.Text("SettingsUpdatedMsg", count), InfoBarSeverity.Success);
        }
        catch (Exception ex)
        {
            ViewModel.ShowInfo(I18nService.Text("CommonUpdateFailed"), ex.Message, InfoBarSeverity.Error);
        }
    }

    private async void AddWatchFolder_Click(object sender, RoutedEventArgs e)
    {
        var hwnd = WinRT.Interop.WindowNative.GetWindowHandle(App.WindowInstance!);
        var paths = await Task.Run(() => FolderDialog.PickFolders(hwnd, I18nService.Text("PickWatchFolders")));
        if (paths.Count > 0) ViewModel.AddWatchFolders(paths);
    }

    private void RemoveWatchFolder_Click(object sender, RoutedEventArgs e)
    {
        if (WatchListView.SelectedItem is string selected) ViewModel.RemoveWatchFolder(selected);
    }

    private async void ExportPreset_Click(object sender, RoutedEventArgs e)
    {
        var hwnd = WinRT.Interop.WindowNative.GetWindowHandle(App.WindowInstance!);
        string defaultName = I18nService.Text("PresetDefaultFileName") + DateTime.Now.ToString("yyyyMMdd") + ".json";
        var path = await Task.Run(() => FolderDialog.SaveJsonFile(hwnd, defaultName));
        if (!string.IsNullOrWhiteSpace(path))
        {
            try { ViewModel.ExportPresetToFile(path); }
            catch (Exception ex) { ViewModel.ShowInfo(I18nService.Text("PresetExportFailed"), ex.Message, InfoBarSeverity.Error); }
        }
    }

    private async void ImportPreset_Click(object sender, RoutedEventArgs e)
    {
        var hwnd = WinRT.Interop.WindowNative.GetWindowHandle(App.WindowInstance!);
        var files = await Task.Run(() => FolderDialog.PickFiles(hwnd, I18nService.Text("PickPresetJson")));
        var json = files.FirstOrDefault(f => f.EndsWith(".json", StringComparison.OrdinalIgnoreCase));
        if (json != null) await ViewModel.ImportPresetFromFileAsync(json);
    }
}
