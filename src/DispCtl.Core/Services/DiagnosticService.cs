using System.Globalization;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;
using DispCtl.Core.Backend;
using DispCtl.Core.Models;

namespace DispCtl.Core.Services;

/// <summary>
/// Builds and formats privacy-safe diagnostic dumps for troubleshooting and GitHub bug reports.
/// </summary>
public static class DiagnosticService
{
    public static string SanitizePaths(
        string text,
        string? localAppData = null,
        string? appData = null,
        string? userProfile = null)
    {
        if (string.IsNullOrEmpty(text))
        {
            return text;
        }

        string localDir = localAppData ?? Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        string roamingDir = appData ?? Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
        string profileDir = userProfile ?? Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);

        var replacements = new List<(string Prefix, string Token)>(3);
        AddIfPresent(replacements, localDir, "<LOCALAPPDATA>");
        AddIfPresent(replacements, roamingDir, "<APPDATA>");
        AddIfPresent(replacements, profileDir, "<USERPROFILE>");

        // Replace longest prefix first so %LOCALAPPDATA% is not partially masked as %USERPROFILE%\AppData\Local.
        replacements.Sort((a, b) => b.Prefix.Length.CompareTo(a.Prefix.Length));

        string result = text;
        foreach (var (prefix, token) in replacements)
        {
            result = ReplaceCaseInsensitive(result, prefix, token);
        }

