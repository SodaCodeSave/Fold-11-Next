using CommunityToolkit.Mvvm.ComponentModel;
using Fold11Next.Models;
using Microsoft.UI.Xaml.Media;

namespace Fold11Next.ViewModels;

public partial class IconItemViewModel : ObservableObject
{
    public IconEntry Entry { get; }
    public string Name => Entry.DisplayName;
    public string TagSummary => Entry.TagsSummary;
    public string MatchHint { get; set; } = string.Empty;
    public string ScoreText { get; set; } = string.Empty;

    [ObservableProperty]
    private ImageSource? _thumbnail;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CacheStatusText))]
    private bool _isCached;

    [ObservableProperty]
    private bool _isLoading;

    [ObservableProperty]
    private bool _isCurrentVariant;

    public string CacheStatusText => IsCached ? "本地已缓存" : "按需下载";

    public IconItemViewModel(IconEntry entry, bool isCached)
    {
        Entry = entry;
        _isCached = isCached;
    }
}
