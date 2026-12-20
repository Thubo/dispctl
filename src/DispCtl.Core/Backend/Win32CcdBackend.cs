using System.Diagnostics;
using System.Globalization;
using System.Runtime.InteropServices;
using DispCtl.Core.Interop;
using DispCtl.Core.Models;

namespace DispCtl.Core.Backend;

/// <summary>
/// Native Windows 10/11 display backend using pure CCD (QueryDisplayConfig / SetDisplayConfig)
/// with DXGI exact rational refresh-rate lookup. Never calls ChangeDisplaySettingsEx(flags=0),
/// avoiding Windows 11/NVIDIA DXGI output mode-list corruption.
/// </summary>
public sealed class Win32CcdBackend : IDisplayBackend, IDiagnosticDisplayBackend
{
    private const int MaxEnumeratedGdiModes = 4096;

    public Action<string>? DebugSink { get; set; }

    private void Trace(string message) => DebugSink?.Invoke(message);

    public IReadOnlyList<DisplayInfo> QueryDisplays()
    {
        var (paths, modes) = QueryAllPaths();
        var preferredPaths = SelectPreferredPaths(paths);
        if (DebugSink is not null)
        {
            Trace(string.Create(CultureInfo.InvariantCulture, $"Selected {preferredPaths.Count} preferred target(s) from {paths.Length} raw path(s)."));
        }

        var results = new List<DisplayInfo>(preferredPaths.Count);

        foreach (var path in preferredPaths.Values)
        {
            bool isActive = (path.flags & CcdNative.DISPLAYCONFIG_PATH_ACTIVE) != 0;
            var targetName = GetTargetDeviceName(path.targetInfo.adapterId, path.targetInfo.id);
            var sourceName = GetSourceDeviceName(path.sourceInfo.adapterId, path.sourceInfo.id);
            var adapterName = GetAdapterName(path.targetInfo.adapterId);

            uint width = 0, height = 0;
            int posX = 0, posY = 0;
            bool isPrimary = false;
            uint refreshNum = path.targetInfo.refreshRate.Numerator;
            uint refreshDen = path.targetInfo.refreshRate.Denominator;

            bool hdrSupported = false;
            bool? hdrEnabled = null;
            int? scalePercent = null;

            if (isActive)
            {
                uint srcIdx = path.sourceInfo.modeInfoIdx;
                if (srcIdx != CcdNative.DISPLAYCONFIG_PATH_MODE_IDX_INVALID &&
                    srcIdx < modes.Length &&
                    modes[srcIdx].infoType == CcdNative.DISPLAYCONFIG_MODE_INFO_TYPE_SOURCE)
                {
                    var sm = modes[srcIdx].sourceMode;
                    width = sm.width;
                    height = sm.height;
                    posX = sm.position.x;
                    posY = sm.position.y;
                    isPrimary = posX == 0 && posY == 0;
                }

                if (refreshDen == 0)
                {
                    uint tgtIdx = path.targetInfo.modeInfoIdx;
                    if (tgtIdx != CcdNative.DISPLAYCONFIG_PATH_MODE_IDX_INVALID &&
                        tgtIdx < modes.Length &&
                        modes[tgtIdx].infoType == CcdNative.DISPLAYCONFIG_MODE_INFO_TYPE_TARGET)
                    {
                        var vSync = modes[tgtIdx].targetMode.targetVideoSignalInfo.vSyncFreq;
                        refreshNum = vSync.Numerator;
                        refreshDen = vSync.Denominator;
                    }
                }

                (hdrSupported, hdrEnabled) = GetAdvancedColorInfo(path.targetInfo.adapterId, path.targetInfo.id);
                scalePercent = GetDpiScalePercent(path.sourceInfo.adapterId, path.sourceInfo.id);
            }

            string friendly = targetName?.monitorFriendlyDeviceName ?? string.Empty;
            string devicePath = targetName?.monitorDevicePath ?? string.Empty;
            string edid = targetName.HasValue && (targetName.Value.edidManufactureId != 0 || targetName.Value.edidProductCodeId != 0)
                ? string.Create(CultureInfo.InvariantCulture, $"{targetName.Value.edidManufactureId:X4}:{targetName.Value.edidProductCodeId:X4}")
                : string.Empty;

            bool isVirtual =
                friendly.Contains("VDD", StringComparison.OrdinalIgnoreCase) ||
                friendly.Contains("Virtual", StringComparison.OrdinalIgnoreCase) ||
                adapterName.Contains("ROOT#DISPLAY", StringComparison.OrdinalIgnoreCase) ||
                adapterName.Contains("Virtual", StringComparison.OrdinalIgnoreCase);

            var displayInfo = new DisplayInfo
            {
                AdapterLowPart = path.targetInfo.adapterId.LowPart,
                AdapterHighPart = path.targetInfo.adapterId.HighPart,
                SourceId = path.sourceInfo.id,
                TargetId = path.targetInfo.id,
                GdiDeviceName = sourceName ?? string.Empty,
                FriendlyName = friendly,
                Edid = edid,
                DevicePath = devicePath,
                AdapterPath = adapterName,
                ConnectorInstance = targetName?.connectorInstance ?? 0,
                OutputTechnology = path.targetInfo.outputTechnology,
                IsActive = isActive,
                IsPrimary = isPrimary,
                Width = width,
                Height = height,
                PositionX = posX,
                PositionY = posY,
                RefreshNumerator = isActive ? refreshNum : 0,
                RefreshDenominator = isActive ? refreshDen : 0,
                Rotation = isActive ? CcdNative.CcdRotationToDegrees(path.targetInfo.rotation) : 0,
                HdrSupported = hdrSupported,
                HdrEnabled = hdrEnabled,
                ScalePercent = scalePercent,
                IsVirtual = isVirtual
            };

            if (DebugSink is not null)
            {
                string state = displayInfo.IsActive ? (displayInfo.IsPrimary ? "active,primary" : "active") : "detached";
                string mode = displayInfo.IsActive
                    ? string.Create(CultureInfo.InvariantCulture, $"{displayInfo.Width}x{displayInfo.Height}@{displayInfo.RefreshHz:0.##}Hz")
                    : "-";
                string hdrText = displayInfo.HdrSupported ? (displayInfo.HdrEnabled == true ? "on" : "off") : "unsupported";
                string scaleText = displayInfo.ScalePercent.HasValue
                    ? string.Create(CultureInfo.InvariantCulture, $"{displayInfo.ScalePercent.Value}%")
                    : "-";
                Trace(string.Create(
                    CultureInfo.InvariantCulture,
                    $"  display '{displayInfo.DisplayLabel}' ({state}) src={displayInfo.SourceId} tgt={displayInfo.TargetId} gdi={(string.IsNullOrEmpty(displayInfo.GdiDeviceName) ? "-" : displayInfo.GdiDeviceName)} mode={mode} hdr={hdrText} scale={scaleText}"));
            }

            results.Add(displayInfo);
        }

        return results
            .OrderByDescending(d => d.IsActive)
            .ThenByDescending(d => d.IsPrimary)
            .ThenBy(d => d.GdiDeviceName, StringComparer.OrdinalIgnoreCase)
            .ThenBy(d => d.FriendlyName, StringComparer.OrdinalIgnoreCase)
            .ToList();
    }

