using System.Collections.Concurrent;

namespace Fold11Next.Services;

public sealed class FolderWatcherService : IDisposable
{
    private readonly Dictionary<string, FileSystemWatcher> _watchers = new(StringComparer.OrdinalIgnoreCase);
    private readonly ConcurrentDictionary<string, DateTime> _pending = new(StringComparer.OrdinalIgnoreCase);
    private readonly Timer _timer;
    private bool _skipHiddenSystem = true;

    public event Action<IReadOnlyList<string>>? OnFoldersDetected;

    public FolderWatcherService()
    {
        _timer = new Timer(FlushPending, null, TimeSpan.FromSeconds(2), TimeSpan.FromSeconds(1));
    }

    public void Configure(bool enabled, IEnumerable<string> folders, bool skipHiddenSystem)
    {
        _skipHiddenSystem = skipHiddenSystem;
        DisposeWatchers();
        _pending.Clear();
        if (!enabled) return;

        foreach (var dir in folders.Distinct(StringComparer.OrdinalIgnoreCase))
        {
            if (string.IsNullOrWhiteSpace(dir) || !Directory.Exists(dir)) continue;
            try
            {
                var watcher = new FileSystemWatcher(dir)
                {
                    IncludeSubdirectories = false,
                    NotifyFilter = NotifyFilters.FileName | NotifyFilters.DirectoryName,
                    EnableRaisingEvents = false
                };
                watcher.Created += OnFsEvent;
                watcher.Renamed += OnRenamedEvent;
                watcher.EnableRaisingEvents = true;
                _watchers[dir] = watcher;
            }
            catch
            {
            }
        }
    }

    private void OnFsEvent(object sender, FileSystemEventArgs e)
    {
        if (ShouldProcess(e.FullPath)) _pending[e.FullPath] = DateTime.UtcNow;
    }

    private void OnRenamedEvent(object sender, RenamedEventArgs e)
    {
        if (ShouldProcess(e.OldFullPath)) _pending.TryRemove(e.OldFullPath, out _);
        if (ShouldProcess(e.FullPath)) _pending[e.FullPath] = DateTime.UtcNow;
    }

    private bool ShouldProcess(string path)
    {
        try
        {
            if (!Directory.Exists(path)) return false;
            var attr = File.GetAttributes(path);
            if ((attr & FileAttributes.ReparsePoint) != 0) return false;
            if (_skipHiddenSystem && (attr & (FileAttributes.Hidden | FileAttributes.System)) != 0) return false;
            return true;
        }
        catch
        {
            return false;
        }
    }

    private void FlushPending(object? state)
    {
        if (_pending.IsEmpty) return;
        var cutoff = DateTime.UtcNow.AddSeconds(-2.5);
        var ready = new List<string>();
        foreach (var kv in _pending)
        {
            if (kv.Value <= cutoff && _pending.TryRemove(kv.Key, out _))
            {
                if (Directory.Exists(kv.Key)) ready.Add(kv.Key);
            }
        }
        if (ready.Count > 0) OnFoldersDetected?.Invoke(ready);
    }

    private void DisposeWatchers()
    {
        foreach (var w in _watchers.Values)
        {
            try { w.EnableRaisingEvents = false; w.Dispose(); } catch { }
        }
        _watchers.Clear();
    }

    public void Dispose()
    {
        _timer.Dispose();
        DisposeWatchers();
    }
}
