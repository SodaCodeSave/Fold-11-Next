using System.Text.RegularExpressions;
using Fold11Next.Models;

namespace Fold11Next.Services;

public sealed class MatchEngine
{
    private sealed class Concept
    {
        public string Key = string.Empty;
        public double Weight = 1.0;
        public string[] Aliases = Array.Empty<string>();
        public string[] PreferredIcons = Array.Empty<string>();
        public string[] Tags = Array.Empty<string>();
        public string[] Categories = Array.Empty<string>();
    }

    private sealed class IndexSnapshot
    {
        public List<IconEntry> Icons = new();
        public string[] LowerNames = Array.Empty<string>();
        public Dictionary<string, int> NameToIndex = new(StringComparer.OrdinalIgnoreCase);
        public Dictionary<string, string> GroupKeys = new(StringComparer.OrdinalIgnoreCase);
        public List<RecommendationRule> Rules = new();
        public List<Concept> Concepts = new();
        public Dictionary<string, List<int>> TagIndex = new(StringComparer.OrdinalIgnoreCase);
        public Dictionary<string, List<int>> NameTokenIndex = new(StringComparer.OrdinalIgnoreCase);
        public Dictionary<string, List<int>> CategoryIndex = new(StringComparer.OrdinalIgnoreCase);
        public string[] FallbackPool = Array.Empty<string>();
    }

    private readonly IconCatalogService _catalog;
    private volatile IndexSnapshot _snapshot = new();

    public MatchEngine(IconCatalogService catalog)
    {
        _catalog = catalog;
        RebuildIndex();
    }

    public void RebuildIndex()
    {
        var snap = new IndexSnapshot();
        snap.Icons = _catalog.Icons.ToList();
        var icons = snap.Icons;
        snap.LowerNames = new string[icons.Count];

        for (int i = 0; i < icons.Count; i++)
        {
            var icon = icons[i];
            snap.LowerNames[i] = icon.Name.ToLowerInvariant();
            snap.NameToIndex.TryAdd(icon.Name, i);
            snap.GroupKeys[icon.Name] = _catalog.GetGroupKey(icon.Name);

            if (icon.Tags != null)
            {
                foreach (var tag in icon.Tags.Select(t => t.ToLowerInvariant()).Distinct())
                {
                    if (!snap.TagIndex.TryGetValue(tag, out var list)) snap.TagIndex[tag] = list = new List<int>();
                    list.Add(i);
                }
            }

            var cats = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            if (!string.IsNullOrWhiteSpace(icon.Category)) cats.Add(icon.Category);
            if (icon.Categories != null)
                foreach (var c in icon.Categories) cats.Add(c);
            foreach (var cat in cats)
            {
                var parts = cat.Split('.');
                for (int len = 1; len <= parts.Length; len++)
                {
                    string key = string.Join('.', parts.Take(len));
                    if (!snap.CategoryIndex.TryGetValue(key, out var clist)) snap.CategoryIndex[key] = clist = new List<int>();
                    if (!clist.Contains(i)) clist.Add(i);
                }
            }

            foreach (var tok in Tokenize(snap.LowerNames[i]).Distinct())
            {
                if (!snap.NameTokenIndex.TryGetValue(tok, out var list)) snap.NameTokenIndex[tok] = list = new List<int>();
                list.Add(i);
            }
        }

        if (File.Exists(AppPaths.RulesPath))
        {
            try
            {
                snap.Rules = System.Text.Json.JsonSerializer.Deserialize<RecommendationRulesRoot>(
                    File.ReadAllText(AppPaths.RulesPath))?.Rules ?? new List<RecommendationRule>();
            }
            catch
            {
            }
        }

        snap.Concepts = BuildConcepts();
        snap.FallbackPool = new[] { "files", "folder11", "bookmark", "kit", "application" }
            .Where(n => snap.NameToIndex.ContainsKey(n)).DefaultIfEmpty("files").ToArray();
        _snapshot = snap;
    }

    private static List<string> Tokenize(string text)
    {
        var tokens = new List<string>();
        foreach (Match m in Regex.Matches(text, "[a-z0-9]+"))
            tokens.Add(m.Value);
        foreach (Match m in Regex.Matches(text, "[一-鿿]+"))
            tokens.Add(m.Value);
        return tokens;
    }

