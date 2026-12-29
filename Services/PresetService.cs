using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace Fold11Next.Services;

public sealed class PresetEntry
{
    public string Path { get; set; } = string.Empty;
    public string FolderName { get; set; } = string.Empty;
    public string IconName { get; set; } = string.Empty;
    public string? EmbeddedIcoBase64 { get; set; }
}

public sealed class PresetFile
{
    public string Format { get; set; } = "Fold11NextPreset";
    public int Version { get; set; } = 1;
    public string Name { get; set; } = string.Empty;
    public DateTime ExportedAt { get; set; } = DateTime.Now;
    public List<PresetEntry> Entries { get; set; } = new();
}

public sealed class PresetService
{
    private static readonly JsonSerializerOptions JsonOpts = new() { WriteIndented = true, Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping };

    public string ExportPreset(IEnumerable<PresetEntry> entries, string name)
    {
        var file = new PresetFile { Name = name, Entries = entries.ToList() };
        string json = JsonSerializer.Serialize(file, JsonOpts);
        string path = Path.Combine(Path.GetTempPath(), name + "_" + DateTime.Now.ToString("yyyyMMdd_HHmmss") + ".json");
        File.WriteAllText(path, json, Encoding.UTF8);
        return path;
    }

    public static void WriteJsonToPath(string targetPath, PresetFile file)
    {
        File.WriteAllText(targetPath, JsonSerializer.Serialize(file, JsonOpts), new UTF8Encoding(false));
    }

    public PresetFile ReadFromFile(string path)
    {
        var file = JsonSerializer.Deserialize<PresetFile>(File.ReadAllText(path, Encoding.UTF8));
        if (file == null || file.Format != "Fold11NextPreset" || file.Entries == null)
            throw new InvalidOperationException(I18nService.Text("PresetInvalidFile"));
        return file;
    }

    public static string? MaterializeEmbeddedIcon(string? base64)
    {
        if (string.IsNullOrWhiteSpace(base64)) return null;
        var bytes = Convert.FromBase64String(base64);
        if (bytes.Length < 22 || bytes[0] != 0 || bytes[2] != 1)
            throw new InvalidOperationException(I18nService.Text("PresetCorruptEmbedded"));
        string hash = Convert.ToHexString(SHA256.HashData(bytes))[..12].ToLowerInvariant();
        string dest = Path.Combine(AppPaths.IconStoreDir, "preset_" + hash + ".ico");
        if (!File.Exists(dest)) File.WriteAllBytes(dest, bytes);
        return dest;
    }
}
