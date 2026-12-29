using System.Diagnostics;
using Fold11Next.Helpers;
using Fold11Next.Models;
using Fold11Next.Services;
using Fold11Next.ViewModels;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Windows.ApplicationModel.DataTransfer;

namespace Fold11Next.Views;

public class FolderTemplateSelector : DataTemplateSelector
{
    public DataTemplate? GridTemplate { get; set; }
    public DataTemplate? ListTemplate { get; set; }
    public bool IsGrid { get; set; } = true;

    protected override DataTemplate SelectTemplateCore(object item, DependencyObject container) =>
        IsGrid ? GridTemplate! : ListTemplate!;

    protected override DataTemplate SelectTemplateCore(object item) =>
        IsGrid ? GridTemplate! : ListTemplate!;
}

public sealed partial class FoldersPage : Page
{
    public MainViewModel ViewModel => App.MainVm;
    public I18nService I18n => I18nService.Instance;
    private DataTemplate? _gridTemplate;
    private DataTemplate? _listTemplate;
    private ItemsPanelTemplate? _gridPanel;
    private ItemsPanelTemplate? _listPanel;

    public FoldersPage()
    {
        InitializeComponent();

        _gridTemplate = (DataTemplate)Resources["FolderGridTemplate"];
        _listTemplate = (DataTemplate)Resources["FolderListTemplate"];
        _gridPanel = (ItemsPanelTemplate)Resources["GridItemsPanel"];
        _listPanel = (ItemsPanelTemplate)Resources["ListItemsPanel"];

        ApplyViewMode();
        DepthNumberBox.Value = ViewModel.RecursionDepth;
        Loaded += FoldersPage_Loaded;
        Unloaded += (_, _) => HideDropOverlay();

        // Child controls (ListView, Button, etc.) may mark drag events as handled; use
        // handledEventsToo so DragLeave/Drop still reach us and never leave the overlay stuck.
        AddHandler(DragOverEvent, new DragEventHandler(PageRoot_DragOver), true);
        AddHandler(DragLeaveEvent, new DragEventHandler(PageRoot_DragLeave), true);
        AddHandler(DropEvent, new DragEventHandler(PageRoot_Drop), true);

        ViewModel.RunInBackground(ViewModel.RefreshMiniLibraryAsync());
    }

    private DispatcherTimer? _miniTimer;

    private void FoldersPage_Loaded(object sender, RoutedEventArgs e)
    {
        ApplyViewMode();
        ViewModel.OnSelectionChanged(FolderListView.SelectedItems.Cast<FolderItemViewModel>().ToList());
    }

    private void ApplyViewMode()
    {
        bool isGrid = ViewModel.IsGridView;
        FolderListView.ItemsPanel = isGrid ? _gridPanel : _listPanel;
        var selector = new FolderTemplateSelector
        {
            GridTemplate = _gridTemplate,
            ListTemplate = _listTemplate,
            IsGrid = isGrid
        };
        FolderListView.ItemTemplateSelector = selector;

        var accentBrush = (Microsoft.UI.Xaml.Media.Brush)Application.Current.Resources["AccentFillColorDefaultBrush"];
        var normalBrush = (Microsoft.UI.Xaml.Media.Brush)Application.Current.Resources["ControlFillColorDefaultBrush"];
        GridModeButton.Background = isGrid ? accentBrush : normalBrush;
        ListModeButton.Background = isGrid ? normalBrush : accentBrush;
        var white = new Microsoft.UI.Xaml.Media.SolidColorBrush(Windows.UI.Color.FromArgb(255, 255, 255, 255));
        var textPrimary = (Microsoft.UI.Xaml.Media.Brush)Application.Current.Resources["TextFillColorPrimaryBrush"];
        ((FontIcon)GridModeButton.Content).Foreground = isGrid ? white : textPrimary;
        ((FontIcon)ListModeButton.Content).Foreground = isGrid ? textPrimary : white;
    }

    private void GridMode_Click(object sender, RoutedEventArgs e)
    {
        ViewModel.IsGridView = true;
        ApplyViewMode();
    }

    private void ListMode_Click(object sender, RoutedEventArgs e)
    {
        ViewModel.IsGridView = false;
        ApplyViewMode();
    }

    private async void AddFolder_Click(object sender, RoutedEventArgs e)
    {
        var hwnd = WinRT.Interop.WindowNative.GetWindowHandle(App.WindowInstance!);
        var paths = await Task.Run(() => FolderDialog.PickFolders(hwnd));
        if (paths.Count > 0) await ViewModel.ImportFoldersAsync(paths);
    }

