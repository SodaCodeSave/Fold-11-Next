namespace Fold11Next.Services;

public static class MirrorUrlService
{
    private const string Placeholder = "{url}";

    public static bool IsValidTemplate(string? template)
    {
        if (string.IsNullOrWhiteSpace(template)) return true;
        return Uri.TryCreate(template.Trim(), UriKind.Absolute, out var uri)
            && (uri.Scheme == Uri.UriSchemeHttp || uri.Scheme == Uri.UriSchemeHttps);
    }

    public static string Resolve(string rawUrl, string? template)
    {
        if (string.IsNullOrWhiteSpace(template)) return rawUrl;
        string trimmed = template.Trim();
        if (!IsValidTemplate(trimmed)) return rawUrl;

        if (trimmed.Contains(Placeholder, StringComparison.OrdinalIgnoreCase))
            return trimmed.Replace(Placeholder, rawUrl, StringComparison.OrdinalIgnoreCase);

        return trimmed.TrimEnd('/') + "/" + rawUrl;
    }
}
