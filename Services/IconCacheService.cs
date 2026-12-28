using System.Collections.Concurrent;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.IO;
using System.Runtime.InteropServices;
using Fold11Next.Helpers;
using Fold11Next.Models;
using Microsoft.UI.Xaml.Media.Imaging;

using LazyIconTask = System.Lazy<System.Threading.Tasks.Task<string>>;

namespace Fold11Next.Services;

public sealed record CacheStats(int CachedCount, long TotalBytes, int ThumbCount);
public sealed record PrefetchProgress(int Completed, int Total, int Failed, long DownloadedBytes);

public sealed class IconCacheService
{
    private readonly HttpClient _http;
    private readonly ConcurrentDictionary<string, LazyIconTask> _inflight = new(StringComparer.OrdinalIgnoreCase);
    private readonly ConcurrentDictionary<string, byte[]> _shellThumbCache = new(StringComparer.OrdinalIgnoreCase);
    private readonly ConcurrentDictionary<string, SemaphoreSlim> _fileLocks = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, (BitmapImage Image, long LastTick)> _bitmapLru = new(StringComparer.OrdinalIgnoreCase);
    private readonly object _lruLock = new();
    private long _tick;

    public IconCacheService()
    {
        _http = new HttpClient { Timeout = TimeSpan.FromSeconds(20) };
        _http.DefaultRequestHeaders.UserAgent.ParseAdd("Fold11Next/1.0 (Folder Icon Studio)");
    }

    public string GetIconStorePath(IconEntry entry) => Path.Combine(AppPaths.IconStoreDir, entry.SafeFileName + ".ico");

    public string? GetCachedIcoPath(IconEntry entry)
    {
        var path = GetIconStorePath(entry);
        return File.Exists(path) && new FileInfo(path).Length > 22 ? path : null;
    }

    public bool IsCached(IconEntry entry) => GetCachedIcoPath(entry) != null;

    public int GetCachedCount() => Directory.Exists(AppPaths.IconStoreDir)
        ? Directory.EnumerateFiles(AppPaths.IconStoreDir, "*.ico").Count()
        : 0;

    public Task<string> EnsureIconAsync(IconEntry entry, CancellationToken ct = default)
    {
        var cached = GetCachedIcoPath(entry);
        if (cached != null) return Task.FromResult(cached);

        var lazy = _inflight.GetOrAdd(entry.Name, _ => new LazyIconTask(() => DownloadIconCoreAsync(entry, ct)));
        return AwaitAndCleanupAsync(entry.Name, lazy);
    }

    private async Task<string> AwaitAndCleanupAsync(string name, LazyIconTask lazy)
    {
        try
        {
            return await lazy.Value;
        }
        finally
        {
            _inflight.TryRemove(new KeyValuePair<string, LazyIconTask>(name, lazy));
        }
    }

    private async Task<string> DownloadIconCoreAsync(IconEntry entry, CancellationToken ct)
    {
        var destPath = GetIconStorePath(entry);
        var lockObj = _fileLocks.GetOrAdd(destPath, _ => new SemaphoreSlim(1, 1));
        await lockObj.WaitAsync(ct);
        try
        {
            if (File.Exists(destPath) && new FileInfo(destPath).Length > 22)
                return destPath;

            var urls = BuildDownloadUrls(entry);
            foreach (var url in urls)
            {
                try
                {
                    using var resp = await _http.GetAsync(url, HttpCompletionOption.ResponseContentRead, ct);
                    if (!resp.IsSuccessStatusCode) continue;
                    var bytes = await resp.Content.ReadAsByteArrayAsync(ct);
                    if (bytes.Length < 22 || bytes[0] != 0 || bytes[1] != 0 || bytes[2] != 1 || bytes[3] != 0)
                        continue;

                    var tmpPath = destPath + "." + Guid.NewGuid().ToString("N") + ".tmp";
                    await File.WriteAllBytesAsync(tmpPath, bytes, ct);
                    File.Move(tmpPath, destPath, true);
                    return destPath;
                }
                catch (OperationCanceledException)
                {
                    throw;
                }
                catch
                {
                }
            }
        }
        finally
        {
            lockObj.Release();
        }

        throw new InvalidOperationException($"图标 {entry.Name} 下载失败");
    }

    private static List<string> BuildDownloadUrls(IconEntry entry)
    {
        string rawUrl = entry.UrlIcon;
        if (string.IsNullOrWhiteSpace(rawUrl))
            rawUrl = $"https://raw.githubusercontent.com/icon11-community/Folder-Ico/main/ico/{Uri.EscapeDataString(entry.SafeFileName)}.ico";

        string fileName = Path.GetFileName(rawUrl);
        var list = new List<string>
        {
            "https://gh-proxy.com/" + rawUrl,
            $"https://cdn.jsdelivr.net/gh/icon11-community/Folder-Ico@main/ico/{Uri.EscapeDataString(fileName)}",
            rawUrl
        };
        return list;
    }

