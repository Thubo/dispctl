using DispCtl.Core.Interop;
using DispCtl.Core.Services;

namespace DispCtl.Tray;

/// <summary>
/// Manages the per-user Start Menu shortcut (%APPDATA%\Microsoft\Windows\Start Menu\Programs\dispctl.lnk).
/// </summary>
internal static class StartMenuManager
{
    private const string ShortcutFileName = "dispctl.lnk";

    public static string GetShortcutPath(string? programsDir = null)
    {
        string dir = programsDir ?? Environment.GetFolderPath(Environment.SpecialFolder.Programs);
        return Path.Combine(dir, ShortcutFileName);
    }

    public static bool IsEnabled(string? programsDir = null) =>
        File.Exists(GetShortcutPath(programsDir));

    public static void SetEnabled(
        bool enabled,
        string? explicitConfigPath,
        string? programsDir = null,
        string? exePathOverride = null)
    {
        string shortcutPath = GetShortcutPath(programsDir);
        if (!enabled)
        {
            if (File.Exists(shortcutPath))
            {
                File.Delete(shortcutPath);
            }
            return;
        }

        string currentExe = exePathOverride ??
            Environment.ProcessPath ??
            Path.Combine(AppContext.BaseDirectory, "dispctl-tray.exe");
        string targetPath = ShortcutCreator.ResolveStableExecutablePath(currentExe);
        string workingDir = Path.GetDirectoryName(targetPath) ?? AppContext.BaseDirectory;
        string args = string.IsNullOrWhiteSpace(explicitConfigPath)
            ? string.Empty
            : $"--config {ShortcutCreator.QuoteWin32Argument(Path.GetFullPath(explicitConfigPath))}";
        string iconPath = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.System), "imageres.dll");

        ShellLinkNative.CreateShortcut(
            shortcutPath,
            targetPath,
            args,
            workingDir,
            "Launch dispctl display profile tray picker",
            iconPath,
            109);
    }
}