    public BackendResult ApplyTopology(IReadOnlyList<PlannedDisplay> activeDisplays, bool dryRun)
    {
        ArgumentNullException.ThrowIfNull(activeDisplays);

        if (activeDisplays.Count == 0)
        {
            return new BackendResult
            {
                Success = false,
                Win32Error = CcdNative.ERROR_INVALID_PARAMETER,
                Message = "Cannot apply a topology with zero active displays."
            };
        }

        var (allPaths, _) = QueryAllPaths();
        var templates = SelectPreferredPaths(allPaths);
        var dxgiOutputs = DxgiNative.QueryOutputs();
        var details = new List<string>();

        if (!BuildPathAndModeArrays(activeDisplays, templates, dxgiOutputs, out var newPaths, out var newModes, out string? missingError))
        {
            return new BackendResult
            {
                Success = false,
                Win32Error = CcdNative.ERROR_INVALID_PARAMETER,
                Message = missingError!
            };
        }

        // Never combine SDC_SAVE_TO_DATABASE with SDC_VALIDATE (Windows returns ERROR_INVALID_PARAMETER).
        uint flags = dryRun
            ? CcdNative.SDC_VALIDATE | CcdNative.SDC_USE_SUPPLIED_DISPLAY_CONFIG | CcdNative.SDC_ALLOW_CHANGES
            : CcdNative.SDC_APPLY | CcdNative.SDC_USE_SUPPLIED_DISPLAY_CONFIG | CcdNative.SDC_ALLOW_CHANGES | CcdNative.SDC_SAVE_TO_DATABASE;

        string sdcMode = dryRun ? "SDC_VALIDATE" : "SDC_APPLY";
        var sdcSw = Stopwatch.StartNew();
        int rc = CcdNative.SetDisplayConfig((uint)newPaths.Length, newPaths, (uint)newModes.Length, newModes, flags);
        sdcSw.Stop();

        if (DebugSink is not null)
        {
            Trace(string.Create(
                CultureInfo.InvariantCulture,
                $"SetDisplayConfig(paths={newPaths.Length}, modes={newModes.Length}, flags=0x{flags:X8}, mode={sdcMode}) -> rc={rc} ({sdcSw.ElapsedMilliseconds}ms)"));
        }

        if (rc != CcdNative.ERROR_SUCCESS)
        {
            return new BackendResult
            {
                Success = false,
                Win32Error = rc,
                Message = $"SetDisplayConfig({sdcMode}) failed: {CcdNative.FormatWin32Error(rc)}",
                Details = details
            };
        }

        if (dryRun)
        {
            return new BackendResult
            {
                Success = true,
                Win32Error = 0,
                Message = "SetDisplayConfig(SDC_VALIDATE) succeeded.",
                Details = details
            };
        }

        details.Add("SetDisplayConfig(SDC_APPLY) succeeded.");

        // Post-apply refresh verification via pure CCD: if a newly woken monitor came up at a default
        // refresh rate (or integer fallback differed), look up its exact DXGI rational timing and issue
        // a second SetDisplayConfig(SDC_APPLY) instead of legacy ChangeDisplaySettingsEx(flags=0).
        var afterDisplays = QueryDisplays();
        bool needsRefreshPass = false;
        foreach (var planned in activeDisplays)
        {
            if (planned.RefreshHz <= 0)
            {
                continue;
            }

            var actual = afterDisplays.FirstOrDefault(d => d.TargetKey == planned.Display.TargetKey);
            if (actual is null || !actual.IsActive)
            {
                continue;
            }

            if (DebugSink is not null)
            {
                Trace(string.Create(
                    CultureInfo.InvariantCulture,
                    $"Post-apply refresh check '{planned.Display.DisplayLabel}': actual={actual.RefreshHz:0.###}Hz vs target={planned.RefreshHz:0.###}Hz"));
            }

            if (Math.Abs(actual.RefreshHz - planned.RefreshHz) > 1.5)
            {
                needsRefreshPass = true;
            }
        }

        bool polishedAny = false;
        if (needsRefreshPass)
        {
            var postDxgi = DxgiNative.QueryOutputs();
            var (postPaths, _) = QueryAllPaths();
            var postTemplates = SelectPreferredPaths(postPaths);

            var updatedPlanned = activeDisplays.Select(p =>
            {
                var live = afterDisplays.FirstOrDefault(d => d.TargetKey == p.Display.TargetKey);
                return live is not null ? p with { Display = live } : p;
            }).ToList();

            if (!BuildPathAndModeArrays(updatedPlanned, postTemplates, postDxgi, out var retryPaths, out var retryModes, out string? retryMissing))
            {
                return new BackendResult
                {
                    Success = false,
                    Win32Error = CcdNative.ERROR_INVALID_PARAMETER,
                    Message = $"Topology applied, but failed to prepare CCD refresh refinement: {retryMissing}",
                    Details = details
                };
            }

            var retrySw = Stopwatch.StartNew();
            int retryRc = CcdNative.SetDisplayConfig((uint)retryPaths.Length, retryPaths, (uint)retryModes.Length, retryModes, flags);
            retrySw.Stop();

            string retryMsg = string.Create(
                CultureInfo.InvariantCulture,
                $"Pure-CCD refresh refinement SetDisplayConfig(SDC_APPLY) -> rc={retryRc} ({retrySw.ElapsedMilliseconds}ms)");
            Trace(retryMsg);
            details.Add(retryMsg);

            if (retryRc != CcdNative.ERROR_SUCCESS)
            {
                return new BackendResult
                {
                    Success = false,
                    Win32Error = retryRc,
                    Message = $"Topology applied, but pure-CCD refresh refinement failed: {CcdNative.FormatWin32Error(retryRc)}",
                    Details = details
                };
            }

            polishedAny = true;
        }

        if (DebugSink is not null)
        {
            var finalDxgi = DxgiNative.QueryOutputs();
            foreach (var o in finalDxgi)
            {
                Trace(string.Create(
                    CultureInfo.InvariantCulture,
                    $"Post-apply DXGI '{o.DeviceName}' attached={o.AttachedToDesktop} modes={o.ModeCountRgba} hr=0x{o.QueryHr:X8}"));
            }
        }

        // Post-apply HDR and DPI scaling (only for explicitly requested targets).
        if (activeDisplays.Any(d => d.Hdr.HasValue || d.ScalePercent.HasValue))
        {
            var refreshed = polishedAny ? QueryDisplays() : afterDisplays;
            foreach (var planned in activeDisplays)
            {
                var actual = refreshed.FirstOrDefault(d => d.TargetKey == planned.Display.TargetKey);
                if (actual is null || !actual.IsActive)
                {
                    continue;
                }

                var adapterId = new CcdNative.LUID { LowPart = actual.AdapterLowPart, HighPart = actual.AdapterHighPart };

                if (planned.Hdr.HasValue)
                {
                    var (hdrRc, hdrMsg) = ApplyHdrState(adapterId, actual.TargetId, actual, planned.Hdr.Value);
                    if (DebugSink is not null)
                    {
                        Trace(string.Create(CultureInfo.InvariantCulture, $"HDR apply '{planned.Display.DisplayLabel}' -> rc={hdrRc}: {hdrMsg}"));
                    }
                    details.Add(hdrMsg);
                    if (hdrRc != 0)
                    {
                        return new BackendResult
                        {
                            Success = false,
                            Win32Error = hdrRc,
                            Message = $"Topology applied, but failed to set HDR on {planned.Display.DisplayLabel}: {hdrMsg}",
                            Details = details
                        };
                    }
                }

                if (planned.ScalePercent.HasValue)
                {
                    var (dpiRc, dpiMsg) = ApplyDpiScale(adapterId, actual.SourceId, planned.ScalePercent.Value);
                    if (DebugSink is not null)
                    {
                        Trace(string.Create(CultureInfo.InvariantCulture, $"DPI apply '{planned.Display.DisplayLabel}' -> rc={dpiRc}: {dpiMsg}"));
                    }
                    details.Add(dpiMsg);
                    if (dpiRc != 0)
                    {
                        return new BackendResult
                        {
                            Success = false,
                            Win32Error = dpiRc,
                            Message = $"Topology applied, but failed to set DPI scale on {planned.Display.DisplayLabel}: {dpiMsg}",
                            Details = details
                        };
                    }
                }
            }
        }

        return new BackendResult
        {
            Success = true,
            Win32Error = 0,
            Message = "Display configuration applied successfully.",
            Details = details
        };
    }

