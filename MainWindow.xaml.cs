using Fold11Next.Services;
using Fold11Next.ViewModels;
using Fold11Next.Views;
using Microsoft.UI;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Imaging;
using Windows.UI;

namespace Fold11Next;

public sealed partial class MainWindow : Window
{
    public MainViewModel ViewModel => App.MainVm;
    public I18nService I18n => I18nService.Instance;
    private bool _initialNavigationDone;

    public MainWindow()
    {
        InitializeComponent();
        AppWindow.SetIcon(Path.Combine(AppContext.BaseDirectory, "Assets", "app.ico"));
        ExtendsContentIntoTitleBar = true;
        SetTitleBar(TitleBarGrid);

        if (File.Exists(AppPaths.AppLogoPath))
            AppLogoImage.Source = new BitmapImage(new Uri(AppPaths.AppLogoPath));

        AppWindow.TitleBar.ButtonBackgroundColor = Colors.Transparent;
        AppWindow.TitleBar.ButtonInactiveBackgroundColor = Colors.Transparent;
        AppWindow.TitleBar.ButtonHoverBackgroundColor = Color.FromArgb(26, 128, 128, 128);

        UpdateCaptionButtonColors();
        ContentFrame.Navigate(typeof(FoldersPage));
        RootNavigationView.SelectedItem = RootNavigationView.MenuItems[0];
        AppWindow.Resize(new Windows.Graphics.SizeInt32(1440, 880));
        _initialNavigationDone = true;
    }

    private void RootGrid_ActualThemeChanged(FrameworkElement sender, object args) => UpdateCaptionButtonColors();

    private void UpdateCaptionButtonColors()
    {
        bool isDark = RootGrid.ActualTheme == ElementTheme.Dark;
        var fg = isDark ? Color.FromArgb(255, 235, 235, 235) : Color.FromArgb(255, 40, 40, 40);
        var hoverFg = isDark ? Colors.White : Colors.Black;
        var hoverBg = isDark ? Color.FromArgb(36, 255, 255, 255) : Color.FromArgb(26, 0, 0, 0);
        var pressedBg = isDark ? Color.FromArgb(20, 255, 255, 255) : Color.FromArgb(14, 0, 0, 0);
        AppWindow.TitleBar.ButtonForegroundColor = fg;
        AppWindow.TitleBar.ButtonHoverForegroundColor = hoverFg;
        AppWindow.TitleBar.ButtonPressedForegroundColor = fg;
        AppWindow.TitleBar.ButtonHoverBackgroundColor = hoverBg;
        AppWindow.TitleBar.ButtonPressedBackgroundColor = pressedBg;
    }

    private void RootNavigationView_SelectionChanged(NavigationView sender, NavigationViewSelectionChangedEventArgs args)
    {
        if (!_initialNavigationDone) return;
        if (args.SelectedItemContainer?.Tag is string tag) NavigateByTag(tag);
    }

    private string _currentTag = "Folders";

    private void NavigateByTag(string? tag)
    {
        if (string.IsNullOrEmpty(tag) || tag == _currentTag) return;
        _currentTag = tag;
        switch (tag)
        {
            case "Library":
                ContentFrame.Navigate(typeof(LibraryPage), null, new Microsoft.UI.Xaml.Media.Animation.EntranceNavigationTransitionInfo());
                break;
            case "Settings":
                ContentFrame.Navigate(typeof(SettingsPage), null, new Microsoft.UI.Xaml.Media.Animation.EntranceNavigationTransitionInfo());
                break;
            default:
                ContentFrame.Navigate(typeof(FoldersPage), null, new Microsoft.UI.Xaml.Media.Animation.EntranceNavigationTransitionInfo());
                break;
        }
    }

    public void NavigateToLibrary(string query)
    {
        ViewModel.LibrarySearchText = query;
        SelectNavTag("Library");
        if (ContentFrame.CurrentSourcePageType != typeof(LibraryPage))
        {
            _currentTag = "Library";
            ContentFrame.Navigate(typeof(LibraryPage), null, new Microsoft.UI.Xaml.Media.Animation.EntranceNavigationTransitionInfo());
        }
        else if (ContentFrame.Content is LibraryPage page)
        {
            page.TriggerRefresh();
        }
    }

    public void SelectNavTag(string tag)
    {
        foreach (var item in RootNavigationView.MenuItems.Concat(RootNavigationView.FooterMenuItems).OfType<NavigationViewItem>())
        {
            if (item.Tag?.ToString() == tag)
            {
                RootNavigationView.SelectedItem = item;
                return;
            }
        }
    }

    private void GlobalSearchBox_QuerySubmitted(AutoSuggestBox sender, AutoSuggestBoxQuerySubmittedEventArgs args)
    {
        NavigateToLibrary(sender.Text ?? string.Empty);
    }

    private void GlobalSearchBox_TextChanged(AutoSuggestBox sender, AutoSuggestBoxTextChangedEventArgs args)
    {
        if (args.Reason == AutoSuggestionBoxTextChangeReason.UserInput &&
            ContentFrame.CurrentSourcePageType == typeof(LibraryPage))
        {
            ViewModel.LibrarySearchText = sender.Text ?? string.Empty;
            if (ContentFrame.Content is LibraryPage page) page.DebouncedRefresh();
        }
    }

    private void CtrlK_Invoked(KeyboardAccelerator sender, KeyboardAcceleratorInvokedEventArgs args)
    {
        GlobalSearchBox.Focus(FocusState.Keyboard);
        args.Handled = true;
    }

    private async void CtrlZ_Invoked(Microsoft.UI.Xaml.Input.KeyboardAccelerator sender, Microsoft.UI.Xaml.Input.KeyboardAcceleratorInvokedEventArgs args)
    {
        var focused = Microsoft.UI.Xaml.Input.FocusManager.GetFocusedElement(RootGrid.XamlRoot);
        if (focused is Microsoft.UI.Xaml.Controls.TextBox or Microsoft.UI.Xaml.Controls.PasswordBox
            or Microsoft.UI.Xaml.Controls.NumberBox or Microsoft.UI.Xaml.Controls.AutoSuggestBox)
            return;
        args.Handled = true;
        await ViewModel.UndoLastOperationAsync();
    }
}
