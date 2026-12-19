using System.Text.Json.Serialization;

namespace DispCtl.Core.Models;

/// <summary>
/// Root schema for profiles.json.
/// </summary>
public sealed class ProfileConfig
{
    public int Version { get; set; } = 1;

    /// <summary>
    /// Named monitor aliases mapping friendly keys (e.g. "primary", "oled") to hardware match criteria.
    /// </summary>
    public Dictionary<string, MonitorAlias> Monitors { get; set; } = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// Named display profiles (e.g. "my_config", "gaming").
    /// </summary>
    public Dictionary<string, DisplayProfile> Profiles { get; set; } = new(StringComparer.OrdinalIgnoreCase);
}

/// <summary>
/// Hardware and name criteria used to match a connected/detached monitor reliably.
/// </summary>
public sealed class MonitorAlias
{
    public string? Name { get; set; }
    public string? Edid { get; set; }
    public string? DevicePath { get; set; }
    public uint? ConnectorInstance { get; set; }
    public string? GdiDevice { get; set; }
}

/// <summary>
/// A named display configuration profile.
/// </summary>
public sealed class DisplayProfile
{
    /// <summary>
    /// What to do with currently active displays not listed in this profile: "disable" (default) or "keep".
    /// </summary>
    public string Unlisted { get; set; } = UnlistedBehaviors.Disable;

    public List<DisplayTargetConfig> Displays { get; set; } = [];
}

public static class UnlistedBehaviors
{
    public const string Disable = "disable";
    public const string Keep = "keep";
}

/// <summary>
/// Desired configuration for a single monitor within a profile.
/// </summary>
public sealed class DisplayTargetConfig
{
    /// <summary>
    /// Either a key in ProfileConfig.Monitors or a direct name/EDID/devicePath selector.
    /// </summary>
    public string Monitor { get; set; } = string.Empty;

    public uint? Width { get; set; }
    public uint? Height { get; set; }
    public double? RefreshHz { get; set; }
    public int? X { get; set; }
    public int? Y { get; set; }
    public bool? Primary { get; set; }

    /// <summary>
    /// Clockwise rotation in degrees: 0, 90, 180, or 270.
    /// </summary>
    public int? Rotation { get; set; }

    /// <summary>
    /// Optional per-monitor HDR state (true = on, false = off).
    /// </summary>
    public bool? Hdr { get; set; }

    /// <summary>
    /// Optional per-monitor Windows DPI scaling percentage (e.g. 100, 125, 150, 200).
    /// </summary>
    [JsonPropertyName("scale")]
    public int? ScalePercent { get; set; }
}
