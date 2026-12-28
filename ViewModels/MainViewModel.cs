using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using Fold11Next.Helpers;
using Fold11Next.Models;
using Microsoft.UI.Xaml.Media.Imaging;
using Fold11Next.Services;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml.Controls;

namespace Fold11Next.ViewModels;

public partial class MainViewModel : ObservableObject
{
    private readonly DispatcherQueue _dispatcher;
    private readonly SemaphoreSlim _operationGate = new(1, 1);
    private CancellationTokenSource _libraryCts = new();
    private CancellationTokenSource? _prefetchCts;
    private List<string> _allRootPaths = new();
    private HashSet<string> _importedPaths = new(StringComparer.OrdinalIgnoreCase);

    public SettingsService SettingsSvc { get; }
    public IconCatalogService Catalog { get; }
    public IconCacheService Cache { get; }
    public FolderIconService FolderIcons { get; }
    public MatchEngine Matcher { get; }
    public AiIconService Ai { get; }
    public CustomIconService CustomIcons { get; }
    public ContextMenuService ContextMenu { get; }
    public PresetService PresetSvc { get; }
    private readonly FolderWatcherService _watcher;
    private readonly Queue<string> _watchQueue = new();
    private int _watchProcessing;

    private sealed record FolderUndoSnapshot(string FolderPath, string? PreviousIconName, string? PreviousIcoFilePath);
    private sealed record UndoBatch(string Description, List<FolderUndoSnapshot> Items);
    private readonly Stack<UndoBatch> _undoStack = new();
    private const int MaxUndoDepth = 25;

    public ObservableCollection<FolderItemViewModel> FolderItems { get; } = new();
    public ObservableCollection<FolderItemViewModel> SelectedFolders { get; } = new();
    public ObservableCollection<IconItemViewModel> RecommendedIcons { get; } = new();
    public ObservableCollection<IconItemViewModel> LibraryItems { get; } = new();
    public ObservableCollection<IconGroupViewModel> LibraryGroups { get; } = new();
    public ObservableCollection<IconItemViewModel> CurrentIconVariants { get; } = new();
    public ObservableCollection<CategoryInfo> CategoryOptions { get; } = new();

    [ObservableProperty] private bool _hasFolders;
    [ObservableProperty] private bool _hasSelection;
    [ObservableProperty] private bool _isBusy;
    [ObservableProperty] private bool _isGridView = true;
    [ObservableProperty] private string _summaryText = "将文件夹拖入窗口即可自动匹配图标";
    [ObservableProperty] private string _statusMessage = "就绪";
    [ObservableProperty] private string _selectionTitle = string.Empty;
    [ObservableProperty] private string _selectionPath = string.Empty;
    [ObservableProperty] private string _selectionDetail = string.Empty;
    [ObservableProperty] private string _selectionHintText = "尚未选中文件夹：请先到“文件夹”页选中目标文件夹，再回到这里点击图标应用。";
    [ObservableProperty] private string _miniLibrarySearchText = string.Empty;

    public bool IsAiConfigured => Ai.IsLlmConfigured;
    public ObservableCollection<IconGroupViewModel> MiniLibraryGroups { get; } = new();
    public ObservableCollection<string> WatchFolderList { get; } = new();

    [ObservableProperty] private bool _isContextMenuEnabled;
    [ObservableProperty] private bool _autoWatchEnabled;
    [ObservableProperty] private string _watchStatusText = "未启用目录监控。";
    [ObservableProperty] private Microsoft.UI.Xaml.Media.ImageSource? _selectedPreview;
    [ObservableProperty] private bool _hasIconVariants;
    [ObservableProperty] private string _variantCountText = string.Empty;

    [ObservableProperty] private string _infoBarMessage = string.Empty;
    [ObservableProperty] private string _infoBarTitle = string.Empty;
    [ObservableProperty] private InfoBarSeverity _infoBarSeverity = InfoBarSeverity.Informational;
    [ObservableProperty] private bool _isInfoBarOpen;

    [ObservableProperty] private bool _isProgressVisible;
    [ObservableProperty] private double _progressValue;
    [ObservableProperty] private double _progressMaximum = 100;
    [ObservableProperty] private string _progressText = string.Empty;

    [ObservableProperty] private int _recursionDepth = 1;
    [ObservableProperty] private bool _autoMatchOnImport = true;
    [ObservableProperty] private bool _skipHiddenSystem = true;

    [ObservableProperty] private string _librarySearchText = string.Empty;
    [ObservableProperty] private int _selectedCategoryIndex;
    [ObservableProperty] private string _librarySummaryText = string.Empty;

    [ObservableProperty] private bool _llmEnabled;
    [ObservableProperty] private string _llmBaseUrl = string.Empty;
    [ObservableProperty] private string _llmModel = string.Empty;
    [ObservableProperty] private string _aiModeHint = string.Empty;

    [ObservableProperty] private string _cacheStatsText = string.Empty;
    [ObservableProperty] private bool _isPrefetching;
    [ObservableProperty] private double _prefetchProgress;
    [ObservableProperty] private string _prefetchStatusText = string.Empty;

    [ObservableProperty] private int _themeIndex;

    public MainViewModel(SettingsService settingsSvc, IconCatalogService catalog, IconCacheService cache,
        FolderIconService folderIcons, MatchEngine matcher, AiIconService ai)
    {
        _dispatcher = DispatcherQueue.GetForCurrentThread();
        SettingsSvc = settingsSvc;
        Catalog = catalog;
        Cache = cache;
        FolderIcons = folderIcons;
        Matcher = matcher;
        Ai = ai;
        CustomIcons = new CustomIconService(catalog);
        ContextMenu = new ContextMenuService();
        PresetSvc = new PresetService();
        _watcher = new FolderWatcherService();
        _watcher.OnFoldersDetected += OnWatchedFoldersDetected;
        _isContextMenuEnabled = ContextMenu.IsEnabled();
        _autoWatchEnabled = SettingsSvc.Settings.AutoWatchEnabled;
        foreach (var wf in SettingsSvc.Settings.WatchFolders) WatchFolderList.Add(wf);
        RefreshWatchStatusText();

        RecursionDepth = SettingsSvc.Settings.RecursionDepth;
        AutoMatchOnImport = SettingsSvc.Settings.AutoMatchOnImport;
        SkipHiddenSystem = SettingsSvc.Settings.SkipHiddenSystem;
        LlmEnabled = SettingsSvc.Settings.LlmEnabled;
        LlmBaseUrl = SettingsSvc.Settings.LlmBaseUrl;
        LlmModel = SettingsSvc.Settings.LlmModel;
        ThemeIndex = SettingsSvc.Settings.Theme switch { "Dark" => 1, "System" => 2, _ => 0 };

        foreach (var c in Catalog.GetCategoryChoices()) CategoryOptions.Add(c);
        RefreshCacheStats();
        UpdateAiHint();
    }

    public void RestoreSession()
    {
        var roots = SettingsSvc.Session.RootFolders.Where(Directory.Exists).ToList();
        _allRootPaths = roots;
        foreach (var r in roots)
            AddItemsForRoot(r, includeSubfolders: true);

        foreach (var item in FolderItems)
            RefreshFolderCurrentPreview(item);
        UpdateSummary();
    }