    private static Dictionary<DisplayTargetKey, CcdNative.DISPLAYCONFIG_PATH_INFO> SelectPreferredPaths(
        CcdNative.DISPLAYCONFIG_PATH_INFO[] paths)
    {
        var selected = new Dictionary<DisplayTargetKey, CcdNative.DISPLAYCONFIG_PATH_INFO>();
        foreach (var p in paths)
        {
            if (!p.targetInfo.targetAvailable)
            {
                continue;
            }

            var key = new DisplayTargetKey(p.targetInfo.adapterId.LowPart, p.targetInfo.adapterId.HighPart, p.targetInfo.id);
            bool isActive = (p.flags & CcdNative.DISPLAYCONFIG_PATH_ACTIVE) != 0;
            if (!selected.TryGetValue(key, out var existing) ||
                ((existing.flags & CcdNative.DISPLAYCONFIG_PATH_ACTIVE) == 0 && isActive))
            {
                selected[key] = p;
            }
        }

        return selected;
    }

    private bool BuildPathAndModeArrays(
        IReadOnlyList<PlannedDisplay> activeDisplays,
        Dictionary<DisplayTargetKey, CcdNative.DISPLAYCONFIG_PATH_INFO> templates,
        IReadOnlyList<DxgiOutputSnapshot> dxgiOutputs,
        out CcdNative.DISPLAYCONFIG_PATH_INFO[] newPaths,
        out CcdNative.DISPLAYCONFIG_MODE_INFO[] newModes,
        out string? missingError)
    {
        newPaths = new CcdNative.DISPLAYCONFIG_PATH_INFO[activeDisplays.Count];
        newModes = new CcdNative.DISPLAYCONFIG_MODE_INFO[activeDisplays.Count];
        var usedSourcesByAdapter = new Dictionary<(uint Low, int High), HashSet<uint>>();

        for (int i = 0; i < activeDisplays.Count; i++)
        {
            var planned = activeDisplays[i];
            if (!templates.TryGetValue(planned.Display.TargetKey, out var path))
            {
                missingError = $"Display target '{planned.Display.DisplayLabel}' is no longer available in Windows CCD.";
                return false;
            }

            var adapterKey = (path.sourceInfo.adapterId.LowPart, path.sourceInfo.adapterId.HighPart);
            if (!usedSourcesByAdapter.TryGetValue(adapterKey, out var usedSources))
            {
                usedSources = [];
                usedSourcesByAdapter[adapterKey] = usedSources;
            }

            // Preserve the current source ID if unused on this adapter; otherwise pick the next free ID.
            uint originalSourceId = path.sourceInfo.id;
            uint sourceId = originalSourceId;
            bool reassigned = false;
            if (!usedSources.Add(sourceId))
            {
                reassigned = true;
                sourceId = 0;
                while (!usedSources.Add(sourceId))
                {
                    sourceId++;
                }
            }

            path.flags = CcdNative.DISPLAYCONFIG_PATH_ACTIVE;
            path.sourceInfo.id = sourceId;
            path.sourceInfo.modeInfoIdx = (uint)i;
            path.sourceInfo.statusFlags = 0;

            path.targetInfo.modeInfoIdx = CcdNative.DISPLAYCONFIG_PATH_MODE_IDX_INVALID;
            path.targetInfo.statusFlags = 0;
            path.targetInfo.rotation = CcdNative.DegreesToCcdRotation(planned.Rotation);
            path.targetInfo.scaling = CcdNative.DISPLAYCONFIG_SCALING_IDENTITY;
            path.targetInfo.refreshRate = ResolveTargetRefreshRate(planned, dxgiOutputs);
            path.targetInfo.scanLineOrdering = CcdNative.DISPLAYCONFIG_SCANLINE_ORDERING_PROGRESSIVE;

            if (DebugSink is not null)
            {
                string srcNote = reassigned ? $"reassigned from {originalSourceId}" : "kept";
                string hdrNote = planned.Hdr.HasValue ? (planned.Hdr.Value ? "on" : "off") : "-";
                string scaleNote = planned.ScalePercent.HasValue
                    ? string.Create(CultureInfo.InvariantCulture, $"{planned.ScalePercent.Value}%")
                    : "-";
                Trace(string.Create(
                    CultureInfo.InvariantCulture,
                    $"  plan[{i}] '{planned.Display.DisplayLabel}' luid={planned.Display.AdapterHighPart}:{planned.Display.AdapterLowPart} tgt={planned.Display.TargetId} src={sourceId} ({srcNote}) {planned.Width}x{planned.Height}@{path.targetInfo.refreshRate.Numerator}/{path.targetInfo.refreshRate.Denominator}Hz pos=({planned.X},{planned.Y}) rot={planned.Rotation}deg hdr={hdrNote} scale={scaleNote}"));
            }

            newPaths[i] = path;
            newModes[i] = new CcdNative.DISPLAYCONFIG_MODE_INFO
            {
                infoType = CcdNative.DISPLAYCONFIG_MODE_INFO_TYPE_SOURCE,
                id = sourceId,
                adapterId = path.sourceInfo.adapterId,
                sourceMode = new CcdNative.DISPLAYCONFIG_SOURCE_MODE
                {
                    width = planned.Width,
                    height = planned.Height,
                    pixelFormat = CcdNative.DISPLAYCONFIG_PIXELFORMAT_32BPP,
                    position = new CcdNative.POINTL { x = planned.X, y = planned.Y }
                }
            };
        }

        missingError = null;
        return true;
    }

