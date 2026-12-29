using CommunityToolkit.Mvvm.ComponentModel;
using Fold11Next.Models;
using Fold11Next.Services;
using Microsoft.UI.Xaml.Media;

namespace Fold11Next.ViewModels;

public partial class IconGroupViewModel : ObservableObject
{
    public I18nService I18n => I18nService.Instance;
    public void RefreshLocalization() => OnPropertyChanged(nameof(CacheStatusText));

    public List<IconEntry> Variants { get; }
    public IconEntry MainIcon => Variants[0];
    public string Name => MainIcon.DisplayName;
    public string TagSummary => MainIcon.TagsSummary;
    public int VariantCount => Variants.Count;
    public bool HasVariants => Variants.Count > 1;
    public string CountBadge => Variants.Count > 1 ? $"×{Variants.Count}" : string.Empty;

    [ObservableProperty] private ImageSource? _thumbnail;
    [ObservableProperty] private ImageSource? _backThumb1;
    [ObservableProperty] private ImageSource? _backThumb2;
    [ObservableProperty] [NotifyPropertyChangedFor(nameof(CacheStatusText))] private bool _isCached;

    public string CacheStatusText => I18nService.Text(IsCached ? "CacheStatusCached" : "CacheStatusOnDemand");

    public bool ThumbnailsRequested { get; set; }

    public IconGroupViewModel(List<IconEntry> variants, bool isCached)
    {
        Variants = variants;
        _isCached = isCached;
    }
}
