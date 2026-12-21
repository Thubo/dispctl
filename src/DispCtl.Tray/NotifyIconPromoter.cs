using Microsoft.Win32;

namespace DispCtl.Tray;

internal enum NotifyIconPromoteResult
{
    NotFound,
    AlreadyConfigured,
    Promoted
}

/// <summary>
/// Promotes the dispctl-tray notification icon on Windows 11 when IsPromoted has not
/// been configured yet, while preserving any explicit user preference (0 or 1).
/// </summary>
internal static class NotifyIconPromoter
{
    private const string DefaultNotifyIconSettingsKeyPath = @"Control Panel\NotifyIconSettings";

    private static readonly Dictionary<string, Environment.SpecialFolder> s_knownFolderGuids =
        new(StringComparer.OrdinalIgnoreCase)
        {
            ["{6D809377-6AF0-444B-8957-A3773F02200E}"] = Environment.SpecialFolder.ProgramFiles,
            ["{7C5A40EF-A0FB-4BFC-874A-C0F2E0B9FA8E}"] = Environment.SpecialFolder.ProgramFilesX86,
            ["{F38BF404-1D43-42F2-9305-67DE0B28FC23}"] = Environment.SpecialFolder.Windows,
            ["{1AC14E77-02E7-4E5D-B744-2EB1AE5198B7}"] = Environment.SpecialFolder.System,
            ["{F1B32785-6FBA-4FCF-9D55-7B8E7F157091}"] = Environment.SpecialFolder.LocalApplicationData,
            ["{3EB685DB-65F9-4CF6-A03A-E3EF65729F3D}"] = Environment.SpecialFolder.ApplicationData,
            ["{5E6C858F-0E22-4760-9AFE-EA3317B67173}"] = Environment.SpecialFolder.UserProfile
        };

    internal static string ExpandKnownFolderPrefix(string storedPath, Func<string, string?>? resolveGuid = null)
    {
        if (storedPath.Length >= 40 &&
            storedPath[0] == '{' &&
            storedPath[37] == '}' &&
            storedPath[38] == '\\')
        {
            string guid = storedPath[..38];
            string relativePart = storedPath[39..];
            string? resolved = resolveGuid is not null
                ? resolveGuid(guid)
                : ResolveDefaultKnownFolder(guid);

            if (!string.IsNullOrWhiteSpace(resolved))
            {
                return Path.Combine(resolved, relativePart);
            }
        }

        return storedPath;
    }

    internal static bool PathsMatch(
        string? storedExecutablePath,
        string targetExecutablePath,
        Func<string, string?>? resolveGuid = null)
    {
        if (string.IsNullOrWhiteSpace(storedExecutablePath) || string.IsNullOrWhiteSpace(targetExecutablePath))
        {
            return false;
        }

        string expanded = ExpandKnownFolderPrefix(storedExecutablePath, resolveGuid);
        try
        {
            string normalizedStored = Path.GetFullPath(expanded);
            string normalizedTarget = Path.GetFullPath(targetExecutablePath);
            return string.Equals(normalizedStored, normalizedTarget, StringComparison.OrdinalIgnoreCase);
        }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException)
        {
            return false;
        }
    }

    internal static NotifyIconPromoteResult TryPromoteIfUnset(
        string targetExecutablePath,
        uint trayIconId,
        string registrySubKeyPath = DefaultNotifyIconSettingsKeyPath)
    {
        if (string.IsNullOrWhiteSpace(targetExecutablePath))
        {
            return NotifyIconPromoteResult.NotFound;
        }

        using var rootKey = Registry.CurrentUser.OpenSubKey(registrySubKeyPath, writable: false);
        if (rootKey is null)
        {
            return NotifyIconPromoteResult.NotFound;
        }

        bool foundAny = false;
        bool promotedAny = false;

        foreach (string subKeyName in rootKey.GetSubKeyNames())
        {
            bool shouldPromote = false;
            using (var subKey = rootKey.OpenSubKey(subKeyName, writable: false))
            {
                if (subKey is null)
                {
                    continue;
                }

                if (subKey.GetValue("ExecutablePath") is not string storedPath ||
                    !PathsMatch(storedPath, targetExecutablePath))
                {
                    continue;
                }

                object? uidObj = subKey.GetValue("UID");
                if (uidObj is int uidInt && uidInt != (int)trayIconId)
                {
                    continue;
                }

                foundAny = true;
                if (subKey.GetValue("IsPromoted") is not null)
                {
                    continue;
                }

                shouldPromote = true;
            }

            if (shouldPromote)
            {
                using var writableSubKey = rootKey.OpenSubKey(subKeyName, writable: true);
                if (writableSubKey is not null && writableSubKey.GetValue("IsPromoted") is null)
                {
                    writableSubKey.SetValue("IsPromoted", 1, RegistryValueKind.DWord);
                    promotedAny = true;
                }
            }
        }

        if (promotedAny)
        {
            return NotifyIconPromoteResult.Promoted;
        }

        return foundAny ? NotifyIconPromoteResult.AlreadyConfigured : NotifyIconPromoteResult.NotFound;
    }

    private static string? ResolveDefaultKnownFolder(string guid)
    {
        if (s_knownFolderGuids.TryGetValue(guid, out var specialFolder))
        {
            string path = Environment.GetFolderPath(specialFolder);
            return string.IsNullOrWhiteSpace(path) ? null : path;
        }

        return null;
    }
}
