using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Security.Cryptography;
using System.Text.Json;
using Fold11Next.Models;

namespace Fold11Next.Services;

public sealed class CustomIconService
{
    private static readonly int[] IcoSizes = { 16, 24, 32, 48, 64, 128, 256 };
    private readonly IconCatalogService _catalog;

    public CustomIconService(IconCatalogService catalog)
    {
        _catalog = catalog;
    }

    public static bool IsSupportedImage(string path)
    {
        var ext = Path.GetExtension(path).ToLowerInvariant();
        return ext is ".ico" or ".png" or ".jpg" or ".jpeg" or ".bmp";
    }

    public Task<List<IconEntry>> ImportImagesAsync(IEnumerable<string> imagePaths, CancellationToken ct = default)
    {
        return Task.Run(() =>
        {
            AppPaths.EnsureDirectories();
            var records = ReadRecords().ToList();
            var imported = new List<IconEntry>();
            bool manifestChanged = false;

            foreach (var src in imagePaths.Distinct(StringComparer.OrdinalIgnoreCase))
            {
                if (ct.IsCancellationRequested) break;
                if (!File.Exists(src) || !IsSupportedImage(src)) continue;
                try
                {
                    using var srcImage = LoadSourceBitmap(src);
                    using var msIco = new MemoryStream();
                    WriteMultiSizeIco(msIco, srcImage, applyHue: false, hueShift: 0);
                    var icoBytes = msIco.ToArray();
                    string hash = Convert.ToHexString(SHA256.HashData(icoBytes))[..12].ToLowerInvariant();
                    string iconKey = "custom_" + hash;
                    string destIco = Path.Combine(AppPaths.IconStoreDir, iconKey + ".ico");

                    if (!File.Exists(destIco)) File.WriteAllBytes(destIco, icoBytes);

                    var entry = new IconEntry
                    {
                        Name = iconKey,
                        DisplayName = Path.GetFileNameWithoutExtension(src),
                        Category = "__custom",
                        Categories = new List<string> { "__custom" },
                        Tags = Path.GetFileNameWithoutExtension(src).Split(new[] { ' ', '-', '_' }, StringSplitOptions.RemoveEmptyEntries).Concat(new[] { "custom" }).ToList()
                    };
                    SaveThumb(icoBytes, entry);
                    imported.Add(entry);

                    if (!records.Any(r => r.Name == iconKey))
                    {
                        records.Add(new CustomIconRecord { Name = iconKey, DisplayName = entry.DisplayName, SourceFile = src });
                        manifestChanged = true;
                    }
                    else
                    {
                        var exist = records.First(r => r.Name == iconKey);
                        if (string.IsNullOrWhiteSpace(exist.DisplayName)) { exist.DisplayName = entry.DisplayName; manifestChanged = true; }
                    }
                }
                catch
                {
                }
            }

            if (manifestChanged) SaveRecords(records);
            _catalog.RegisterCustomIcons(records.Select(r => new IconEntry
            {
                Name = r.Name,
                DisplayName = r.DisplayName,
                Category = "__custom",
                Categories = new List<string> { "__custom" },
                Tags = new List<string> { r.DisplayName, r.Name }
            }).Where(r => File.Exists(Path.Combine(AppPaths.IconStoreDir, r.Name + ".ico"))));

            return imported;
        }, ct);
    }