    public List<IconMatchResult> Match(string folderName, string? folderPath = null, int topN = 12, bool deepSemantic = false)
    {
        var snap = _snapshot;
        var icons = snap.Icons;
        var nameLower = folderName.Trim().ToLowerInvariant();
        var tokens = Tokenize(nameLower);
        var candidateScores = new Dictionary<int, double>();
        var candidateReasons = new Dictionary<int, List<string>>();
        var matchedConceptKeys = new List<string>();

        void AddScore(int idx, double delta, string reason)
        {
            if (delta <= 0) return;
            candidateScores[idx] = (candidateScores.TryGetValue(idx, out var cur) ? cur : 0) + delta;
            if (!candidateReasons.TryGetValue(idx, out var list))
                candidateReasons[idx] = list = new List<string>();
            if (!string.IsNullOrEmpty(reason) && !list.Contains(reason)) list.Add(reason);
        }

        var brandMatched = false;
        foreach (var concept in snap.Concepts)
        {
            double bestAliasStrength = 0;
            string? matchedAlias = null;
            bool exactWhole = false;
            foreach (var alias in concept.Aliases)
            {
                double s = GetAliasStrength(nameLower, tokens, alias);
                if (s > bestAliasStrength)
                {
                    bestAliasStrength = s;
                    matchedAlias = alias;
                    exactWhole = string.Equals(alias, nameLower, StringComparison.Ordinal);
                }
            }
            if (bestAliasStrength <= 0 || matchedAlias == null) continue;

            double effectiveWeight = concept.Weight;
            if (concept.Key == "work") effectiveWeight *= 1.2;
            if (concept.Key == "files") effectiveWeight *= 0.82;

            if (concept.Weight >= 1.8) brandMatched = true;
            var conceptWeight = effectiveWeight * bestAliasStrength * (exactWhole ? 1.25 : 1.0);
            string reason = I18nService.Text("MatchSemantic", matchedAlias);
            if (!matchedConceptKeys.Contains(concept.Key)) matchedConceptKeys.Add(concept.Key);

            for (int r = 0; r < concept.PreferredIcons.Length; r++)
            {
                if (!snap.NameToIndex.TryGetValue(concept.PreferredIcons[r], out int idx)) continue;
                double prefScore = (72 - r * 6) * conceptWeight;
                if (brandMatched && concept.Weight < 1.8 && !HasBrandAffinity(icons[idx], matchedConceptKeys))
                    prefScore *= 0.35;
                AddScore(idx, prefScore, reason);
            }

            foreach (var tag in concept.Tags)
            {
                if (!snap.TagIndex.TryGetValue(tag.ToLowerInvariant(), out var list)) continue;
                foreach (var idx in list)
                    AddScore(idx, 9.5 * conceptWeight * (brandMatched && concept.Weight < 1.8 ? 0.45 : 1.0), reason);
            }

            foreach (var cat in concept.Categories)
            {
                if (!snap.CategoryIndex.TryGetValue(cat, out var clist)) continue;
                foreach (var idx in clist)
                    AddScore(idx, 8.0 * conceptWeight * (brandMatched && concept.Weight < 1.8 ? 0.35 : 1.0), reason);
            }
        }

        foreach (var tok in tokens.Where(t => t.All(c => c < 128)).ToList())
        {
            if (tok.Length < 2 || StopWords.Contains(tok)) continue;
            if (snap.TagIndex.TryGetValue(tok, out var tlist))
            {
                double w = Math.Log(1.0 + (double)icons.Count / tlist.Count) * 7.5;
                foreach (var idx in tlist)
                    AddScore(idx, w, I18nService.Text("MatchTag", tok));
            }
            if (snap.NameTokenIndex.TryGetValue(tok, out var nlist))
            {
                double w = Math.Log(1.0 + (double)icons.Count / nlist.Count) * 10.0;
                foreach (var idx in nlist)
                    AddScore(idx, w, I18nService.Text("MatchName", tok));
            }
        }

        var officialRuleIndices = new HashSet<int>();
        foreach (var rule in snap.Rules)
        {
            double bestAlias = 0;
            string? matchedAlias = null;
            foreach (var alias in rule.FolderAliases)
            {
                double s = GetAliasStrength(nameLower, tokens, alias.ToLowerInvariant());
                if (s > bestAlias) { bestAlias = s; matchedAlias = alias; }
            }

            double ruleScore = 0;
            string? ruleReason = null;
            if (bestAlias > 0)
            {
                ruleScore = rule.Weights.FolderName * bestAlias * 0.65;
                ruleReason = I18nService.Text("MatchOfficialRule", matchedAlias);
            }

            if (deepSemantic && !string.IsNullOrEmpty(folderPath) && Directory.Exists(folderPath))
            {
                try
                {
                    foreach (var marker in rule.MarkerFiles.Take(12))
                    {
                        if (File.Exists(Path.Combine(folderPath, marker)))
                        {
                            ruleScore += rule.Weights.MarkerFile * 1.2;
                            ruleReason = I18nService.Text("MatchFeatureFile", marker);
                            break;
                        }
                    }
                    if (ruleScore == 0 && rule.Extensions.Count > 0)
                    {
                        int extHits = 0;
                        int sampled = 0;
                        foreach (var f in Directory.EnumerateFiles(folderPath).Take(40))
                        {
                            sampled++;
                            var ext = Path.GetExtension(f);
                            if (rule.Extensions.Contains(ext, StringComparer.OrdinalIgnoreCase)) extHits++;
                        }
                        if (sampled >= 3 && extHits >= Math.Max(2, sampled * 0.5))
                        {
                            ruleScore += rule.Weights.DominantExtension * 1.4;
                            ruleReason = I18nService.Text("MatchFileType", rule.Extensions.First());
                        }
                    }
                }
                catch
                {
                }
            }

            if (ruleScore <= 0) continue;
            var tags = rule.RecommendedTags;
            var touched = new HashSet<int>();
            foreach (var tag in tags)
            {
                if (!snap.TagIndex.TryGetValue(tag.ToLowerInvariant(), out var tlist)) continue;
                foreach (var idx in tlist)
                {
                    AddScore(idx, ruleScore * 0.85, ruleReason ?? I18nService.Text("SourceOfficialRule"));
                    touched.Add(idx);
                    officialRuleIndices.Add(idx);
                }
            }
            if (snap.CategoryIndex.TryGetValue(rule.Category, out var ruleCats))
            {
                foreach (var idx in ruleCats)
                {
                    if (!touched.Contains(idx)) AddScore(idx, ruleScore * 0.65, ruleReason ?? I18nService.Text("SourceOfficialRule"));
                    else AddScore(idx, ruleScore * 0.25, ruleReason ?? I18nService.Text("SourceOfficialRule"));
                    officialRuleIndices.Add(idx);
                }
            }
        }

        for (int idx = 0; idx < icons.Count; idx++)
        {
            var name = snap.LowerNames[idx];
            if (name == nameLower)
                AddScore(idx, 600, I18nService.Text("MatchExactName"));
            else if (name.Replace("_", "") == nameLower.Replace(" ", ""))
                AddScore(idx, 220, I18nService.Text("MatchDirectName"));
            else if (tokens.Count > 0 && name == string.Join("_", tokens))
                AddScore(idx, 260, I18nService.Text("MatchTokenName"));

            if (candidateScores.ContainsKey(idx))
            {
                if (icons[idx].Name.EndsWith("-1", StringComparison.Ordinal) && !nameLower.EndsWith("1"))
                    candidateScores[idx] -= 3.5;
                var catsOfIcon = icons[idx].Categories;
                if (!brandMatched && catsOfIcon != null &&
                    catsOfIcon.Contains("generic", StringComparer.OrdinalIgnoreCase))
                    candidateScores[idx] += 6.0;
            }
        }

        var results = new List<IconMatchResult>();
        foreach (var kv in candidateScores.OrderByDescending(kv => kv.Value).Take(topN * 2))
        {
            var icon = icons[kv.Key];
            var reasons = candidateReasons.TryGetValue(kv.Key, out var r) ? r : new List<string>();
            string reason = reasons.Count == 0 ? I18nService.Text("MatchSemanticGeneral") : string.Join(" · ", reasons.Take(2));
            string source = officialRuleIndices.Contains(kv.Key) ? I18nService.Text("SourceOfficialRule") : I18nService.Text("SourceLocalSemantic");
            results.Add(new IconMatchResult(icon, Math.Max(1, kv.Value), reason, source));
        }

        results = results.OrderByDescending(r => r.Score)
            .GroupBy(r => snap.GroupKeys.TryGetValue(r.Icon.Name, out var gk) ? gk : r.Icon.Name, StringComparer.OrdinalIgnoreCase)
            .Select(g => g.First())
            .Take(topN).ToList();

        if (results.Count == 0)
        {
            for (int i = 0; i < snap.FallbackPool.Length; i++)
            {
                if (!snap.NameToIndex.TryGetValue(snap.FallbackPool[i], out int idx)) continue;
                results.Add(new IconMatchResult(icons[idx], 12 - i, I18nService.Text("MatchGenericDefault"), I18nService.Text("SourceGeneric")));
            }
        }

        if (results.Count > 0)
        {
            double topScore = results[0].Score;
            results = results.Select((r, i) =>
                new IconMatchResult(r.Icon, Math.Clamp(Math.Round(r.Score / Math.Max(60.0, topScore) * 96), 5, 99),
                    r.Reason, r.Source)).ToList();
        }
        return results;
    }

