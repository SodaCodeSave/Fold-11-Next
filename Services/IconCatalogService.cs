using System.Text.Json;
using System.Text.RegularExpressions;
using Fold11Next.Models;

namespace Fold11Next.Services;

public sealed class IconCatalogService
{
    private List<IconEntry> _icons = new();
    private Dictionary<string, IconEntry> _byName = new(StringComparer.OrdinalIgnoreCase);
    private List<CategoryInfo> _categories = new();
    private readonly Dictionary<string, List<IconEntry>> _variantGroups = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, string> _iconToGroupKey = new(StringComparer.OrdinalIgnoreCase);
    private readonly List<IconEntry> _customIcons = new();

    public IReadOnlyList<IconEntry> Icons => _icons;
    public IReadOnlyList<CategoryInfo> Categories => _categories;

    private static readonly Dictionary<string, string> CategoryZhMap = new(StringComparer.OrdinalIgnoreCase)
    {
        ["applications"] = "应用与软件",
        ["ai"] = "AI 人工智能",
        ["development"] = "开发编程",
        ["development.web"] = "Web 前端开发",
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
        ["development.databases"] = "数据库",
        ["development.game"] = "游戏开发",
        ["development.devops"] = "DevOps",
        ["gaming"] = "游戏",
        ["entertainment"] = "影音娱乐",
        ["entertainment.memes"] = "梗图与趣味",
        ["activities"] = "生活与活动",
        ["activities.sports"] = "体育运动",
        ["activities.travel-outdoors"] = "旅行户外",
        ["activities.family-personal"] = "家庭与个人",
        ["activities.food"] = "美食",
        ["activities.health-fitness"] = "健康健身",
        ["marketplaces"] = "商店与市场",
        ["brands"] = "品牌与机构",
        ["design"] = "设计创意",
        ["design.3d"] = "3D 建模",
        ["design.cad"] = "CAD 工程",
        ["media"] = "媒体影音",
        ["media.photos"] = "照片图片",
        ["media.video"] = "视频影视",
        ["media.audio"] = "音乐音频",
        ["productivity"] = "效率办公",
        ["communication"] = "社交沟通",
        ["web"] = "网页与浏览器",
        ["cloud"] = "云存储与同步",
        ["download-transfer"] = "下载与传输",
        ["security-privacy"] = "安全与隐私",
        ["system-tools"] = "系统工具",
        ["operating-systems"] = "操作系统",
        ["hardware"] = "硬件外设",
        ["education"] = "教育与学习",
        ["finance"] = "金融理财",
        ["archive-backup"] = "压缩与备份",
        ["personalization"] = "个性美化",
        ["generic"] = "通用文件夹"
    };