    private static CcdNative.DISPLAYCONFIG_RATIONAL ResolveTargetRefreshRate(
        PlannedDisplay planned,
        IReadOnlyList<DxgiOutputSnapshot> dxgiOutputs)
    {
        if (planned.RefreshHz <= 0)
        {
            return new CcdNative.DISPLAYCONFIG_RATIONAL { Numerator = 0, Denominator = 0 };
        }

        if (planned.Display.IsActive &&
            planned.Display.RefreshDenominator > 0 &&
            Math.Abs(planned.Display.RefreshHz - planned.RefreshHz) <= 1.0)
        {
            return new CcdNative.DISPLAYCONFIG_RATIONAL
            {
                Numerator = planned.Display.RefreshNumerator,
                Denominator = planned.Display.RefreshDenominator
            };
        }

        if (!string.IsNullOrWhiteSpace(planned.Display.GdiDeviceName) &&
            DxgiNative.TryFindExactRefreshRate(
                dxgiOutputs,
                planned.Display.GdiDeviceName,
                planned.Width,
                planned.Height,
                planned.RefreshHz,
                out uint dxgiNum,
                out uint dxgiDen))
        {
            return new CcdNative.DISPLAYCONFIG_RATIONAL
            {
                Numerator = dxgiNum,
                Denominator = dxgiDen
            };
        }

        return new CcdNative.DISPLAYCONFIG_RATIONAL
        {
            Numerator = (uint)Math.Round(planned.RefreshHz),
            Denominator = 1
        };
    }

