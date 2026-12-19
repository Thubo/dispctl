namespace DispCtl.Core.Models;

/// <summary>
/// Resolved active display configuration ready to pass to IDisplayBackend.
/// </summary>
public sealed record PlannedDisplay
{
    public required DisplayInfo Display { get; init; }
    public required string Selector { get; init; }
    public required string MatchTier { get; init; }
    public required uint Width { get; init; }
    public required uint Height { get; init; }
    public required double RefreshHz { get; init; }
    public required int X { get; init; }
    public required int Y { get; init; }
    public required bool Primary { get; init; }
    public required int Rotation { get; init; }
    public bool? Hdr { get; init; }
    public int? ScalePercent { get; init; }

    /// <summary>
    /// True when the display was preserved because unlisted="keep" rather than explicitly listed.
    /// </summary>
    public bool KeptImplicitly { get; init; }
}

/// <summary>
/// Complete execution plan produced by ProfilePlanner for dry-run inspection and apply.
/// </summary>
public sealed record ApplyPlan
{
    public required string Description { get; init; }
    public required IReadOnlyList<PlannedDisplay> ActiveDisplays { get; init; }
    public required IReadOnlyList<DisplayInfo> DisabledDisplays { get; init; }
    public required IReadOnlyList<string> Warnings { get; init; }
    public string? BlockingError { get; init; }

    public bool IsBlocked => !string.IsNullOrEmpty(BlockingError);
}

/// <summary>
/// Result returned by IDisplayBackend.ApplyTopology.
/// </summary>
public sealed record BackendResult
{
    public required bool Success { get; init; }
    public required int Win32Error { get; init; }
    public required string Message { get; init; }
    public IReadOnlyList<string> Details { get; init; } = [];
}

/// <summary>
/// Result returned by CommandRunner.
/// </summary>
public sealed record CommandResult
{
    public required int ExitCode { get; init; }
    public required string Output { get; init; }
    public required string Error { get; init; }
    public string DebugLog { get; init; } = string.Empty;
}