        return result;
    }

    public static DiagnosticReport BuildReport(
        IDisplayBackend backend,
        string configPath,
        string? logPath = null,
        string? localAppData = null,
        string? appData = null,
        string? userProfile = null)
    {
        ArgumentNullException.ThrowIfNull(backend);
        ArgumentException.ThrowIfNullOrWhiteSpace(configPath);

        string Sanitize(string value) => SanitizePaths(value, localAppData, appData, userProfile);

        var environment = new EnvironmentDiagnostics
        {
            OsDescription = RuntimeInformation.OSDescription,
            OsVersion = Environment.OSVersion.VersionString,
            OsArchitecture = RuntimeInformation.OSArchitecture.ToString(),
            ProcessArchitecture = RuntimeInformation.ProcessArchitecture.ToString(),
            FrameworkDescription = RuntimeInformation.FrameworkDescription,
            ProcessName = Path.GetFileName(Environment.ProcessPath ?? "dispctl")
        };

        var displays = backend.QueryDisplays();
        BackendDiagnostics? backendDiag = backend is IDiagnosticDisplayBackend diagBackend
            ? diagBackend.QueryDiagnostics()
            : null;

        bool configExists = File.Exists(configPath);
        string? loadError = null;
        ProfileConfig? loadedConfig = null;
        string? activeMatch = null;
        if (configExists)
        {
            try
            {
                loadedConfig = ProfileStore.Load(configPath);
                activeMatch = ProfilePlanner.FindMatchingProfileName(loadedConfig, displays);
            }
            catch (Exception ex)
            {
                loadError = Sanitize(ex.Message);
            }
        }

        var configDiag = new ConfigDiagnostics
        {
            ResolvedPath = Sanitize(Path.GetFullPath(configPath)),
            Exists = configExists,
            LoadError = loadError,
            MonitorCount = loadedConfig?.Monitors.Count ?? 0,
            ProfileCount = loadedConfig?.Profiles.Count ?? 0,
            ActiveMatchingProfile = activeMatch,
            LoadedConfig = loadedConfig
        };

        string? recentLogPath = null;
        string? recentLogTail = null;
        if (!string.IsNullOrWhiteSpace(logPath))
        {
            string? tail = DebugLogWriter.ReadTail(logPath);
            if (tail is not null)
            {
                recentLogPath = Sanitize(Path.GetFullPath(logPath));
                recentLogTail = Sanitize(tail);
            }
        }

        return new DiagnosticReport
        {
            ToolVersion = CommandRunner.Version,
            GeneratedAtUtc = DateTime.UtcNow.ToString("yyyy-MM-ddTHH:mm:ss.fffZ", CultureInfo.InvariantCulture),
            Environment = environment,
            Displays = displays,
            Backend = backendDiag,
            Config = configDiag,
            RecentLogPath = recentLogPath,
            RecentLogTail = recentLogTail
        };
    }

    public static string FormatJson(DiagnosticReport report)
    {
        ArgumentNullException.ThrowIfNull(report);
        return JsonSerializer.Serialize(report, DispCtlJsonContext.Default.DiagnosticReport);
    }

    public static string FormatText(DiagnosticReport report)
    {
        ArgumentNullException.ThrowIfNull(report);

        var sb = new StringBuilder();
        sb.AppendLine("=== dispctl Diagnostic Report ===");
        sb.AppendLine(CultureInfo.InvariantCulture, $"Version      : {report.ToolVersion}");
        sb.AppendLine(CultureInfo.InvariantCulture, $"GeneratedUtc : {report.GeneratedAtUtc}");
        sb.AppendLine();

        sb.AppendLine("[Environment]");
        sb.AppendLine(CultureInfo.InvariantCulture, $"  OS          : {report.Environment.OsDescription}");
        sb.AppendLine(CultureInfo.InvariantCulture, $"  OSVersion   : {report.Environment.OsVersion}");
        sb.AppendLine(CultureInfo.InvariantCulture, $"  OSArch      : {report.Environment.OsArchitecture}");
        sb.AppendLine(CultureInfo.InvariantCulture, $"  ProcessArch : {report.Environment.ProcessArchitecture}");
        sb.AppendLine(CultureInfo.InvariantCulture, $"  Runtime     : {report.Environment.FrameworkDescription}");
        sb.AppendLine(CultureInfo.InvariantCulture, $"  Process     : {report.Environment.ProcessName}");
        sb.AppendLine();

        sb.AppendLine(CultureInfo.InvariantCulture, $"[Displays] ({report.Displays.Count})");
        if (report.Displays.Count == 0)
        {
            sb.AppendLine("  (none)");
        }
        else
        {
            foreach (var d in report.Displays)
            {
                string state = d.IsActive ? (d.IsPrimary ? "active, primary" : "active") : "detached";
                string kind = d.IsVirtual ? " [virtual]" : string.Empty;
                sb.AppendLine(CultureInfo.InvariantCulture, $"  - {d.DisplayLabel}{kind} ({state})");
                sb.AppendLine(CultureInfo.InvariantCulture, $"    GDI={OrDash(d.GdiDeviceName)} EDID={OrDash(d.Edid)} AdapterLuid={d.AdapterHighPart}:{d.AdapterLowPart} Src={d.SourceId} Tgt={d.TargetId} OutTech={d.OutputTechnology} Conn={d.ConnectorInstance}");
                if (d.IsActive)
                {
                    string hdr = d.HdrSupported ? (d.HdrEnabled == true ? "on" : "off") : "unsupported";
                    string scale = d.ScalePercent.HasValue ? $"{d.ScalePercent.Value}%" : "-";
                    sb.AppendLine(CultureInfo.InvariantCulture, $"    Mode={d.Width}x{d.Height} @ {d.RefreshHz:0.###} Hz ({d.RefreshNumerator}/{d.RefreshDenominator}) pos=({d.PositionX},{d.PositionY}) rot={d.Rotation}deg scale={scale} hdr={hdr}");
                }
                if (!string.IsNullOrWhiteSpace(d.DevicePath))
                {
                    sb.AppendLine(CultureInfo.InvariantCulture, $"    DevicePath={d.DevicePath}");
                }
                if (!string.IsNullOrWhiteSpace(d.AdapterPath))
                {
                    sb.AppendLine(CultureInfo.InvariantCulture, $"    AdapterPath={d.AdapterPath}");
                }
            }
        }
        sb.AppendLine();

        sb.AppendLine("[Config]");
        sb.AppendLine(CultureInfo.InvariantCulture, $"  Path     : {report.Config.ResolvedPath}");
        sb.AppendLine(CultureInfo.InvariantCulture, $"  Exists   : {report.Config.Exists}");
        if (!string.IsNullOrEmpty(report.Config.LoadError))
        {
            sb.AppendLine(CultureInfo.InvariantCulture, $"  Error    : {report.Config.LoadError}");
        }
        else if (report.Config.LoadedConfig is not null)
        {
            sb.AppendLine(CultureInfo.InvariantCulture, $"  Monitors : {report.Config.MonitorCount}");
            sb.AppendLine(CultureInfo.InvariantCulture, $"  Profiles : {report.Config.ProfileCount}");
            sb.AppendLine(CultureInfo.InvariantCulture, $"  Active   : {OrDash(report.Config.ActiveMatchingProfile)}");

            foreach (var (key, alias) in report.Config.LoadedConfig.Monitors)
            {
                sb.AppendLine(
                    CultureInfo.InvariantCulture,
                    $"    alias '{key}': name={OrDash(alias.Name)} edid={OrDash(alias.Edid)} gdi={OrDash(alias.GdiDevice)} hasDevicePath={!string.IsNullOrWhiteSpace(alias.DevicePath)}");
            }

            foreach (var (name, profile) in report.Config.LoadedConfig.Profiles)
            {
                sb.AppendLine(
                    CultureInfo.InvariantCulture,
                    $"    profile '{name}': displays={profile.Displays.Count} unlisted={profile.Unlisted}");
                foreach (var entry in profile.Displays)
                {
                    string res = entry.Width.HasValue && entry.Height.HasValue
                        ? $"{entry.Width.Value}x{entry.Height.Value}"
                        : "-";
                    string hz = entry.RefreshHz.HasValue
                        ? string.Create(CultureInfo.InvariantCulture, $"{entry.RefreshHz.Value:0.##}Hz")
                        : "-";
                    string pos = entry.X.HasValue || entry.Y.HasValue
                        ? string.Create(CultureInfo.InvariantCulture, $"({entry.X ?? 0},{entry.Y ?? 0})")
                        : "-";
                    string hdr = entry.Hdr.HasValue ? (entry.Hdr.Value ? "on" : "off") : "-";
                    string scale = entry.ScalePercent.HasValue
                        ? string.Create(CultureInfo.InvariantCulture, $"{entry.ScalePercent.Value}%")
                        : "-";
                    sb.AppendLine(
                        CultureInfo.InvariantCulture,
                        $"      - monitor='{entry.Monitor}' res={res} hz={hz} pos={pos} primary={entry.Primary?.ToString() ?? "-"} rot={entry.Rotation?.ToString(CultureInfo.InvariantCulture) ?? "-"} hdr={hdr} scale={scale}");
                }
            }
        }
        sb.AppendLine();

        if (report.Backend is not null)
        {
            sb.AppendLine(CultureInfo.InvariantCulture, $"[Backend Probes] ({report.Backend.Probes.Count})");
            foreach (var p in report.Backend.Probes)
            {
                string state = p.IsActive ? "active" : "detached";
                sb.AppendLine(CultureInfo.InvariantCulture, $"  - {p.DisplayLabel} ({state}, src={p.SourceId}, tgt={p.TargetId}, gdi={OrDash(p.GdiDeviceName)})");
                sb.AppendLine(
                    CultureInfo.InvariantCulture,
                    $"    HDR: rc={FmtOpt(p.HdrQueryRc)} raw={(p.HdrRawValue.HasValue ? $"0x{p.HdrRawValue.Value:X}" : "-")} bpc={FmtOpt(p.HdrBitsPerColorChannel)}");
                sb.AppendLine(
                    CultureInfo.InvariantCulture,
                    $"    DPI: rc={FmtOpt(p.DpiQueryRc)} min={FmtOpt(p.DpiMinRel)} cur={FmtOpt(p.DpiCurRel)} max={FmtOpt(p.DpiMaxRel)} resolved={(p.ResolvedScalePercent.HasValue ? $"{p.ResolvedScalePercent.Value}%" : "-")}");
                if (p.IsActive || p.DxgiModeCount.HasValue || p.DxgiQueryHr.HasValue)
                {
                    string dxgiWarn = p.IsActive && p.SupportedGdiModes.Count > 0 && (p.DxgiModeCount is null or 0)
                        ? " [WARNING: GDI/DXGI mismatch - 0 DXGI modes]"
                        : string.Empty;
                    string hrText = p.DxgiQueryHr.HasValue ? $"0x{p.DxgiQueryHr.Value:X8}" : "-";
                    sb.AppendLine(
                        CultureInfo.InvariantCulture,
                        $"    DXGI: modes={FmtOpt(p.DxgiModeCount)} hr={hrText}{dxgiWarn}");
                }
                if (p.SupportedGdiModes.Count > 0)
                {
                    sb.AppendLine("    Modes:");
                    foreach (string mode in p.SupportedGdiModes)
                    {
                        sb.AppendLine(CultureInfo.InvariantCulture, $"      {mode}");
                    }
                }
            }
            sb.AppendLine();

            sb.AppendLine(CultureInfo.InvariantCulture, $"[DXGI Outputs] ({report.Backend.DxgiOutputs.Count})");
            if (report.Backend.DxgiOutputs.Count == 0)
            {
                sb.AppendLine("  (none)");
            }
            else
            {
                foreach (var o in report.Backend.DxgiOutputs)
                {
                    sb.AppendLine(
                        CultureInfo.InvariantCulture,
                        $"  - {o.DeviceName} adapter='{o.AdapterDescription}' luid={o.AdapterHighPart}:{o.AdapterLowPart} attached={o.AttachedToDesktop} rect=({o.Left},{o.Top},{o.Width}x{o.Height}) modesRgba={o.ModeCountRgba} hr=0x{o.QueryHr:X8}");
                }
            }
            sb.AppendLine();

            sb.AppendLine(CultureInfo.InvariantCulture, $"[Raw CCD Paths] ({report.Backend.TotalRawPaths})");
            foreach (var rp in report.Backend.RawPaths)
            {
                sb.AppendLine(
                    CultureInfo.InvariantCulture,
                    $"  [{rp.Index}] luid={rp.AdapterHighPart}:{rp.AdapterLowPart} src={rp.SourceId}(mode={FormatModeIdx(rp.SourceModeIdx)},st=0x{rp.SourceStatusFlags:X}) tgt={rp.TargetId}(mode={FormatModeIdx(rp.TargetModeIdx)},st=0x{rp.TargetStatusFlags:X},avail={rp.TargetAvailable}) active={rp.IsActive} flags=0x{rp.Flags:X} outTech={rp.OutputTechnology} rot={rp.Rotation} scale={rp.Scaling} hz={rp.RefreshNumerator}/{rp.RefreshDenominator} scan={rp.ScanLineOrdering}");
            }
            sb.AppendLine();

            sb.AppendLine(CultureInfo.InvariantCulture, $"[Raw CCD Modes] ({report.Backend.TotalRawModes})");
            foreach (var rm in report.Backend.RawModes)
            {
                if (rm.InfoType == 1)
                {
                    sb.AppendLine(
                        CultureInfo.InvariantCulture,
                        $"  [{rm.Index}] SOURCE id={rm.Id} luid={rm.AdapterHighPart}:{rm.AdapterLowPart} {rm.Width}x{rm.Height} pos=({rm.PositionX},{rm.PositionY}) pixFmt={rm.PixelFormat}");
                }
                else if (rm.InfoType == 2)
                {
                    sb.AppendLine(
                        CultureInfo.InvariantCulture,
                        $"  [{rm.Index}] TARGET id={rm.Id} luid={rm.AdapterHighPart}:{rm.AdapterLowPart} active={rm.ActiveWidth}x{rm.ActiveHeight} vSync={rm.VSyncNumerator}/{rm.VSyncDenominator} scan={rm.ScanLineOrdering}");
                }
                else
                {
                    sb.AppendLine(
                        CultureInfo.InvariantCulture,
                        $"  [{rm.Index}] TYPE({rm.InfoType}) id={rm.Id} luid={rm.AdapterHighPart}:{rm.AdapterLowPart}");
                }
            }
            sb.AppendLine();
        }

        if (!string.IsNullOrEmpty(report.RecentLogPath))
        {
            sb.AppendLine(CultureInfo.InvariantCulture, $"[Recent Log] ({report.RecentLogPath})");
            sb.AppendLine(string.IsNullOrEmpty(report.RecentLogTail) ? "  (empty)" : report.RecentLogTail);
        }

        return sb.ToString().TrimEnd();
    }

    private static void AddIfPresent(List<(string Prefix, string Token)> list, string? prefix, string token)
    {
        if (string.IsNullOrWhiteSpace(prefix))
        {
            return;
        }

        string backslash = prefix.TrimEnd('\\', '/').Replace('/', '\\');
        string forward = backslash.Replace('\\', '/');
        list.Add((backslash, token));
        if (!string.Equals(forward, backslash, StringComparison.Ordinal))
        {
            list.Add((forward, token));
        }
    }

    private static string ReplaceCaseInsensitive(string input, string search, string replacement)
    {
        if (string.IsNullOrEmpty(search))
        {
            return input;
        }

        int index = input.IndexOf(search, StringComparison.OrdinalIgnoreCase);
        if (index < 0)
        {
            return input;
        }

        var sb = new StringBuilder(input.Length);
        int start = 0;
        while (index >= 0)
        {
            sb.Append(input, start, index - start);
            sb.Append(replacement);
            start = index + search.Length;
            index = input.IndexOf(search, start, StringComparison.OrdinalIgnoreCase);
        }

        sb.Append(input, start, input.Length - start);
        return sb.ToString();
    }

    private static string OrDash(string? value) => string.IsNullOrWhiteSpace(value) ? "-" : value;

    private static string FmtOpt<T>(T? value) where T : struct =>
        value.HasValue ? Convert.ToString(value.Value, CultureInfo.InvariantCulture) ?? "-" : "-";

    private static string FormatModeIdx(uint idx) =>
        idx == uint.MaxValue ? "none" : idx.ToString(CultureInfo.InvariantCulture);
}
