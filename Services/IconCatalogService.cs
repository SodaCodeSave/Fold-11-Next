using System.Text.Json;
using System.Text.RegularExpressions;
using Fold11Next.Models;

namespace Fold11Next.Services;

public sealed class IconCatalogService
{
    private readonly SettingsService _settings;

    public IconCatalogService(SettingsService settings) => _settings = settings;

    private volatile IReadOnlyList<IconEntry> _icons = Array.Empty<IconEntry>();
    private volatile Dictionary<string, IconEntry> _byName = new(StringComparer.OrdinalIgnoreCase);
    private volatile List<CategoryInfo> _categories = new();
    private volatile Dictionary<string, List<IconEntry>> _variantGroups = new(StringComparer.OrdinalIgnoreCase);
    private volatile Dictionary<string, string> _iconToGroupKey = new(StringComparer.OrdinalIgnoreCase);

    public IReadOnlyList<IconEntry> Icons => _icons;
    public IReadOnlyList<CategoryInfo> Categories => _categories;

    private static readonly Dictionary<string, string> CategoryNameKeys = new(StringComparer.OrdinalIgnoreCase)
    {
        ["applications"] = "Cat_applications",
        ["ai"] = "Cat_ai",
        ["development"] = "Cat_development",
        ["development.web"] = "Cat_development.web",
        ["development.dotnet"] = ".NET / C#",
        ["development.python"] = "Python",
        ["development.javascript"] = "JavaScript",
        ["development.typescript"] = "TypeScript",
        ["development.nodejs"] = "Node.js",
        ["development.java"] = "Java",
        ["development.cpp"] = "C / C++",
        ["development.rust"] = "Rust",
        ["development.golang"] = "Go",
        ["development.go"] = "Go",
        ["development.databases"] = "Cat_development.databases",
        ["development.game"] = "Cat_development.game",
        ["development.devops"] = "DevOps",
        ["gaming"] = "Cat_gaming",
        ["entertainment"] = "Cat_entertainment",
        ["entertainment.memes"] = "Cat_entertainment.memes",
        ["activities"] = "Cat_activities",
        ["activities.sports"] = "Cat_activities.sports",
        ["activities.travel-outdoors"] = "Cat_activities.travel-outdoors",
        ["activities.family-personal"] = "Cat_activities.family-personal",
        ["activities.food"] = "Cat_activities.food",
        ["activities.health-fitness"] = "Cat_activities.health-fitness",
        ["marketplaces"] = "Cat_marketplaces",
        ["brands"] = "Cat_brands",
        ["design"] = "Cat_design",
        ["design.3d"] = "Cat_design.3d",
        ["design.cad"] = "Cat_design.cad",
        ["media"] = "Cat_media",
        ["media.photos"] = "Cat_media.photos",
        ["media.video"] = "Cat_media.video",
        ["media.audio"] = "Cat_media.audio",
        ["productivity"] = "Cat_productivity",
        ["communication"] = "Cat_communication",
        ["web"] = "Cat_web",
        ["cloud"] = "Cat_cloud",
        ["download-transfer"] = "Cat_download-transfer",
        ["security-privacy"] = "Cat_security-privacy",
        ["system-tools"] = "Cat_system-tools",
        ["operating-systems"] = "Cat_operating-systems",
        ["hardware"] = "Cat_hardware",
        ["education"] = "Cat_education",
        ["finance"] = "Cat_finance",
        ["archive-backup"] = "Cat_archive-backup",
        ["personalization"] = "Cat_personalization",
        ["generic"] = "Cat_generic",
    };

    public void RefreshCategoryNames()
    {
        foreach (var c in _categories)
            SetCategoryDisplayName(c);
    }

    private static void SetCategoryDisplayName(CategoryInfo c)
    {
        string name = CategoryNameKeys.TryGetValue(c.Id, out string? key)
            ? (key.StartsWith("Cat_", StringComparison.Ordinal) ? I18nService.Text(key) : key)
            : c.Name;
        c.DisplayName = string.IsNullOrEmpty(c.Parent) ? $"📁 {name}" : $"   {name} ({c.Id})";
    }

