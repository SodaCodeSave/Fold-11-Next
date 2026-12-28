using CommunityToolkit.Mvvm.ComponentModel;
using Microsoft.UI.Xaml.Media;

namespace Fold11Next.Models;

public partial class FolderItemViewModel : ObservableObject
{
    public string Path { get; init; } = string.Empty;
    public string Name { get; init; } = string.Empty;
    public string RootPath { get; init; } = string.Empty;
    public int Level { get; init; }
    public string RootDisplayName { get; init; } = string.Empty;

    public string Subtitle => Level > 0 ? $"↳ {Name}  ·  层级 L{Level}" : Name;

    [ObservableProperty]
    private string _matchedIconName = string.Empty;

    [ObservableProperty]
    private string _appliedIconName = string.Empty;

    [ObservableProperty]
    private string _statusText = "待匹配";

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
    public string CardToolTip => string.IsNullOrEmpty(MatchReason) ? Path : $"{Path}\n原因：{MatchReason}";
    public string LevelBadge => Level == 0 ? "主文件夹" : $"子级 L{Level}";
}