    private async void BatchAutoMatch_Click(object sender, RoutedEventArgs e) =>
        await ViewModel.BatchAutoMatchAsync();

    private async void AiSmartMatch_Click(object sender, RoutedEventArgs e) =>
        await ViewModel.BatchAutoMatchAsync(null, useAi: true);

    private async void ResetAll_Click(object sender, RoutedEventArgs e)
    {
        if (ViewModel.FolderItems.Count == 0 && ViewModel.SettingsSvc.Session.AppliedIcons.Count == 0)
        {
            ViewModel.ShowInfo(I18nService.Text("NoIconsToClearTitle"), I18nService.Text("NoIconsToClearMsg"), InfoBarSeverity.Informational);
            return;
        }

        var dialog = new ContentDialog
        {
            XamlRoot = XamlRoot,
            Title = I18nService.Text("ResetAllConfirmTitle"),
            Content = I18nService.Text("ResetAllConfirmMsg"),
            PrimaryButtonText = I18nService.Text("BtnResetSelected"),
            CloseButtonText = I18nService.Text("Cancel"),
            DefaultButton = ContentDialogButton.Close
        };
        if (await dialog.ShowAsync() == ContentDialogResult.Primary)
            await ViewModel.ResetAllIconsAsync();
    }

    private void DepthNumberBox_ValueChanged(NumberBox sender, NumberBoxValueChangedEventArgs args)
    {
        if (double.IsNaN(args.NewValue)) return;
        int depth = Math.Clamp((int)args.NewValue, 0, 20);
        if (depth != ViewModel.RecursionDepth)
            ViewModel.RecursionDepth = depth;
    }

    private void FolderListView_SelectionChanged(object sender, SelectionChangedEventArgs e) =>
        ViewModel.OnSelectionChanged(FolderListView.SelectedItems.Cast<FolderItemViewModel>().ToList());

    private async void RecommendGridView_ItemClick(object sender, ItemClickEventArgs e)
    {
        if (e.ClickedItem is IconItemViewModel iconVm)
            await ViewModel.ApplySpecificIconAsync(iconVm.Entry);
    }

    private async void SelectionAi_Click(object sender, RoutedEventArgs e) =>
        await ViewModel.BatchAutoMatchAsync(ViewModel.SelectedFolders.ToList(), useAi: true);

    private async void ResetSelected_Click(object sender, RoutedEventArgs e) =>
        await ViewModel.ResetSelectedAsync();

    private void OpenSelectedExplorer_Click(object sender, RoutedEventArgs e)
    {
        if (ViewModel.SelectedFolders.Count == 0) return;
        foreach (var item in ViewModel.SelectedFolders.Take(4))
            OpenInExplorer(item.Path);
    }

    private void BrowseLibrary_Click(object sender, RoutedEventArgs e)
    {
        string q = ViewModel.SelectedFolders.Count == 1 ? string.Empty : string.Empty;
        App.WindowInstance?.NavigateToLibrary(q);
    }

    private static void OpenInExplorer(string path)
    {
        try
        {
            Process.Start(new ProcessStartInfo("explorer.exe", $"\"{path}\"") { UseShellExecute = true });
        }
        catch
        {
        }
    }

    private static FolderItemViewModel? GetFlyoutItem(object sender) =>
        (sender as MenuFlyoutItem)?.Tag as FolderItemViewModel;

    private async void ContextMatch_Click(object sender, RoutedEventArgs e)
    {
        if (GetFlyoutItem(sender) is { } item)
            await ViewModel.BatchAutoMatchAsync(new List<FolderItemViewModel> { item });
    }

    private async void ContextAi_Click(object sender, RoutedEventArgs e)
    {
        if (GetFlyoutItem(sender) is { } item)
            await ViewModel.BatchAutoMatchAsync(new List<FolderItemViewModel> { item }, useAi: true);
    }

    private void ContextOpenExplorer_Click(object sender, RoutedEventArgs e)
    {
        if (GetFlyoutItem(sender) is { } item) OpenInExplorer(item.Path);
    }

    private async void ContextReset_Click(object sender, RoutedEventArgs e)
    {
        if (GetFlyoutItem(sender) is { } item)
        {
            FolderListView.SelectedItems.Clear();
            FolderListView.SelectedItems.Add(item);
            await ViewModel.ResetSelectedAsync();
        }
    }

    private void ContextRemove_Click(object sender, RoutedEventArgs e)
    {
        if (GetFlyoutItem(sender) is { } item)
        {
            FolderListView.SelectedItems.Clear();
            FolderListView.SelectedItems.Add(item);
            ViewModel.RemoveSelectedFromList();
        }
    }

