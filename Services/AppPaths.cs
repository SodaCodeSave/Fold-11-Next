namespace Fold11Next.Services;

public static class AppPaths
{
    public static string Root { get; } = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Fold11Next");

    public static string IconStoreDir { get; } = Path.Combine(Root, "Icons");
    public static string ThumbCacheDir { get; } = Path.Combine(Root, "Thumbs");
    public static string BackupDir { get; } = Path.Combine(Root, "Backups");
    public static string CatalogCachePath { get; } = Path.Combine(Root, "community-catalog.json");
    public static string SettingsPath { get; } = Path.Combine(Root, "settings.json");
    public static string CustomIconsManifestPath => Path.Combine(IconStoreDir, "custom-icons.json");
    public static string SessionPath { get; } = Path.Combine(Root, "session.json");

    public static string SeedCatalogPath => Path.Combine(AppContext.BaseDirectory, "Assets", "Metadata", "Folder11.json");
    public static string RulesPath => Path.Combine(AppContext.BaseDirectory, "Assets", "Metadata", "recommendation-rules.json");
    public static string CategoriesPath => Path.Combine(AppContext.BaseDirectory, "Assets", "Metadata", "categories.json");
    public static string AppLogoPath => Path.Combine(AppContext.BaseDirectory, "Assets", "logo.png");

    public static void EnsureDirectories()
    {
        Directory.CreateDirectory(Root);
        Directory.CreateDirectory(IconStoreDir);
        Directory.CreateDirectory(ThumbCacheDir);
        Directory.CreateDirectory(BackupDir);
    }
}
