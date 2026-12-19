using System.Globalization;
using System.Text;
using DispCtl.Core.Interop;

namespace DispCtl.Core.Services;

/// <summary>
/// Generates Windows .lnk shortcuts targeting dispctlw.exe (preferred) or dispctl.exe.
/// </summary>
public static class ShortcutCreator
{
    private const string WingetPackagesMarker = @"\Microsoft\WinGet\Packages\";
    private static readonly char[] InvalidNameChars = Path.GetInvalidFileNameChars();

    /// <summary>
    /// When running from a WinGet package folder, returns the matching stable WinGet Links shim
    /// if it exists so shortcuts and startup entries survive <c>winget upgrade</c>.
    /// </summary>
    public static string ResolveStableExecutablePath(string exePath, string? wingetLinksDir = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(exePath);

        string full = Path.GetFullPath(exePath);
        if (full.Contains(WingetPackagesMarker, StringComparison.OrdinalIgnoreCase))
        {
            string linksDir = wingetLinksDir ?? Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                "Microsoft",
                "WinGet",
                "Links");

            string linked = Path.Combine(linksDir, Path.GetFileName(full));
            if (File.Exists(linked))
            {
                return linked;
            }
        }

        return full;
    }

    public static string ResolveTargetExecutable(string? exeDir = null, string? wingetLinksDir = null)
    {
        string dir = Path.GetFullPath(exeDir ?? AppContext.BaseDirectory);
        string launcherPath = Path.Combine(dir, "dispctlw.exe");
        string cliPath = Path.Combine(dir, "dispctl.exe");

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

        return File.Exists(launcherPath) ? launcherPath : cliPath;
    }

    /// <summary>
    /// Parses an icon specification such as "C:\Icons\game.ico", "shell32.dll,15",
    /// "shell32.dll,-16", or "%SystemRoot%\System32\imageres.dll,109".
    /// </summary>
    public static (string IconPath, int IconIndex) ParseIconSpec(string iconSpec)
    {
        ArgumentNullException.ThrowIfNull(iconSpec);
        DebugLogWriter.ValidateNoControlChars(iconSpec, nameof(iconSpec));

        string trimmed = iconSpec.Trim();
        if (trimmed.Length == 0)
        {
            throw new ArgumentException("Icon specification cannot be empty.", nameof(iconSpec));
        }

        string rawPath = trimmed;
        int iconIndex = 0;

        int commaIdx = trimmed.LastIndexOf(',');
        if (commaIdx >= 0)
        {
            rawPath = trimmed[..commaIdx].Trim();
            string rawIndex = trimmed[(commaIdx + 1)..].Trim();
            if (!int.TryParse(rawIndex, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out iconIndex))
            {
                throw new ArgumentException($"Invalid icon index '{rawIndex}' in '{iconSpec}'. Expected an integer.", nameof(iconSpec));
            }
        }

        if (rawPath.Length == 0)
        {
            throw new ArgumentException($"Icon path cannot be empty in '{iconSpec}'.", nameof(iconSpec));
        }

        string expanded = Environment.ExpandEnvironmentVariables(rawPath);
        string resolvedPath;
        if (Path.IsPathRooted(expanded) || expanded.Contains('\\') || expanded.Contains('/'))
        {
            resolvedPath = Path.GetFullPath(expanded);
        }
        else
        {
            string candidate = Path.GetFullPath(expanded);
            resolvedPath = File.Exists(candidate) ? candidate : expanded;
        }

        return (resolvedPath, iconIndex);
    }

    public static string CreateProfileShortcut(
        string profileName,
        string? outputDir = null,
        string? shortcutTitle = null,
        string? explicitConfigPath = null,
        string? exeDir = null,
        string? iconSpec = null)
    {
        DebugLogWriter.ValidateNoControlChars(profileName, nameof(profileName));
        if (string.IsNullOrWhiteSpace(profileName))
        {
            throw new ArgumentException("Profile name cannot be empty.", nameof(profileName));
        }

        string? iconPath = null;
        int iconIndex = 0;
        if (!string.IsNullOrWhiteSpace(iconSpec))
        {
            (iconPath, iconIndex) = ParseIconSpec(iconSpec);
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
            $"Switch displays to profile '{profileName}' using dispctl",
            iconPath,
            iconIndex);

        return shortcutPath;
    }

    /// <summary>
    /// Quotes a single argument according to Windows CommandLineToArgvW parsing rules.
    /// </summary>
    public static string QuoteWin32Argument(string value)
    {
        ArgumentNullException.ThrowIfNull(value);
        DebugLogWriter.ValidateNoControlChars(value, nameof(value));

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
        DebugLogWriter.ValidateNoControlChars(fileName, paramName);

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
}