    private void HideDropOverlay() => DropOverlay.Visibility = Visibility.Collapsed;

    private void PageRoot_DragOver(object sender, DragEventArgs e)
    {
        if (e.DataView.Contains(StandardDataFormats.StorageItems))
        {
            e.AcceptedOperation = DataPackageOperation.Copy;
            e.DragUIOverride.Caption = I18nService.Text("DragCaption");
            e.DragUIOverride.IsCaptionVisible = true;
            DropOverlay.Visibility = Visibility.Visible;
        }
        else
        {
            e.AcceptedOperation = DataPackageOperation.None;
            HideDropOverlay();
        }
        e.Handled = true;
    }

    private void PageRoot_DragLeave(object sender, DragEventArgs e)
    {
        HideDropOverlay();
        e.Handled = true;
    }

    private async void PageRoot_Drop(object sender, DragEventArgs e)
    {
        HideDropOverlay();
        e.Handled = true;
        if (!e.DataView.Contains(StandardDataFormats.StorageItems)) return;
        var deferral = e.GetDeferral();
        try
        {
            var storageItems = await e.DataView.GetStorageItemsAsync();
            var folders = storageItems.OfType<Windows.Storage.StorageFolder>().Select(f => f.Path).ToList();
            var images = storageItems.Where(s => !s.IsOfType(Windows.Storage.StorageItemTypes.Folder) &&
                CustomIconService.IsSupportedImage(s.Path)).Select(s => s.Path).ToList();

            if (folders.Count > 0) await ViewModel.ImportFoldersAsync(folders);
            if (images.Count > 0) await ViewModel.ImportCustomImagesAsync(images);
            if (folders.Count == 0 && images.Count == 0)
                ViewModel.ShowInfo(I18nService.Text("CommonHint"), I18nService.Text("DropInvalidTitle"), InfoBarSeverity.Warning);
        }
        finally
        {
            HideDropOverlay();
            deferral.Complete();
        }
    }

    private async void PrevVariant_Click(object sender, RoutedEventArgs e) =>
        await ViewModel.CycleVariantAsync(-1);

    private async void NextVariant_Click(object sender, RoutedEventArgs e) =>
        await ViewModel.CycleVariantAsync(1);

    private async void VariantList_ItemClick(object sender, ItemClickEventArgs e)
    {
        if (e.ClickedItem is IconItemViewModel vm)
            await ViewModel.ApplySpecificIconAsync(vm.Entry);
    }

    private async void ContextCycleVariant_Click(object sender, RoutedEventArgs e)
    {
        if (GetFlyoutItem(sender) is { } item)
            await ViewModel.CycleVariantAsync(1, new List<FolderItemViewModel> { item });
    }

    private void MiniSearchBox_TextChanged(object sender, TextChangedEventArgs e)
    {
        _miniTimer ??= CreateMiniDebounce();
        _miniTimer.Stop();
        _miniTimer.Start();
    }

    private DispatcherTimer CreateMiniDebounce()
    {
        var t = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(180) };
        t.Tick += async (_, _) =>
        {
            t.Stop();
            ViewModel.MiniLibrarySearchText = MiniSearchBox.Text ?? string.Empty;
            await ViewModel.RefreshMiniLibraryAsync();
        };
        return t;
    }

    private async void MiniLibraryGrid_ItemClick(object sender, ItemClickEventArgs e)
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

    private void ClearList_Click(object sender, RoutedEventArgs e) => ViewModel.ClearListOnly();

    private async void ImportLocalIcon_Click(object sender, RoutedEventArgs e)
    {
        var hwnd = WinRT.Interop.WindowNative.GetWindowHandle(App.WindowInstance!);
        var files = await Task.Run(() => FolderDialog.PickFiles(hwnd, I18nService.Text("PickLocalIcons")));
        var images = files.Where(CustomIconService.IsSupportedImage).ToList();
        if (images.Count > 0) await ViewModel.ImportCustomImagesAsync(images);
        else if (files.Count > 0) ViewModel.ShowInfo(I18nService.Text("UnsupportedFormatTitle"), I18nService.Text("UnsupportedFormatMsg"), InfoBarSeverity.Warning);
    }

    private async void HueSwatch_Click(object sender, RoutedEventArgs e)
    {
        if (sender is Button btn && btn.Tag is string tag && int.TryParse(tag, out int hue))
            await ViewModel.ApplyHueToSelectionAsync(hue);
    }
}
