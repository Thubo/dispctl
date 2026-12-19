using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using DispCtl.Core.Models;

namespace DispCtl.Core.Services;

/// <summary>
/// Resolves, reads, writes, and snapshots profiles.json.
/// </summary>
public static partial class ProfileStore
{
    public const string DefaultFileName = "profiles.json";
    public const long MaxConfigBytes = 1024 * 1024; // 1 MiB
    public const int SupportedVersion = 1;

    private static readonly UTF8Encoding Utf8NoBom = new(encoderShouldEmitUTF8Identifier: false);

    /// <summary>
    /// Resolution order: explicit --config > ./profiles.json next to executable (portable mode) > %APPDATA%\dispctl\profiles.json.
    /// </summary>
    public static string ResolveConfigPath(string? explicitPath = null, string? baseDir = null, string? appDataDir = null)
    {
        if (!string.IsNullOrWhiteSpace(explicitPath))
        {
            return Path.GetFullPath(explicitPath);
        }

        string exeDir = baseDir ?? AppContext.BaseDirectory;
        string portablePath = Path.Combine(exeDir, DefaultFileName);
        if (File.Exists(portablePath))
        {
            return portablePath;
        }

        string roaming = appDataDir ?? Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
        return Path.Combine(roaming, "dispctl", DefaultFileName);
    }

    public static ProfileConfig Load(string path)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);

        var fileInfo = new FileInfo(path);
        if (!fileInfo.Exists)
        {
            throw new FileNotFoundException($"Profile config not found at '{path}'. Run 'dispctl save <profile>' to create one.", path);
        }

        if (fileInfo.Length > MaxConfigBytes)
        {
            throw new InvalidDataException($"Profile config '{path}' exceeds the maximum supported size of {MaxConfigBytes} bytes.");
        }

        string json = File.ReadAllText(path, Utf8NoBom);
        ProfileConfig? config;
        try
        {
            config = JsonSerializer.Deserialize(json, DispCtlJsonContext.Default.ProfileConfig);
        }
        catch (JsonException ex)
        {
            throw new InvalidDataException($"Profile config '{path}' contains invalid JSON: {ex.Message}", ex);
        }

        if (config is null)
        {
            throw new InvalidDataException($"Profile config '{path}' is empty or invalid JSON.");
        }

        if (config.Version != SupportedVersion)
        {
            throw new InvalidDataException($"Unsupported profile config version {config.Version} in '{path}'. Expected version {SupportedVersion}.");
        }

        // Guard against null collections in hand-edited JSON and ensure case-insensitive dictionaries.
        config.Monitors = config.Monitors is null
            ? new Dictionary<string, MonitorAlias>(StringComparer.OrdinalIgnoreCase)
            : new Dictionary<string, MonitorAlias>(config.Monitors, StringComparer.OrdinalIgnoreCase);

        config.Profiles = config.Profiles is null
            ? new Dictionary<string, DisplayProfile>(StringComparer.OrdinalIgnoreCase)
            : new Dictionary<string, DisplayProfile>(config.Profiles, StringComparer.OrdinalIgnoreCase);

        foreach (var profile in config.Profiles.Values)
        {
            profile.Unlisted ??= UnlistedBehaviors.Disable;
            profile.Displays ??= [];
        }

        return config;
    }

    public static ProfileConfig LoadIfExists(string path) =>
        File.Exists(path) ? Load(path) : new ProfileConfig();

    public static void Save(string path, ProfileConfig config)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        ArgumentNullException.ThrowIfNull(config);

        string fullPath = Path.GetFullPath(path);
        string? dir = Path.GetDirectoryName(fullPath);
        if (!string.IsNullOrEmpty(dir))
        {
            Directory.CreateDirectory(dir);
        }

        string json = JsonSerializer.Serialize(config, DispCtlJsonContext.Default.ProfileConfig) + Environment.NewLine;
        string tempPath = $"{fullPath}.{Guid.NewGuid():N}.tmp";
        try
        {
            File.WriteAllText(tempPath, json, Utf8NoBom);
            File.Move(tempPath, fullPath, overwrite: true);
        }
        finally
        {
            if (File.Exists(tempPath))
            {
                try
                {
                    File.Delete(tempPath);
                }
                catch
                {
                    // Best-effort cleanup of temp file.
                }
            }
        }
    }

    /// <summary>
    /// Captures all currently active displays into the named profile and updates monitor aliases.
    /// </summary>
    public static ProfileConfig SaveSnapshot(string path, string profileName, IReadOnlyList<DisplayInfo> currentDisplays)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        ArgumentException.ThrowIfNullOrWhiteSpace(profileName);
        ArgumentNullException.ThrowIfNull(currentDisplays);

        var active = currentDisplays.Where(d => d.IsActive).ToList();
        if (active.Count == 0)
        {
            throw new InvalidOperationException("No active displays detected to snapshot.");
        }

        var config = LoadIfExists(path);
        var entries = new List<DisplayTargetConfig>();

        foreach (var disp in active.OrderByDescending(d => d.IsPrimary).ThenBy(d => d.PositionY).ThenBy(d => d.PositionX))
        {
            string aliasKey = FindOrCreateAlias(config, disp);
            entries.Add(new DisplayTargetConfig
            {
                Monitor = aliasKey,
                Width = disp.Width > 0 ? disp.Width : null,
                Height = disp.Height > 0 ? disp.Height : null,
                RefreshHz = disp.RefreshHz > 0 ? Math.Round(disp.RefreshHz) : null,
                X = disp.PositionX,
                Y = disp.PositionY,
                Primary = disp.IsPrimary,
                Rotation = disp.Rotation != 0 ? disp.Rotation : null,
                Hdr = disp.HdrSupported ? disp.HdrEnabled : null,
                ScalePercent = disp.ScalePercent
            });
        }

        config.Profiles[profileName] = new DisplayProfile
        {
            Unlisted = UnlistedBehaviors.Disable,
            Displays = entries
        };

        Save(path, config);
        return config;
    }

    private static string FindOrCreateAlias(ProfileConfig config, DisplayInfo disp)
    {
        foreach (var kv in config.Monitors)
        {
            if (!string.IsNullOrWhiteSpace(disp.DevicePath) &&
                string.Equals(kv.Value.DevicePath, disp.DevicePath, StringComparison.OrdinalIgnoreCase))
            {
                return kv.Key;
            }
        }

        string baseSlug = Slugify(disp.DisplayLabel);
        string candidate = baseSlug;
        int suffix = 2;
        while (config.Monitors.ContainsKey(candidate))
        {
            candidate = $"{baseSlug}-{suffix++}";
        }

        config.Monitors[candidate] = new MonitorAlias
        {
            Name = string.IsNullOrWhiteSpace(disp.FriendlyName) ? null : disp.FriendlyName,
            Edid = string.IsNullOrWhiteSpace(disp.Edid) ? null : disp.Edid,
            DevicePath = string.IsNullOrWhiteSpace(disp.DevicePath) ? null : disp.DevicePath,
            ConnectorInstance = disp.ConnectorInstance
        };

        return candidate;
    }

    private static string Slugify(string value)
    {
        string lower = value.Trim().ToLowerInvariant();
        string slug = NonSlugCharsRegex().Replace(lower, "-").Trim('-');
        return string.IsNullOrEmpty(slug) ? "monitor" : slug;
    }

    [GeneratedRegex("[^a-z0-9]+")]
    private static partial Regex NonSlugCharsRegex();
}