    private static CcdNative.DEVMODE CreateDevMode() => new()
    {
        dmSize = (ushort)Marshal.SizeOf<CcdNative.DEVMODE>()
    };

    public BackendDiagnostics QueryDiagnostics()
    {
        var (paths, modes) = QueryAllPaths();

        var rawPaths = new List<RawCcdPathInfo>(paths.Length);
        for (int i = 0; i < paths.Length; i++)
        {
            var p = paths[i];
            rawPaths.Add(new RawCcdPathInfo
            {
                Index = i,
                AdapterLowPart = p.targetInfo.adapterId.LowPart,
                AdapterHighPart = p.targetInfo.adapterId.HighPart,
                SourceId = p.sourceInfo.id,
                TargetId = p.targetInfo.id,
                Flags = p.flags,
                IsActive = (p.flags & CcdNative.DISPLAYCONFIG_PATH_ACTIVE) != 0,
                TargetAvailable = p.targetInfo.targetAvailable,
                SourceModeIdx = p.sourceInfo.modeInfoIdx,
                TargetModeIdx = p.targetInfo.modeInfoIdx,
                SourceStatusFlags = p.sourceInfo.statusFlags,
                TargetStatusFlags = p.targetInfo.statusFlags,
                OutputTechnology = p.targetInfo.outputTechnology,
                Rotation = p.targetInfo.rotation,
                Scaling = p.targetInfo.scaling,
                RefreshNumerator = p.targetInfo.refreshRate.Numerator,
                RefreshDenominator = p.targetInfo.refreshRate.Denominator,
                ScanLineOrdering = p.targetInfo.scanLineOrdering
            });
        }

        var rawModes = new List<RawCcdModeInfo>(modes.Length);
        for (int i = 0; i < modes.Length; i++)
        {
            var m = modes[i];
            var info = new RawCcdModeInfo
            {
                Index = i,
                InfoType = m.infoType,
                Id = m.id,
                AdapterLowPart = m.adapterId.LowPart,
                AdapterHighPart = m.adapterId.HighPart,
                Width = m.infoType == CcdNative.DISPLAYCONFIG_MODE_INFO_TYPE_SOURCE ? m.sourceMode.width : null,
                Height = m.infoType == CcdNative.DISPLAYCONFIG_MODE_INFO_TYPE_SOURCE ? m.sourceMode.height : null,
                PositionX = m.infoType == CcdNative.DISPLAYCONFIG_MODE_INFO_TYPE_SOURCE ? m.sourceMode.position.x : null,
                PositionY = m.infoType == CcdNative.DISPLAYCONFIG_MODE_INFO_TYPE_SOURCE ? m.sourceMode.position.y : null,
                PixelFormat = m.infoType == CcdNative.DISPLAYCONFIG_MODE_INFO_TYPE_SOURCE ? m.sourceMode.pixelFormat : null,
                ActiveWidth = m.infoType == CcdNative.DISPLAYCONFIG_MODE_INFO_TYPE_TARGET ? m.targetMode.targetVideoSignalInfo.activeSize.cx : null,
                ActiveHeight = m.infoType == CcdNative.DISPLAYCONFIG_MODE_INFO_TYPE_TARGET ? m.targetMode.targetVideoSignalInfo.activeSize.cy : null,
                VSyncNumerator = m.infoType == CcdNative.DISPLAYCONFIG_MODE_INFO_TYPE_TARGET ? m.targetMode.targetVideoSignalInfo.vSyncFreq.Numerator : null,
                VSyncDenominator = m.infoType == CcdNative.DISPLAYCONFIG_MODE_INFO_TYPE_TARGET ? m.targetMode.targetVideoSignalInfo.vSyncFreq.Denominator : null,
                ScanLineOrdering = m.infoType == CcdNative.DISPLAYCONFIG_MODE_INFO_TYPE_TARGET ? m.targetMode.targetVideoSignalInfo.scanLineOrdering : null
            };
            rawModes.Add(info);
        }

        var preferred = SelectPreferredPaths(paths);
        var dxgiSnapshots = DxgiNative.QueryOutputs();
        var dxgiDiagnostics = dxgiSnapshots.Select(o => new DxgiOutputDiagnostic
        {
            AdapterDescription = o.AdapterDescription,
            AdapterLowPart = o.AdapterLowPart,
            AdapterHighPart = o.AdapterHighPart,
            DeviceName = o.DeviceName,
            AttachedToDesktop = o.AttachedToDesktop,
            Left = o.Left,
            Top = o.Top,
            Width = Math.Max(0, o.Right - o.Left),
            Height = Math.Max(0, o.Bottom - o.Top),
            ModeCountRgba = o.ModeCountRgba,
            QueryHr = o.QueryHr
        }).ToList();

        var probes = new List<DisplayProbeInfo>(preferred.Count);
        foreach (var path in preferred.Values)
        {
            bool isActive = (path.flags & CcdNative.DISPLAYCONFIG_PATH_ACTIVE) != 0;
            var targetName = GetTargetDeviceName(path.targetInfo.adapterId, path.targetInfo.id);
            string gdiName = GetSourceDeviceName(path.sourceInfo.adapterId, path.sourceInfo.id) ?? string.Empty;
            string friendly = targetName?.monitorFriendlyDeviceName ?? string.Empty;
            string label = !string.IsNullOrWhiteSpace(friendly)
                ? friendly
                : (!string.IsNullOrWhiteSpace(gdiName) ? gdiName : $"Target {path.targetInfo.id}");

            var (hdrRc, hdrReq) = QueryRawAdvancedColor(path.targetInfo.adapterId, path.targetInfo.id);
            var (dpiRc, dpiReq) = QueryRawDpiScale(path.sourceInfo.adapterId, path.sourceInfo.id);

            IReadOnlyList<string> supportedModes = isActive && !string.IsNullOrWhiteSpace(gdiName)
                ? EnumerateSupportedGdiModes(gdiName)
                : [];

            var dxgiMatch = !string.IsNullOrWhiteSpace(gdiName)
                ? dxgiDiagnostics.FirstOrDefault(o => string.Equals(o.DeviceName, gdiName, StringComparison.OrdinalIgnoreCase))
                : null;

            probes.Add(new DisplayProbeInfo
            {
                TargetId = path.targetInfo.id,
                SourceId = path.sourceInfo.id,
                DisplayLabel = label,
                GdiDeviceName = gdiName,
                IsActive = isActive,
                HdrQueryRc = hdrRc,
                HdrRawValue = hdrRc == CcdNative.ERROR_SUCCESS ? hdrReq.value : null,
                HdrBitsPerColorChannel = hdrRc == CcdNative.ERROR_SUCCESS ? hdrReq.bitsPerColorChannel : null,
                DpiQueryRc = dpiRc,
                DpiMinRel = dpiRc == CcdNative.ERROR_SUCCESS ? dpiReq.minScaleRel : null,
                DpiCurRel = dpiRc == CcdNative.ERROR_SUCCESS ? dpiReq.curScaleRel : null,
                DpiMaxRel = dpiRc == CcdNative.ERROR_SUCCESS ? dpiReq.maxScaleRel : null,
                ResolvedScalePercent = dpiRc == CcdNative.ERROR_SUCCESS
                    ? CcdNative.ResolveDpiPercent(dpiReq.minScaleRel, dpiReq.curScaleRel)
                    : null,
                DxgiModeCount = dxgiMatch?.ModeCountRgba,
                DxgiQueryHr = dxgiMatch?.QueryHr,
                SupportedGdiModes = supportedModes
            });
        }

        return new BackendDiagnostics
        {
            TotalRawPaths = paths.Length,
            TotalRawModes = modes.Length,
            RawPaths = rawPaths,
            RawModes = rawModes,
            Probes = probes,
            DxgiOutputs = dxgiDiagnostics
        };
    }

