using System.Text.Json;
using Fold11Next.Helpers;

namespace Fold11Next.Services;

public sealed class AppSettings
{
    public bool AutoMatchOnImport { get; set; } = true;
    public int RecursionDepth { get; set; } = 1;
    public bool SkipHiddenSystem { get; set; } = true;
    public string Theme { get; set; } = "Light";
    public string Language { get; set; } = "auto";
    public bool LlmEnabled { get; set; }
    public string LlmBaseUrl { get; set; } = "https://api.deepseek.com/v1";
    public string LlmModel { get; set; } = "deepseek-chat";
    public string LlmApiKeyProtected { get; set; } = string.Empty;
    public bool AutoWatchEnabled { get; set; }
    public List<string> WatchFolders { get; set; } = new();
    public string MirrorUrl { get; set; } = string.Empty;

    public string GetLlmApiKey() => Win32Interop.UnprotectString(LlmApiKeyProtected);
    public void SetLlmApiKey(string key) => LlmApiKeyProtected = Win32Interop.ProtectString(key);
}

public sealed class SessionState
{
    public List<string> RootFolders { get; set; } = new();
    public Dictionary<string, string> AppliedIcons { get; set; } = new(StringComparer.OrdinalIgnoreCase);
}

public sealed class SettingsService
{
    private readonly object _sync = new();
    private static readonly JsonSerializerOptions JsonOptions = new() { WriteIndented = true };

    public AppSettings Settings { get; private set; } = new();
    public SessionState Session { get; private set; } = new();

    public void Load()
    {
        AppPaths.EnsureDirectories();
        lock (_sync)
        {
            try
            {
                if (File.Exists(AppPaths.SettingsPath))
                {
                    var s = JsonSerializer.Deserialize<AppSettings>(File.ReadAllText(AppPaths.SettingsPath));
                    if (s != null) Settings = s;
                }
                Settings.RecursionDepth = Math.Clamp(Settings.RecursionDepth, 0, 30);
            }
            catch
            {
                Settings = new AppSettings();
            }

            try
            {
                if (File.Exists(AppPaths.SessionPath))
                {
                    var st = JsonSerializer.Deserialize<SessionState>(File.ReadAllText(AppPaths.SessionPath));
                    if (st != null) Session = st;
                }
            }
            catch
            {
                Session = new SessionState();
            }
        }
    }

    public void SaveSettings()
    {
        lock (_sync)
        {
            try
            {
                Directory.CreateDirectory(AppPaths.Root);
                File.WriteAllText(AppPaths.SettingsPath, JsonSerializer.Serialize(Settings, JsonOptions));
            }
            catch
            {
            }
        }
    }

    public void SaveSession()
    {
        lock (_sync)
        {
            try
            {
                File.WriteAllText(AppPaths.SessionPath, JsonSerializer.Serialize(Session, JsonOptions));
            }
            catch
            {
            }
        }
    }
}