    private static bool HasBrandAffinity(IconEntry icon, List<string> brandConceptKeys)
    {
        foreach (var key in brandConceptKeys)
        {
            if (icon.Name.Contains(key, StringComparison.OrdinalIgnoreCase)) return true;
            if (icon.Tags != null && icon.Tags.Contains(key, StringComparer.OrdinalIgnoreCase)) return true;
        }
        return false;
    }

    private static readonly System.Collections.Concurrent.ConcurrentDictionary<string, Regex> ShortAliasRegexCache = new();
    private static readonly System.Collections.Concurrent.ConcurrentDictionary<string, Regex> WordAliasRegexCache = new();

    private static Regex GetAliasRegex(string alias) =>
        ShortAliasRegexCache.GetOrAdd(alias, a => new Regex($@"(?<![a-z0-9#+]){Regex.Escape(a)}(?![a-z0-9#+])", RegexOptions.Compiled));

    private static Regex GetWordRegex(string alias) =>
        WordAliasRegexCache.GetOrAdd(alias, a => new Regex($@"(?<![a-z0-9]){Regex.Escape(a)}(?![a-z0-9])", RegexOptions.Compiled));

    private static double GetAliasStrength(string nameLower, List<string> tokens, string alias)
    {
        if (string.IsNullOrWhiteSpace(alias)) return 0;
        alias = alias.ToLowerInvariant();
        if (string.Equals(alias, nameLower, StringComparison.Ordinal)) return 3.0;
        if (tokens.Contains(alias, StringComparer.Ordinal)) return 2.4;

        bool isAscii = alias.All(c => c < 128);
        if (isAscii)
        {
            if (alias.Length <= 2)
            {
                if (GetAliasRegex(alias).IsMatch(nameLower)) return 1.8;
                return 0;
            }
            if (alias == "cpp" && nameLower.Contains("c#")) return 0;
            if (alias.Length >= 4 && nameLower.Contains(alias, StringComparison.Ordinal))
            {
                if (GetWordRegex(alias).IsMatch(nameLower)) return 2.0;
            }
            return 0;
        }

        return nameLower.Contains(alias, StringComparison.Ordinal) ? 1.9 : 0;
    }