    public void Load()
    {
        var icons = new List<IconEntry>();
        var sourcePath = AppPaths.SeedCatalogPath;
        if (File.Exists(AppPaths.CatalogCachePath))
        {
            try
            {
                var info = new FileInfo(AppPaths.CatalogCachePath);
                var seedInfo = new FileInfo(AppPaths.SeedCatalogPath);
                if (info.Exists && info.Length > 10000 && info.LastWriteTimeUtc >= seedInfo.LastWriteTimeUtc.AddDays(-1))
                    sourcePath = AppPaths.CatalogCachePath;
            }
            catch
            {
            }
        }

        try
        {
            using var doc = JsonDocument.Parse(File.ReadAllText(sourcePath));
            if (doc.RootElement.TryGetProperty("icons", out var iconsProp))
            {
                icons = JsonSerializer.Deserialize<List<IconEntry>>(iconsProp.GetRawText()) ?? new List<IconEntry>();
            }
        }
        catch
        {
            icons = new List<IconEntry>();
        }

        var categories = new List<CategoryInfo>();
        if (File.Exists(AppPaths.CategoriesPath))
        {
            try
            {
                var root = JsonSerializer.Deserialize<CategoriesRoot>(File.ReadAllText(AppPaths.CategoriesPath));
                if (root?.Categories != null)
                {
                    foreach (var c in root.Categories)
                    {
                        SetCategoryDisplayName(c);
                    }
                    categories = root.Categories;
                }
            }
            catch
            {
            }
        }
        _categories = categories;

        ApplyCatalog(icons);
        LoadCustomIconsFromDisk();
    }

    private void ApplyCatalog(List<IconEntry> icons)
    {
        var byName = icons
            .GroupBy(i => i.Name, StringComparer.OrdinalIgnoreCase)
            .ToDictionary(g => g.Key, g => g.First(), StringComparer.OrdinalIgnoreCase);
        var (groups, keyMap) = BuildVariantGroups(icons, byName);
        _icons = icons;
        _byName = byName;
        _variantGroups = groups;
        _iconToGroupKey = keyMap;
    }

    private static (Dictionary<string, List<IconEntry>> Groups, Dictionary<string, string> Keys) BuildVariantGroups(
        List<IconEntry> icons, Dictionary<string, IconEntry> byName)
    {
        var variantGroups = new Dictionary<string, List<IconEntry>>(StringComparer.OrdinalIgnoreCase);
        var iconToGroupKey = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        var buckets = new Dictionary<string, List<IconEntry>>(StringComparer.OrdinalIgnoreCase);

        foreach (var icon in icons)
        {
            var m = Regex.Match(icon.Name, @"^(.*?)[-_]\d+$");
            string baseKey = m.Success && m.Groups[1].Value.Length > 0 ? m.Groups[1].Value : icon.Name;
            if (!buckets.TryGetValue(baseKey, out var list)) buckets[baseKey] = list = new List<IconEntry>();
            list.Add(icon);
        }

        foreach (var kv in buckets)
        {
            var list = kv.Value;
            if (list.Count == 1)
            {
                string singleName = list[0].Name;
                variantGroups[singleName] = new List<IconEntry> { list[0] };
                iconToGroupKey[singleName] = singleName;
                continue;
            }

            string groupKey = kv.Key;
            IconEntry? rep = byName.TryGetValue(groupKey, out var exact) ? exact : null;
            var ordered = new List<IconEntry>();
            if (rep != null)
            {
                ordered.Add(rep);
                ordered.AddRange(list.Where(i => !i.Name.Equals(rep.Name, StringComparison.OrdinalIgnoreCase))
                    .OrderBy(i => ExtractSuffixOrder(i.Name, groupKey)));
            }
            else
            {
                ordered.AddRange(list.OrderBy(i => ExtractSuffixOrder(i.Name, groupKey)));
            }

            variantGroups[groupKey] = ordered;
            foreach (var item in ordered) iconToGroupKey[item.Name] = groupKey;
        }
        return (variantGroups, iconToGroupKey);
    }