    public void Load()
    {
        _icons = new List<IconEntry>();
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
                _icons = JsonSerializer.Deserialize<List<IconEntry>>(iconsProp.GetRawText()) ?? new List<IconEntry>();
            }
        }
        catch
        {
            _icons = new List<IconEntry>();
        }

        _byName = _icons
            .GroupBy(i => i.Name, StringComparer.OrdinalIgnoreCase)
            .ToDictionary(g => g.Key, g => g.First(), StringComparer.OrdinalIgnoreCase);

        BuildVariantGroups();

        _categories = new List<CategoryInfo>();
        if (File.Exists(AppPaths.CategoriesPath))
        {
            try
            {
                var root = JsonSerializer.Deserialize<CategoriesRoot>(File.ReadAllText(AppPaths.CategoriesPath));
                if (root?.Categories != null)
                {
                    foreach (var c in root.Categories)
                    {
                        var zh = CategoryZhMap.TryGetValue(c.Id, out var z) ? z : c.Name;
                        c.DisplayName = string.IsNullOrEmpty(c.Parent) ? $"📁 {zh}" : $"   {zh} ({c.Id})";
                    }
                    _categories = root.Categories;
                }
            }
            catch
            {
            }
        }
    
        LoadCustomIconsFromDisk();
    }


    private void BuildVariantGroups()
    {
        _variantGroups.Clear();
        _iconToGroupKey.Clear();
        var buckets = new Dictionary<string, List<IconEntry>>(StringComparer.OrdinalIgnoreCase);

        foreach (var icon in _icons)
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
                _variantGroups[singleName] = new List<IconEntry> { list[0] };
                _iconToGroupKey[singleName] = singleName;
                continue;
            }

            string groupKey = kv.Key;
            IconEntry? rep = _byName.TryGetValue(groupKey, out var exact) ? exact : null;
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

            _variantGroups[groupKey] = ordered;
            foreach (var item in ordered) _iconToGroupKey[item.Name] = groupKey;
        }
    }

    private static int ExtractSuffixOrder(string name, string baseKey)
    {
        string rest = name[baseKey.Length..].TrimStart('-', '_');
        return int.TryParse(rest, out int n) ? n : int.MaxValue;
    }


    public void RegisterCustomIcons(IEnumerable<IconEntry> customIcons)
    {
        _icons.RemoveAll(i => i.Categories != null && i.Categories.Contains("__custom"));
        _customIcons.Clear();
        _customIcons.AddRange(customIcons);
        _icons.InsertRange(0, _customIcons);
        foreach (var c in _customIcons) _byName[c.Name] = c;
        BuildVariantGroups();
    }

    public void RegisterGeneratedIcon(IconEntry entry)
    {
        if (!_icons.Any(i => i.Name.Equals(entry.Name, StringComparison.OrdinalIgnoreCase)))
            _icons.Add(entry);
        _byName[entry.Name] = entry;
    }

    public string GetGroupKey(string iconName) =>
        _iconToGroupKey.TryGetValue(iconName, out var key) ? key : iconName;

    public List<IconEntry> GetVariantsFor(string iconName)
    {
        string key = GetGroupKey(iconName);
        return _variantGroups.TryGetValue(key, out var list) ? list : new List<IconEntry>();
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
            new() { Id = string.Empty, DisplayName = "全部分类" }
        };
        list.Add(new CategoryInfo { Id = "__custom", DisplayName = "自定义图标" });
        list.AddRange(_categories.OrderBy(c => c.Parent == null ? 0 : 1).ThenBy(c => c.DisplayName));
        return list;
    }


    public List<List<IconEntry>> SearchGroups(string? query, string? categoryId, int limit = 1000)
    {
        var results = new List<List<IconEntry>>();
        var keys = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        foreach (var icon in _icons)
        {
            if (results.Count >= limit) break;
            string gk = GetGroupKey(icon.Name);
            if (!keys.Add(gk)) continue;

            var group = GetVariantsFor(icon.Name);
            if (group.Count == 0) group = new List<IconEntry> { icon };

            if (!string.IsNullOrWhiteSpace(categoryId))
            {
                bool inCat = group.Any(i =>
                    (i.Categories != null && i.Categories.Contains(categoryId, StringComparer.OrdinalIgnoreCase)) ||
                    string.Equals(i.Category, categoryId, StringComparison.OrdinalIgnoreCase));
                if (!inCat) continue;
            }

            if (!string.IsNullOrWhiteSpace(query))
            {
                var terms = query.Trim().Split(' ', StringSplitOptions.RemoveEmptyEntries);
                bool allMatch = terms.All(t =>
                    group.Any(i => i.Name.Contains(t, StringComparison.OrdinalIgnoreCase) || i.DisplayName.Contains(t, StringComparison.OrdinalIgnoreCase)) ||
                    group.Any(i => i.Tags != null && i.Tags.Any(tag => tag.Contains(t, StringComparison.OrdinalIgnoreCase))));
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
        string[] urls =
        {
            "https://gh-proxy.com/" + rawUrl,
            "https://cdn.jsdelivr.net/gh/icon11-community/Folder-Ico@main/Folder11.json",
            rawUrl
        };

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
        throw new InvalidOperationException("图标目录更新失败，请检查网络连接（内置目录仍可正常使用）。");
    }
}
