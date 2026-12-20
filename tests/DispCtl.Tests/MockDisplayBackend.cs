using DispCtl.Core.Backend;
using DispCtl.Core.Models;

namespace DispCtl.Tests;

internal sealed class MockDisplayBackend(IReadOnlyList<DisplayInfo> displays) : IDisplayBackend, IDiagnosticDisplayBackend
{
    public Action<string>? DebugSink { get; set; }
    public List<DisplayInfo> Displays { get; set; } = displays.ToList();
    public List<(IReadOnlyList<PlannedDisplay> Active, bool DryRun)> Calls { get; } = [];
    public BackendResult NextResult { get; set; } = new()
    {
        Success = true,
        Win32Error = 0,
        Message = "Mock apply succeeded."
    };

    public IReadOnlyList<DisplayInfo> QueryDisplays()
    {
        DebugSink?.Invoke($"MockQueryDisplays returned {Displays.Count} display(s).");
        return Displays;
    }

    public BackendResult ApplyTopology(IReadOnlyList<PlannedDisplay> activeDisplays, bool dryRun)
    {
        DebugSink?.Invoke($"MockApplyTopology active={activeDisplays.Count} dryRun={dryRun}");
        Calls.Add((activeDisplays.ToList(), dryRun));
        return NextResult;
    }

    public BackendDiagnostics QueryDiagnostics()
    {
        var rawPaths = Displays.Select((d, i) => new RawCcdPathInfo
        {
            Index = i,
            AdapterLowPart = d.AdapterLowPart,
            AdapterHighPart = d.AdapterHighPart,
            SourceId = d.SourceId,
            TargetId = d.TargetId,
            Flags = d.IsActive ? 1u : 0u,
            IsActive = d.IsActive,
            TargetAvailable = true,
            SourceModeIdx = d.IsActive ? (uint)i : uint.MaxValue,
            TargetModeIdx = uint.MaxValue,
            OutputTechnology = d.OutputTechnology,
            Rotation = 1,
            Scaling = 1,
            RefreshNumerator = d.RefreshNumerator,
            RefreshDenominator = d.RefreshDenominator,
            ScanLineOrdering = 1
        }).ToList();

        var rawModes = Displays.Where(d => d.IsActive).Select((d, i) => new RawCcdModeInfo
        {
            Index = i,
            InfoType = 1,
            Id = d.SourceId,
            AdapterLowPart = d.AdapterLowPart,
            AdapterHighPart = d.AdapterHighPart,
            Width = d.Width,
            Height = d.Height,
            PositionX = d.PositionX,
            PositionY = d.PositionY,
            PixelFormat = 4
        }).ToList();

        var dxgiOutputs = Displays.Where(d => d.IsActive).Select(d => new DxgiOutputDiagnostic
        {
            AdapterDescription = "Mock GPU",
            AdapterLowPart = d.AdapterLowPart,
            AdapterHighPart = d.AdapterHighPart,
            DeviceName = d.GdiDeviceName,
            AttachedToDesktop = true,
            Left = d.PositionX,
            Top = d.PositionY,
            Width = (int)d.Width,
            Height = (int)d.Height,
            ModeCountRgba = 24,
            QueryHr = 0
        }).ToList();

        var probes = Displays.Select(d => new DisplayProbeInfo
        {
            TargetId = d.TargetId,
            SourceId = d.SourceId,
            DisplayLabel = d.DisplayLabel,
            GdiDeviceName = d.GdiDeviceName,
            IsActive = d.IsActive,
            HdrQueryRc = 0,
            HdrRawValue = d.HdrSupported ? (d.HdrEnabled == true ? 3u : 1u) : 0u,
            HdrBitsPerColorChannel = d.HdrSupported ? 10u : 8u,
            DpiQueryRc = 0,
            DpiMinRel = 0,
            DpiCurRel = 0,
            DpiMaxRel = 4,
            ResolvedScalePercent = d.ScalePercent ?? 100,
            DxgiModeCount = d.IsActive ? 24 : null,
            DxgiQueryHr = d.IsActive ? 0 : null,
            SupportedGdiModes = d.IsActive ? [$"{d.Width}x{d.Height} @ 60, 120 Hz"] : []
        }).ToList();

        return new BackendDiagnostics
        {
            TotalRawPaths = rawPaths.Count,
            TotalRawModes = rawModes.Count,
            RawPaths = rawPaths,
            RawModes = rawModes,
            Probes = probes,
            DxgiOutputs = dxgiOutputs
        };
    }

    public static DisplayInfo PrimaryMonitor(
        bool active = true,
        bool primary = true,
        uint hz = 144,
        int x = 0,
        int y = 0,
        string gdi = @"\\.\DISPLAY1") => new()
    {
        AdapterLowPart = 100,
        AdapterHighPart = 0,
        SourceId = 0,
        TargetId = 101,
        GdiDeviceName = gdi,
        FriendlyName = "ACME-27Q",
        Edid = "AAA1:1001",
        DevicePath = @"\\?\DISPLAY#AAA1001#0&00000000&0&UID101#{e6f07b5f-ee97-4a90-b076-33f57bf4eaa7}",
        ConnectorInstance = 0,
        OutputTechnology = 10,
        IsActive = active,
        IsPrimary = active && primary,
        Width = active ? 2560u : 0u,
        Height = active ? 1440u : 0u,
        PositionX = active ? x : 0,
        PositionY = active ? y : 0,
        RefreshNumerator = active ? hz * 1000 - 20 : 0,
        RefreshDenominator = active ? 1000u : 0u
    };

    public static DisplayInfo SecondaryMonitor(
        bool active = true,
        bool primary = false,
        uint hz = 60,
        int x = 2560,
        int y = 0,
        string gdi = @"\\.\DISPLAY2") => new()
    {
        AdapterLowPart = 100,
        AdapterHighPart = 0,
        SourceId = 1,
        TargetId = 102,
        GdiDeviceName = gdi,
        FriendlyName = "BETA-24F",
        Edid = "BBB2:2002",
        DevicePath = @"\\?\DISPLAY#BBB2002#0&00000000&0&UID102#{e6f07b5f-ee97-4a90-b076-33f57bf4eaa7}",
        ConnectorInstance = 1,
        OutputTechnology = 10,
        IsActive = active,
        IsPrimary = active && primary,
        Width = active ? 1920u : 0u,
        Height = active ? 1080u : 0u,
        PositionX = active ? x : 0,
        PositionY = active ? y : 0,
        RefreshNumerator = active ? hz * 1000 - 60 : 0,
        RefreshDenominator = active ? 1000u : 0u
    };

    public static DisplayInfo VirtualDisplay(bool active = false, string gdi = @"\\.\DISPLAY5") => new()
    {
        AdapterLowPart = 200,
        AdapterHighPart = 0,
        SourceId = 0,
        TargetId = 200,
        GdiDeviceName = gdi,
        FriendlyName = "Virtual Display",
        Edid = "VVV0:0001",
        DevicePath = @"\\?\DISPLAY#VVV0001#0&00000000&0&UID200#{e6f07b5f-ee97-4a90-b076-33f57bf4eaa7}",
        ConnectorInstance = 0,
        OutputTechnology = 5,
        IsActive = active,
        IsPrimary = false,
        Width = active ? 1920u : 0u,
        Height = active ? 1080u : 0u,
        PositionX = active ? 4480 : 0,
        PositionY = 0,
        RefreshNumerator = active ? 60u : 0u,
        RefreshDenominator = active ? 1u : 0u,
        IsVirtual = true
    };
}
