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
        TaskScheduler.UnobservedTaskException += (_, e) =>
        {
            WriteCrash("Task", e.Exception);
            e.SetObserved();
        };
        InitializeComponent();
    }

    private void App_UnhandledException(object sender, Microsoft.UI.Xaml.UnhandledExceptionEventArgs e)
    {
        string logPath = WriteCrash("XAML", e.Exception);
        ShowCrashDialog(e.Exception, logPath);
        e.Handled = false;
    }

    private static void ShowCrashDialog(Exception? ex, string logPath)
    {
        try
        {
            string message = I18nService.Text("CrashMessage", logPath, ex?.Message ?? string.Empty);
            Helpers.Win32Interop.MessageBox(IntPtr.Zero, message, "Fold 11 Next", 0x10);
        }
        catch
        {
        }
    }

    public static string WriteCrash(string source, Exception? ex)
    {
        string logPath = Path.Combine(AppPaths.Root, "crash.log");
        try
        {
            AppPaths.EnsureDirectories();
            File.AppendAllText(logPath, $"[{DateTime.Now:yyyy-MM-dd HH:mm:ss}] {source}: {ex}\n\n");
        }
        catch { }
        return logPath;
    }

    protected override void OnLaunched(LaunchActivatedEventArgs args)
    {
        AppPaths.EnsureDirectories();

        var settingsSvc = new SettingsService();
        settingsSvc.Load();
        I18nService.Instance.Initialize(settingsSvc.Settings.Language);

        var catalog = new IconCatalogService(settingsSvc);
        catalog.Load();

        var cache = new IconCacheService(settingsSvc);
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

        string? cliMode = null, cliFolder = null;
        var rawArgs = Environment.GetCommandLineArgs();
        for (int i = 0; i < rawArgs.Length - 1; i++)
        {
            if (rawArgs[i] is "--match" or "--reset" or "--pick")
            {
                cliMode = rawArgs[i];
                cliFolder = rawArgs[i + 1];
                break;
            }
        }

        if (window.Content is FrameworkElement rootTheme)
            rootTheme.RequestedTheme = ParseTheme(settingsSvc.Settings.Theme);

        if ((cliMode == "--match" || cliMode == "--reset") && !string.IsNullOrEmpty(cliFolder))
        {
            string mode = cliMode, folder = cliFolder;
            _ = Task.Run(async () =>
            {
                string log;
                try
                {
                    if (mode == "--match" && Directory.Exists(folder))
                    {
                        var matches = matcher.Match(new DirectoryInfo(folder).Name, folder, 1, deepSemantic: true);
                        if (matches.Count > 0)
                        {
                            var icon = matches[0].Icon;
                            string ico = cache.GetCachedIcoPath(icon) ?? await cache.EnsureIconAsync(icon);
                            folderIcons.ApplyIcon(folder, ico);
                            settingsSvc.Session.AppliedIcons[folder] = icon.Name;
                            settingsSvc.SaveSession();
                            log = $"OK {mode} {folder} -> {icon.Name}";
                        }
                        else log = $"NO_MATCH {folder}";
                    }
                    else if (mode == "--reset" && Directory.Exists(folder))
                    {
                        folderIcons.ClearIcon(folder);
                        settingsSvc.Session.AppliedIcons.Remove(folder);
                        settingsSvc.SaveSession();
                        log = $"OK {mode} {folder}";
                    }
                    else log = $"SKIP missing folder {folder}";

                    folderIcons.RefreshExplorerIcons();
                }
                catch (Exception ex) { log = $"ERR {mode} {folder}: {ex.Message}"; }

                try { File.AppendAllText(Path.Combine(AppPaths.Root, "cli.log"), $"[{DateTime.Now:HH:mm:ss}] {log}\n"); } catch { }
                window.DispatcherQueue.TryEnqueue(() => { window.Close(); Exit(); });
            });
            return;
        }

        window.Activate();
        MainVm.RunInBackground(MainVm.RestoreSessionAsync());
        MainVm.InitializeWatcher();

        if (cliMode == "--pick" && !string.IsNullOrEmpty(cliFolder))
        {
            string f = cliFolder;
            _ = Task.Run(async () =>
            {
                await Task.Delay(600);
                window.DispatcherQueue.TryEnqueue(() => MainVm.FocusFolderInWorkspace(f));
            });
        }
    }

    private static ElementTheme ParseTheme(string theme) => theme switch
    {
        "Dark" => ElementTheme.Dark,
        "System" => ElementTheme.Default,
        _ => ElementTheme.Light
    };
}
