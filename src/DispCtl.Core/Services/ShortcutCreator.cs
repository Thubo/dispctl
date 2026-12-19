using System.Text;
using DispCtl.Core.Interop;

namespace DispCtl.Core.Services;

/// <summary>
/// Generates Windows .lnk shortcuts targeting dispctlw.exe (preferred) or dispctl.exe.
/// </summary>
public static class ShortcutCreator
{
    private const string WingetPackagesMarker = @"\Microsoft\WinGet\Packages\";
    private static readonly char[] ControlChars = ['\0', '\r', '\n'];
    private static readonly char[] InvalidNameChars = Path.GetInvalidFileNameChars();

    public static string ResolveTargetExecutable(string? exeDir = null, string? wingetLinksDir = null)
    {
        string dir = Path.GetFullPath(exeDir ?? AppContext.BaseDirectory);

        // When installed via WinGet, prefer the stable %LOCALAPPDATA%\Microsoft\WinGet\Links symlink
        // so pinned taskbar shortcuts continue working after `winget upgrade`.
        if (dir.Contains(WingetPackagesMarker, StringComparison.OrdinalIgnoreCase))
        {
            string linksDir = wingetLinksDir ?? Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                "Microsoft",
                "WinGet",
                "Links");

            string linkedLauncher = Path.Combine(linksDir, "dispctlw.exe");
            if (File.Exists(linkedLauncher))
            {
                return linkedLauncher;
            }

            string linkedCli = Path.Combine(linksDir, "dispctl.exe");
            if (File.Exists(linkedCli))
            {
                return linkedCli;
            }
        }

        string launcherPath = Path.Combine(dir, "dispctlw.exe");
        string cliPath = Path.Combine(dir, "dispctl.exe");
        return File.Exists(launcherPath) ? launcherPath : cliPath;
    }

    public static string CreateProfileShortcut(
        string profileName,
        string? outputDir = null,
        string? shortcutTitle = null,
        string? explicitConfigPath = null,
        string? exeDir = null)
    {
        ValidateNoControlChars(profileName, nameof(profileName));
        if (string.IsNullOrWhiteSpace(profileName))
        {
            throw new ArgumentException("Profile name cannot be empty.", nameof(profileName));
        }

        string dir = Path.GetFullPath(exeDir ?? AppContext.BaseDirectory);
        string targetPath = ResolveTargetExecutable(dir);
        string workingDir = Path.GetDirectoryName(targetPath) ?? dir;

        string targetFolder = Path.GetFullPath(!string.IsNullOrWhiteSpace(outputDir)
            ? outputDir
            : Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory));

        string rawTitle = string.IsNullOrWhiteSpace(shortcutTitle) ? $"dispctl - {profileName}" : shortcutTitle.Trim();
        string fileName = rawTitle.EndsWith(".lnk", StringComparison.OrdinalIgnoreCase)
            ? rawTitle
            : $"{rawTitle}.lnk";

        ValidateShortcutFileName(fileName, nameof(shortcutTitle));

        string shortcutPath = Path.GetFullPath(Path.Combine(targetFolder, fileName));
        string? shortcutParent = Path.GetDirectoryName(shortcutPath);
        if (!string.Equals(shortcutParent?.TrimEnd(Path.DirectorySeparatorChar), targetFolder.TrimEnd(Path.DirectorySeparatorChar), StringComparison.OrdinalIgnoreCase))
        {
            throw new ArgumentException($"Shortcut name '{rawTitle}' resolves outside the target directory.", nameof(shortcutTitle));
        }

        string args = $"apply {QuoteWin32Argument(profileName)}";
        if (!string.IsNullOrWhiteSpace(explicitConfigPath))
        {
            args += $" --config {QuoteWin32Argument(Path.GetFullPath(explicitConfigPath))}";
        }

        ShellLinkNative.CreateShortcut(
            shortcutPath,
            targetPath,
            args,
            workingDir,
            $"Switch displays to profile '{profileName}' using dispctl");

        return shortcutPath;
    }

    /// <summary>
    /// Quotes a single argument according to Windows CommandLineToArgvW parsing rules.
    /// </summary>
    public static string QuoteWin32Argument(string value)
    {
        ArgumentNullException.ThrowIfNull(value);
        ValidateNoControlChars(value, nameof(value));

        if (value.Length > 0 && value.IndexOfAny([' ', '\t', '"']) == -1)
        {
            return value;
        }

        var sb = new StringBuilder(value.Length + 2);
        sb.Append('"');

        int backslashes = 0;
        foreach (char c in value)
        {
            if (c == '\\')
            {
                backslashes++;
            }
            else if (c == '"')
            {
                sb.Append('\\', backslashes * 2 + 1);
                sb.Append('"');
                backslashes = 0;
            }
            else
            {
                if (backslashes > 0)
                {
                    sb.Append('\\', backslashes);
                    backslashes = 0;
                }
                sb.Append(c);
            }
        }

        if (backslashes > 0)
        {
            sb.Append('\\', backslashes * 2);
        }

        sb.Append('"');
        return sb.ToString();
    }

    private static void ValidateShortcutFileName(string fileName, string paramName)
    {
        ValidateNoControlChars(fileName, paramName);

        if (Path.IsPathRooted(fileName) ||
            fileName.Contains('\\') ||
            fileName.Contains('/') ||
            fileName.Contains(':') ||
            fileName.Contains("..", StringComparison.Ordinal) ||
            fileName.IndexOfAny(InvalidNameChars) >= 0)
        {
            throw new ArgumentException($"Shortcut name '{fileName}' contains invalid filename characters or path segments.", paramName);
        }
    }

    private static void ValidateNoControlChars(string value, string paramName)
    {
        if (value.IndexOfAny(ControlChars) >= 0)
        {
            throw new ArgumentException($"Value for '{paramName}' cannot contain control characters (CR, LF, or NUL).", paramName);
        }
    }
}
