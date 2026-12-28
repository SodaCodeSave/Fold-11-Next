using Fold11Next.Services;
using Fold11Next.ViewModels;
using Microsoft.UI.Xaml;

namespace Fold11Next;

public partial class App : Application
{
    public static MainViewModel MainVm { get; private set; } = null!;
    public static MainWindow? WindowInstance { get; private set; }

    public App()
    {
        UnhandledException += App_UnhandledException;
        AppDomain.CurrentDomain.UnhandledException += (_, e) => WriteCrash("Domain", e.ExceptionObject as Exception);
        TaskScheduler.UnobservedTaskException += (_, e) => WriteCrash("Task", e.Exception);
        InitializeComponent();
    }

    private void App_UnhandledException(object sender, Microsoft.UI.Xaml.UnhandledExceptionEventArgs e)
    {
        WriteCrash("XAML", e.Exception);
        e.Handled = false;
    }

    public static void WriteCrash(string source, Exception? ex)
    {
        try
        {
            AppPaths.EnsureDirectories();
            File.AppendAllText(Path.Combine(AppPaths.Root, "crash.log"),
                $"[{DateTime.Now:yyyy-MM-dd HH:mm:ss}] {source}: {ex}\n\n");
        }
        catch { }
    }

    protected override void OnLaunched(LaunchActivatedEventArgs args)
    {
        AppPaths.EnsureDirectories();

        var settingsSvc = new SettingsService();
        settingsSvc.Load();

        var catalog = new IconCatalogService();
        catalog.Load();

        var cache = new IconCacheService();
        var folderIcons = new FolderIconService();
        var matcher = new MatchEngine(catalog);
        var ai = new AiIconService(settingsSvc, catalog, matcher);

        MainVm = new MainViewModel(settingsSvc, catalog, cache, folderIcons, matcher, ai);

        var window = new MainWindow();
        WindowInstance = window;
        MainVm.ThemeChanged += (_, theme) =>
        {
            window.DispatcherQueue.TryEnqueue(() =>
            {
                if (window.Content is FrameworkElement fe)
                    fe.RequestedTheme = ParseTheme(theme);
            });
        };

        window.Activate();
        if (window.Content is FrameworkElement root)
            root.RequestedTheme = ParseTheme(settingsSvc.Settings.Theme);

        MainVm.RestoreSession();
    }

    private static ElementTheme ParseTheme(string theme) => theme switch
    {
        "Dark" => ElementTheme.Dark,
        "System" => ElementTheme.Default,
        _ => ElementTheme.Light
    };
}