    public async Task<IconEntry> GetOrCreateTintedIconAsync(IconEntry baseIcon, int hueDegrees, CancellationToken ct = default)
    {
        int hue = ((hueDegrees % 360) + 360) % 360;
        if (hue == 0) return baseIcon;

        string iconName = baseIcon.SafeFileName + "_hue" + hue;
        string destIco = Path.Combine(AppPaths.IconStoreDir, iconName + ".ico");
        var entry = new IconEntry
        {
            Name = iconName,
            DisplayName = baseIcon.DisplayName + I18nService.Text("CustomTintSuffix", hue),
            Category = baseIcon.Category,
            Categories = baseIcon.Categories,
            Tags = baseIcon.Tags
        };
        _catalog.RegisterGeneratedIcon(entry);

        if (File.Exists(destIco) && new FileInfo(destIco).Length > 22)
        {
            return entry;
        }

        string? baseIcoPath = baseIcon.UrlIcon.StartsWith("custom", StringComparison.Ordinal) || File.Exists(Path.Combine(AppPaths.IconStoreDir, baseIcon.SafeFileName + ".ico"))
            ? Path.Combine(AppPaths.IconStoreDir, baseIcon.SafeFileName + ".ico") : null;
        if (baseIcoPath == null || !File.Exists(baseIcoPath))
            throw new InvalidOperationException(I18nService.Text("CustomNeedCachedBase"));

        await Task.Run(() =>
        {
            using var baseIconHandle = new Icon(baseIcoPath, 256, 256);
            using var baseBmp = baseIconHandle.ToBitmap();
            using var msIco = new MemoryStream();
            WriteMultiSizeIco(msIco, baseBmp, applyHue: true, hueShift: hue);
            var bytes = msIco.ToArray();
            var tmp = destIco + ".tmp";
            File.WriteAllBytes(tmp, bytes);
            File.Move(tmp, destIco, true);
            SaveThumb(bytes, entry);
        }, ct);

        return entry;
    }

    private static Bitmap LoadSourceBitmap(string path)
    {
        if (Path.GetExtension(path).Equals(".ico", StringComparison.OrdinalIgnoreCase))
        {
            using var icon = new Icon(path, 256, 256);
            return icon.ToBitmap();
        }
        byte[] bytes = File.ReadAllBytes(path);
        using var ms = new MemoryStream(bytes);
        using var img = Image.FromStream(ms);
        var bmp = new Bitmap(512, 512, PixelFormat.Format32bppArgb);
        using var g = Graphics.FromImage(bmp);
        g.Clear(Color.Transparent);
        g.InterpolationMode = InterpolationMode.HighQualityBicubic;
        g.DrawImage(img, ComputeFitRect(img.Width, img.Height, 512, 512));
        return bmp;
    }

    private static Rectangle ComputeFitRect(int w, int h, int box, int boxH)
    {
        double scale = Math.Min((double)box / w, (double)boxH / h);
        int nw = Math.Max(1, (int)Math.Round(w * scale));
        int nh = Math.Max(1, (int)Math.Round(h * scale));
        return new Rectangle((box - nw) / 2, (boxH - nh) / 2, nw, nh);
    }

    private static void WriteMultiSizeIco(Stream output, Image source, bool applyHue, int hueShift)
    {
        var frames = new List<byte[]>();
        foreach (int size in IcoSizes)
        {
            using var bmp = new Bitmap(size, size, PixelFormat.Format32bppArgb);
            using (var g = Graphics.FromImage(bmp))
            {
                g.Clear(Color.Transparent);
                g.SmoothingMode = SmoothingMode.HighQuality;
                g.InterpolationMode = InterpolationMode.HighQualityBicubic;
                g.PixelOffsetMode = PixelOffsetMode.HighQuality;
                g.DrawImage(source, ComputeFitRect(source.Width, source.Height, size, size));
            }
            if (applyHue && hueShift != 0) ShiftHue(bmp, hueShift);
            using var ms = new MemoryStream();
            bmp.Save(ms, ImageFormat.Png);
            frames.Add(ms.ToArray());
        }

        using var bw = new BinaryWriter(output, System.Text.Encoding.UTF8, leaveOpen: true);
        bw.Write((ushort)0);
        bw.Write((ushort)1);
        bw.Write((ushort)frames.Count);

        uint offset = (uint)(6 + 16 * frames.Count);
        for (int i = 0; i < frames.Count; i++)
        {
            int size = IcoSizes[i];
            bw.Write((byte)(size >= 256 ? 0 : size));
            bw.Write((byte)(size >= 256 ? 0 : size));
            bw.Write((byte)0);
            bw.Write((byte)0);
            bw.Write((ushort)1);
            bw.Write((ushort)32);
            bw.Write((uint)frames[i].Length);
            bw.Write(offset);
            offset += (uint)frames[i].Length;
        }
        foreach (var f in frames) bw.Write(f);
        bw.Flush();
    }