    private static List<string> EnumerateSupportedGdiModes(string gdiDeviceName)
    {
        var current = CreateDevMode();
        uint currentBpp = CcdNative.EnumDisplaySettingsEx(gdiDeviceName, CcdNative.ENUM_CURRENT_SETTINGS, ref current, 0)
            ? current.dmBitsPerPel
            : 0;

        var grouped = new Dictionary<(uint Width, uint Height), HashSet<uint>>();
        for (int modeIdx = 0; modeIdx < MaxEnumeratedGdiModes; modeIdx++)
        {
            var mode = CreateDevMode();
            if (!CcdNative.EnumDisplaySettingsEx(gdiDeviceName, modeIdx, ref mode, 0))
            {
                break;
            }

            if (mode.dmPelsWidth == 0 || mode.dmPelsHeight == 0)
            {
                continue;
            }

            if (currentBpp != 0 && mode.dmBitsPerPel != 0 && mode.dmBitsPerPel != currentBpp)
            {
                continue;
            }

            var key = (mode.dmPelsWidth, mode.dmPelsHeight);
            if (!grouped.TryGetValue(key, out var freqs))
            {
                freqs = [];
                grouped[key] = freqs;
            }

            if (mode.dmDisplayFrequency > 0)
            {
                freqs.Add(mode.dmDisplayFrequency);
            }
        }

        return grouped
            .OrderByDescending(kv => (ulong)kv.Key.Width * kv.Key.Height)
            .ThenByDescending(kv => kv.Key.Width)
            .Select(kv =>
            {
                string hzList = kv.Value.Count > 0
                    ? string.Join(", ", kv.Value.OrderBy(f => f))
                    : "-";
                return string.Create(CultureInfo.InvariantCulture, $"{kv.Key.Width}x{kv.Key.Height} @ {hzList} Hz");
            })
            .ToList();
    }