    private static int ExtractSuffixOrder(string name, string baseKey)
    {
        string rest = name[baseKey.Length..].TrimStart('-', '_');
        return int.TryParse(rest, out int n) ? n : int.MaxValue;
    }


    public void RegisterCustomIcons(IEnumerable<IconEntry> customIcons)
    {
        var merged = new List<IconEntry>(customIcons);
        merged.AddRange(_icons.Where(i => i.Categories == null || !i.Categories.Contains("__custom")));
        ApplyCatalog(merged);
    }

    public void RegisterGeneratedIcon(IconEntry entry)
    {
        var merged = _icons.ToList();
        int existing = merged.FindIndex(i => i.Name.Equals(entry.Name, StringComparison.OrdinalIgnoreCase));
        if (existing >= 0) merged[existing] = entry;
        else merged.Add(entry);
        _icons = merged;
        _byName = new Dictionary<string, IconEntry>(_byName, StringComparer.OrdinalIgnoreCase) { [entry.Name] = entry };
    }

    public string GetGroupKey(string iconName) =>
        _iconToGroupKey.TryGetValue(iconName, out var key) ? key : iconName;

    public List<IconEntry> GetVariantsFor(string iconName)
    {
        var keyMap = _iconToGroupKey;
        var groups = _variantGroups;
        string key = keyMap.TryGetValue(iconName, out var k) ? k : iconName;
        return groups.TryGetValue(key, out var list) ? list : new List<IconEntry>();
    }

    public List<List<IconEntry>> GroupIcons(IEnumerable<IconEntry> icons)
    {
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var result = new List<List<IconEntry>>();
        foreach (var icon in icons)
        {
            string gk = GetGroupKey(icon.Name);
            if (!seen.Add(gk)) continue;
            var variants = GetVariantsFor(icon.Name);
            result.Add(variants.Count > 0 ? variants : new List<IconEntry> { icon });
        }
        return result;
    }

    private void LoadCustomIconsFromDisk()
    {
        if (!File.Exists(AppPaths.CustomIconsManifestPath)) return;
        try
        {
            var records = JsonSerializer.Deserialize<List<CustomIconRecord>>(File.ReadAllText(AppPaths.CustomIconsManifestPath));
            if (records == null) return;
            var list = new List<IconEntry>();
            foreach (var r in records)
            {
                string ico = Path.Combine(AppPaths.IconStoreDir, r.Name + ".ico");
                if (!File.Exists(ico)) continue;
                list.Add(new IconEntry
                {
                    Name = r.Name,
                    DisplayName = string.IsNullOrWhiteSpace(r.DisplayName) ? r.Name : r.DisplayName,
                    Category = "__custom",
                    Categories = new List<string> { "__custom" },
                    Tags = (r.DisplayName ?? r.Name).Split(new[] { ' ', '-', '_' }, StringSplitOptions.RemoveEmptyEntries).Concat(new[] { "custom" }).ToList()
                });
            }
            RegisterCustomIcons(list);
        }
        catch
        {
        }
    }

    public IconEntry? GetByName(string name) => _byName.TryGetValue(name, out var entry) ? entry : null;

    public List<CategoryInfo> GetCategoryChoices()
    {
        var list = new List<CategoryInfo>
        {
            new() { Id = string.Empty, DisplayName = I18nService.Text("Cat_all") }
        };
        list.Add(new CategoryInfo { Id = "__custom", DisplayName = I18nService.Text("Cat_custom") });
        list.AddRange(_categories.OrderBy(c => c.Parent == null ? 0 : 1).ThenBy(c => c.DisplayName));
        return list;
    }


