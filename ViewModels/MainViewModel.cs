using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using Fold11Next.Collections;
using Fold11Next.Helpers;
using Fold11Next.Models;
using Microsoft.UI.Xaml.Media.Imaging;
using Fold11Next.Services;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml.Controls;

namespace Fold11Next.ViewModels;

public partial class MainViewModel : ObservableObject
{
    public I18nService I18n => I18nService.Instance;
    private static string L(string key, params object[] args) => I18nService.Text(key, args);

    private readonly DispatcherQueue _dispatcher;
    private readonly SemaphoreSlim _operationGate = new(1, 1);
    private int _libraryRefreshVersion;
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

    public BulkObservableCollection<FolderItemViewModel> FolderItems { get; } = new();
    public ObservableCollection<FolderItemViewModel> SelectedFolders { get; } = new();
    public ObservableCollection<IconItemViewModel> RecommendedIcons { get; } = new();
    public ObservableCollection<IconItemViewModel> LibraryItems { get; } = new();
    public BulkObservableCollection<IconGroupViewModel> LibraryGroups { get; } = new();
    public ObservableCollection<IconItemViewModel> CurrentIconVariants { get; } = new();
    public ObservableCollection<CategoryInfo> CategoryOptions { get; } = new();

    [ObservableProperty] private bool _hasFolders;
    [ObservableProperty] private bool _hasSelection;
    [ObservableProperty] private bool _isBusy;
    [ObservableProperty] private bool _isGridView = true;
    [ObservableProperty] private string _summaryText = L("SummaryDropHint");
    [ObservableProperty] private string _statusMessage = L("StatusReady");
    [ObservableProperty] private string _selectionTitle = string.Empty;
    [ObservableProperty] private string _selectionPath = string.Empty;
    [ObservableProperty] private string _selectionDetail = string.Empty;
    [ObservableProperty] private string _selectionHintText = L("SelectionHintNone");
    [ObservableProperty] private string _miniLibrarySearchText = string.Empty;

    public bool IsAiConfigured => Ai.IsLlmConfigured;
    public BulkObservableCollection<IconGroupViewModel> MiniLibraryGroups { get; } = new();
    public ObservableCollection<string> WatchFolderList { get; } = new();

    [ObservableProperty] private bool _isContextMenuEnabled;
    [ObservableProperty] private bool _autoWatchEnabled;
    [ObservableProperty] private string _watchStatusText = L("WatchStatusOff");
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

    [ObservableProperty] private string _mirrorUrl = string.Empty;

    [ObservableProperty] private string _cacheStatsText = string.Empty;
    [ObservableProperty] private bool _isPrefetching;
    [ObservableProperty] private double _prefetchProgress;
    [ObservableProperty] private string _prefetchStatusText = string.Empty;

    [ObservableProperty] private int _themeIndex;
    [ObservableProperty] private int _languageIndex;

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
        _mirrorUrl = SettingsSvc.Settings.MirrorUrl;
        ThemeIndex = SettingsSvc.Settings.Theme switch { "Dark" => 1, "System" => 2, _ => 0 };
        _languageIndex = SettingsSvc.Settings.Language switch
        {
            "en-US" => 1, "id-ID" => 2, "zh-CN" => 3, _ => 0
        };
        I18nService.Instance.PropertyChanged += OnLanguageChanged;