    public async Task<PrefetchProgress> PrefetchAllAsync(
        IReadOnlyList<IconEntry> allIcons,
        IProgress<PrefetchProgress>? progress,
        CancellationToken ct)
    {
        var pending = allIcons.Where(i => !IsCached(i)).ToList();
        int total = pending.Count;
        int completed = 0;
        int failed = 0;
        long bytes = 0;
        using var semaphore = new SemaphoreSlim(8, 8);

        var tasks = pending.Select(async entry =>
        {
            await semaphore.WaitAsync(ct);
            try
            {
                await EnsureIconAsync(entry, ct);
                Interlocked.Increment(ref completed);
            }
            catch (OperationCanceledException)
            {
                throw;
            }
            catch
            {
                Interlocked.Increment(ref completed);
                Interlocked.Increment(ref failed);
            }
            finally
            {
                semaphore.Release();
                if (completed % 5 == 0 || completed == total)
                    progress?.Report(new PrefetchProgress(completed, total, failed, Interlocked.Read(ref bytes)));
            }
        }).ToList();

        try
        {
            await Task.WhenAll(tasks);
        }
        catch (OperationCanceledException)
        {
        }

        long sumBytes = 0;
        foreach (var f in Directory.EnumerateFiles(AppPaths.IconStoreDir, "*.ico"))
        {
            try { sumBytes += new FileInfo(f).Length; } catch { }
        }
        var result = new PrefetchProgress(completed, total, failed, sumBytes);
        progress?.Report(result);
        return result;
    }

    public CacheStats GetCacheStats()
    {
        int count = 0;
        long bytes = 0;
        if (Directory.Exists(AppPaths.IconStoreDir))
        {
            foreach (var f in Directory.EnumerateFiles(AppPaths.IconStoreDir, "*.ico"))
            {
                try { count++; bytes += new FileInfo(f).Length; } catch { }
            }
        }
        int thumbs = Directory.Exists(AppPaths.ThumbCacheDir)
            ? Directory.EnumerateFiles(AppPaths.ThumbCacheDir, "*.png").Count()
            : 0;
        return new CacheStats(count, bytes, thumbs);
    }

    public int ClearThumbnails()
    {
        int removed = 0;
        if (Directory.Exists(AppPaths.ThumbCacheDir))
        {
            foreach (var f in Directory.EnumerateFiles(AppPaths.ThumbCacheDir, "*.png"))
            {
                try { File.Delete(f); removed++; } catch { }
            }
        }
        lock (_lruLock) _bitmapLru.Clear();
        return removed;
    }

    public string GetThumbnailFilePath(IconEntry entry) =>
        Path.Combine(AppPaths.ThumbCacheDir, entry.SafeFileName + "_128.png");

    public async Task<string?> GetIconThumbnailPathAsync(IconEntry entry, CancellationToken ct = default)
    {
        string pngPath = GetThumbnailFilePath(entry);
        if (File.Exists(pngPath)) return pngPath;

        string? icoPath = GetCachedIcoPath(entry);
        if (icoPath == null)
        {
            try { icoPath = await EnsureIconAsync(entry, ct); }
            catch { return null; }
        }

        var gate = _fileLocks.GetOrAdd(pngPath, _ => new SemaphoreSlim(1, 1));
        await gate.WaitAsync(ct);
        try
        {
            if (File.Exists(pngPath)) return pngPath;
            await Task.Run(() => ConvertIcoToPng(icoPath, pngPath, 128), ct);
            return File.Exists(pngPath) ? pngPath : null;
        }
        finally
        {
            gate.Release();
        }
    }

    public static void ConvertIcoToPng(string icoPath, string pngPath, int size)
    {
        using var icon = new Icon(icoPath, size, size);
        using var bmp = new Bitmap(size, size, PixelFormat.Format32bppArgb);
        using (var g = Graphics.FromImage(bmp))
        {
            g.Clear(Color.Transparent);
            g.SmoothingMode = SmoothingMode.HighQuality;
            g.InterpolationMode = InterpolationMode.HighQualityBicubic;
            g.PixelOffsetMode = PixelOffsetMode.HighQuality;
            using var src = icon.ToBitmap();
            g.DrawImage(src, new Rectangle(0, 0, size, size));
        }
        bmp.Save(pngPath, ImageFormat.Png);
    }

    public async Task<BitmapImage?> GetBitmapForIconAsync(IconEntry entry, CancellationToken ct = default)
    {
        string pngPath = GetThumbnailFilePath(entry);
        var existing = GetLru(pngPath);
        if (existing != null) return existing;

        var path = await GetIconThumbnailPathAsync(entry, ct);
        if (path == null) return null;
        return await LoadBitmapFromPngAsync(path);
    }

    public async Task<BitmapImage?> LoadBitmapFromPngAsync(string pngPath)
    {
        var cached = GetLru(pngPath);
        if (cached != null) return cached;
        try
        {
            var bytes = await File.ReadAllBytesAsync(pngPath);
            return await CreateBitmapFromBytesAsync(bytes);
        }
        catch
        {
            return null;
        }
    }

