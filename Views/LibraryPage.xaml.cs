using Fold11Next.ViewModels;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace Fold11Next.Views;

public sealed partial class LibraryPage : Page
{
    public MainViewModel ViewModel => App.MainVm;
    private DispatcherTimer? _debounceTimer;
    private bool _initialized;

    public LibraryPage()
    {
        InitializeComponent();
        Loaded += LibraryPage_Loaded;
    }

    private async void LibraryPage_Loaded(object sender, RoutedEventArgs e)
    {
        if (!_initialized)
        {
            _initialized = true;
            LibrarySearchBox.Text = ViewModel.LibrarySearchText;
            if (ViewModel.SelectedCategoryIndex >= 0 && ViewModel.SelectedCategoryIndex < ViewModel.CategoryOptions.Count)
                CategoryComboBox.SelectedIndex = ViewModel.SelectedCategoryIndex;
        }
        await ViewModel.RefreshLibraryAsync();
        UpdateEmptyState();
    }

    public void TriggerRefresh()
    {
        ViewModel.LibrarySearchText = LibrarySearchBox.Text ?? string.Empty;
        _ = RefreshSafeAsync();
    }

    public void DebouncedRefresh()
    {
        _debounceTimer ??= CreateDebounceTimer();
        _debounceTimer.Stop();
        _debounceTimer.Start();
    }

    private DispatcherTimer CreateDebounceTimer()
    {
        var timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(220) };
        timer.Tick += async (s, e) =>
        {
            timer.Stop();
            ViewModel.LibrarySearchText = LibrarySearchBox.Text ?? string.Empty;
            await RefreshSafeAsync();
        };
        return timer;
    }

    private async Task RefreshSafeAsync()
    {
        try { await ViewModel.RefreshLibraryAsync(); UpdateEmptyState(); }
        catch (OperationCanceledException) { }
    }

    private void UpdateEmptyState() =>
        LibraryEmptyPanel.Visibility = ViewModel.LibraryGroups.Count == 0 ? Visibility.Visible : Visibility.Collapsed;

    private void LibrarySearchBox_TextChanged(AutoSuggestBox sender, AutoSuggestBoxTextChangedEventArgs args)
    {
        if (args.Reason != AutoSuggestionBoxTextChangeReason.UserInput) return;
        ViewModel.LibrarySearchText = sender.Text ?? string.Empty;
        DebouncedRefresh();
    }

    private async void LibrarySearchBox_QuerySubmitted(AutoSuggestBox sender, AutoSuggestBoxQuerySubmittedEventArgs args)
    {
        ViewModel.LibrarySearchText = sender.Text ?? string.Empty;
        await RefreshSafeAsync();
    }

    private async void CategoryComboBox_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (!_initialized) return;
        ViewModel.SelectedCategoryIndex = Math.Max(0, CategoryComboBox.SelectedIndex);
        await RefreshSafeAsync();
    }

    private async void RefreshCatalog_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            ViewModel.ShowInfo("正在更新目录", "正在通过 gh-proxy 拉取 Folder11 最新图标目录…", InfoBarSeverity.Informational);
            int count = await ViewModel.RefreshCatalogAndIndexAsync();
            ViewModel.ShowInfo("目录已更新", $"已更新本地图标目录，共 {count} 个图标，名称匹配索引已同步重建。", InfoBarSeverity.Success);
        }
        catch (Exception ex)
        {
            ViewModel.ShowInfo("更新失败", ex.Message, InfoBarSeverity.Error);
        }
    }

    private async void LibraryGridView_ItemClick(object sender, ItemClickEventArgs e)
    {
        if (e.ClickedItem is not IconGroupViewModel group) return;
        if (!group.HasVariants)
        {
            await ViewModel.ApplySpecificIconAsync(group.MainIcon);
            return;
        }
        var dialog = new VariantDialog(group.Name, group.Variants) { XamlRoot = XamlRoot };
        await dialog.ShowAsync();
        if (dialog.ChosenIcon != null)
            await ViewModel.ApplySpecificIconAsync(dialog.ChosenIcon);
    }
}
