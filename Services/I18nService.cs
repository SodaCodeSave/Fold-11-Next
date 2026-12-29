using System.ComponentModel;
using System.Globalization;
using System.Text.Json;
using Windows.Globalization;

namespace Fold11Next.Services;

public sealed class I18nService : INotifyPropertyChanged
{
    public const string AutoLanguage = "auto";
    public static readonly string[] SupportedLanguages = ["en-US", "id-ID", "zh-CN"];

    public static I18nService Instance { get; } = new();

    private Dictionary<string, string> _strings = new(StringComparer.Ordinal);
    private string _language = "en-US";
    private string _preferredLanguage = AutoLanguage;
    private string _systemLanguage = "en-US";
    private bool _initialized;

    public string Language => _language;
    public string PreferredLanguage => _preferredLanguage;

    public event PropertyChangedEventHandler? PropertyChanged;

    public void Initialize(string? preferred)
    {
        _systemLanguage = DetectSystemLanguage();
        _preferredLanguage = NormalizePreferred(preferred);
        _language = ResolveLanguage(_preferredLanguage);
        LoadStrings();
        ApplySystemLanguage();
        _initialized = true;
    }

    public void SetLanguage(string? preferred)
    {
        _preferredLanguage = NormalizePreferred(preferred);
        string resolved = ResolveLanguage(_preferredLanguage);
        bool changed = resolved != _language || !_initialized;
        _language = resolved;
        if (changed)
        {
            LoadStrings();
            ApplySystemLanguage();
            _initialized = true;
        }
        NotifyChanged();
    }

    public string T(string key, params object?[] args)
    {
        string format = _strings.TryGetValue(key, out string? value) ? value : key;
        return args.Length == 0 ? format : string.Format(CultureInfo.CurrentCulture, format, args);
    }

    public string Get(string key) => T(key);

    public static string Text(string key, params object?[] args) => Instance.T(key, args);

    private void NotifyChanged() =>
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(string.Empty));

    private static string NormalizePreferred(string? preferred) =>
        string.IsNullOrWhiteSpace(preferred) || preferred == AutoLanguage
            ? AutoLanguage
            : SupportedLanguages.FirstOrDefault(l => l.Equals(preferred, StringComparison.OrdinalIgnoreCase)) ?? AutoLanguage;

    private string ResolveLanguage(string preferred) =>
        preferred != AutoLanguage ? preferred : _systemLanguage;

    private static string DetectSystemLanguage()
    {
        try
        {
            var systemLanguages = ApplicationLanguages.Languages;
            if (systemLanguages.Count > 0)
            {
                string top = systemLanguages[0];
                if (top.StartsWith("zh", StringComparison.OrdinalIgnoreCase)) return "zh-CN";
                if (top.StartsWith("id", StringComparison.OrdinalIgnoreCase)) return "id-ID";
            }
        }
        catch
        {
        }
        return "en-US";
    }

    private void LoadStrings()
    {
        string path = Path.Combine(AppContext.BaseDirectory, "Assets", "Locales", _language + ".json");
        if (!File.Exists(path))
            path = Path.Combine(AppContext.BaseDirectory, "Assets", "Locales", "en-US.json");
        try
        {
            var loaded = JsonSerializer.Deserialize<Dictionary<string, string>>(File.ReadAllText(path));
            _strings = loaded != null
                ? new Dictionary<string, string>(loaded, StringComparer.Ordinal)
                : new Dictionary<string, string>(StringComparer.Ordinal);
        }
        catch
        {
            _strings = new Dictionary<string, string>(StringComparer.Ordinal);
        }
    }

    private void ApplySystemLanguage()
    {
        try { ApplicationLanguages.PrimaryLanguageOverride = _language; }
        catch { }
    }
}