    public static async Task<BitmapImage> CreateBitmapFromBytesAsync(byte[] bytes)
    {
        var ras = new Windows.Storage.Streams.InMemoryRandomAccessStream();
        using (var writer = new Windows.Storage.Streams.DataWriter(ras))
        {
            writer.WriteBytes(bytes);
            await writer.StoreAsync();
            writer.DetachStream();
        }
        ras.Seek(0);
        var bmp = new BitmapImage();
        await bmp.SetSourceAsync(ras);
        return bmp;
    }

    private BitmapImage? GetLru(string key)
    {
        lock (_lruLock)
        {
            if (_bitmapLru.TryGetValue(key, out var entry))
            {
                long t = ++_tick;
                _bitmapLru[key] = (entry.Image, t);
                return entry.Image;
            }
            return null;
        }
    }

    public void PutLru(string key, BitmapImage image)
    {
        lock (_lruLock)
        {
            _bitmapLru[key] = (image, ++_tick);
            if (_bitmapLru.Count > 1200)
            {
                var oldest = _bitmapLru.OrderBy(kv => kv.Value.LastTick).Take(300).Select(kv => kv.Key).ToList();
                foreach (var k in oldest) _bitmapLru.Remove(k);
            }
        }
    }


    public byte[] GetFolderShellIconBytesSync(string folderPath)
    {
        string cacheKey = folderPath + "|" + (Directory.Exists(folderPath) ? Directory.GetLastWriteTimeUtc(folderPath).Ticks : 0);
        if (_shellThumbCache.TryGetValue(cacheKey, out var cached) && cached.Length > 0) return cached;

        byte[] resultBytes = Array.Empty<byte>();
        try
        {
            var shinfo = new Win32Interop.SHFILEINFO();
            IntPtr ret = Win32Interop.SHGetFileInfo(folderPath, 0, ref shinfo, (uint)Marshal.SizeOf<Win32Interop.SHFILEINFO>(),
                Win32Interop.SHGFI_ICON | Win32Interop.SHGFI_LARGEICON);
            if (ret != IntPtr.Zero && shinfo.hIcon != IntPtr.Zero)
            {
                try
                {
                    using var icon = Icon.FromHandle(shinfo.hIcon);
                    using var src = icon.ToBitmap();
                    using var bmp = new Bitmap(96, 96, PixelFormat.Format32bppArgb);
                    using (var g = Graphics.FromImage(bmp))
                    {
                        g.Clear(Color.Transparent);
                        g.InterpolationMode = InterpolationMode.HighQualityBicubic;
                        int w = Math.Min(96, src.Width);
                        int h = Math.Min(96, src.Height);
                        g.DrawImage(src, new Rectangle((96 - w) / 2, (96 - h) / 2, w, h));
                    }
                    using var ms = new MemoryStream();
                    bmp.Save(ms, ImageFormat.Png);
                    resultBytes = ms.ToArray();
                }
                finally
                {
                    Win32Interop.DestroyIcon(shinfo.hIcon);
                }
            }
        }
        catch
        {
            resultBytes = Array.Empty<byte>();
        }

        if (resultBytes.Length > 0)
        {
            if (_shellThumbCache.Count > 800) _shellThumbCache.Clear();
            _shellThumbCache[cacheKey] = resultBytes;
        }
        return resultBytes;
    }

    public Task<byte[]> GetFolderShellIconBytesAsync(string folderPath)
    {
        string cacheKey = folderPath + "|" + (Directory.Exists(folderPath) ? Directory.GetLastWriteTimeUtc(folderPath).Ticks : 0);
        if (_shellThumbCache.TryGetValue(cacheKey, out var cached)) return Task.FromResult(cached);
        if (_shellThumbCache.Count > 600) _shellThumbCache.Clear();

        return Task.Run(() =>
        {
            byte[] resultBytes;
            try
            {
                var shinfo = new Win32Interop.SHFILEINFO();
                IntPtr ret = Win32Interop.SHGetFileInfo(folderPath, 0, ref shinfo, (uint)Marshal.SizeOf<Win32Interop.SHFILEINFO>(),
                    Win32Interop.SHGFI_ICON | Win32Interop.SHGFI_LARGEICON);
                if (ret == IntPtr.Zero || shinfo.hIcon == IntPtr.Zero) return Array.Empty<byte>();
                try
                {
                    using var icon = Icon.FromHandle(shinfo.hIcon);
                    using var src = icon.ToBitmap();
                    using var bmp = new Bitmap(96, 96, PixelFormat.Format32bppArgb);
                    using (var g = Graphics.FromImage(bmp))
                    {
                        g.Clear(Color.Transparent);
                        g.InterpolationMode = InterpolationMode.HighQualityBicubic;
                        int w = Math.Min(96, src.Width);
                        int h = Math.Min(96, src.Height);
                        g.DrawImage(src, new Rectangle((96 - w) / 2, (96 - h) / 2, w, h));
                    }
                    using var ms = new MemoryStream();
                    bmp.Save(ms, ImageFormat.Png);
                    resultBytes = ms.ToArray();
                }
                finally
                {
                    Win32Interop.DestroyIcon(shinfo.hIcon);
                }
            }
            catch
            {
                resultBytes = Array.Empty<byte>();
            }
            _shellThumbCache[cacheKey] = resultBytes;
            return resultBytes;
        });
    }
}