    partial void OnRecursionDepthChanged(int value)
    {
        if (value == SettingsSvc.Settings.RecursionDepth) return;
        SettingsSvc.Settings.RecursionDepth = value;
        SettingsSvc.SaveSettings();
        _ = ApplyRecursionDepthAsync();
    }

    partial void OnAutoMatchOnImportChanged(bool value)
    {
        SettingsSvc.Settings.AutoMatchOnImport = value;
        SettingsSvc.SaveSettings();
    }

    partial void OnSkipHiddenSystemChanged(bool value)
    {
        SettingsSvc.Settings.SkipHiddenSystem = value;
        SettingsSvc.SaveSettings();
    }

    partial void OnLlmEnabledChanged(bool value)
    {
        SettingsSvc.Settings.LlmEnabled = value;
        SettingsSvc.SaveSettings();
        UpdateAiHint();
        OnPropertyChanged(nameof(IsAiConfigured));
    }

    partial void OnLlmBaseUrlChanged(string value)
    {
        SettingsSvc.Settings.LlmBaseUrl = value;
        SettingsSvc.SaveSettings();
        OnPropertyChanged(nameof(IsAiConfigured));
    }

    partial void OnLlmModelChanged(string value)
    {
        SettingsSvc.Settings.LlmModel = value;
        SettingsSvc.SaveSettings();
        UpdateAiHint();
        OnPropertyChanged(nameof(IsAiConfigured));
    }

    partial void OnMiniLibrarySearchTextChanged(string value)
    {
        _ = RefreshMiniLibraryAsync();
    }

    partial void OnIsContextMenuEnabledChanged(bool value)
    {
        try
        {
            ContextMenu.SetEnabled(value);
            ShowInfo(value ? "右键菜单已启用" : "右键菜单已关闭",
                value ? "在文件夹上右键点击“显示更多选项”（或按 Shift+F10）即可看到 Fold 11 Next 菜单项。" : "资源管理器右键菜单项已移除。",
                InfoBarSeverity.Success);
        }
        catch (Exception ex)
        {
            ShowInfo("设置失败", ex.Message, InfoBarSeverity.Error);
        }
    }

    partial void OnAutoWatchEnabledChanged(bool value)
    {
        SettingsSvc.Settings.AutoWatchEnabled = value;
        SettingsSvc.SaveSettings();
        RefreshWatcherConfig();
    }

    partial void OnThemeIndexChanged(int value)
    {
        string theme = value switch { 1 => "Dark", 2 => "System", _ => "Light" };
        if (SettingsSvc.Settings.Theme == theme) return;
        SettingsSvc.Settings.Theme = theme;
        SettingsSvc.SaveSettings();
        ThemeChanged?.Invoke(this, theme);
    }

    public event EventHandler<string>? ThemeChanged;

    public void SaveLlmApiKeyFromPassword(string key)
    {
        SettingsSvc.Settings.SetLlmApiKey(key);
        SettingsSvc.SaveSettings();
        UpdateAiHint();
        OnPropertyChanged(nameof(IsAiConfigured));
    }

    private void UpdateAiHint()
    {
        bool hasKey = !string.IsNullOrWhiteSpace(SettingsSvc.Settings.GetLlmApiKey());
        AiModeHint = (LlmEnabled && hasKey)
            ? $"已启用大模型精排：{LlmModel}（未命中时自动回退本地语义）"
            : hasKey
                ? "API Key 已保存；开启上方开关后即可使用大模型 AI 精排。"
                : "未配置大模型 Key：AI 智能选图标将使用内置本地深度语义引擎（名称同义词 + 标签向量 + 目录特征分析），完全免费离线可用。";
    }

    public async Task ImportFoldersAsync(IEnumerable<string> paths)
    {
        var valid = paths.Where(p => !string.IsNullOrWhiteSpace(p) && Directory.Exists(p))
            .Select(Path.GetFullPath)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();

        var newItems = new List<FolderItemViewModel>();
        foreach (var path in valid)
        {
            if (_allRootPaths.Contains(path, StringComparer.OrdinalIgnoreCase)) continue;
            _allRootPaths.Add(path);
            newItems.AddRange(AddItemsForRoot(path, includeSubfolders: true, onlyNew: true));
        }

        SettingsSvc.Session.RootFolders = _allRootPaths.ToList();
        SettingsSvc.SaveSession();
        UpdateSummary();

        if (newItems.Count == 0)
        {
            if (valid.Count > 0) ShowInfo("提示", "所选文件夹已在列表中。", InfoBarSeverity.Informational);
            return;
        }

        foreach (var item in newItems) _ = LoadFolderPreviewAsync(item);

        if (AutoMatchOnImport)
        {
            await RunBatchAsync(newItems, useAi: false, silent: false, sourceLabel: "导入自动匹配");
        }
        else
        {
            foreach (var item in newItems) RefreshFolderCurrentPreview(item);
            ShowInfo("已导入", $"已添加 {newItems.Count} 个文件夹，点击“一键自动匹配”开始更换图标。", InfoBarSeverity.Success);
        }
    }

    private List<FolderItemViewModel> AddItemsForRoot(string rootPath, bool includeSubfolders, bool onlyNew = false)
    {
        var created = new List<FolderItemViewModel>();
        string rootName = new DirectoryInfo(rootPath).Name;
        if (string.IsNullOrEmpty(rootName)) rootName = rootPath;

        if (!onlyNew || !_importedPaths.Contains(rootPath))
        {
            var rootItem = new FolderItemViewModel
            {
                Path = rootPath,
                Name = rootName,
                RootPath = rootPath,
                Level = 0,
                RootDisplayName = rootName
            };
            FolderItems.Add(rootItem);
            _importedPaths.Add(rootPath);
            created.Add(rootItem);
        }

        if (includeSubfolders && RecursionDepth > 0)
        {
            foreach (var sub in EnumerateSubfolders(rootPath, RecursionDepth))
            {
                if (_importedPaths.Contains(sub)) continue;
                var parts = Path.GetRelativePath(rootPath, sub).Split(Path.DirectorySeparatorChar);
                int level = parts.Length;
                var item = new FolderItemViewModel
                {
                    Path = sub,
                    Name = parts.Last(),
                    RootPath = rootPath,
                    Level = level,
                    RootDisplayName = rootName
                };
                InsertUnderRoot(item);
                _importedPaths.Add(sub);
                created.Add(item);
            }
        }
        return created;
    }

    private void InsertUnderRoot(FolderItemViewModel item)
    {
        int lastIndex = -1;
        for (int i = 0; i < FolderItems.Count; i++)
        {
            if (string.Equals(FolderItems[i].RootPath, item.RootPath, StringComparison.OrdinalIgnoreCase))
                lastIndex = i;
        }
        if (lastIndex >= 0) FolderItems.Insert(lastIndex + 1, item);
        else FolderItems.Add(item);
    }

