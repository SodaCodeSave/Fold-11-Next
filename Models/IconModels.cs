using System.Text.Json.Serialization;
using CommunityToolkit.Mvvm.ComponentModel;

namespace Fold11Next.Models;

public sealed class IconEntry
{
    [JsonPropertyName("name")]
    public string Name { get; set; } = string.Empty;

    private string? _displayName;

    [JsonIgnore]
    public string DisplayName
    {
        get => string.IsNullOrEmpty(_displayName) ? Name : _displayName;
        set => _displayName = value;
    }

    [JsonPropertyName("author")]
    public string Author { get; set; } = string.Empty;

    [JsonPropertyName("size")]
    public long Size { get; set; }

    [JsonPropertyName("url_icon")]
    public string UrlIcon { get; set; } = string.Empty;

    [JsonPropertyName("hash")]
    public string Hash { get; set; } = string.Empty;

    [JsonPropertyName("category")]
    public string Category { get; set; } = string.Empty;

    [JsonPropertyName("categories")]
    public List<string>? Categories { get; set; }

    [JsonPropertyName("tags")]
    public List<string>? Tags { get; set; }

    public string SafeFileName
    {
        get
        {
            var chars = Name.Select(c => Path.GetInvalidFileNameChars().Contains(c) ? '_' : c).ToArray();
            return new string(chars);
        }
    }

    public string TagsSummary => Tags == null ? string.Empty : string.Join(", ", Tags.Take(6));
}

public sealed class CatalogRoot
{
    [JsonPropertyName("icons")]
    public List<IconEntry> Icons { get; set; } = new();
}

public sealed partial class CategoryInfo : ObservableObject
{
    [JsonPropertyName("id")]
    public string Id { get; set; } = string.Empty;

    [JsonPropertyName("name")]
    public string Name { get; set; } = string.Empty;

    [JsonPropertyName("parent")]
    public string? Parent { get; set; }

    [JsonPropertyName("description")]
    public string Description { get; set; } = string.Empty;

    [ObservableProperty]
    private string _displayName = string.Empty;
}

public sealed class CategoriesRoot
{
    [JsonPropertyName("categories")]
    public List<CategoryInfo> Categories { get; set; } = new();
}

public sealed class RecommendationRulesRoot
{
    [JsonPropertyName("rules")]
    public List<RecommendationRule> Rules { get; set; } = new();
}

public sealed class RecommendationRule
{
    [JsonPropertyName("id")]
    public string Id { get; set; } = string.Empty;

    [JsonPropertyName("category")]
    public string Category { get; set; } = string.Empty;

    [JsonPropertyName("folderAliases")]
    public List<string> FolderAliases { get; set; } = new();

    [JsonPropertyName("markerFiles")]
    public List<string> MarkerFiles { get; set; } = new();

    [JsonPropertyName("extensions")]
    public List<string> Extensions { get; set; } = new();

    [JsonPropertyName("weights")]
    public RuleWeights Weights { get; set; } = new();

    [JsonPropertyName("recommendedTags")]
    public List<string> RecommendedTags { get; set; } = new();
}

public sealed class RuleWeights
{
    [JsonPropertyName("folderName")]
    public int FolderName { get; set; }

    [JsonPropertyName("markerFile")]
    public int MarkerFile { get; set; }

    [JsonPropertyName("dominantExtension")]
    public int DominantExtension { get; set; }
}

public sealed record IconMatchResult(IconEntry Icon, double Score, string Reason, string Source);


public sealed class CustomIconRecord
{
    public string Name { get; set; } = string.Empty;
    public string DisplayName { get; set; } = string.Empty;
    public string SourceFile { get; set; } = string.Empty;
}
