using System.Diagnostics;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Fold11Next.Helpers;

namespace Fold11Next.Services;

public sealed class FolderIconService
{
    private sealed class BackupMeta
    {
        public string FolderPath { get; set; } = string.Empty;
        public int OriginalFolderAttributes { get; set; }
        public bool HadDesktopIni { get; set; }
        public int OriginalDesktopIniAttributes { get; set; }
    }

    private static string GetBackupKey(string folderPath)
    {
        var full = Path.GetFullPath(folderPath).TrimEnd('\\').ToLowerInvariant();
        return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(full)))[..32];
    }

    private static string GetMetaPath(string folderPath) => Path.Combine(AppPaths.BackupDir, GetBackupKey(folderPath) + ".json");
    private static string GetIniBackupPath(string folderPath) => Path.Combine(AppPaths.BackupDir, GetBackupKey(folderPath) + ".ini");

    public void ApplyIcon(string folderPath, string icoPath)
    {
        if (!Directory.Exists(folderPath)) throw new DirectoryNotFoundException(I18nService.Text("FolderNotFound", folderPath));
        if (!File.Exists(icoPath)) throw new FileNotFoundException(I18nService.Text("IconFileNotFound"), icoPath);

        var folderAttr = File.GetAttributes(folderPath);
        CreateBackupIfNeeded(folderPath, folderAttr);

        string iniPath = Path.Combine(folderPath, "desktop.ini");
        if (File.Exists(iniPath))
        {
            try { File.SetAttributes(iniPath, FileAttributes.Normal); } catch { }
        }
        string newContent = BuildDesktopIniWithIcon(iniPath, icoPath);
        WriteDesktopIni(iniPath, newContent);

        File.SetAttributes(iniPath, FileAttributes.Hidden | FileAttributes.System | FileAttributes.Archive);
        try
        {
            File.SetAttributes(folderPath, File.GetAttributes(folderPath) | FileAttributes.ReadOnly);
        }
        catch
        {
        }

        Win32Interop.NotifyPathUpdated(folderPath);
    }

    public void ClearIcon(string folderPath)
    {
        if (!Directory.Exists(folderPath)) return;

        string metaPath = GetMetaPath(folderPath);
        string iniBackup = GetIniBackupPath(folderPath);
        string iniPath = Path.Combine(folderPath, "desktop.ini");

        if (File.Exists(metaPath))
        {
            var meta = JsonSerializer.Deserialize<BackupMeta>(File.ReadAllText(metaPath));
            if (File.Exists(iniPath)) File.SetAttributes(iniPath, FileAttributes.Normal);

            if (meta != null && meta.HadDesktopIni && File.Exists(iniBackup))
            {
                File.Copy(iniBackup, iniPath, true);
                File.SetAttributes(iniPath, (FileAttributes)meta.OriginalDesktopIniAttributes | FileAttributes.Hidden);
            }
            else if (File.Exists(iniPath))
            {
                File.Delete(iniPath);
            }

            if (meta != null)
                File.SetAttributes(folderPath, (FileAttributes)meta.OriginalFolderAttributes);

            File.Delete(metaPath);
            if (File.Exists(iniBackup)) File.Delete(iniBackup);
        }
        else if (File.Exists(iniPath))
        {
            var lines = ReadAllLinesSafe(iniPath);
            var cleaned = lines.Where(l =>
            {
                var t = l.TrimStart();
                return !t.StartsWith("IconResource", StringComparison.OrdinalIgnoreCase) &&
                       !t.StartsWith("IconFile", StringComparison.OrdinalIgnoreCase) &&
                       !t.StartsWith("IconIndex", StringComparison.OrdinalIgnoreCase);
            }).ToList();

            bool hasContent = cleaned.Any(l =>
            {
                var t = l.Trim();
                return t.Length > 0 && !t.StartsWith(';') && !t.StartsWith('[');
            });

            File.SetAttributes(iniPath, FileAttributes.Normal);
            if (!hasContent)
            {
                File.Delete(iniPath);
                var attr = File.GetAttributes(folderPath);
                File.SetAttributes(folderPath, attr & ~FileAttributes.ReadOnly);
            }
            else
            {
                WriteDesktopIni(iniPath, string.Join("\r\n", cleaned) + "\r\n");
                File.SetAttributes(iniPath, FileAttributes.Hidden | FileAttributes.System | FileAttributes.Archive);
            }
        }

        Win32Interop.NotifyPathUpdated(folderPath);
    }

    private void CreateBackupIfNeeded(string folderPath, FileAttributes currentAttr)
    {
        string metaPath = GetMetaPath(folderPath);
        if (File.Exists(metaPath)) return;

        string iniPath = Path.Combine(folderPath, "desktop.ini");
        bool hasIni = File.Exists(iniPath);
        int iniAttr = 0;
        if (hasIni)
        {
            iniAttr = (int)File.GetAttributes(iniPath);
            string bak = GetIniBackupPath(folderPath);
            if (File.Exists(bak)) { try { File.SetAttributes(bak, FileAttributes.Normal); } catch { } }
            File.Copy(iniPath, bak, true);
        }

        var meta = new BackupMeta
        {
            FolderPath = folderPath,
            OriginalFolderAttributes = (int)currentAttr,
            HadDesktopIni = hasIni,
            OriginalDesktopIniAttributes = iniAttr
        };
        File.WriteAllText(metaPath, JsonSerializer.Serialize(meta, new JsonSerializerOptions { WriteIndented = true }));
    }

    private static string BuildDesktopIniWithIcon(string iniPath, string icoPath)
    {
        var lines = File.Exists(iniPath) ? ReadAllLinesSafe(iniPath).ToList() : new List<string>();
        var result = new List<string>();
        bool sectionFound = false;
        bool inserted = false;
        bool hasSectionHeader = lines.Any(l => l.Trim().StartsWith('['));

        if (!hasSectionHeader)
        {
            result.Add("[.ShellClassInfo]");
            result.Add("IconResource=" + icoPath + ",0");
            sectionFound = true;
            inserted = true;
        }

        foreach (var line in lines)
        {
            var trimmed = line.TrimStart();
            if (trimmed.StartsWith("IconResource", StringComparison.OrdinalIgnoreCase) ||
                trimmed.StartsWith("IconFile", StringComparison.OrdinalIgnoreCase) ||
                trimmed.StartsWith("IconIndex", StringComparison.OrdinalIgnoreCase))
                continue;

            if (trimmed.StartsWith("[", StringComparison.Ordinal))
            {
                if (!inserted && sectionFound)
                {
                    result.Insert(result.FindIndex(l => l.TrimStart().StartsWith("[.ShellClassInfo]", StringComparison.OrdinalIgnoreCase)) + 1,
                        "IconResource=" + icoPath + ",0");
                    inserted = true;
                }
                if (trimmed.StartsWith("[.ShellClassInfo]", StringComparison.OrdinalIgnoreCase))
                    sectionFound = true;
            }

            result.Add(line);
        }

        if (!sectionFound)
        {
            result.Add("[.ShellClassInfo]");
            result.Add("IconResource=" + icoPath + ",0");
        }
        else if (!inserted)
        {
            int idx = result.FindIndex(l => l.TrimStart().StartsWith("[.ShellClassInfo]", StringComparison.OrdinalIgnoreCase));
            result.Insert(idx >= 0 ? idx + 1 : result.Count, "IconResource=" + icoPath + ",0");
        }

        if (!result.Any(l => l.Contains("Fold11Next")))
            result.Add("; Managed by Fold11Next");

        return string.Join("\r\n", result) + "\r\n";
    }

    private static void WriteDesktopIni(string iniPath, string content)
    {
        var enc = Encoding.Unicode;
        var preamble = enc.GetPreamble();
        var body = enc.GetBytes(content);
        var all = new byte[preamble.Length + body.Length];
        Buffer.BlockCopy(preamble, 0, all, 0, preamble.Length);
        Buffer.BlockCopy(body, 0, all, preamble.Length, body.Length);
        File.WriteAllBytes(iniPath, all);
    }

    private static List<string> ReadAllLinesSafe(string path)
    {
        try
        {
            using var fs = File.Open(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            if (fs.Length >= 2)
            {
                int b0 = fs.ReadByte(), b1 = fs.ReadByte();
                fs.Position = 0;
                Encoding enc = Encoding.Default;
                if (b0 == 0xFF && b1 == 0xFE) enc = Encoding.Unicode;
                else if (b0 == 0xFE && b1 == 0xFF) enc = Encoding.BigEndianUnicode;
                else if (b0 == 0xEF && b1 == 0xBB) enc = Encoding.UTF8;
                using var sr = new StreamReader(fs, enc, true);
                var list = new List<string>();
                while (sr.ReadLine() is { } line) list.Add(line);
                return list;
            }
        }
        catch
        {
        }
        return new List<string>();
    }

    public string? ReadCustomIconPath(string folderPath)
    {
        string iniPath = Path.Combine(folderPath, "desktop.ini");
        if (!File.Exists(iniPath)) return null;
        string? iconFile = null;
        foreach (var line in ReadAllLinesSafe(iniPath))
        {
            var t = line.Trim();
            if (t.StartsWith("IconResource=", StringComparison.OrdinalIgnoreCase))
            {
                var val = t[13..].Trim().Trim('"');
                int comma = val.LastIndexOf(',');
                string pathPart = comma > 0 ? val[..comma] : val;
                pathPart = Environment.ExpandEnvironmentVariables(pathPart.Trim('"'));
                if (File.Exists(pathPart)) return pathPart;
                return pathPart;
            }
            if (t.StartsWith("IconFile=", StringComparison.OrdinalIgnoreCase))
            {
                iconFile = Environment.ExpandEnvironmentVariables(t[9..].Trim().Trim('"'));
            }
        }
        return iconFile != null && File.Exists(iconFile) ? iconFile : null;
    }

    private int _explorerRefreshPending;

    /// <summary>
    /// 合并短时间内的多次图标刷新请求，避免重复启动 ie4uinit。
    /// </summary>
    public void ScheduleExplorerRefresh()
    {
        if (Interlocked.Exchange(ref _explorerRefreshPending, 1) == 1) return;
        _ = Task.Run(async () =>
        {
            await Task.Delay(400);
            Interlocked.Exchange(ref _explorerRefreshPending, 0);
            RefreshExplorerIcons();
        });
    }

    public void RefreshExplorerIcons()
    {
        try
        {
            Win32Interop.SHChangeNotify(Win32Interop.SHCNE_ASSOCCHANGED, Win32Interop.SHCNF_FLUSH, IntPtr.Zero, IntPtr.Zero);
        }
        catch
        {
        }

        try
        {
            var psi = new ProcessStartInfo
            {
                FileName = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.System), "ie4uinit.exe"),
                Arguments = "-show",
                CreateNoWindow = true,
                UseShellExecute = false
            };
            Process.Start(psi);
        }
        catch
        {
        }
    }

    public bool HasOriginalBackup(string folderPath) => File.Exists(GetMetaPath(folderPath));
}