    private List<string> EnumerateSubfolders(string rootPath, int maxDepth)
    {
        var result = new List<string>();
        try
        {
            var queue = new Queue<(string Dir, int Depth)>();
            queue.Enqueue((rootPath, 0));
            while (queue.Count > 0 && result.Count < 2000)
            {
                var (dir, depth) = queue.Dequeue();
                if (depth >= maxDepth) continue;
                IEnumerable<string> children;
                try { children = Directory.EnumerateDirectories(dir); }
                catch { continue; }

                foreach (var child in children)
                {
                    try
                    {
                        var attr = File.GetAttributes(child);
                        if ((attr & FileAttributes.ReparsePoint) != 0) continue;
                        if (SkipHiddenSystem && (attr & (FileAttributes.Hidden | FileAttributes.System)) != 0) continue;
                        result.Add(child);
                        queue.Enqueue((child, depth + 1));
                        if (result.Count >= 2000) break;
                    }
                    catch
                    {
                    }
                }
            }
        }
        catch
        {
        }
        return result;
    }

    private async Task ApplyRecursionDepthAsync()
    {
        if (IsBusy) return;
        var rootPaths = FolderItems.Where(f => f.Level == 0).Select(f => f.Path).ToList();

        for (int i = FolderItems.Count - 1; i >= 0; i--)
        {
            if (FolderItems[i].Level > 0)
            {
                _importedPaths.Remove(FolderItems[i].Path);
                FolderItems.RemoveAt(i);
            }
        }

        var added = new List<FolderItemViewModel>();
        foreach (var rp in rootPaths)
            added.AddRange(AddItemsForRoot(rp, includeSubfolders: true, onlyNew: true).Where(x => x.Level > 0));

        foreach (var item in added) RefreshFolderCurrentPreview(item);
        UpdateSummary();

        if (added.Count > 0 && AutoMatchOnImport)
            await RunBatchAsync(added, useAi: false, silent: false, sourceLabel: $"递归至 {RecursionDepth} 层");
    }

    public void RefreshFolderCurrentPreview(FolderItemViewModel item)
    {
        var customIco = FolderIcons.ReadCustomIconPath(item.Path);
        if (customIco != null)
        {
            string? name = Path.GetFileNameWithoutExtension(customIco);
            item.AppliedIconName = name;
            item.IsApplied = true;
            item.IsMatched = true;
            item.StatusText = "已应用图标";
            if (!string.IsNullOrEmpty(name)) SettingsSvc.Session.AppliedIcons.TryAdd(item.Path, name);
        }
        _ = LoadFolderPreviewAsync(item);
    }

    private async Task LoadFolderPreviewAsync(FolderItemViewModel item)
    {
        if (!string.IsNullOrEmpty(item.AppliedIconName))
        {
            var entry = Catalog.GetByName(item.AppliedIconName);
            if (entry != null)
            {
                var bmp = await Cache.GetBitmapForIconAsync(entry);
                if (bmp != null)
                {
                    item.IconPreview = bmp;
                    if (SelectedFolders.Count > 0 && ReferenceEquals(SelectedFolders[0], item))
                        SelectedPreview = bmp;
                    return;
                }
            }
        }

        var bytes = Cache.GetFolderShellIconBytesSync(item.Path);
        if (bytes.Length > 0)
        {
            var bmp = await IconCacheService.CreateBitmapFromBytesAsync(bytes);
            item.IconPreview = bmp;
            if (SelectedFolders.Count > 0 && ReferenceEquals(SelectedFolders[0], item))
                SelectedPreview = bmp;
        }
    }

    private void UpdateSummary()
    {
        int total = FolderItems.Count;
        int roots = FolderItems.Count(f => f.Level == 0);
        int applied = FolderItems.Count(f => f.IsApplied);
        HasFolders = total > 0;
        SummaryText = total == 0
            ? "将文件夹拖入窗口即可自动匹配图标"
            : $"共 {total} 个文件夹（{roots} 个主文件夹） · 已设置图标 {applied} 个";
    }

    public void OnSelectionChanged(IList<FolderItemViewModel> selected)
    {
        SelectedFolders.Clear();
        foreach (var s in selected) SelectedFolders.Add(s);
        HasSelection = SelectedFolders.Count > 0;
        SelectionHintText = SelectedFolders.Count > 0
            ? $"已选中 {SelectedFolders.Count} 个文件夹，点击任意图标即可应用到这些文件夹（已自动下载并缓存）。"
            : "尚未选中文件夹：请先到“文件夹”页选中目标文件夹，再回到这里点击图标应用。";

        if (!HasSelection)
        {
            SelectionTitle = string.Empty;
            SelectionPath = string.Empty;
            SelectionDetail = string.Empty;
            SelectedPreview = null;
            HasIconVariants = false;
            VariantCountText = string.Empty;
            CurrentIconVariants.Clear();
            RecommendedIcons.Clear();
            return;
        }

        var primary = SelectedFolders[0];
        SelectedPreview = primary.IconPreview;
        SelectionTitle = SelectedFolders.Count == 1 ? primary.Name : $"已选中 {SelectedFolders.Count} 个文件夹";
        SelectionPath = SelectedFolders.Count == 1 ? primary.Path : string.Join("\n", SelectedFolders.Take(4).Select(x => x.Path));
        SelectionDetail = string.IsNullOrEmpty(primary.AppliedIconName)
            ? "当前使用默认图标，可从下方推荐图标中点击更换"
            : $"当前图标：{primary.AppliedIconName}";
        _ = LoadRecommendationsAsync(primary);
        _ = LoadCurrentVariantsAsync(primary);
    }


    private async Task LoadCurrentVariantsAsync(FolderItemViewModel item)
    {
        string currentName = item.AppliedIconName;
        if (string.IsNullOrEmpty(currentName))
        {
            HasIconVariants = false;
            VariantCountText = string.Empty;
            CurrentIconVariants.Clear();
            return;
        }

        var variants = Catalog.GetVariantsFor(currentName);
        CurrentIconVariants.Clear();
        foreach (var v in variants)
        {
            CurrentIconVariants.Add(new IconItemViewModel(v, Cache.IsCached(v))
            {
                IsCurrentVariant = v.Name.Equals(currentName, StringComparison.OrdinalIgnoreCase)
            });
        }
        HasIconVariants = CurrentIconVariants.Count > 0;
        VariantCountText = CurrentIconVariants.Count > 1
            ? $"当前 {currentName} · 共 {CurrentIconVariants.Count} 款可切换"
            : $"当前 {currentName}（仅此一款）";

        var snapshot = CurrentIconVariants.ToList();
        using var sem = new SemaphoreSlim(6, 6);
        var tasks = snapshot.Select(async vm =>
        {
            await sem.WaitAsync();
            try
            {
                var bmp = await Cache.GetBitmapForIconAsync(vm.Entry);
                if (bmp != null) _dispatcher.TryEnqueue(() => vm.Thumbnail = bmp);
            }
            finally { sem.Release(); }
        });
        await Task.WhenAll(tasks);
    }

    public async Task CycleVariantAsync(int step, IList<FolderItemViewModel>? targets = null)
    {
        var list = (targets ?? SelectedFolders.ToList()).ToList();
        if (list.Count == 0) return;

        var primary = list[0];
        if (string.IsNullOrEmpty(primary.AppliedIconName))
            await RunBatchAsync(new List<FolderItemViewModel> { primary }, useAi: false, silent: true, sourceLabel: "先匹配图标");

        string currentName = primary.AppliedIconName;
        if (string.IsNullOrEmpty(currentName)) return;
        var variants = Catalog.GetVariantsFor(currentName);
        if (variants.Count <= 1)
        {
            ShowInfo("没有更多变体", $"图标 {currentName} 在图标库中没有其他配色/样式变体。", InfoBarSeverity.Informational);
            return;
        }

        int idx = variants.FindIndex(v => v.Name.Equals(currentName, StringComparison.OrdinalIgnoreCase));
        int nextIdx = ((idx < 0 ? 0 : idx) + step % variants.Count + variants.Count) % variants.Count;
        await ApplySpecificIconAsync(variants[nextIdx], list);
    }

