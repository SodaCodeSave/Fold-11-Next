using Fold11Next.Models;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;

namespace Fold11Next.Services;

public sealed record AiChoice(string FolderName, string IconName, string Reason, string Engine);

public sealed class AiIconService
{
    private readonly SettingsService _settings;
    private readonly IconCatalogService _catalog;
    private readonly MatchEngine _matchEngine;
    private static readonly HttpClient Http = new() { Timeout = TimeSpan.FromSeconds(60) };

    public AiIconService(SettingsService settings, IconCatalogService catalog, MatchEngine matchEngine)
    {
        _settings = settings;
        _catalog = catalog;
        _matchEngine = matchEngine;
    }

    public bool IsLlmConfigured =>
        _settings.Settings.LlmEnabled &&
        !string.IsNullOrWhiteSpace(_settings.Settings.LlmBaseUrl) &&
        !string.IsNullOrWhiteSpace(_settings.Settings.LlmModel) &&
        !string.IsNullOrWhiteSpace(_settings.Settings.GetLlmApiKey());

    public async Task<List<AiChoice>> SelectForFoldersAsync(
        IReadOnlyList<(string Path, string Name, List<IconMatchResult> Candidates)> items,
        IProgress<string>? status = null,
        CancellationToken ct = default)
    {
        if (!IsLlmConfigured)
        {
            status?.Report(I18nService.Text("AiStatusLocal"));
            return items.Select(i =>
            {
                var best = i.Candidates.First();
                return new AiChoice(i.Path, best.Icon.Name, best.Reason, best.Source);
            }).ToList();
        }

        status?.Report(I18nService.Text("AiStatusLlm", _settings.Settings.LlmModel));
        var result = new Dictionary<string, AiChoice>(StringComparer.OrdinalIgnoreCase);

        const int batchSize = 20;
        for (int start = 0; start < items.Count; start += batchSize)
        {
            var batch = items.Skip(start).Take(batchSize).ToList();
            try
            {
                var choices = await CallLlmBatchAsync(batch, ct);
                foreach (var choice in choices)
                    result[choice.FolderName] = choice;
            }
            catch (OperationCanceledException) { throw; }
            catch (Exception ex)
            {
                status?.Report(I18nService.Text("AiFallback", ex.Message));
                break;
            }
        }

        var output = new List<AiChoice>();
        foreach (var item in items)
        {
            if (result.TryGetValue(item.Path, out var found) && _catalog.GetByName(found.IconName) != null)
            {
                output.Add(found with { FolderName = item.Path });
            }
            else
            {
                var best = item.Candidates.FirstOrDefault();
                if (best != null)
                    output.Add(new AiChoice(item.Path, best.Icon.Name, I18nService.Text("AiLocalFallbackReason", best.Reason), I18nService.Text("SourceLocalSemantic")));
            }
        }
        return output;
    }

    private async Task<List<AiChoice>> CallLlmBatchAsync(
        List<(string Path, string Name, List<IconMatchResult> Candidates)> batch,
        CancellationToken ct)
    {
        var sb = new StringBuilder();
        for (int i = 0; i < batch.Count; i++)
        {
            var item = batch[i];
            sb.AppendLine(I18nService.Text("AiPromptHeader", i, item.Name));
            foreach (var c in item.Candidates.Take(14))
                sb.AppendLine(I18nService.Text("AiPromptTag", c.Icon.Name, string.Join(",", (c.Icon.Tags ?? new List<string>()).Take(5))));
        }

        string systemPrompt = I18nService.Text("AiSystemPrompt");

        string userPrompt = sb.ToString();
        string baseUrl = _settings.Settings.LlmBaseUrl.TrimEnd('/');
        string url = baseUrl.EndsWith("/chat/completions", StringComparison.OrdinalIgnoreCase)
            ? baseUrl : baseUrl + "/chat/completions";

        string responseText = await SendRequestAsync(url, systemPrompt, userPrompt, true, ct)
            ?? await SendRequestAsync(url, systemPrompt, userPrompt, false, ct)
            ?? throw new InvalidOperationException(I18nService.Text("AiNoResponse"));

        using var doc = JsonDocument.Parse(responseText);
        string content = doc.RootElement.GetProperty("choices")[0].GetProperty("message").GetProperty("content").GetString() ?? "";
        int s = content.IndexOf('{');
        int e = content.LastIndexOf('}');
        if (s < 0 || e <= s) throw new InvalidOperationException(I18nService.Text("AiInvalidJson"));

        var list = new List<AiChoice>();
        using var contentDoc = JsonDocument.Parse(content[s..(e + 1)]);
        if (contentDoc.RootElement.TryGetProperty("choices", out var arr) && arr.ValueKind == JsonValueKind.Array)
        {
            foreach (var el in arr.EnumerateArray())
            {
                int idx = el.TryGetProperty("index", out var idxProp) && idxProp.TryGetInt32(out var v) ? v : -1;
                string iconName = el.TryGetProperty("icon", out var iconProp) ? iconProp.GetString() ?? "" : "";
                string reason = el.TryGetProperty("reason", out var rProp) ? rProp.GetString() ?? I18nService.Text("AiDefaultReason") : I18nService.Text("AiDefaultReason");
                if (idx >= 0 && idx < batch.Count && !string.IsNullOrWhiteSpace(iconName))
                    list.Add(new AiChoice(batch[idx].Path, iconName, reason, I18nService.Text("AiSource")));
            }
        }
        return list;
    }

    private async Task<string?> SendRequestAsync(string url, string systemPrompt, string userPrompt, bool jsonMode, CancellationToken ct)
    {
        using var req = new HttpRequestMessage(HttpMethod.Post, url);
        req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", _settings.Settings.GetLlmApiKey().Trim());

        var payload = new Dictionary<string, object>
        {
            ["model"] = _settings.Settings.LlmModel.Trim(),
            ["temperature"] = 0.1,
            ["messages"] = new object[]
            {
                new { role = "system", content = systemPrompt },
                new { role = "user", content = userPrompt }
            }
        };
        if (jsonMode) payload["response_format"] = new { type = "json_object" };

        req.Content = new StringContent(JsonSerializer.Serialize(payload), Encoding.UTF8, "application/json");
        using var resp = await Http.SendAsync(req, ct);
        if (!resp.IsSuccessStatusCode) return null;
        return await resp.Content.ReadAsStringAsync(ct);
    }

    public async Task<(bool Ok, string Message)> TestConnectionAsync(CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(_settings.Settings.GetLlmApiKey()))
            return (false, I18nService.Text("AiKeyRequired"));
        try
        {
            string baseUrl = _settings.Settings.LlmBaseUrl.TrimEnd('/');
            string url = baseUrl.EndsWith("/chat/completions", StringComparison.OrdinalIgnoreCase)
                ? baseUrl : baseUrl + "/chat/completions";
            string sys = "You are a test assistant. Reply with strict JSON.";
            string usr = "{\"ok\":true}";
            var res = await SendRequestAsync(url, sys, usr, true, ct) ?? await SendRequestAsync(url, sys, usr, false, ct);
            if (res == null) return (false, I18nService.Text("AiTestFailed"));
            using var doc = JsonDocument.Parse(res);
            var content = doc.RootElement.GetProperty("choices")[0].GetProperty("message").GetProperty("content").GetString();
            return (true, I18nService.Text("AiTestSuccess", content?.Length > 60 ? content[..60] : content));
        }
        catch (Exception ex)
        {
            return (false, I18nService.Text("AiTestError", ex.Message));
        }
    }
}