    private static readonly HashSet<string> StopWords = new(StringComparer.OrdinalIgnoreCase)
    { "the", "and", "for", "new", "my", "of", "to", "in", "1", "2", "01", "2024", "2025", "2026" };

    private static List<Concept> BuildConcepts()
    {
        return new List<Concept>
        {
            new() { Key = "music", Aliases = new[]{"音乐","歌曲","歌单","音频","听歌","music","song","songs","audio","mp3","flac","lossless","hifi"},
                PreferredIcons = new[]{"music","music-1","audio"}, Tags = new[]{"music","audio"}, Categories = new[]{"media.audio"} },
            new() { Key = "netease", Weight = 2.6, Aliases = new[]{"网易云","网易云音乐","云音乐","netease","neteasemusic"}, PreferredIcons = new[]{"netease_cloud_music","netease_cloud_music-1"}, Tags = new[]{"netease","music"} },
            new() { Key = "kugou", Weight = 2.6, Aliases = new[]{"酷狗","酷狗音乐","kugou"}, PreferredIcons = new[]{"kugou_music"}, Tags = new[]{"kugou","music"} },
            new() { Key = "lxmusic", Weight = 2.5, Aliases = new[]{"洛雪","lx music","lxmusic"}, PreferredIcons = new[]{"lx_music"}, Tags = new[]{"music"} },
            new() { Key = "spotify", Weight = 2.6, Aliases = new[]{"spotify","声破天"}, PreferredIcons = new[]{"spotify"}, Tags = new[]{"spotify","music"} },
            new() { Key = "applemusic", Weight = 2.6, Aliases = new[]{"apple music","苹果音乐"}, PreferredIcons = new[]{"apple_music"}, Tags = new[]{"apple","music"} },
            new() { Key = "qqmusic", Weight = 2.5, Aliases = new[]{"qq音乐","qqmusic"}, PreferredIcons = new[]{"qq"}, Tags = new[]{"qq","music","music","tencent"} },
            new() { Key = "video", Aliases = new[]{"视频","影视","电影","影片","录像","video","videos","movie","movies","film","films","mp4","mkv","cinema"},
                PreferredIcons = new[]{"movie","Movie-2","movie-1","vlc"}, Tags = new[]{"video","movie"}, Categories = new[]{"media.video"} },
            new() { Key = "photo", Aliases = new[]{"图片","照片","相册","图库","壁纸","美图","photo","photos","picture","pictures","image","images","wallpaper","pics","jpg","png"},
                PreferredIcons = new[]{"pictures","pictures-1","pictures-2","pictures_folder-3"}, Tags = new[]{"photos","pictures","pictures"}, Categories = new[]{"media.photos"} },
            new() { Key = "screenshot", Aliases = new[]{"截图","截屏","screenshot","screenshots"}, PreferredIcons = new[]{"pictures","graphics"}, Tags = new[]{"shot","photos"} },
            new() { Key = "download", Aliases = new[]{"下载","下载器","download","downloads","downloader"},
                PreferredIcons = new[]{"downloads","ab_download_manager"}, Tags = new[]{"download"}, Categories = new[]{"download-transfer"} },
            new() { Key = "archive", Aliases = new[]{"压缩","压缩包","解压","备份","归档","打包","backup","archive","archives","zip","rar","7z"},
                PreferredIcons = new[]{"archive","7zip","bandizip","winrar"}, Tags = new[]{"archive","backup"}, Categories = new[]{"archive-backup"} },
            new() { Key = "work", Aliases = new[]{"工作","办公","商务","职场","work","office","job","business","workplace"},
                PreferredIcons = new[]{"briefcase","microsoft_office","wps"}, Tags = new[]{"office","productivity"}, Categories = new[]{"productivity"} },
            new() { Key = "files", Aliases = new[]{"文件","文档","资料","文稿","我的文件","document","documents","docs","doc","files","file","misc"},
                PreferredIcons = new[]{"files","files-2","file_browser","file_browser-1"}, Tags = new[]{"files","documents","file"} },
            new() { Key = "study", Aliases = new[]{"学习","课程","学校","网课","教育","study","school","education","course","courses","learn","learning","class"},
                PreferredIcons = new[]{"education"}, Tags = new[]{"education","academia"}, Categories = new[]{"education"} },
            new() { Key = "math", Aliases = new[]{"数学","高数","math","maths","mathematics"}, PreferredIcons = new[]{"education_mathematics"}, Tags = new[]{"mathematics","education"} },
            new() { Key = "english", Aliases = new[]{"英语","英文","外语","english","language"}, PreferredIcons = new[]{"education_language"}, Tags = new[]{"language","education"} },
            new() { Key = "physics", Aliases = new[]{"物理","physics"}, PreferredIcons = new[]{"education_physics"}, Tags = new[]{"physics","education"} },
            new() { Key = "chemistry", Aliases = new[]{"化学","chemistry"}, PreferredIcons = new[]{"education_chemistry"}, Tags = new[]{"chemistry","education"} },
            new() { Key = "biology", Aliases = new[]{"生物","biology"}, PreferredIcons = new[]{"education_biology"}, Tags = new[]{"biology","education"} },
            new() { Key = "book", Aliases = new[]{"书","书籍","小说","阅读","电子书","图书馆","book","books","novel","reading","ebook","literature"},
                PreferredIcons = new[]{"books","bookmark"}, Tags = new[]{"reading","books","book"} },
            new() { Key = "money", Aliases = new[]{"钱","钱包","财务","理财","金融","银行","账单","工资","记账","发票","money","finance","bank","wallet","budget","bill","bills","cash"},
                PreferredIcons = new[]{"money","coin"}, Tags = new[]{"finance"}, Categories = new[]{"finance"} },
            new() { Key = "private", Aliases = new[]{"私密","隐私","秘密","加密","保险箱","private","secret","vault","encrypted","secure"},
                PreferredIcons = new[]{"vault_closed","lock","locker"}, Tags = new[]{"security","privacy"} },
            new() { Key = "lock", Aliases = new[]{"锁定","密码","密钥","password","passwords","key","keys"}, PreferredIcons = new[]{"lock","locker"}, Tags = new[]{"security","privacy"} },
            new() { Key = "trash", Aliases = new[]{"垃圾","回收站","废弃","废纸篓","临时文件","trash","junk","garbage","recycle","temp","tmp"},
                PreferredIcons = new[]{"trash"}, Tags = new[]{"trash"} },
            new() { Key = "favorite", Aliases = new[]{"收藏","收藏夹","喜欢","精选","书签","favorite","favorites","favourite","bookmarks","starred"},
                PreferredIcons = new[]{"bookmark"}, Tags = new[]{"bookmark"} },
            new() { Key = "contact", Aliases = new[]{"联系人","通讯录","contact","contacts","address"}, PreferredIcons = new[]{"Contacts","microsoft_contacts"}, Tags = new[]{"contacts"} },
            new() { Key = "schedule", Aliases = new[]{"日程","计划","待办","任务","时间表","schedule","calendar","todo","tasks","plan","planner"},
                PreferredIcons = new[]{"schedule","google_calendar","clock"}, Tags = new[]{"schedule","productivity"} },
            new() { Key = "travel", Aliases = new[]{"旅行","旅游","出游","度假","风景","travel","trip","tour","vacation","holiday","mountains"},
                PreferredIcons = new[]{"mountains"}, Tags = new[]{"travel","outdoors"}, Categories = new[]{"activities.travel-outdoors"} },
            new() { Key = "art", Aliases = new[]{"设计","画画","绘画","插画","美术","艺术","素材","design","draw","drawing","art","illustration","sketch","creative","assets"},
                PreferredIcons = new[]{"drawing","Design","graphics","drawing"}, Tags = new[]{"draw","design"}, Categories = new[]{"design"} },
            new() { Key = "font", Aliases = new[]{"字体","字库","font","fonts","typeface"}, PreferredIcons = new[]{"Font","Font-2"}, Tags = new[]{"font"}, Categories = new[]{"personalization"} },
            new() { Key = "app", Aliases = new[]{"软件","程序","应用","工具","app","apps","program","programs","application","tool","tools","utility","utilities"},
                PreferredIcons = new[]{"apps","application","program_manager","program_exe"}, Tags = new[]{"tools","applications"} },

            new() { Key = "code", Aliases = new[]{"代码","编程","开发","源码","代码库","code","coding","dev","develop","development","source","src","programming","repo"},
                PreferredIcons = new[]{"visual_studio_code","notepad++","git"}, Tags = new[]{"code"}, Categories = new[]{"development"} },
            new() { Key = "python", Weight = 1.6, Aliases = new[]{"python","py","蟒蛇"}, PreferredIcons = new[]{"python","python-1"}, Tags = new[]{"python"}, Categories = new[]{"development.python"} },
            new() { Key = "javascript", Weight = 1.6, Aliases = new[]{"javascript","js","js脚本"}, PreferredIcons = new[]{"javascript","javascript-1"}, Tags = new[]{"javascript"}, Categories = new[]{"development.javascript"} },
            new() { Key = "typescript", Weight = 1.6, Aliases = new[]{"typescript","ts"}, PreferredIcons = new[]{"typescript","typescript-1"}, Tags = new[]{"typescript"}, Categories = new[]{"development.typescript"} },
            new() { Key = "java", Weight = 1.6, Aliases = new[]{"java","jdk"}, PreferredIcons = new[]{"java"}, Tags = new[]{"java"}, Categories = new[]{"development.java"} },
            new() { Key = "csharp", Weight = 1.6, Aliases = new[]{"c#","csharp",".net","dotnet","dot net"}, PreferredIcons = new[]{"csharp"}, Tags = new[]{"dotnet","csharp"}, Categories = new[]{"development.dotnet"} },
            new() { Key = "cpp", Weight = 1.6, Aliases = new[]{"c++","cpp","c/c++"}, PreferredIcons = new[]{"cpp"}, Tags = new[]{"cpp","cplusplus"}, Categories = new[]{"development.cpp"} },
            new() { Key = "rust", Weight = 1.6, Aliases = new[]{"rust","rs"}, PreferredIcons = new[]{"rust","rust-1"}, Tags = new[]{"rust"}, Categories = new[]{"development.rust"} },
            new() { Key = "golang", Weight = 1.6, Aliases = new[]{"golang","go语言","go lang"}, PreferredIcons = new[]{"golang","golang-1"}, Tags = new[]{"go","golang"} },
            new() { Key = "html", Weight = 1.5, Aliases = new[]{"html","html5","网页前端"}, PreferredIcons = new[]{"html"}, Tags = new[]{"html"}, Categories = new[]{"development.html"} },
            new() { Key = "css", Weight = 1.5, Aliases = new[]{"css","样式表"}, PreferredIcons = new[]{"css"}, Tags = new[]{"css"}, Categories = new[]{"development.css"} },
            new() { Key = "vue", Weight = 2.0, Aliases = new[]{"vue","vuejs","vue.js"}, PreferredIcons = new[]{"vue"}, Tags = new[]{"vue"} },
            new() { Key = "react", Weight = 2.0, Aliases = new[]{"react","reactjs","react.js"}, PreferredIcons = new[]{"react"}, Tags = new[]{"react"} },
            new() { Key = "nodejs", Weight = 1.8, Aliases = new[]{"nodejs","node.js","node","npm","pnpm"}, PreferredIcons = new[]{"nodejs"}, Tags = new[]{"nodejs","node"}, Categories = new[]{"development.nodejs"} },
            new() { Key = "vscode", Weight = 2.8, Aliases = new[]{"vscode","vs code","visual studio code"}, PreferredIcons = new[]{"visual_studio_code","visual_studio_code-1"}, Tags = new[]{"code"} },
            new() { Key = "git", Weight = 2.2, Aliases = new[]{"git","git仓库","版本控制","git repo"}, PreferredIcons = new[]{"git"}, Tags = new[]{"git"} },
            new() { Key = "github", Weight = 2.8, Aliases = new[]{"github","gh"}, PreferredIcons = new[]{"github","github-1"}, Tags = new[]{"github"} },
            new() { Key = "docker", Weight = 2.8, Aliases = new[]{"docker","容器","container","containers","k8s","kubernetes"}, PreferredIcons = new[]{"docker"}, Tags = new[]{"docker","devops"} },
            new() { Key = "database", Aliases = new[]{"数据库","数据集","sql","database","data","db","sqlserver","mysql"}, PreferredIcons = new[]{"libre_office_base_database"}, Tags = new[]{"databases","database"}, Categories = new[]{"development.databases"} },
            new() { Key = "ai", Aliases = new[]{"人工智能","大模型","智能体","ai","llm","aigc","gpt","chatbot"}, PreferredIcons = new[]{"chatgpt","Deepseek","claude"}, Tags = new[]{"ai"}, Categories = new[]{"ai"} },
            new() { Key = "openai", Weight = 2.8, Aliases = new[]{"openai","chatgpt","gpt-4","gpt4"}, PreferredIcons = new[]{"chatgpt","openai-dot"}, Tags = new[]{"chatgpt","openai"} },
            new() { Key = "deepseek", Weight = 2.8, Aliases = new[]{"deepseek","深度求索"}, PreferredIcons = new[]{"Deepseek"}, Tags = new[]{"deepseek"} },
            new() { Key = "claude", Weight = 2.8, Aliases = new[]{"claude","anthropic"}, PreferredIcons = new[]{"claude"}, Tags = new[]{"claude"} },
            new() { Key = "gemini", Weight = 2.8, Aliases = new[]{"gemini","谷歌大模型"}, PreferredIcons = new[]{"Gemini"}, Tags = new[]{"gemini"} },
            new() { Key = "terminal", Weight = 2.4, Aliases = new[]{"终端","命令行","命令行工具","terminal","cmd","powershell","bash","shell"}, PreferredIcons = new[]{"terminal","windows_terminal"}, Tags = new[]{"terminal"} },
            new() { Key = "notion", Weight = 2.8, Aliases = new[]{"notion"}, PreferredIcons = new[]{"notion"}, Tags = new[]{"notion"} },
            new() { Key = "obsidian", Weight = 2.8, Aliases = new[]{"obsidian","黑曜石"}, PreferredIcons = new[]{"obsidian"}, Tags = new[]{"obsidian"} },
            new() { Key = "notes", Aliases = new[]{"笔记","备忘录","note","notes","memo","evernote","印象笔记"}, PreferredIcons = new[]{"evernote","sticky_notes","notepad++"}, Tags = new[]{"notes","office"} },
            new() { Key = "pdf", Weight = 2.0, Aliases = new[]{"pdf"}, PreferredIcons = new[]{"wps_pdf","wondershare_pdfreader"}, Tags = new[]{"pdf","office"} },
            new() { Key = "excel", Weight = 2.4, Aliases = new[]{"excel","表格","电子表格","spreadsheet","spreadsheets"}, PreferredIcons = new[]{"microsoft_excel","wps_spreadsheets"}, Tags = new[]{"spreadsheets","excel"} },
            new() { Key = "ppt", Weight = 2.4, Aliases = new[]{"ppt","演示文稿","幻灯片","slides","presentation","presentations","powerpoint"}, PreferredIcons = new[]{"wps_presentation","microsoft_office"}, Tags = new[]{"presentations","office"} },
            new() { Key = "word", Weight = 2.2, Aliases = new[]{"word","文稿处理"}, PreferredIcons = new[]{"wps_writer","microsoft_word"}, Tags = new[]{"word","office"} },
            new() { Key = "office", Weight = 1.9, Aliases = new[]{"office","办公软件","wps"}, PreferredIcons = new[]{"wps","microsoft_office"}, Tags = new[]{"office"}, Categories = new[]{"productivity"} },

            new() { Key = "game", Aliases = new[]{"游戏","电玩","game","games","gaming","gamer","steam游戏"}, PreferredIcons = new[]{"steam","epic_game_store"}, Tags = new[]{"gaming","games"}, Categories = new[]{"gaming"} },
            new() { Key = "steam", Weight = 2.8, Aliases = new[]{"steam","蒸汽平台"}, PreferredIcons = new[]{"steam"}, Tags = new[]{"steam"} },
            new() { Key = "epic", Weight = 2.8, Aliases = new[]{"epic","epic games","e宝"}, PreferredIcons = new[]{"epic_game_store","epic"}, Tags = new[]{"epic"} },
            new() { Key = "minecraft", Weight = 2.8, Aliases = new[]{"我的世界","minecraft","mc"}, PreferredIcons = new[]{"minecraft","minecraft-1"}, Tags = new[]{"minecraft"} },
            new() { Key = "pokemon", Weight = 2.8, Aliases = new[]{"宝可梦","神奇宝贝","pokemon","pokémon","皮卡丘"}, PreferredIcons = new[]{"pokemon"}, Tags = new[]{"pokemon"} },
            new() { Key = "genshin", Weight = 2.8, Aliases = new[]{"原神","genshin","genshin impact"}, PreferredIcons = new[]{"genshin_impact"}, Tags = new[]{"genshin"} },
            new() { Key = "playstation", Weight = 2.8, Aliases = new[]{"ps4","ps5","playstation","索尼游戏机"}, PreferredIcons = new[]{"playstation","playstation_logo"}, Tags = new[]{"playstation","consoles"} },
            new() { Key = "xbox", Weight = 2.8, Aliases = new[]{"xbox","微软游戏机"}, PreferredIcons = new[]{"xbox"}, Tags = new[]{"xbox","consoles"} },
            new() { Key = "switch", Weight = 2.8, Aliases = new[]{"switch","ns游戏","任天堂","nintendo","switch游戏"}, PreferredIcons = new[]{"nintendo_switch","nintendo"}, Tags = new[]{"nintendo","consoles"} },

            new() { Key = "wechat", Weight = 2.8, Aliases = new[]{"微信","wechat","wx"}, PreferredIcons = new[]{"wechat"}, Tags = new[]{"wechat"} },
            new() { Key = "qq", Weight = 2.8, Aliases = new[]{"qq","企鹅"}, PreferredIcons = new[]{"qq"}, Tags = new[]{"qq","tencent"} },
            new() { Key = "bilibili", Weight = 2.8, Aliases = new[]{"b站","哔哩哔哩","bilibili","小破站"}, PreferredIcons = new[]{"bilibili"}, Tags = new[]{"bilibili"} },
            new() { Key = "telegram", Weight = 2.8, Aliases = new[]{"telegram","纸飞机","tg"}, PreferredIcons = new[]{"telegram"}, Tags = new[]{"telegram"} },
            new() { Key = "discord", Weight = 2.8, Aliases = new[]{"discord","dc"}, PreferredIcons = new[]{"discord"}, Tags = new[]{"discord"} },
            new() { Key = "whatsapp", Weight = 2.8, Aliases = new[]{"whatsapp"}, PreferredIcons = new[]{"whatsapp"}, Tags = new[]{"whatsapp"} },
            new() { Key = "lark", Weight = 2.8, Aliases = new[]{"飞书","lark","feishu"}, PreferredIcons = new[]{"lark"}, Tags = new[]{"lark"} },
            new() { Key = "chat", Aliases = new[]{"聊天","社交","沟通","chat","social","message","messages"}, PreferredIcons = new[]{"wechat","telegram"}, Tags = new[]{"communication"}, Categories = new[]{"communication"} },
            new() { Key = "mail", Weight = 1.8, Aliases = new[]{"邮件","邮箱","mail","email","gmail"}, PreferredIcons = new[]{"microsoft_outlook","google_mail"}, Tags = new[]{"mail"} },

            new() { Key = "cloud", Aliases = new[]{"云盘","网盘","云存储","云服务","cloud","cloudstorage","网盘同步"}, PreferredIcons = new[]{"onedrive","baidu_netdisk"}, Tags = new[]{"cloud"}, Categories = new[]{"cloud"} },
            new() { Key = "onedrive", Weight = 2.8, Aliases = new[]{"onedrive","微软云盘"}, PreferredIcons = new[]{"onedrive"}, Tags = new[]{"onedrive"} },
            new() { Key = "gdrive", Weight = 2.8, Aliases = new[]{"google drive","谷歌云盘","gdrive"}, PreferredIcons = new[]{"google_drive"}, Tags = new[]{"drive"} },
            new() { Key = "dropbox", Weight = 2.8, Aliases = new[]{"dropbox"}, PreferredIcons = new[]{"dropbox"}, Tags = new[]{"dropbox"} },
            new() { Key = "baidu", Weight = 2.8, Aliases = new[]{"百度网盘","百度云","baidu netdisk"}, PreferredIcons = new[]{"baidu_netdisk"}, Tags = new[]{"cloud"} },
            new() { Key = "quark", Weight = 2.8, Aliases = new[]{"夸克","夸克网盘","quark"}, PreferredIcons = new[]{"quark_drive","quark_drive_alt"}, Tags = new[]{"cloud"} },
            new() { Key = "aliyun", Weight = 2.8, Aliases = new[]{"阿里云盘","aliyundrive","aliyun drive"}, PreferredIcons = new[]{"aliyun_drive"}, Tags = new[]{"cloud"} },
            new() { Key = "pan115", Weight = 2.8, Aliases = new[]{"115网盘","115"}, PreferredIcons = new[]{"netdisk_115"}, Tags = new[]{"cloud"} },
            new() { Key = "thunder", Weight = 2.8, Aliases = new[]{"迅雷","xunlei","thunder"}, PreferredIcons = new[]{"xunlei_drive"}, Tags = new[]{"download"} },
            new() { Key = "torrent", Aliases = new[]{"种子","磁力","torrent","torrents","bt下载","pt站","magnet"}, PreferredIcons = new[]{"qbittorrent","bittorrent"}, Tags = new[]{"download"}, Categories = new[]{"download-transfer"} },
            new() { Key = "proxy", Aliases = new[]{"代理","梯子","翻墙","机场","vpn","proxy","clash"}, PreferredIcons = new[]{"clash_verge","v2ray"}, Tags = new[]{"proxy","security"} },

            new() { Key = "photoshop", Weight = 2.8, Aliases = new[]{"photoshop","ps设计"}, PreferredIcons = new[]{"adobe_photoshop"}, Tags = new[]{"photoshop"} },
            new() { Key = "premiere", Weight = 2.8, Aliases = new[]{"premiere","pr剪辑","adobe premiere"}, PreferredIcons = new[]{"adobe_premiere"}, Tags = new[]{"adobe"} },
            new() { Key = "ae", Weight = 2.8, Aliases = new[]{"after effects","ae特效","adobe after effects"}, PreferredIcons = new[]{"adobe_after_effect"}, Tags = new[]{"adobe"} },
            new() { Key = "illustrator", Weight = 2.8, Aliases = new[]{"illustrator","ai矢量","adobe illustrator"}, PreferredIcons = new[]{"adobe_illustrator"}, Tags = new[]{"adobe"} },
            new() { Key = "blender", Weight = 2.8, Aliases = new[]{"blender","3d建模"}, PreferredIcons = new[]{"blender"}, Tags = new[]{"3d","design"} },
            new() { Key = "figma", Weight = 2.8, Aliases = new[]{"figma","ui设计"}, PreferredIcons = new[]{"figma"}, Tags = new[]{"design"} },
            new() { Key = "cad", Weight = 2.6, Aliases = new[]{"cad","autocad","工程制图"}, PreferredIcons = new[]{"autodesk_autocad"}, Tags = new[]{"cad"}, Categories = new[]{"design.cad"} },

            new() { Key = "chrome", Weight = 2.8, Aliases = new[]{"chrome","谷歌浏览器"}, PreferredIcons = new[]{"google_chrome"}, Tags = new[]{"browser"} },
            new() { Key = "edge", Weight = 2.8, Aliases = new[]{"edge","微软浏览器"}, PreferredIcons = new[]{"microsoft_edge"}, Tags = new[]{"browser"} },
            new() { Key = "firefox", Weight = 2.8, Aliases = new[]{"firefox","火狐"}, PreferredIcons = new[]{"firefox"}, Tags = new[]{"browser"} },
            new() { Key = "browser", Aliases = new[]{"浏览器","browser","browsers"}, PreferredIcons = new[]{"google_chrome"}, Tags = new[]{"browser"}, Categories = new[]{"web"} },

            new() { Key = "windows", Weight = 2.4, Aliases = new[]{"windows","win10","win11","视窗系统"}, PreferredIcons = new[]{"microsoft_windows_11","microsoft_windows_10"}, Tags = new[]{"windows"} },
            new() { Key = "linux", Weight = 2.4, Aliases = new[]{"linux","ubuntu","乌班图"}, PreferredIcons = new[]{"ubuntu","arch_linux"}, Tags = new[]{"linux"} },
            new() { Key = "apple", Weight = 2.4, Aliases = new[]{"mac","macos","苹果电脑","apple"}, PreferredIcons = new[]{"apple","mac_os_ventura"}, Tags = new[]{"apple"} },
            new() { Key = "android", Weight = 2.4, Aliases = new[]{"安卓","android","apk"}, PreferredIcons = new[]{"android"}, Tags = new[]{"android"} },
            new() { Key = "security", Aliases = new[]{"安全","杀毒","防护","security","antivirus","protect"}, PreferredIcons = new[]{"lock","locker"}, Tags = new[]{"security"}, Categories = new[]{"security-privacy"} },
            new() { Key = "system", Aliases = new[]{"系统","系统工具","settings","system","setting","config","configuration"}, PreferredIcons = new[]{"menu_settings","Shortcuts"}, Tags = new[]{"system","tools"}, Categories = new[]{"system-tools"} },
            new() { Key = "hardware", Aliases = new[]{"硬件","外设","设备","hardware","device","devices"}, PreferredIcons = new[]{"memory","3D_Printer"}, Tags = new[]{"hardware"}, Categories = new[]{"hardware"} },
            new() { Key = "shop", Aliases = new[]{"购物","商城","电商","shop","shopping","store","marketplace"}, PreferredIcons = new[]{"apps"}, Tags = new[]{"marketplaces"}, Categories = new[]{"marketplaces"} }
        };
    }
}
