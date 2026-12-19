using System.Text.Json.Serialization;

namespace DispCtl.Core.Models;

/// <summary>
/// Represents a physical or virtual display target reported by Windows CCD.
/// </summary>
public sealed record DisplayInfo
{
    public uint AdapterLowPart { get; init; }
    public int AdapterHighPart { get; init; }
    public uint SourceId { get; init; }
    public uint TargetId { get; init; }

    public string GdiDeviceName { get; init; } = string.Empty;
    public string FriendlyName { get; init; } = string.Empty;
    public string Edid { get; init; } = string.Empty;
    public string DevicePath { get; init; } = string.Empty;
    public string AdapterPath { get; init; } = string.Empty;
    public uint ConnectorInstance { get; init; }
    public uint OutputTechnology { get; init; }

    public bool IsActive { get; init; }
    public bool IsPrimary { get; init; }
    public uint Width { get; init; }
    public uint Height { get; init; }
    public int PositionX { get; init; }
    public int PositionY { get; init; }

    public uint RefreshNumerator { get; init; }
    public uint RefreshDenominator { get; init; }

    [JsonPropertyName("refreshHz")]
    public double RefreshHz => RefreshDenominator > 0
        ? Math.Round((double)RefreshNumerator / RefreshDenominator, 3)
        : 0.0;

    /// <summary>
    /// Clockwise rotation in degrees: 0, 90, 180, or 270.
    /// </summary>
    public int Rotation { get; init; }

    /// <summary>
    /// True when the active display reports Windows Advanced Color (HDR) support.
    /// </summary>
    public bool HdrSupported { get; init; }

    /// <summary>
    /// Current HDR state for active displays that support it; null otherwise.
    /// </summary>
    public bool? HdrEnabled { get; init; }

    /// <summary>
    /// Current Windows DPI scaling percentage (e.g. 100, 125, 150) for active displays.
    /// </summary>
    public int? ScalePercent { get; init; }

    /// <summary>
    /// Best-effort heuristic indicating a virtual/indirect display driver.
    /// </summary>
    public bool IsVirtual { get; init; }

    /// <summary>
    /// Unique identifier for this display target within the current Windows session.
    /// </summary>
    [JsonIgnore]
    public DisplayTargetKey TargetKey => new(AdapterLowPart, AdapterHighPart, TargetId);

    /// <summary>
    /// Display name suitable for CLI tables and logs.
    /// </summary>
    [JsonIgnore]
    public string DisplayLabel =>
        !string.IsNullOrWhiteSpace(FriendlyName) ? FriendlyName :
        !string.IsNullOrWhiteSpace(GdiDeviceName) ? GdiDeviceName :
        $"Target {TargetId}";
}

/// <summary>
/// Stable session-scoped identity for a display target (adapter LUID + target ID).
/// </summary>
public readonly record struct DisplayTargetKey(uint AdapterLowPart, int AdapterHighPart, uint TargetId);