    private async Task LoadRecommendationsAsync(FolderItemViewModel item)
    {
        var matches = Matcher.Match(item.Name, item.Path, 12, deepSemantic: true);
        RecommendedIcons.Clear();
        foreach (var m in matches)
        {
            RecommendedIcons.Add(new IconItemViewModel(m.Icon, Cache.IsCached(m.Icon))
            {
                MatchHint = m.Reason,
                ScoreText = $"{m.Score:0}%"
            });
        }
        var snapshot = RecommendedIcons.ToList();
        using var sem = new SemaphoreSlim(6, 6);
        var tasks = snapshot.Select(async vm =>
        {
            await sem.WaitAsync();
            try
            {
                var bmp = await Cache.GetBitmapForIconAsync(vm.Entry);
                if (bmp != null && snapshot.Contains(vm))
                    _dispatcher.TryEnqueue(() => vm.Thumbnail = bmp);
            }
            finally { sem.Release(); }
        });
        await Task.WhenAll(tasks);
    }

    public Task BatchAutoMatchAsync(IEnumerable<FolderItemViewModel>? target = null, bool useAi = false)
    {
        var items = (target ?? FolderItems).ToList();
        if (items.Count == 0)
        {
            ShowInfo("提示", "请先拖入或添加文件夹。", InfoBarSeverity.Warning);
            return Task.CompletedTask;
        }
        return RunBatchAsync(items, useAi, silent: false, sourceLabel: useAi ? "AI 智能选图标" : "一键自动匹配");
    }

    private async Task RunBatchAsync(List<FolderItemViewModel> items, bool useAi, bool silent, string sourceLabel)
    {
        if (!await _operationGate.WaitAsync(0))
        {
            ShowInfo("正在处理中", "上一批图标任务正在执行，请稍候。", InfoBarSeverity.Informational);
            return;
        }

        CaptureUndo(items.Select(i => i.Path), sourceLabel);
        IsBusy = true;
        IsProgressVisible = true;
        ProgressMaximum = items.Count;
        ProgressValue = 0;
        try
        {
            foreach (var it in items)
            {
                it.IsBusy = true;
                it.StatusText = "分析匹配中…";
            }

            var matchMap = new Dictionary<string, List<IconMatchResult>>(StringComparer.OrdinalIgnoreCase);
            await Task.Run(() =>
            {
                Parallel.ForEach(items, new ParallelOptions { MaxDegreeOfParallelism = 4 }, item =>
                {
                    var matches = Matcher.Match(item.Name, item.Path, 12, deepSemantic: true);
                    lock (matchMap) matchMap[item.Path] = matches;
                });
            });

            List<AiChoice>? aiChoices = null;
            if (useAi)
            {
                var input = items.Where(i => matchMap.ContainsKey(i.Path))
                    .Select(i => (i.Path, i.Name, matchMap[i.Path])).ToList();
                aiChoices = await Ai.SelectForFoldersAsync(input, new Progress<string>(msg =>
                {
                    ProgressText = msg;
                    StatusMessage = msg;
                }));
            }

            int cacheHits = 0, downloads = 0, success = 0, failed = 0;
            var aiLookup = aiChoices?.GroupBy(a => a.FolderName).ToDictionary(g => g.Key, g => g.First(), StringComparer.OrdinalIgnoreCase);
            int processed = 0;

            foreach (var item in items)
            {
                ProgressValue = processed;
                ProgressText = $"正在处理 ({processed + 1}/{items.Count})：{item.Name}";

                try
                {
                    string iconName;
                    string reason;
                    string source;
                    if (aiLookup != null && aiLookup.TryGetValue(item.Path, out var aiPick))
                    {
                        iconName = aiPick.IconName;
                        reason = aiPick.Reason;
                        source = aiPick.Engine;
                    }
                    else if (matchMap.TryGetValue(item.Path, out var list) && list.Count > 0)
                    {
                        iconName = list[0].Icon.Name;
                        reason = list[0].Reason;
                        source = list[0].Source;
                    }
                    else
                    {
                        failed++;
                        item.StatusText = "未匹配到图标";
                        processed++;
                        continue;
                    }

                    var entry = Catalog.GetByName(iconName);
                    if (entry == null)
                    {
                        failed++;
                        item.StatusText = "图标不存在";
                        processed++;
                        continue;
                    }

                    string? cachedPath = Cache.GetCachedIcoPath(entry);
                    if (cachedPath != null) cacheHits++;
                    else downloads++;
                    string icoPath = cachedPath ?? await Cache.EnsureIconAsync(entry);

                    item.IsBusy = true;
                    item.StatusText = "正在写入图标…";
                    string pathCopy = item.Path;
                    await Task.Run(() => FolderIcons.ApplyIcon(pathCopy, icoPath));

                    item.MatchedIconName = entry.Name;
                    item.AppliedIconName = entry.Name;
                    item.MatchReason = reason;
                    item.IsMatched = true;
                    item.IsApplied = true;
                    item.StatusText = $"{source} · 已应用";
                    SettingsSvc.Session.AppliedIcons[item.Path] = entry.Name;
                    _ = LoadFolderPreviewAsync(item);
                    success++;
                }
                catch (Exception ex)
                {
                    failed++;
                    item.StatusText = ex is UnauthorizedAccessException ? "无写入权限" : "设置失败";
                    item.MatchReason = ex.Message;
                    _ = LoadFolderPreviewAsync(item);
                }
                finally
                {
                    item.IsBusy = false;
                }

                processed++;
                ProgressValue = processed;
            }

            SettingsSvc.SaveSession();
            await Task.Run(() => FolderIcons.RefreshExplorerIcons());
            RefreshCacheStats();
            UpdateSummary();
            if (SelectedFolders.Count > 0) OnSelectionChanged(SelectedFolders.ToList());
            StatusMessage = $"完成：成功 {success} 个" + (failed > 0 ? $"，失败 {failed} 个" : "");
            if (!silent)
            {
                string detail = $"成功 {success} 个文件夹（缓存命中 {cacheHits} 次，新下载 {downloads} 个图标）" +
                    (failed > 0 ? $"。{failed} 个未成功（可在详情中查看原因）。" : "。资源管理器图标已刷新。");
                ShowInfo(sourceLabel + "完成", detail, failed > 0 ? InfoBarSeverity.Warning : InfoBarSeverity.Success);
            }
        }
        finally
        {
            IsBusy = false;
            IsProgressVisible = false;
            ProgressText = string.Empty;
            _operationGate.Release();
        }
    }

