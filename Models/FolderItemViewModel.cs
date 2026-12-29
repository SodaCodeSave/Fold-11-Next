using CommunityToolkit.Mvvm.ComponentModel;
using Fold11Next.Services;
using Microsoft.UI.Xaml.Media;

namespace Fold11Next.Models;

public partial class FolderItemViewModel : ObservableObject
{
    public I18nService I18n => I18nService.Instance;
    public void RefreshLocalization()
    {
        if (!IsBusy)
            StatusText = string.IsNullOrEmpty(AppliedIconName)
                ? I18nService.Text("FolderStatusPending")
                : I18nService.Text("StatusAppliedIconName", AppliedIconName);
        OnPropertyChanged(nameof(Subtitle));
        OnPropertyChanged(nameof(CardToolTip));
        OnPropertyChanged(nameof(LevelBadge));
    }

    public string Path { get; init; } = string.Empty;
    public string Name { get; init; } = string.Empty;
    public string RootPath { get; init; } = string.Empty;
    public int Level { get; init; }
    public string RootDisplayName { get; init; } = string.Empty;

    public string Subtitle => Level > 0 ? I18nService.Text("FolderSubtitle", Name, Level) : Name;

    [ObservableProperty]
    private string _matchedIconName = string.Empty;

    [ObservableProperty]
    private string _appliedIconName = string.Empty;

    [ObservableProperty]
    private string _statusText = I18nService.Text("FolderStatusPending");

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CardToolTip))]
    private string _matchReason = string.Empty;

    [ObservableProperty]
    private bool _isBusy;

    [ObservableProperty]
    private string? _iconPreviewPath;

    [ObservableProperty]
    private ImageSource? _iconPreview;

    [ObservableProperty]
    private bool _isMatched;

    [ObservableProperty]
    private bool _isApplied;

    public string FullPath => Path;
    public string CardToolTip => string.IsNullOrEmpty(MatchReason) ? Path : I18nService.Text("FolderCardToolTip", Path, MatchReason);
    public string LevelBadge => Level == 0 ? I18nService.Text("FolderBadgeRoot") : I18nService.Text("FolderBadgeSub", Level);
}