    private (CcdNative.DISPLAYCONFIG_PATH_INFO[] Paths, CcdNative.DISPLAYCONFIG_MODE_INFO[] Modes) QueryAllPaths()
    {
        for (int attempt = 0; attempt < 4; attempt++)
        {
            int sizeRc = CcdNative.GetDisplayConfigBufferSizes(CcdNative.QDC_ALL_PATHS, out uint pathCount, out uint modeCount);
            if (DebugSink is not null)
            {
                Trace(string.Create(CultureInfo.InvariantCulture, $"GetDisplayConfigBufferSizes -> rc={sizeRc}, paths={pathCount}, modes={modeCount}"));
            }
            if (sizeRc != CcdNative.ERROR_SUCCESS)
            {
                throw new InvalidOperationException($"GetDisplayConfigBufferSizes failed: {CcdNative.FormatWin32Error(sizeRc)}");
            }

            var paths = new CcdNative.DISPLAYCONFIG_PATH_INFO[pathCount];
            var modes = new CcdNative.DISPLAYCONFIG_MODE_INFO[modeCount];
            int queryRc = CcdNative.QueryDisplayConfig(CcdNative.QDC_ALL_PATHS, ref pathCount, paths, ref modeCount, modes, IntPtr.Zero);
            if (DebugSink is not null)
            {
                Trace(string.Create(CultureInfo.InvariantCulture, $"QueryDisplayConfig -> rc={queryRc} (paths={pathCount}, modes={modeCount})"));
            }

            if (queryRc == CcdNative.ERROR_INSUFFICIENT_BUFFER)
            {
                continue;
            }

            if (queryRc != CcdNative.ERROR_SUCCESS)
            {
                throw new InvalidOperationException($"QueryDisplayConfig failed: {CcdNative.FormatWin32Error(queryRc)}");
            }

            if (pathCount < paths.Length)
            {
                Array.Resize(ref paths, (int)pathCount);
            }
            if (modeCount < modes.Length)
            {
                Array.Resize(ref modes, (int)modeCount);
            }

            return (paths, modes);
        }

        throw new InvalidOperationException("Display configuration kept changing while querying Windows CCD.");
    }

    private static CcdNative.DISPLAYCONFIG_TARGET_DEVICE_NAME? GetTargetDeviceName(CcdNative.LUID adapterId, uint targetId)
    {
        var req = new CcdNative.DISPLAYCONFIG_TARGET_DEVICE_NAME();
        req.header.type = CcdNative.DISPLAYCONFIG_DEVICE_INFO_GET_TARGET_NAME;
        req.header.size = (uint)Marshal.SizeOf<CcdNative.DISPLAYCONFIG_TARGET_DEVICE_NAME>();
        req.header.adapterId = adapterId;
        req.header.id = targetId;

        return CcdNative.DisplayConfigGetDeviceInfo(ref req) == CcdNative.ERROR_SUCCESS ? req : null;
    }

    private static string? GetSourceDeviceName(CcdNative.LUID adapterId, uint sourceId)
    {
        var req = new CcdNative.DISPLAYCONFIG_SOURCE_DEVICE_NAME();
        req.header.type = CcdNative.DISPLAYCONFIG_DEVICE_INFO_GET_SOURCE_NAME;
        req.header.size = (uint)Marshal.SizeOf<CcdNative.DISPLAYCONFIG_SOURCE_DEVICE_NAME>();
        req.header.adapterId = adapterId;
        req.header.id = sourceId;

        return CcdNative.DisplayConfigGetDeviceInfo(ref req) == CcdNative.ERROR_SUCCESS ? req.viewGdiDeviceName : null;
    }

    private static (int Rc, CcdNative.DISPLAYCONFIG_GET_ADVANCED_COLOR_INFO Packet) QueryRawAdvancedColor(
        CcdNative.LUID adapterId,
        uint targetId)
    {
        var req = new CcdNative.DISPLAYCONFIG_GET_ADVANCED_COLOR_INFO();
        req.header.type = CcdNative.DISPLAYCONFIG_DEVICE_INFO_GET_ADVANCED_COLOR_INFO;
        req.header.size = (uint)Marshal.SizeOf<CcdNative.DISPLAYCONFIG_GET_ADVANCED_COLOR_INFO>();
        req.header.adapterId = adapterId;
        req.header.id = targetId;

        int rc = CcdNative.DisplayConfigGetDeviceInfo(ref req);
        return (rc, req);
    }