    public async Task ApplySpecificIconAsync(IconEntry icon, IList<FolderItemViewModel>? targets = null)
    {
        var list = (targets ?? (SelectedFolders.Count > 0 ? SelectedFolders : new List<FolderItemViewModel>())).ToList();
        if (list.Count == 0)
        {
            ShowInfo("未选择文件夹", "请先在“文件夹”页选中一个或多个文件夹，再来图标库点击应用图标。", InfoBarSeverity.Warning);
            return;
        }

        CaptureUndo(list.Select(i => i.Path), $"应用图标 {icon.DisplayName}");
        IsBusy = true;
        try
        {
            foreach (var vm in list) { vm.IsBusy = true; vm.StatusText = "正在应用图标…"; }
            string icoPath = await Cache.EnsureIconAsync(icon);
            foreach (var vm in list)
            {
                try
                {
                    await Task.Run(() => FolderIcons.ApplyIcon(vm.Path, icoPath));
                    vm.AppliedIconName = icon.Name;
                    vm.MatchedIconName = icon.Name;
                    vm.MatchReason = "手动选择图标";
                    vm.IsMatched = true;
                    vm.IsApplied = true;
                    vm.StatusText = $"已应用 · {icon.Name}";
                    SettingsSvc.Session.AppliedIcons[vm.Path] = icon.Name;
                    _ = LoadFolderPreviewAsync(vm);
                }
                finally { vm.IsBusy = false; }
            }
            SettingsSvc.SaveSession();
            await Task.Run(() => FolderIcons.RefreshExplorerIcons());
            RefreshCacheStats();
            UpdateSummary();
            ShowInfo("图标已应用", $"已将“{icon.Name}”应用到 {list.Count} 个文件夹。", InfoBarSeverity.Success);
            OnSelectionChanged(list);
        }
        finally { IsBusy = false; }
    }