        foreach (var c in Catalog.GetCategoryChoices()) CategoryOptions.Add(c);
        RefreshCacheStats();
        UpdateAiHint();
    }

    public async Task RestoreSessionAsync()
    {
        var roots = SettingsSvc.Session.RootFolders.Where(Directory.Exists).ToList();
        _allRootPaths = roots;
        int depth = RecursionDepth;
        bool skipHidden = SkipHiddenSystem;
        var enumeration = await Task.Run(() => roots
            .Select(r => (Root: r, Subfolders: depth > 0 ? EnumerateSubfolders(r, depth, skipHidden) : new List<string>()))
            .ToList());

        foreach (var (root, subs) in enumeration)
            InsertItemsForRoot(root, subs, onlyNew: false);

        var pending = FolderItems.Select(i => (Item: i, i.Path)).ToList();
        var customIcons = await Task.Run(() => pending
            .Select(p => (p.Item, CustomIco: FolderIcons.ReadCustomIconPath(p.Path)))
            .ToList());

        foreach (var (item, customIco) in customIcons)
            RefreshFolderCurrentPreview(item, customIco);
        UpdateSummary();
    }

    partial void OnRecursionDepthChanged(int value)
    {
        if (value == SettingsSvc.Settings.RecursionDepth) return;
        SettingsSvc.Settings.RecursionDepth = value;
        SettingsSvc.SaveSettings();
        Forget(ApplyRecursionDepthAsync());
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

    partial void OnMirrorUrlChanged(string value)
    {
        string trimmed = value.Trim();
        if (!MirrorUrlService.IsValidTemplate(trimmed))
        {
            ShowInfo(L("MirrorUrlInvalidTitle"), L("MirrorUrlInvalidMsg"), InfoBarSeverity.Warning);
            return;
        }
        SettingsSvc.Settings.MirrorUrl = trimmed;
        SettingsSvc.SaveSettings();
    }

    partial void OnMiniLibrarySearchTextChanged(string value)
    {
        Forget(RefreshMiniLibraryAsync());
    }

    partial void OnIsContextMenuEnabledChanged(bool value)
    {
        try
        {
            ContextMenu.SetEnabled(value);
            ShowInfo(L(value ? "ContextMenuEnabledTitle" : "ContextMenuDisabledTitle"),
                L(value ? "ContextMenuEnabledMsg" : "ContextMenuDisabledMsg"),
                InfoBarSeverity.Success);
        }
        catch (Exception ex)
        {
            ShowInfo(L("CommonSettingsFailed"), ex.Message, InfoBarSeverity.Error);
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

    partial void OnLanguageIndexChanged(int value)
    {
        string code = value switch { 1 => "en-US", 2 => "id-ID", 3 => "zh-CN", _ => "auto" };
        if (SettingsSvc.Settings.Language == code) return;
        SettingsSvc.Settings.Language = code;
        SettingsSvc.SaveSettings();
        I18nService.Instance.SetLanguage(code);
    }

    private void OnLanguageChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
    {
        Catalog.RefreshCategoryNames();
        if (ContextMenu.IsEnabled())
        {
            try { ContextMenu.SetEnabled(true); } catch { }
        }
        IsInfoBarOpen = false;
        UpdateSummary();
        UpdateAiHint();
        RefreshWatchStatusText();
        RefreshCacheStats();
        OnSelectionChanged(SelectedFolders.ToList());
        foreach (var item in FolderItems) item.RefreshLocalization();
        foreach (var item in RecommendedIcons) item.RefreshLocalization();
        foreach (var item in CurrentIconVariants) item.RefreshLocalization();
        foreach (var group in MiniLibraryGroups) group.RefreshLocalization();
        foreach (var group in LibraryGroups) group.RefreshLocalization();
        OnPropertyChanged(string.Empty);
    }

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
            ? L("AiHintEnabled", LlmModel)
            : hasKey
                ? L("AiHintKeySaved")
                : L("AiHintNoKey");
    }

    public async Task ImportFoldersAsync(IEnumerable<string> paths)
    {
        var valid = paths.Where(p => !string.IsNullOrWhiteSpace(p) && Directory.Exists(p))
            .Select(Path.GetFullPath)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();

        var toImport = valid.Where(p => !_allRootPaths.Contains(p, StringComparer.OrdinalIgnoreCase)).ToList();
        if (toImport.Count == 0)
        {
            if (valid.Count > 0) ShowInfo(L("CommonHint"), L("InfoAlreadyInListTitle"), InfoBarSeverity.Informational);
            return;
        }

        int depth = RecursionDepth;
        bool skipHidden = SkipHiddenSystem;
        var enumeration = await Task.Run(() => toImport
            .Select(p => (Root: p, Subfolders: depth > 0 ? EnumerateSubfolders(p, depth, skipHidden) : new List<string>()))
            .ToList());

        var newItems = new List<FolderItemViewModel>();
        foreach (var (root, subs) in enumeration)
        {
            _allRootPaths.Add(root);
            newItems.AddRange(InsertItemsForRoot(root, subs, onlyNew: true));
        }

        SettingsSvc.Session.RootFolders = _allRootPaths.ToList();
        SettingsSvc.SaveSession();
        UpdateSummary();

        if (newItems.Count == 0)
        {
            ShowInfo(L("CommonHint"), L("InfoAlreadyInListTitle"), InfoBarSeverity.Informational);
            return;
        }

        foreach (var item in newItems) Forget(LoadFolderPreviewAsync(item));

        if (AutoMatchOnImport)
        {
            await RunBatchAsync(newItems, useAi: false, silent: false, sourceLabel: L("UndoImportAutoMatch"));
        }
        else
        {
            foreach (var item in newItems) RefreshFolderCurrentPreview(item);
            ShowInfo(L("InfoImportedTitle"), L("InfoImportedMsg", newItems.Count), InfoBarSeverity.Success);
        }
    }

    private List<FolderItemViewModel> InsertItemsForRoot(string rootPath, IReadOnlyList<string> subfolders, bool onlyNew)
    {
        var created = new List<FolderItemViewModel>();
        string rootName = new DirectoryInfo(rootPath).Name;
        if (string.IsNullOrEmpty(rootName)) rootName = rootPath;

        FolderItemViewModel? rootItem = null;
        if (!onlyNew || !_importedPaths.Contains(rootPath))
        {
            rootItem = new FolderItemViewModel
            {
                Path = rootPath,
                Name = rootName,
                RootPath = rootPath,
                Level = 0,
                RootDisplayName = rootName
            };
            _importedPaths.Add(rootPath);
            created.Add(rootItem);
        }

        var subItems = new List<FolderItemViewModel>();
        foreach (var sub in subfolders)
        {
            if (_importedPaths.Contains(sub)) continue;
            var parts = Path.GetRelativePath(rootPath, sub).Split(Path.DirectorySeparatorChar);
            var item = new FolderItemViewModel
            {
                Path = sub,
                Name = parts.Last(),
                RootPath = rootPath,
                Level = parts.Length,
                RootDisplayName = rootName
            };
            subItems.Add(item);
            _importedPaths.Add(sub);
            created.Add(item);
        }

        if (rootItem != null)
        {
            FolderItems.Add(rootItem);
            if (subItems.Count > 0) FolderItems.InsertRange(FolderItems.Count, subItems);
        }
        else if (subItems.Count > 0)
        {
            int lastIndex = FindLastIndexOfRoot(rootPath);
            FolderItems.InsertRange(lastIndex >= 0 ? lastIndex + 1 : FolderItems.Count, subItems);
        }
        return created;
    }

    private int FindLastIndexOfRoot(string rootPath)
    {
        for (int i = FolderItems.Count - 1; i >= 0; i--)
        {
            if (string.Equals(FolderItems[i].RootPath, rootPath, StringComparison.OrdinalIgnoreCase))
                return i;
        }
        return -1;
    }

    private static List<string> EnumerateSubfolders(string rootPath, int maxDepth, bool skipHidden)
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
                        if (skipHidden && (attr & (FileAttributes.Hidden | FileAttributes.System)) != 0) continue;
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

        var removed = FolderItems.Where(f => f.Level > 0).Select(f => f.Path).ToList();
        FolderItems.RemoveWhere(f => f.Level > 0);
        foreach (var p in removed) _importedPaths.Remove(p);

        int depth = RecursionDepth;
        bool skipHidden = SkipHiddenSystem;
        var enumeration = await Task.Run(() => rootPaths
            .Select(rp => (Root: rp, Subfolders: depth > 0 ? EnumerateSubfolders(rp, depth, skipHidden) : new List<string>()))
            .ToList());

        var added = new List<FolderItemViewModel>();
        foreach (var (rp, subs) in enumeration)
            added.AddRange(InsertItemsForRoot(rp, subs, onlyNew: true).Where(x => x.Level > 0));

        foreach (var item in added) RefreshFolderCurrentPreview(item);
        UpdateSummary();

        if (added.Count > 0 && AutoMatchOnImport)
            await RunBatchAsync(added, useAi: false, silent: false, sourceLabel: L("UndoRecurseDepth", RecursionDepth));
    }

    public void RefreshFolderCurrentPreview(FolderItemViewModel item) =>
        RefreshFolderCurrentPreview(item, FolderIcons.ReadCustomIconPath(item.Path));

    private void RefreshFolderCurrentPreview(FolderItemViewModel item, string? customIco)
    {
        if (customIco != null)
        {
            string? name = Path.GetFileNameWithoutExtension(customIco);
            item.AppliedIconName = name;
            item.IsApplied = true;
            item.IsMatched = true;
            item.StatusText = L("StatusAppliedIcon");
            if (!string.IsNullOrEmpty(name)) SettingsSvc.Session.AppliedIcons.TryAdd(item.Path, name);
        }
        Forget(LoadFolderPreviewAsync(item));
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

        var bytes = await Cache.GetFolderShellIconBytesAsync(item.Path);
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
            ? L("SummaryDropHint")
            : L("SummaryWithFolders", total, roots, applied);
    }

    public void OnSelectionChanged(IList<FolderItemViewModel> selected)
    {
        SelectedFolders.Clear();
        foreach (var s in selected) SelectedFolders.Add(s);
        HasSelection = SelectedFolders.Count > 0;
        SelectionHintText = SelectedFolders.Count > 0
            ? L("SelectionHintSome", SelectedFolders.Count)
            : L("SelectionHintNone");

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
        SelectionTitle = SelectedFolders.Count == 1 ? primary.Name : L("SelectionTitleMultiple", SelectedFolders.Count);
        SelectionPath = SelectedFolders.Count == 1 ? primary.Path : string.Join("\n", SelectedFolders.Take(4).Select(x => x.Path));
        SelectionDetail = string.IsNullOrEmpty(primary.AppliedIconName)
            ? L("SelectionDetailDefault")
            : L("SelectionDetailCurrent", primary.AppliedIconName);
        Forget(LoadRecommendationsAsync(primary));
        Forget(LoadCurrentVariantsAsync(primary));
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
            ? L("VariantCountMulti", currentName, CurrentIconVariants.Count)
            : L("VariantCountSingle", currentName);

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
            await RunBatchAsync(new List<FolderItemViewModel> { primary }, useAi: false, silent: true, sourceLabel: L("UndoMatchFirst"));

        string currentName = primary.AppliedIconName;
        if (string.IsNullOrEmpty(currentName)) return;
        var variants = Catalog.GetVariantsFor(currentName);
        if (variants.Count <= 1)
        {
            ShowInfo(L("NoMoreVariantsTitle"), L("NoMoreVariantsMsg", currentName), InfoBarSeverity.Informational);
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
            ShowInfo(L("CommonHint"), L("BatchNoFoldersMsg"), InfoBarSeverity.Warning);
            return Task.CompletedTask;
        }
        return RunBatchAsync(items, useAi, silent: false, sourceLabel: L(useAi ? "SourceAiMatch" : "SourceAutoMatch"));
    }

    private async Task RunBatchAsync(List<FolderItemViewModel> items, bool useAi, bool silent, string sourceLabel)
    {
        if (!await _operationGate.WaitAsync(0))
        {
            ShowInfo(L("CommonBusy"), L("BusyPreviousTask"), InfoBarSeverity.Informational);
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
                it.StatusText = L("StatusAnalyzing");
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
                ProgressText = L("ProgressProcessing", processed + 1, items.Count, item.Name);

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
                        item.StatusText = L("StatusNoMatch");
                        processed++;
                        continue;
                    }

                    var entry = Catalog.GetByName(iconName);
                    if (entry == null)
                    {
                        failed++;
                        item.StatusText = L("StatusIconMissing");
                        processed++;
                        continue;
                    }

                    string? cachedPath = Cache.GetCachedIcoPath(entry);
                    if (cachedPath != null) cacheHits++;
                    else downloads++;
                    string icoPath = cachedPath ?? await Cache.EnsureIconAsync(entry);

                    item.IsBusy = true;
                    item.StatusText = L("StatusWritingIcon");
                    string pathCopy = item.Path;
                    await Task.Run(() => FolderIcons.ApplyIcon(pathCopy, icoPath));

                    item.MatchedIconName = entry.Name;
                    item.AppliedIconName = entry.Name;
                    item.MatchReason = reason;
                    item.IsMatched = true;
                    item.IsApplied = true;
                    item.StatusText = L("StatusAppliedWithSource", source);
                    SettingsSvc.Session.AppliedIcons[item.Path] = entry.Name;
                    Forget(LoadFolderPreviewAsync(item));
                    success++;
                }
                catch (Exception ex)
                {
                    failed++;
                    item.StatusText = L(ex is UnauthorizedAccessException ? "StatusNoWritePermission" : "CommonSettingsFailed");
                    item.MatchReason = ex.Message;
                    Forget(LoadFolderPreviewAsync(item));
                }
                finally
                {
                    item.IsBusy = false;
                }

                processed++;
                ProgressValue = processed;
            }

            SettingsSvc.SaveSession();
            FolderIcons.ScheduleExplorerRefresh();
            RefreshCacheStats();
            UpdateSummary();
            if (SelectedFolders.Count > 0) OnSelectionChanged(SelectedFolders.ToList());
            StatusMessage = L("StatusCompleteSuccess", success) + (failed > 0 ? L("StatusCompleteFailed", failed) : "");
            if (!silent)
            {
                string detail = L("BatchDoneDetail", success, cacheHits, downloads) +
                    (failed > 0 ? L("BatchDoneWithFailures", failed) : L("BatchDoneExplorerRefreshed"));
                ShowInfo(L("BatchDoneTitle", sourceLabel), detail, failed > 0 ? InfoBarSeverity.Warning : InfoBarSeverity.Success);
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
            ShowInfo(L("NoFolderSelectedTitle"), L("NoFolderSelectedMsg"), InfoBarSeverity.Warning);
            return;
        }

        CaptureUndo(list.Select(i => i.Path), L("UndoApplyIcon", icon.DisplayName));
        IsBusy = true;
        try
        {
            foreach (var vm in list) { vm.IsBusy = true; vm.StatusText = L("StatusApplying"); }
            string icoPath = await Cache.EnsureIconAsync(icon);
            foreach (var vm in list)
            {
                try
                {
                    await Task.Run(() => FolderIcons.ApplyIcon(vm.Path, icoPath));
                    vm.AppliedIconName = icon.Name;
                    vm.MatchedIconName = icon.Name;
                    vm.MatchReason = L("ReasonManualPick");
                    vm.IsMatched = true;
                    vm.IsApplied = true;
                    vm.StatusText = L("StatusAppliedIconName", icon.Name);
                    SettingsSvc.Session.AppliedIcons[vm.Path] = icon.Name;
                    Forget(LoadFolderPreviewAsync(vm));
                }
                finally { vm.IsBusy = false; }
            }
            SettingsSvc.SaveSession();
            FolderIcons.ScheduleExplorerRefresh();
            RefreshCacheStats();
            UpdateSummary();
            ShowInfo(L("IconAppliedTitle"), L("IconAppliedMsg", icon.Name, list.Count), InfoBarSeverity.Success);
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
            CaptureUndo(paths, L("UndoResetAll"));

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
                item.StatusText = L("StatusResetDefault");
                Forget(LoadFolderPreviewAsync(item));
            }

            FolderIcons.ScheduleExplorerRefresh();
            RefreshCacheStats();
            UpdateSummary();
            ShowInfo(L("ResetAllTitle"), L("ResetAllMsg", restored) + (failed > 0 ? L("ResetAllFailures", failed) : L("UndoDoneEnd")),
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
        CaptureUndo(targets.Select(t => t.Path), L("UndoResetSelected"));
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
                item.StatusText = L("StatusResetDefault");
                Forget(LoadFolderPreviewAsync(item));
            }
            SettingsSvc.SaveSession();
            FolderIcons.ScheduleExplorerRefresh();
            UpdateSummary();
            OnSelectionChanged(targets);
            ShowInfo(L("StatusResetDefault"), L("ResetSelectedMsg", targets.Count), InfoBarSeverity.Success);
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
            ? L("WatchStatusOn", WatchFolderList.Count)
            : L("WatchStatusOff");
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
        Forget(Task.Run(ProcessWatchQueueAsync));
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
                            ShowInfo(L("WatchAutoApplyTitle"), L("WatchAutoApplyMsg", name, icon.DisplayName), InfoBarSeverity.Success));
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
            ShowInfo(L("ImportCustomNoImageTitle"), L("ImportCustomNoImageMsg"), InfoBarSeverity.Warning);
            return;
        }

        if (SelectedFolders.Count > 0)
            await ApplySpecificIconAsync(entries[0]);

        ShowInfo(L("ImportCustomTitle"), L("ImportCustomMsg", entries.Count) +
            (SelectedFolders.Count > 0 ? L("ImportCustomApplied", SelectedFolders.Count) : L("ImportCustomReady")),
            InfoBarSeverity.Success);
    }

    public async Task ApplyHueToSelectionAsync(int hueDegrees)
    {
        if (SelectedFolders.Count == 0)
        {
            ShowInfo(L("TintSelectFolderTitle"), L("TintSelectFolderMsg"), InfoBarSeverity.Warning);
            return;
        }
        var targets = SelectedFolders.ToList();
        if (targets.Any(t => string.IsNullOrEmpty(t.AppliedIconName)))
            await RunBatchAsync(targets.Where(t => string.IsNullOrEmpty(t.AppliedIconName)).ToList(), false, true, L("UndoTintMatch"));

        var primary = targets[0];
        string baseName = StripHueSuffix(string.IsNullOrEmpty(primary.AppliedIconName) ? primary.MatchedIconName : primary.AppliedIconName);
        var baseIcon = Catalog.GetByName(baseName);
        if (baseIcon == null)
        {
            ShowInfo(L("TintBaseMissingTitle"), L("TintBaseMissingMsg"), InfoBarSeverity.Warning);
            return;
        }

        try
        {
            var tinted = await CustomIcons.GetOrCreateTintedIconAsync(baseIcon, hueDegrees);
            await ApplySpecificIconAsync(tinted, targets);
            foreach (var t in targets)
            {
                t.MatchReason = hueDegrees == 0 ? L("ReasonTintRestore") : L("ReasonTintCustom", hueDegrees);
                t.StatusText = L("StatusTinted", tinted.DisplayName);
            }
        }
        catch (Exception ex)
        {
            ShowInfo(L("TintFailed"), ex.Message, InfoBarSeverity.Error);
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
            ShowInfo(L("CommonBusy"), L("UndoBusyMsg"), InfoBarSeverity.Informational);
            return;
        }
        if (_undoStack.Count == 0)
        {
            ShowInfo(L("UndoNothingTitle"), L("UndoNothingMsg"), InfoBarSeverity.Informational);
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
                    string restoredName = snap.PreviousIconName ?? string.Empty;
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
                            restoredName = Path.GetFileNameWithoutExtension(stablePath);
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
                        item.AppliedIconName = restoredName;
                        item.IsApplied = !string.IsNullOrEmpty(item.AppliedIconName);
                        item.IsMatched = item.IsApplied;
                        item.StatusText = item.IsApplied ? L("StatusUndoRestored", item.AppliedIconName) : L("StatusResetDefault");
                        if (!item.IsApplied) SettingsSvc.Session.AppliedIcons.Remove(snap.FolderPath);
                        else SettingsSvc.Session.AppliedIcons[snap.FolderPath] = item.AppliedIconName;
                        Forget(LoadFolderPreviewAsync(item));
                    }
                    restored++;
                }
                catch { failed++; }
            }

            SettingsSvc.SaveSession();
            FolderIcons.ScheduleExplorerRefresh();
            UpdateSummary();
            if (SelectedFolders.Count > 0) OnSelectionChanged(SelectedFolders.ToList());
            ShowInfo(L("UndoDoneTitle"), L("UndoDoneMsg", batch.Description, restored) +
                (failed > 0 ? L("UndoDoneFailures", failed) : L("UndoDoneEnd")), failed > 0 ? InfoBarSeverity.Warning : InfoBarSeverity.Success);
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
        ShowInfo(L("PresetExportedTitle"), L("PresetExportedMsg", preset.Entries.Count, targetPath), InfoBarSeverity.Success);
    }

    public async Task ImportPresetFromFileAsync(string sourcePath)
    {
        PresetFile preset;
        try { preset = PresetSvc.ReadFromFile(sourcePath); }
        catch (Exception ex)
        {
            ShowInfo(L("PresetImportFailed"), ex.Message, InfoBarSeverity.Error);
            return;
        }

        var validEntries = preset.Entries.Where(e => Directory.Exists(e.Path)).ToList();
        if (validEntries.Count == 0)
        {
            ShowInfo(L("PresetNoMatchingDirsTitle"), L("PresetNoMatchingDirsMsg", preset.Entries.Count), InfoBarSeverity.Warning);
            return;
        }

        CaptureUndo(validEntries.Select(e => e.Path), L("UndoImportPreset"));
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
                        item.StatusText = L("StatusPresetApplied");
                        Forget(LoadFolderPreviewAsync(item));
                    }
                    ok++;
                }
                catch { fail++; }
            }
            SettingsSvc.SaveSession();
            FolderIcons.ScheduleExplorerRefresh();
            UpdateSummary();
            RefreshCacheStats();
            ShowInfo(L("PresetImportDoneTitle"), L("PresetImportDoneMsg", ok, preset.Entries.Count - ok, fail),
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
            Forget(ImportFoldersAsync(new[] { folderPath }));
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
            ShowInfo(L("CommonBusy"), L("ClearListBusyMsg"), InfoBarSeverity.Informational);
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
        ShowInfo(L("ClearListDoneTitle"), L("ClearListDoneMsg"), InfoBarSeverity.Success);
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
        string? query = string.IsNullOrWhiteSpace(MiniLibrarySearchText) ? null : MiniLibrarySearchText;
        var snapshot = await Task.Run(() =>
        {
            var groups = Catalog.SearchGroups(query, null, 48);
            return groups.Select(g => new IconGroupViewModel(g, Cache.IsCached(g[0]))).ToList();
        });
        MiniLibraryGroups.ReplaceAll(snapshot);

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
        int version = ++_libraryRefreshVersion;
        string? category = SelectedCategoryIndex > 0 && SelectedCategoryIndex < CategoryOptions.Count
            ? CategoryOptions[SelectedCategoryIndex].Id : null;
        string query = LibrarySearchText;

        var result = await Task.Run(() =>
        {
            var groups = Catalog.SearchGroups(query, category, 3000);
            var vms = groups.Select(g => new IconGroupViewModel(g, Cache.IsCached(g[0]))).ToList();
            return (Vms: vms, Stats: Cache.GetCacheStats());
        });
        if (version != _libraryRefreshVersion) return;

        LibraryGroups.ReplaceAll(result.Vms);
        LibrarySummaryText = L("LibrarySummary", result.Vms.Count, Catalog.Icons.Count, result.Stats.CachedCount);
        ApplyCacheStats(result.Stats);
    }

    public void RequestGroupThumbnails(IconGroupViewModel group)
    {
        if (group.ThumbnailsRequested) return;
        group.ThumbnailsRequested = true;
        Forget(LoadGroupThumbnailsAsync(group));
    }

    private async Task LoadGroupThumbnailsAsync(IconGroupViewModel group)
    {
        var front = await Cache.GetBitmapForIconAsync(group.MainIcon);
        BitmapImage? back1 = null, back2 = null;
        if (group.Variants.Count > 1) back1 = await Cache.GetBitmapForIconAsync(group.Variants[1]);
        if (group.Variants.Count > 2) back2 = await Cache.GetBitmapForIconAsync(group.Variants[2]);
        _dispatcher.TryEnqueue(() =>
        {
            if (front != null) { group.Thumbnail = front; group.IsCached = true; }
            if (back1 != null) group.BackThumb1 = back1;
            if (back2 != null) group.BackThumb2 = back2;
        });
    }

    public void RefreshCacheStats()
    {
        ApplyCacheStats(Cache.GetCacheStats());
    }

    private void ApplyCacheStats(CacheStats s)
    {
        CacheStatsText = L("CacheStats", s.CachedCount, Catalog.Icons.Count, FormatSize(s.TotalBytes), s.ThumbCount, SettingsSvc.Session.AppliedIcons.Count);
        StatusMessage = L("StatusCatalogSummary", Catalog.Icons.Count, s.CachedCount);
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
                PrefetchStatusText = L("PrefetchProgress", p.Completed, p.Total, p.Failed, FormatSize(p.DownloadedBytes));
            });
            await Cache.PrefetchAllAsync(Catalog.Icons, progress, _prefetchCts.Token);
            RefreshCacheStats();
            PrefetchStatusText = L("PrefetchDoneStatus");
            ShowInfo(L("PrefetchDoneTitle"), L("PrefetchDoneMsg", Cache.GetCachedCount()), InfoBarSeverity.Success);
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
        var protectedIcons = CollectProtectedIconFiles();

        int removedIcons = 0;
        foreach (var f in Directory.EnumerateFiles(AppPaths.IconStoreDir, "*.ico"))
        {
            string name = Path.GetFileName(f);
            if (IsGeneratedIconFile(name) || protectedIcons.Contains(name)) continue;
            try { File.Delete(f); removedIcons++; } catch { }
        }
        RefreshCacheStats();
        ShowInfo(L("ClearCacheTitle"), L("ClearCacheMsg", removedIcons, removedThumbs), InfoBarSeverity.Success);
    }

    private static bool IsGeneratedIconFile(string fileName)
    {
        return fileName.StartsWith("custom_", StringComparison.OrdinalIgnoreCase)
            || fileName.StartsWith("undo_", StringComparison.OrdinalIgnoreCase)
            || System.Text.RegularExpressions.Regex.IsMatch(fileName, @"_hue\d+\.ico$", System.Text.RegularExpressions.RegexOptions.IgnoreCase);
    }

    private HashSet<string> CollectProtectedIconFiles()
    {
        var protectedIcons = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        void Protect(string? iconNameOrPath)
        {
            if (string.IsNullOrWhiteSpace(iconNameOrPath)) return;
            string fileName = Path.GetFileName(iconNameOrPath);
            if (string.IsNullOrEmpty(fileName)) return;
            protectedIcons.Add(fileName.EndsWith(".ico", StringComparison.OrdinalIgnoreCase) ? fileName : fileName + ".ico");
        }

        foreach (var kv in SettingsSvc.Session.AppliedIcons) Protect(kv.Value);
        foreach (var item in FolderItems)
        {
            Protect(item.AppliedIconName);
            var currentIco = FolderIcons.ReadCustomIconPath(item.Path);
            if (currentIco != null) Protect(currentIco);
        }
        foreach (var icon in Catalog.Icons)
        {
            if (icon.Categories != null && icon.Categories.Contains("__custom", StringComparer.OrdinalIgnoreCase))
                Protect(icon.SafeFileName);
        }
        foreach (var batch in _undoStack)
        {
            foreach (var snap in batch.Items)
            {
                Protect(snap.PreviousIconName);
                Protect(snap.PreviousIcoFilePath);
            }
        }
        return protectedIcons;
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

    public void RunInBackground(Task task) => Forget(task);

    private static void Forget(Task task)
    {
        _ = ObserveAsync(task);
    }

    private static async Task ObserveAsync(Task task)
    {
        try { await task; }
        catch (OperationCanceledException) { }
        catch (Exception ex) { App.WriteCrash("BackgroundTask", ex); }
    }

}