    private static (int Rc, CcdNative.DISPLAYCONFIG_SOURCE_DPI_SCALE_GET Packet) QueryRawDpiScale(
        CcdNative.LUID adapterId,
        uint sourceId)
    {
        var req = new CcdNative.DISPLAYCONFIG_SOURCE_DPI_SCALE_GET();
        req.header.type = CcdNative.DISPLAYCONFIG_DEVICE_INFO_GET_DPI_SCALE;
        req.header.size = (uint)Marshal.SizeOf<CcdNative.DISPLAYCONFIG_SOURCE_DPI_SCALE_GET>();
        req.header.adapterId = adapterId;
        req.header.id = sourceId;

        int rc = CcdNative.DisplayConfigGetDeviceInfo(ref req);
        return (rc, req);
    }

    private static (bool Supported, bool? Enabled) GetAdvancedColorInfo(CcdNative.LUID adapterId, uint targetId)
    {
        var (rc, req) = QueryRawAdvancedColor(adapterId, targetId);
        if (rc != CcdNative.ERROR_SUCCESS)
        {
            return (false, null);
        }

        bool supported = (req.value & CcdNative.ADV_COLOR_SUPPORTED_MASK) != 0;
        bool enabled = (req.value & CcdNative.ADV_COLOR_ENABLED_MASK) != 0;
        return (supported, supported ? enabled : null);
    }

    private static (int ExitCode, string Message) ApplyHdrState(
        CcdNative.LUID adapterId,
        uint targetId,
        DisplayInfo actual,
        bool enable)
    {
        if (enable && !actual.HdrSupported)
        {
            return (CcdNative.ERROR_NOT_SUPPORTED, $"Display '{actual.DisplayLabel}' does not support HDR.");
        }

        if (actual.HdrEnabled == enable)
        {
            return (0, $"HDR already {(enable ? "on" : "off")} on {actual.DisplayLabel}.");
        }

        var set = new CcdNative.DISPLAYCONFIG_SET_ADVANCED_COLOR_STATE();
        set.header.type = CcdNative.DISPLAYCONFIG_DEVICE_INFO_SET_ADVANCED_COLOR_STATE;
        set.header.size = (uint)Marshal.SizeOf<CcdNative.DISPLAYCONFIG_SET_ADVANCED_COLOR_STATE>();
        set.header.adapterId = adapterId;
        set.header.id = targetId;
        set.value = enable ? 1u : 0u;

        int rc = CcdNative.DisplayConfigSetDeviceInfo(ref set);
        return rc == CcdNative.ERROR_SUCCESS
            ? (0, $"Set HDR {(enable ? "on" : "off")} on {actual.DisplayLabel} (rc=0).")
            : (rc, $"Set HDR {(enable ? "on" : "off")} failed: {CcdNative.FormatWin32Error(rc)}");
    }

    private static int? GetDpiScalePercent(CcdNative.LUID adapterId, uint sourceId)
    {
        var (rc, req) = QueryRawDpiScale(adapterId, sourceId);
        return rc == CcdNative.ERROR_SUCCESS
            ? CcdNative.ResolveDpiPercent(req.minScaleRel, req.curScaleRel)
            : null;
    }

    private static (int ExitCode, string Message) ApplyDpiScale(
        CcdNative.LUID adapterId,
        uint sourceId,
        int targetPercent)
    {
        var (getRc, get) = QueryRawDpiScale(adapterId, sourceId);
        if (getRc != CcdNative.ERROR_SUCCESS)
        {
            return (getRc, $"Failed to query DPI scale range: {CcdNative.FormatWin32Error(getRc)}");
        }

        if (!CcdNative.TryComputeRelativeDpi(targetPercent, get.minScaleRel, get.maxScaleRel, out int relScale, out string error))
        {
            return (CcdNative.ERROR_NOT_SUPPORTED, error);
        }

        if (get.curScaleRel == relScale)
        {
            return (0, string.Create(CultureInfo.InvariantCulture, $"DPI scale already {targetPercent}%."));
        }

        var set = new CcdNative.DISPLAYCONFIG_SOURCE_DPI_SCALE_SET();
        set.header.type = CcdNative.DISPLAYCONFIG_DEVICE_INFO_SET_DPI_SCALE;
        set.header.size = (uint)Marshal.SizeOf<CcdNative.DISPLAYCONFIG_SOURCE_DPI_SCALE_SET>();
        set.header.adapterId = adapterId;
        set.header.id = sourceId;
        set.scaleRel = relScale;

        int setRc = CcdNative.DisplayConfigSetDeviceInfo(ref set);
        return setRc == CcdNative.ERROR_SUCCESS
            ? (0, string.Create(CultureInfo.InvariantCulture, $"Set DPI scale to {targetPercent}% (rc=0)."))
            : (setRc, string.Create(CultureInfo.InvariantCulture, $"Set DPI scale to {targetPercent}% failed: {CcdNative.FormatWin32Error(setRc)}"));
    }

    private static string GetAdapterName(CcdNative.LUID adapterId)
    {
        var req = new CcdNative.DISPLAYCONFIG_ADAPTER_NAME();
        req.header.type = CcdNative.DISPLAYCONFIG_DEVICE_INFO_GET_ADAPTER_NAME;
        req.header.size = (uint)Marshal.SizeOf<CcdNative.DISPLAYCONFIG_ADAPTER_NAME>();
        req.header.adapterId = adapterId;

        return CcdNative.DisplayConfigGetDeviceInfo(ref req) == CcdNative.ERROR_SUCCESS
            ? req.adapterDevicePath ?? string.Empty
            : string.Empty;
    }
}