    private static unsafe void ShiftHue(Bitmap bmp, int shiftDegrees)
    {
        int w = bmp.Width, h = bmp.Height;
        var rect = new Rectangle(0, 0, w, h);
        var data = bmp.LockBits(rect, ImageLockMode.ReadWrite, PixelFormat.Format32bppArgb);
        try
        {
            int bytesPerPixel = 4;
            byte* scan = (byte*)data.Scan0;
            for (int y = 0; y < h; y++)
            {
                byte* row = scan + y * data.Stride;
                for (int x = 0; x < w; x++)
                {
                    byte* p = row + x * bytesPerPixel;
                    byte b = p[0], g = p[1], r = p[2], a = p[3];
                    if (a == 0) continue;
                    ToHsl(r, g, b, out double h0, out double s, out double l);
                    if (s < 0.10) continue;
                    h0 = (h0 + shiftDegrees) % 360.0;
                    if (h0 < 0) h0 += 360.0;
                    FromHsl(h0, s, l, out int nr, out int ng, out int nb);
                    p[0] = (byte)nb;
                    p[1] = (byte)ng;
                    p[2] = (byte)nr;
                }
            }
        }
        finally
        {
            bmp.UnlockBits(data);
        }
    }

    private static void ToHsl(int r, int g, int b, out double h, out double s, out double l)
    {
        double rd = r / 255.0, gd = g / 255.0, bd = b / 255.0;
        double max = Math.Max(rd, Math.Max(gd, bd)), min = Math.Min(rd, Math.Min(gd, bd));
        l = (max + min) / 2.0;
        if (Math.Abs(max - min) < 1e-6) { h = 0; s = 0; return; }
        double d = max - min;
        s = l > 0.5 ? d / (2.0 - max - min) : d / (max + min);
        if (max == rd) h = (gd - bd) / d + (gd < bd ? 6 : 0);
        else if (max == gd) h = (bd - rd) / d + 2;
        else h = (rd - gd) / d + 4;
        h *= 60;
    }

    private static void FromHsl(double h, double s, double l, out int r, out int g, out int b)
    {
        double c = (1 - Math.Abs(2 * l - 1)) * s;
        double x = c * (1 - Math.Abs((h / 60.0) % 2 - 1));
        double m = l - c / 2.0;
        double r1 = 0, g1 = 0, b1 = 0;
        if (h < 60) { r1 = c; g1 = x; }
        else if (h < 120) { r1 = x; g1 = c; }
        else if (h < 180) { g1 = c; b1 = x; }
        else if (h < 240) { g1 = x; b1 = c; }
        else if (h < 300) { r1 = x; b1 = c; }
        else { r1 = c; b1 = x; }
        r = Math.Clamp((int)Math.Round((r1 + m) * 255), 0, 255);
        g = Math.Clamp((int)Math.Round((g1 + m) * 255), 0, 255);
        b = Math.Clamp((int)Math.Round((b1 + m) * 255), 0, 255);
    }

    private static void SaveThumb(byte[] icoBytes, IconEntry entry)
    {
        string pngPath = Path.Combine(AppPaths.ThumbCacheDir, entry.SafeFileName + "_128.png");
        var tmpIco = Path.Combine(Path.GetTempPath(), "f11_" + Guid.NewGuid().ToString("N") + ".ico");
        try
        {
            File.WriteAllBytes(tmpIco, icoBytes);
            IconCacheService.ConvertIcoToPng(tmpIco, pngPath, 128);
        }
        finally
        {
            try { if (File.Exists(tmpIco)) File.Delete(tmpIco); } catch { }
        }
    }

    public static List<CustomIconRecord> ReadRecords()
    {
        if (!File.Exists(AppPaths.CustomIconsManifestPath)) return new List<CustomIconRecord>();
        try { return JsonSerializer.Deserialize<List<CustomIconRecord>>(File.ReadAllText(AppPaths.CustomIconsManifestPath)) ?? new List<CustomIconRecord>(); }
        catch { return new List<CustomIconRecord>(); }
    }

    private static void SaveRecords(List<CustomIconRecord> records)
    {
        File.WriteAllText(AppPaths.CustomIconsManifestPath, JsonSerializer.Serialize(records, new JsonSerializerOptions { WriteIndented = true }));
    }
}