    public async Task ResetAllIconsAsync()
    {
        if (IsBusy) return;
        IsBusy = true;
        try
        {
            var paths = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var f in FolderItems) paths.Add(f.Path);
            foreach (var p in SettingsSvc.Session.AppliedIcons.Keys) paths.Add(p);
            CaptureUndo(paths, "清空恢复默认");

            int restored = 0, failed = 0;
            IsProgressVisible = true;
            ProgressMaximum = Math.Max(1, paths.Count);
            ProgressValue = 0;

            foreach (var p in paths)
            {
                try
                {
                    string pathCopy = p;
                    await Task.Run(() => FolderIcons.ClearIcon(pathCopy));
                    restored++;
                }
                catch { failed++; }
                ProgressValue++;
            }

            SettingsSvc.Session.AppliedIcons.Clear();
            SettingsSvc.SaveSession();
            foreach (var item in FolderItems)
            {
                item.AppliedIconName = string.Empty;
                item.MatchedIconName = string.Empty;
                item.IsApplied = false;
                item.IsMatched = false;
                item.MatchReason = string.Empty;
                item.StatusText = "已恢复默认";
                _ = LoadFolderPreviewAsync(item);
            }

            await Task.Run(() => FolderIcons.RefreshExplorerIcons());
            RefreshCacheStats();
            UpdateSummary();
            ShowInfo("已恢复默认图标", $"已清理 {restored} 个文件夹的自定义图标设置" + (failed > 0 ? $"，{failed} 个失败（可能文件夹已移动或删除）。" : "。"),
                failed > 0 ? InfoBarSeverity.Warning : InfoBarSeverity.Success);
        }
        finally
        {
            IsBusy = false;
            IsProgressVisible = false;
        }
    }

    public async Task ResetSelectedAsync()
    {
        if (SelectedFolders.Count == 0) return;
        var targets = SelectedFolders.ToList();
        CaptureUndo(targets.Select(t => t.Path), "恢复选中项默认图标");
        IsBusy = true;
        try
        {
            foreach (var item in targets)
            {
                string p = item.Path;
                await Task.Run(() => FolderIcons.ClearIcon(p));
                SettingsSvc.Session.AppliedIcons.Remove(p);
                item.AppliedIconName = string.Empty;
                item.IsApplied = false;
                item.StatusText = "已恢复默认";
                _ = LoadFolderPreviewAsync(item);
            }
            SettingsSvc.SaveSession();
            await Task.Run(() => FolderIcons.RefreshExplorerIcons());
            UpdateSummary();
            OnSelectionChanged(targets);
            ShowInfo("已恢复默认", $"已恢复 {targets.Count} 个文件夹的默认图标。", InfoBarSeverity.Success);
        }
        finally { IsBusy = false; }
    }



    private void RefreshWatcherConfig()
    {
        _watcher.Configure(AutoWatchEnabled, WatchFolderList.ToList(), SkipHiddenSystem);
        RefreshWatchStatusText();
    }

    private void RefreshWatchStatusText()
    {
        WatchStatusText = AutoWatchEnabled
            ? $"正在监控 {WatchFolderList.Count} 个目录，新建或重命名子文件夹会自动匹配换图标。"
            : "未启用目录监控。";
    }

    public void InitializeWatcher() => RefreshWatcherConfig();

    public void AddWatchFolders(IEnumerable<string> paths)
    {
        bool changed = false;
        foreach (var p in paths)
        {
            if (!string.IsNullOrWhiteSpace(p) && Directory.Exists(p) && !WatchFolderList.Contains(p, StringComparer.OrdinalIgnoreCase))
            {
                WatchFolderList.Add(p);
                changed = true;
            }
        }
        if (changed)
        {
            SettingsSvc.Settings.WatchFolders = WatchFolderList.ToList();
            SettingsSvc.SaveSettings();
            RefreshWatcherConfig();
        }
    }

    public void RemoveWatchFolder(string path)
    {
        for (int i = WatchFolderList.Count - 1; i >= 0; i--)
            if (WatchFolderList[i].Equals(path, StringComparison.OrdinalIgnoreCase))
                WatchFolderList.RemoveAt(i);
        SettingsSvc.Settings.WatchFolders = WatchFolderList.ToList();
        SettingsSvc.SaveSettings();
        RefreshWatcherConfig();
    }

    private void OnWatchedFoldersDetected(IReadOnlyList<string> paths)
    {
        lock (_watchQueue)
        {
            foreach (var p in paths) _watchQueue.Enqueue(p);
        }
        if (Interlocked.CompareExchange(ref _watchProcessing, 1, 0) != 0) return;
        _ = Task.Run(ProcessWatchQueueAsync);
    }

    private async Task ProcessWatchQueueAsync()
    {
        try
        {
            while (true)
            {
                List<string> batch;
                lock (_watchQueue)
                {
                    if (_watchQueue.Count == 0)
                    {
                        _watchProcessing = 0;
                        return;
                    }
                    var set = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                    while (_watchQueue.Count > 0 && set.Count < 30) set.Add(_watchQueue.Dequeue());
                    batch = set.ToList();
                }

                foreach (var dir in batch)
                {
                    try
                    {
                        if (!Directory.Exists(dir)) continue;
                        string name = Path.GetFileName(dir.TrimEnd(Path.DirectorySeparatorChar));
                        if (string.IsNullOrEmpty(name)) continue;
                        var matches = Matcher.Match(name, dir, 1, deepSemantic: true);
                        if (matches.Count == 0) continue;
                        var icon = matches[0].Icon;
                        string icoPath = Cache.GetCachedIcoPath(icon) ?? await Cache.EnsureIconAsync(icon);
                        string d = dir;
                        await Task.Run(() => FolderIcons.ApplyIcon(d, icoPath));
                        SettingsSvc.Session.AppliedIcons[d] = icon.Name;
                        SettingsSvc.SaveSession();
                        _dispatcher.TryEnqueue(() =>
                            ShowInfo("监控自动换图标", $"已为“{name}”应用图标 {icon.DisplayName}。", InfoBarSeverity.Success));
                    }
                    catch
                    {
                    }
                }
            }
        }
        catch
        {
            _watchProcessing = 0;
        }
    }

    public async Task ImportCustomImagesAsync(IEnumerable<string> paths)
    {
        var entries = await CustomIcons.ImportImagesAsync(paths);
        Matcher.RebuildIndex();
        RefreshCacheStats();
        await RefreshLibraryAsync();
        await RefreshMiniLibraryAsync();

        if (entries.Count == 0)
        {
            ShowInfo("未导入图标", "请选择有效的图标图片（支持 .ico / .png / .jpg / .bmp）。", InfoBarSeverity.Warning);
            return;
        }

        if (SelectedFolders.Count > 0)
            await ApplySpecificIconAsync(entries[0]);

        ShowInfo("本地图标已导入", $"已导入 {entries.Count} 个自定义图标到本地库（图标库“自定义图标”分类可直接找到）" +
            (SelectedFolders.Count > 0 ? $"，并已应用到当前选中的 {SelectedFolders.Count} 个文件夹。" : "，选中文件夹后点击图标即可应用。"),
            InfoBarSeverity.Success);
    }

    public async Task ApplyHueToSelectionAsync(int hueDegrees)
    {
        if (SelectedFolders.Count == 0)
        {
            ShowInfo("请先选择文件夹", "先在列表中选中要染色的文件夹，再点击颜色色板。", InfoBarSeverity.Warning);
            return;
        }
        var targets = SelectedFolders.ToList();
        if (targets.Any(t => string.IsNullOrEmpty(t.AppliedIconName)))
            await RunBatchAsync(targets.Where(t => string.IsNullOrEmpty(t.AppliedIconName)).ToList(), false, true, "染色前先匹配图标");

        var primary = targets[0];
        string baseName = StripHueSuffix(string.IsNullOrEmpty(primary.AppliedIconName) ? primary.MatchedIconName : primary.AppliedIconName);
        var baseIcon = Catalog.GetByName(baseName);
        if (baseIcon == null)
        {
            ShowInfo("未找到基础图标", "该图标不在图标库中，暂不支持染色。", InfoBarSeverity.Warning);
            return;
        }

        try
        {
            var tinted = await CustomIcons.GetOrCreateTintedIconAsync(baseIcon, hueDegrees);
            await ApplySpecificIconAsync(tinted, targets);
            foreach (var t in targets)
            {
                t.MatchReason = hueDegrees == 0 ? "恢复原始配色" : $"自定义染色（色相偏移 {hueDegrees}°）";
                t.StatusText = $"已染色 · {tinted.DisplayName}";
            }
        }
        catch (Exception ex)
        {
            ShowInfo("染色失败", ex.Message, InfoBarSeverity.Error);
        }
    }

    private static string StripHueSuffix(string name)
    {
        var m = System.Text.RegularExpressions.Regex.Match(name, @"^(.*)_hue\d+$");
        return m.Success ? m.Groups[1].Value : name;
    }

    private void CaptureUndo(IEnumerable<string> folderPaths, string description)
    {
        var snapshots = new List<FolderUndoSnapshot>();
        foreach (var path in folderPaths.Distinct(StringComparer.OrdinalIgnoreCase))
        {
            string? prevIco = FolderIcons.ReadCustomIconPath(path);
            string? prevName = null;
            var existingItem = FolderItems.FirstOrDefault(f => f.Path.Equals(path, StringComparison.OrdinalIgnoreCase));
            if (!string.IsNullOrEmpty(existingItem?.AppliedIconName)) prevName = existingItem!.AppliedIconName;
            else if (SettingsSvc.Session.AppliedIcons.TryGetValue(path, out var sName)) prevName = sName;
            else if (prevIco != null) prevName = Path.GetFileNameWithoutExtension(prevIco);
            snapshots.Add(new FolderUndoSnapshot(path, prevName, prevIco));
        }
        if (snapshots.Count == 0) return;
        _undoStack.Push(new UndoBatch(description, snapshots));
        while (_undoStack.Count > MaxUndoDepth)
        {
            var arr = _undoStack.ToArray();
            _undoStack.Clear();
            for (int i = arr.Length - 2; i >= 0; i--) _undoStack.Push(arr[i]);
        }
    }

    public async Task UndoLastOperationAsync()
    {
        if (IsBusy)
        {
            ShowInfo("正在处理中", "当前批量任务执行中，完成后再按 Ctrl+Z 撤销。", InfoBarSeverity.Informational);
            return;
        }
        if (_undoStack.Count == 0)
        {
            ShowInfo("无可撤销操作", "当前没有可撤销的图标更改（Ctrl+Z 可撤销批量匹配、换图标、染色或恢复默认）。", InfoBarSeverity.Informational);
            return;
        }

        var batch = _undoStack.Pop();
        IsBusy = true;
        int restored = 0, failed = 0;
        try
        {
            foreach (var snap in batch.Items)
            {
                try
                {
                    string pathCopy = snap.FolderPath;
                    if (!string.IsNullOrEmpty(snap.PreviousIcoFilePath) && File.Exists(snap.PreviousIcoFilePath))
                    {
                        string icoPath = snap.PreviousIcoFilePath;
                        if (!icoPath.StartsWith(AppPaths.IconStoreDir, StringComparison.OrdinalIgnoreCase))
                        {
                            string stableName = "undo_" + Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(
                                System.Text.Encoding.UTF8.GetBytes(icoPath.ToLowerInvariant())))[..12].ToLowerInvariant() + ".ico";
                            string stablePath = Path.Combine(AppPaths.IconStoreDir, stableName);
                            if (!File.Exists(stablePath)) File.Copy(icoPath, stablePath);
                            icoPath = stablePath;
                        }
                        await Task.Run(() => FolderIcons.ApplyIcon(pathCopy, icoPath));
                    }
                    else
                    {
                        await Task.Run(() => FolderIcons.ClearIcon(pathCopy));
                    }

                    SettingsSvc.Session.AppliedIcons.Remove(pathCopy);
                    var item = FolderItems.FirstOrDefault(f => f.Path.Equals(snap.FolderPath, StringComparison.OrdinalIgnoreCase));
                    if (item != null)
                    {
                        item.AppliedIconName = snap.PreviousIconName ?? string.Empty;
                        item.IsApplied = !string.IsNullOrEmpty(item.AppliedIconName);
                        item.IsMatched = item.IsApplied;
                        item.StatusText = item.IsApplied ? $"已恢复 · {item.AppliedIconName}" : "已恢复默认";
                        if (!item.IsApplied) SettingsSvc.Session.AppliedIcons.Remove(snap.FolderPath);
                        else SettingsSvc.Session.AppliedIcons[snap.FolderPath] = item.AppliedIconName;
                        _ = LoadFolderPreviewAsync(item);
                    }
                    restored++;
                }
                catch { failed++; }
            }

            SettingsSvc.SaveSession();
            await Task.Run(() => FolderIcons.RefreshExplorerIcons());
            UpdateSummary();
            if (SelectedFolders.Count > 0) OnSelectionChanged(SelectedFolders.ToList());
            ShowInfo("已撤销（Ctrl+Z）", $"已撤销「{batch.Description}」，恢复 {restored} 个文件夹到之前状态" +
                (failed > 0 ? $"（{failed} 个恢复失败）。" : "。"), failed > 0 ? InfoBarSeverity.Warning : InfoBarSeverity.Success);
        }
        finally { IsBusy = false; }
    }

    public PresetFile BuildPreset(string name)
    {
        var map = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var kv in SettingsSvc.Session.AppliedIcons) map[kv.Key] = kv.Value;
        foreach (var item in FolderItems)
            if (!string.IsNullOrEmpty(item.AppliedIconName)) map[item.Path] = item.AppliedIconName;

        var entries = new List<PresetEntry>();
        foreach (var kv in map)
        {
            var entry = new PresetEntry
            {
                Path = kv.Key,
                FolderName = System.IO.Path.GetFileName(kv.Key.TrimEnd('\\')),
                IconName = kv.Value
            };
            var cat = Catalog.GetByName(kv.Value);
            bool needEmbed = cat == null || (cat.Categories != null && cat.Categories.Contains("__custom")) || kv.Value.Contains("_hue");
            if (needEmbed)
            {
                string ico = System.IO.Path.Combine(AppPaths.IconStoreDir, cat?.SafeFileName ?? kv.Value + ".ico");
                if (cat != null) ico = System.IO.Path.Combine(AppPaths.IconStoreDir, cat.SafeFileName + ".ico");
                else ico = System.IO.Path.Combine(AppPaths.IconStoreDir, kv.Value + ".ico");
                if (File.Exists(ico)) entry.EmbeddedIcoBase64 = Convert.ToBase64String(File.ReadAllBytes(ico));
            }
            entries.Add(entry);
        }
        return new PresetFile { Name = name, Entries = entries };
    }

    public void ExportPresetToFile(string targetPath)
    {
        var preset = BuildPreset(Path.GetFileNameWithoutExtension(targetPath));
        PresetService.WriteJsonToPath(targetPath, preset);
        ShowInfo("方案已导出", $"已将 {preset.Entries.Count} 个文件夹的图标配置保存到：\n{targetPath}", InfoBarSeverity.Success);
    }

    public async Task ImportPresetFromFileAsync(string sourcePath)
    {
        PresetFile preset;
        try { preset = PresetSvc.ReadFromFile(sourcePath); }
        catch (Exception ex)
        {
            ShowInfo("导入失败", ex.Message, InfoBarSeverity.Error);
            return;
        }

        var validEntries = preset.Entries.Where(e => Directory.Exists(e.Path)).ToList();
        if (validEntries.Count == 0)
        {
            ShowInfo("无匹配目录", $"方案包含 {preset.Entries.Count} 条记录，但这些文件夹路径在当前电脑上都不存在。", InfoBarSeverity.Warning);
            return;
        }

        CaptureUndo(validEntries.Select(e => e.Path), "导入图标方案");
        IsBusy = true;
        int ok = 0, fail = 0;
        try
        {
            foreach (var e in validEntries)
            {
                try
                {
                    string icoPath;
                    string recordKey = e.IconName;
                    if (!string.IsNullOrEmpty(e.EmbeddedIcoBase64))
                    {
                        icoPath = PresetService.MaterializeEmbeddedIcon(e.EmbeddedIcoBase64)!;
                        string newKey = Path.GetFileNameWithoutExtension(icoPath);
                        Catalog.RegisterGeneratedIcon(new IconEntry
                        {
                            Name = newKey,
                            DisplayName = e.IconName,
                            Category = "__custom",
                            Categories = new List<string> { "__custom" }
                        });
                        recordKey = newKey;
                    }
                    else
                    {
                        var icon = Catalog.GetByName(e.IconName);
                        if (icon == null) { fail++; continue; }
                        icoPath = Cache.GetCachedIcoPath(icon) ?? await Cache.EnsureIconAsync(icon);
                    }
                    string p = e.Path;
                    await Task.Run(() => FolderIcons.ApplyIcon(p, icoPath));
                    SettingsSvc.Session.AppliedIcons[p] = recordKey;
                    var item = FolderItems.FirstOrDefault(f => f.Path.Equals(p, StringComparison.OrdinalIgnoreCase));
                    if (item != null)
                    {
                        item.AppliedIconName = recordKey;
                        item.IsApplied = true;
                        item.StatusText = "已按方案应用";
                        _ = LoadFolderPreviewAsync(item);
                    }
                    ok++;
                }
                catch { fail++; }
            }
            SettingsSvc.SaveSession();
            await Task.Run(() => FolderIcons.RefreshExplorerIcons());
            UpdateSummary();
            RefreshCacheStats();
            ShowInfo("方案导入完成", $"成功应用 {ok} 个文件夹，跳过 {preset.Entries.Count - ok} 条（目录不存在或失败 {fail}）。按 Ctrl+Z 可撤销本次导入。",
                fail > 0 ? InfoBarSeverity.Warning : InfoBarSeverity.Success);
        }
        finally { IsBusy = false; }
    }

    public void FocusFolderInWorkspace(string folderPath)
    {
        if (!Directory.Exists(folderPath)) return;
        var existing = FolderItems.FirstOrDefault(f => f.Path.Equals(folderPath, StringComparison.OrdinalIgnoreCase));
        if (existing == null)
        {
            _ = ImportFoldersAsync(new[] { folderPath });
            return;
        }
        SelectedFolders.Clear();
        SelectedFolders.Add(existing);
        OnSelectionChanged(new List<FolderItemViewModel> { existing });
    }

    public void ClearListOnly()
    {
        if (IsBusy)
        {
            ShowInfo("正在处理中", "批量图标任务正在执行，请完成后再清空列表。", InfoBarSeverity.Informational);
            return;
        }

        FolderItems.Clear();
        SelectedFolders.Clear();
        _allRootPaths.Clear();
        _importedPaths.Clear();
        SettingsSvc.Session.RootFolders.Clear();
        SettingsSvc.SaveSession();

        HasSelection = false;
        HasIconVariants = false;
        SelectedPreview = null;
        RecommendedIcons.Clear();
        CurrentIconVariants.Clear();
        UpdateSummary();
        ShowInfo("列表已清空", "已移除列表中的所有文件夹，未修改任何磁盘上的图标。需要还原图标时可点“清空恢复默认”。", InfoBarSeverity.Success);
    }

    public void RemoveSelectedFromList()
    {
        var targets = SelectedFolders.ToList();
        foreach (var item in targets)
        {
            if (item.Level == 0)
            {
                _allRootPaths.RemoveAll(p => string.Equals(p, item.Path, StringComparison.OrdinalIgnoreCase));
                for (int i = FolderItems.Count - 1; i >= 0; i--)
                {
                    if (string.Equals(FolderItems[i].RootPath, item.Path, StringComparison.OrdinalIgnoreCase))
                    {
                        _importedPaths.Remove(FolderItems[i].Path);
                        FolderItems.RemoveAt(i);
                    }
                }
            }
            else
            {
                _importedPaths.Remove(item.Path);
                FolderItems.Remove(item);
            }
        }
        SettingsSvc.Session.RootFolders = _allRootPaths.ToList();
        SettingsSvc.SaveSession();
        UpdateSummary();
    }

    public async Task RefreshMiniLibraryAsync()
    {
        var groups = await Task.Run(() => Catalog.SearchGroups(string.IsNullOrWhiteSpace(MiniLibrarySearchText) ? null : MiniLibrarySearchText, null, 48));
        MiniLibraryGroups.Clear();
        foreach (var g in groups)
            MiniLibraryGroups.Add(new IconGroupViewModel(g, Cache.IsCached(g[0])));

        var snapshot = MiniLibraryGroups.ToList();
        using var sem = new SemaphoreSlim(8, 8);
        var tasks = snapshot.Select(async vm =>
        {
            await sem.WaitAsync();
            try
            {
                var front = await Cache.GetBitmapForIconAsync(vm.MainIcon);
                BitmapImage? back1 = null;
                if (vm.Variants.Count > 1) back1 = await Cache.GetBitmapForIconAsync(vm.Variants[1]);
                _dispatcher.TryEnqueue(() =>
                {
                    if (front != null) { vm.Thumbnail = front; vm.IsCached = true; }
                    if (back1 != null) vm.BackThumb1 = back1;
                });
            }
            finally { sem.Release(); }
        });
        await Task.WhenAll(tasks);
    }

    public async Task RefreshLibraryAsync()
    {
        _libraryCts.Cancel();
        _libraryCts = new CancellationTokenSource();
        var ct = _libraryCts.Token;

        string? category = SelectedCategoryIndex > 0 && SelectedCategoryIndex < CategoryOptions.Count
            ? CategoryOptions[SelectedCategoryIndex].Id : null;
        string query = LibrarySearchText;

        var groups = await Task.Run(() => Catalog.SearchGroups(query, category, 3000), ct);
        LibraryGroups.Clear();
        int totalGroups = Catalog.SearchGroups(null, null, 5000).Count;
        foreach (var group in groups)
            LibraryGroups.Add(new IconGroupViewModel(group, Cache.IsCached(group[0])));

        LibrarySummaryText = $"显示 {groups.Count} 组图标（合并自 {Catalog.Icons.Count} 个图标及变体） · 本地已缓存 {Cache.GetCachedCount()} 个";
        RefreshCacheStats();

        var snapshot = LibraryGroups.ToList();
        using var sem = new SemaphoreSlim(8, 8);
        var tasks = snapshot.Select(async vm =>
        {
            try { await sem.WaitAsync(ct); }
            catch { return; }
            try
            {
                if (ct.IsCancellationRequested) return;
                var front = await Cache.GetBitmapForIconAsync(vm.MainIcon, ct);
                BitmapImage? back1 = null, back2 = null;
                if (vm.Variants.Count > 1) back1 = await Cache.GetBitmapForIconAsync(vm.Variants[1], ct);
                if (vm.Variants.Count > 2) back2 = await Cache.GetBitmapForIconAsync(vm.Variants[2], ct);
                if (!ct.IsCancellationRequested)
                {
                    _dispatcher.TryEnqueue(() =>
                    {
                        if (front != null) { vm.Thumbnail = front; vm.IsCached = true; }
                        if (back1 != null) vm.BackThumb1 = back1;
                        if (back2 != null) vm.BackThumb2 = back2;
                    });
                }
            }
            catch
            {
            }
            finally { sem.Release(); }
        });
        await Task.WhenAll(tasks);
    }

    public void RefreshCacheStats()
    {
        var s = Cache.GetCacheStats();
        CacheStatsText = $"本地图标 {s.CachedCount} / {Catalog.Icons.Count} 个（{FormatSize(s.TotalBytes)}） · 缩略图 {s.ThumbCount} 张 · 已设置保护 {SettingsSvc.Session.AppliedIcons.Count} 项";
        StatusMessage = $"图标库 {Catalog.Icons.Count} 个 · 本地缓存 {s.CachedCount} 个";
    }

    public async Task PrefetchAllAsync()
    {
        if (IsPrefetching) return;
        IsPrefetching = true;
        _prefetchCts = new CancellationTokenSource();
        try
        {
            var progress = new Progress<PrefetchProgress>(p =>
            {
                PrefetchProgress = p.Total == 0 ? 100 : p.Completed * 100.0 / p.Total;
                PrefetchStatusText = $"已处理 {p.Completed}/{p.Total} 个未缓存图标（失败 {p.Failed}），本地累计 {FormatSize(p.DownloadedBytes)}";
            });
            await Cache.PrefetchAllAsync(Catalog.Icons, progress, _prefetchCts.Token);
            RefreshCacheStats();
            PrefetchStatusText = "预下载结束，图标已保存在本地缓存中。";
            ShowInfo("预下载完成", $"本地已缓存 {Cache.GetCachedCount()} 个图标，之后匹配和浏览无需重新下载。", InfoBarSeverity.Success);
        }
        finally
        {
            IsPrefetching = false;
            _prefetchCts.Dispose();
            _prefetchCts = null;
        }
    }

    public void CancelPrefetch() => _prefetchCts?.Cancel();

    public void ClearUnusedCache()
    {
        int removedThumbs = Cache.ClearThumbnails();
        var protectedIcons = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var kv in SettingsSvc.Session.AppliedIcons)
        {
            var p = Path.Combine(AppPaths.IconStoreDir, kv.Value + ".ico");
            protectedIcons.Add(Path.GetFileName(p));
        }
        foreach (var f in FolderItems.Where(x => !string.IsNullOrEmpty(x.AppliedIconName)))
            protectedIcons.Add(f.AppliedIconName + ".ico");

        int removedIcons = 0;
        foreach (var f in Directory.EnumerateFiles(AppPaths.IconStoreDir, "*.ico"))
        {
            string name = Path.GetFileName(f);
            if (!protectedIcons.Contains(name))
            {
                try { File.Delete(f); removedIcons++; } catch { }
            }
        }
        RefreshCacheStats();
        ShowInfo("缓存已清理", $"已清理 {removedIcons} 个未使用图标文件和 {removedThumbs} 张缩略图；正在使用的图标均已保留。", InfoBarSeverity.Success);
    }

    public async Task<int> RefreshCatalogAndIndexAsync()
    {
        int count = await Catalog.RefreshCatalogAsync();
        Matcher.RebuildIndex();
        foreach (var c in CategoryOptions.Skip(1).ToList()) CategoryOptions.Remove(c);
        foreach (var c in Catalog.GetCategoryChoices().Skip(1)) CategoryOptions.Add(c);
        RefreshCacheStats();
        await RefreshLibraryAsync();
        return count;
    }

    public async Task<(bool Ok, string Message)> TestLlmAsync()
    {
        var r = await Ai.TestConnectionAsync();
        UpdateAiHint();
        return r;
    }

    public void ShowInfo(string title, string message, InfoBarSeverity severity)
    {
        InfoBarTitle = title;
        InfoBarMessage = message;
        InfoBarSeverity = severity;
        IsInfoBarOpen = true;
        StatusMessage = message.Length > 80 ? message[..80] + "…" : message;
    }

    public static string FormatSize(long bytes)
    {
        if (bytes < 1024) return bytes + " B";
        if (bytes < 1024 * 1024) return (bytes / 1024.0).ToString("0.0") + " KB";
        return (bytes / 1024.0 / 1024.0).ToString("0.0") + " MB";
    }

}
