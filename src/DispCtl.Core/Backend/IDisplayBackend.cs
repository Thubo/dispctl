using DispCtl.Core.Models;

namespace DispCtl.Core.Backend;

/// <summary>
/// Abstraction over Windows display APIs so planning and CLI logic are fully unit-testable.
/// </summary>
public interface IDisplayBackend
{
    /// <summary>
    /// Returns all currently attached and detached available display targets.
    /// </summary>
    IReadOnlyList<DisplayInfo> QueryDisplays();

    /// <summary>
    /// Validates (when dryRun=true) or atomically applies the supplied active display topology.
    /// Any connected displays omitted from activeDisplays are disabled.
    /// </summary>
    BackendResult ApplyTopology(IReadOnlyList<PlannedDisplay> activeDisplays, bool dryRun);
}

/// <summary>
/// Optional capability interface for backends that expose raw diagnostic snapshots and debug tracing.
/// </summary>
public interface IDiagnosticDisplayBackend
{
    BackendDiagnostics QueryDiagnostics();
    Action<string>? DebugSink { get; set; }
}
