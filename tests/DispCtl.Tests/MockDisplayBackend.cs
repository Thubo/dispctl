using DispCtl.Core.Backend;
using DispCtl.Core.Models;

namespace DispCtl.Tests;

internal sealed class MockDisplayBackend(IReadOnlyList<DisplayInfo> displays) : IDisplayBackend
{
    public List<DisplayInfo> Displays { get; set; } = displays.ToList();
    public List<(IReadOnlyList<PlannedDisplay> Active, bool DryRun)> Calls { get; } = [];
    public BackendResult NextResult { get; set; } = new()
    {
        Success = true,
        Win32Error = 0,
        Message = "Mock apply succeeded."
    };

    public IReadOnlyList<DisplayInfo> QueryDisplays() => Displays;

    public BackendResult ApplyTopology(IReadOnlyList<PlannedDisplay> activeDisplays, bool dryRun)
    {
        Calls.Add((activeDisplays.ToList(), dryRun));
        return NextResult;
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
