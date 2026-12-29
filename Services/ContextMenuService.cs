using Microsoft.Win32;

namespace Fold11Next.Services;

public sealed class ContextMenuService
{
    private const string MenuBaseKey = @"Software\Classes\Directory\shell";

    public static string GetAppExePath()
    {
        var processPath = Environment.ProcessPath;
        if (!string.IsNullOrWhiteSpace(processPath) &&
            processPath.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) &&
            !processPath.EndsWith("dotnet.exe", StringComparison.OrdinalIgnoreCase))
        {
            return processPath;
        }
        return Path.Combine(AppContext.BaseDirectory, "Fold11Next.exe");
    }

    public bool IsEnabled()
    {
        using var key = Registry.CurrentUser.OpenSubKey(Path.Combine(MenuBaseKey, "Fold11Next.Match"));
        return key != null;
    }

    public void SetEnabled(bool enable)
    {
        if (!enable)
        {
            foreach (var sub in new[] { "Fold11Next.Match", "Fold11Next.Pick", "Fold11Next.Reset" })
            {
                try { Registry.CurrentUser.DeleteSubKeyTree(Path.Combine(MenuBaseKey, sub), false); } catch { }
            }
            return;
        }

        string exe = GetAppExePath();
        WriteMenuItem("Fold11Next.Match", I18nService.Text("ContextMenuMatch"), exe, "--match");
        WriteMenuItem("Fold11Next.Pick", I18nService.Text("ContextMenuPick"), exe, "--pick");
        WriteMenuItem("Fold11Next.Reset", I18nService.Text("ContextMenuReset"), exe, "--reset");
    }

    private static void WriteMenuItem(string subKey, string label, string exe, string verb)
    {
        using var key = Registry.CurrentUser.CreateSubKey(Path.Combine(MenuBaseKey, subKey));
        key.SetValue("MUIVerb", label);
        key.SetValue("Icon", $"\"{exe}\",0");
        using var cmd = key.CreateSubKey("command");
        cmd.SetValue("", $"\"{exe}\" {verb} \"%1\"");
    }
}
