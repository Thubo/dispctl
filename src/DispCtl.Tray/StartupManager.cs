using DispCtl.Core.Services;
using Microsoft.Win32;

namespace DispCtl.Tray;

/// <summary>
/// Manages the per-user Windows startup entry for dispctl-tray.exe under HKCU\...\Run.
/// </summary>
internal static class StartupManager
{
    private const string RunKeyPath = @"Software\Microsoft\Windows\CurrentVersion\Run";
    private const string ValueName = "dispctl-tray";
    private const string WingetPackagesMarker = @"\Microsoft\WinGet\Packages\";

    public static bool IsEnabled()
    {
        using var key = Registry.CurrentUser.OpenSubKey(RunKeyPath, writable: false);
        return key?.GetValue(ValueName) is string value && !string.IsNullOrWhiteSpace(value);
    }

    public static void SetEnabled(bool enabled, string? explicitConfigPath)
    {
        using var key = Registry.CurrentUser.CreateSubKey(RunKeyPath, writable: true)
            ?? throw new InvalidOperationException("Failed to open Windows startup registry key.");

        if (!enabled)
        {
            key.DeleteValue(ValueName, throwOnMissingValue: false);
            return;
        }

        string exePath = ResolveTrayExecutable();
        string command = ShortcutCreator.QuoteWin32Argument(exePath);
        if (!string.IsNullOrWhiteSpace(explicitConfigPath))
        {
            command += $" --config {ShortcutCreator.QuoteWin32Argument(Path.GetFullPath(explicitConfigPath))}";
        }

        key.SetValue(ValueName, command, RegistryValueKind.String);
    }

    private static string ResolveTrayExecutable()
    {
        string current = Environment.ProcessPath ?? Path.Combine(AppContext.BaseDirectory, "dispctl-tray.exe");
        string full = Path.GetFullPath(current);

        // Prefer the stable WinGet Links shim when installed via WinGet so startup survives upgrades.
        if (full.Contains(WingetPackagesMarker, StringComparison.OrdinalIgnoreCase))
        {
            string linkPath = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                "Microsoft",
                "WinGet",
                "Links",
                "dispctl-tray.exe");
            if (File.Exists(linkPath))
            {
                return linkPath;
            }
        }

        return full;
    }
}