    public List<List<IconEntry>> SearchGroups(string? query, string? categoryId, int limit = 1000)
    {
        var results = new List<List<IconEntry>>();
        var keys = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var terms = string.IsNullOrWhiteSpace(query)
            ? Array.Empty<string>()
            : query.Trim().Split(' ', StringSplitOptions.RemoveEmptyEntries);
        bool hasCategory = !string.IsNullOrWhiteSpace(categoryId);
        bool hasQuery = terms.Length > 0;

        foreach (var icon in _icons)
        {
            if (results.Count >= limit) break;
            string gk = GetGroupKey(icon.Name);
            if (!keys.Add(gk)) continue;

            var group = GetVariantsFor(icon.Name);
            if (group.Count == 0) group = new List<IconEntry> { icon };

            if (hasCategory && !group.Any(i =>
                (i.Categories != null && i.Categories.Contains(categoryId!, StringComparer.OrdinalIgnoreCase)) ||
                string.Equals(i.Category, categoryId, StringComparison.OrdinalIgnoreCase)))
                continue;

            if (hasQuery)
            {
                bool allMatch = true;
                foreach (var t in terms)
                {
                    bool termMatch = false;
                    foreach (var i in group)
                    {
                        if (i.Name.Contains(t, StringComparison.OrdinalIgnoreCase)
                            || i.DisplayName.Contains(t, StringComparison.OrdinalIgnoreCase)
                            || (i.Tags != null && i.Tags.Any(tag => tag.Contains(t, StringComparison.OrdinalIgnoreCase))))
                        {
                            termMatch = true;
                            break;
                        }
                    }
                    if (!termMatch)
                    {
                        allMatch = false;
                        break;
                    }
                }
                if (!allMatch) continue;
            }

            results.Add(group);
        }
        return results;
    }

    public List<IconEntry> Search(string? query, string? categoryId, int limit = 1000)
    {
        IEnumerable<IconEntry> queryable = _icons;
        if (!string.IsNullOrWhiteSpace(categoryId))
        {
            queryable = queryable.Where(i =>
                (i.Categories != null && i.Categories.Contains(categoryId, StringComparer.OrdinalIgnoreCase)) ||
                string.Equals(i.Category, categoryId, StringComparison.OrdinalIgnoreCase));
        }

        if (!string.IsNullOrWhiteSpace(query))
        {
            var terms = query.Trim().Split(' ', StringSplitOptions.RemoveEmptyEntries);
            queryable = queryable.Where(i => terms.All(t =>
                i.Name.Contains(t, StringComparison.OrdinalIgnoreCase) ||
                (i.Tags != null && i.Tags.Any(tag => tag.Contains(t, StringComparison.OrdinalIgnoreCase)))));
        }

        return queryable.Take(limit).ToList();
    }

    public async Task<int> RefreshCatalogAsync(CancellationToken ct = default)
    {
        using var http = new HttpClient { Timeout = TimeSpan.FromSeconds(25) };
        http.DefaultRequestHeaders.UserAgent.ParseAdd("Fold11Next/1.0");
        const string rawUrl = "https://raw.githubusercontent.com/icon11-community/Folder-Ico/main/Folder11.json";
        string[] urls = { MirrorUrlService.Resolve(rawUrl, _settings.Settings.MirrorUrl) };

        foreach (var url in urls)
        {
            try
            {
                var bytes = await http.GetByteArrayAsync(url, ct);
                var root = JsonSerializer.Deserialize<CatalogRoot>(bytes);
                if (root?.Icons != null && root.Icons.Count > 500)
                {
                    await File.WriteAllBytesAsync(AppPaths.CatalogCachePath, bytes, ct);
                    Load();
                    return _icons.Count;
                }
            }
            catch
            {
            }
        }
        throw new InvalidOperationException(I18nService.Text("CatalogUpdateFailed"));
    }
}
