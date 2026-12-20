namespace DispCtl.Core.Models;

/// <summary>
/// Full privacy-safe diagnostic snapshot suitable for GitHub issues and troubleshooting.
/// </summary>
public sealed class DiagnosticReport
{
    public required string ToolVersion { get; init; }
    public required string GeneratedAtUtc { get; init; }
    public required EnvironmentDiagnostics Environment { get; init; }
    public required IReadOnlyList<DisplayInfo> Displays { get; init; }
    public BackendDiagnostics? Backend { get; init; }
    public required ConfigDiagnostics Config { get; init; }
    public string? RecentLogPath { get; init; }
    public string? RecentLogTail { get; init; }
}

public sealed class EnvironmentDiagnostics
{
    public required string OsDescription { get; init; }
    public required string OsVersion { get; init; }
    public required string OsArchitecture { get; init; }
    public required string ProcessArchitecture { get; init; }
    public required string FrameworkDescription { get; init; }
    public required string ProcessName { get; init; }
}

public sealed class ConfigDiagnostics
{
    public required string ResolvedPath { get; init; }
    public required bool Exists { get; init; }
    public string? LoadError { get; init; }
    public int MonitorCount { get; init; }
    public int ProfileCount { get; init; }
    public string? ActiveMatchingProfile { get; init; }
    public ProfileConfig? LoadedConfig { get; init; }
}

public sealed class BackendDiagnostics
{
    public required int TotalRawPaths { get; init; }
    public required int TotalRawModes { get; init; }
    public required IReadOnlyList<RawCcdPathInfo> RawPaths { get; init; }
    public required IReadOnlyList<RawCcdModeInfo> RawModes { get; init; }
    public required IReadOnlyList<DisplayProbeInfo> Probes { get; init; }
    public IReadOnlyList<DxgiOutputDiagnostic> DxgiOutputs { get; init; } = [];
}

public sealed class DxgiOutputDiagnostic
{
    public required string AdapterDescription { get; init; }
    public uint AdapterLowPart { get; init; }
    public int AdapterHighPart { get; init; }
    public required string DeviceName { get; init; }
    public bool AttachedToDesktop { get; init; }
    public int Left { get; init; }
    public int Top { get; init; }
    public int Width { get; init; }
    public int Height { get; init; }
    public int ModeCountRgba { get; init; }
    public int QueryHr { get; init; }
}

public sealed class RawCcdPathInfo
{
    public int Index { get; init; }
    public uint AdapterLowPart { get; init; }
    public int AdapterHighPart { get; init; }
    public uint SourceId { get; init; }
    public uint TargetId { get; init; }
    public uint Flags { get; init; }
    public bool IsActive { get; init; }
    public bool TargetAvailable { get; init; }
    public uint SourceModeIdx { get; init; }
    public uint TargetModeIdx { get; init; }
    public uint SourceStatusFlags { get; init; }
    public uint TargetStatusFlags { get; init; }
    public uint OutputTechnology { get; init; }
    public uint Rotation { get; init; }
    public uint Scaling { get; init; }
    public uint RefreshNumerator { get; init; }
    public uint RefreshDenominator { get; init; }
    public uint ScanLineOrdering { get; init; }
}

public sealed class RawCcdModeInfo
{
    public int Index { get; init; }
    public uint InfoType { get; init; }
    public uint Id { get; init; }
    public uint AdapterLowPart { get; init; }
    public int AdapterHighPart { get; init; }
    public uint? Width { get; init; }
    public uint? Height { get; init; }
    public int? PositionX { get; init; }
    public int? PositionY { get; init; }
    public uint? PixelFormat { get; init; }
    public uint? ActiveWidth { get; init; }
    public uint? ActiveHeight { get; init; }
    public uint? VSyncNumerator { get; init; }
    public uint? VSyncDenominator { get; init; }
    public uint? ScanLineOrdering { get; init; }
}

public sealed class DisplayProbeInfo
{
    public uint TargetId { get; init; }
    public uint SourceId { get; init; }
    public required string DisplayLabel { get; init; }
    public required string GdiDeviceName { get; init; }
    public bool IsActive { get; init; }
    public int? HdrQueryRc { get; init; }
    public uint? HdrRawValue { get; init; }
    public uint? HdrBitsPerColorChannel { get; init; }
    public int? DpiQueryRc { get; init; }
    public int? DpiMinRel { get; init; }
    public int? DpiCurRel { get; init; }
    public int? DpiMaxRel { get; init; }
    public int? ResolvedScalePercent { get; init; }
    public int? DxgiModeCount { get; init; }
    public int? DxgiQueryHr { get; init; }
    public required IReadOnlyList<string> SupportedGdiModes { get; init; }
}
