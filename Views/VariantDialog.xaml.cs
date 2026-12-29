using System.Collections.ObjectModel;
using Fold11Next.Models;
using Fold11Next.Services;
using Fold11Next.ViewModels;
using Microsoft.UI.Xaml.Controls;

namespace Fold11Next.Views;

public sealed partial class VariantDialog : ContentDialog
{
    public I18nService I18n => I18nService.Instance;
    public IconEntry? ChosenIcon { get; private set; }
    public ObservableCollection<IconItemViewModel> Items { get; } = new();

    public VariantDialog(string groupName, IReadOnlyList<IconEntry> variants)
    {
        InitializeComponent();
        TitleTextBlock.Text = I18nService.Text("VariantDialogTitle", groupName, variants.Count);
        CloseButtonText = I18nService.Text("Cancel");
        foreach (var v in variants)
            Items.Add(new IconItemViewModel(v, App.MainVm.Cache.IsCached(v)) { IsCurrentVariant = v == variants[0] });
        VariantGrid.ItemsSource = Items;
        Loaded += VariantDialog_Loaded;
    }

    private async void VariantDialog_Loaded(object sender, Microsoft.UI.Xaml.RoutedEventArgs e)
    {
        foreach (var vm in Items)
        {
            var bmp = await App.MainVm.Cache.GetBitmapForIconAsync(vm.Entry);
            if (bmp != null) vm.Thumbnail = bmp;
        }
    }

    private void VariantGrid_ItemClick(object sender, ItemClickEventArgs e)
    {
        if (e.ClickedItem is IconItemViewModel vm)
        {
            ChosenIcon = vm.Entry;
            Hide();
        }
    }
}
