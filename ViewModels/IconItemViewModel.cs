using CommunityToolkit.Mvvm.ComponentModel;
using Fold11Next.Models;
using Fold11Next.Services;
using Microsoft.UI.Xaml.Media;

namespace Fold11Next.ViewModels;

public partial class IconItemViewModel : ObservableObject
{
    public I18nService I18n => I18nService.Instance;
    public void RefreshLocalization() => OnPropertyChanged(string.Empty);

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

    public string CacheStatusText => I18nService.Text(IsCached ? "CacheStatusCached" : "CacheStatusOnDemand");

    public IconItemViewModel(IconEntry entry, bool isCached)
    {
        Entry = entry;
        _isCached = isCached;
    }
}
