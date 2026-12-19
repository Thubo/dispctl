using System.Globalization;
using System.Reflection;
using System.Text;
using System.Text.Json;
using DispCtl.Core.Backend;
using DispCtl.Core.Interop;
using DispCtl.Core.Models;

namespace DispCtl.Core.Services;

/// <summary>
/// Shared CLI command parser and executor used by both dispctl.exe and dispctlw.exe.
/// Exit codes: 0 = success, 1 = runtime/Win32 failure, 2 = invalid arguments/config, 3 = reverted (not confirmed).
/// </summary>
public sealed class CommandRunner
{
    public const int RevertedExitCode = 3;
    public const int DefaultConfirmSeconds = 15;
    public const int MaxConfirmSeconds = 120;

    private static readonly char[] ForbiddenControlChars = ['\0', '\r', '\n'];

    private static readonly HashSet<string> NoFlags = new(StringComparer.OrdinalIgnoreCase);
    private static readonly HashSet<string> NoValues = new(StringComparer.OrdinalIgnoreCase);

    private static readonly HashSet<string> ListFlags = new(StringComparer.OrdinalIgnoreCase) { "json" };
    private static readonly HashSet<string> ConfigValues = new(StringComparer.OrdinalIgnoreCase) { "config" };
    private static readonly HashSet<string> ApplyFlags = new(StringComparer.OrdinalIgnoreCase) { "dry-run", "force", "confirm" };
    private static readonly HashSet<string> ConfirmOptionalValues = new(StringComparer.OrdinalIgnoreCase) { "confirm" };
    private static readonly HashSet<string> SetFlags = new(StringComparer.OrdinalIgnoreCase) { "dry-run", "force", "primary", "enable", "disable", "confirm" };
    private static readonly HashSet<string> SetValues = new(StringComparer.OrdinalIgnoreCase) { "monitor", "res", "refresh", "pos", "rotation", "hdr", "scale", "config" };
    private static readonly HashSet<string> ShortcutValues = new(StringComparer.OrdinalIgnoreCase) { "out", "name", "icon", "config" };

    private readonly IDisplayBackend _backend;
    private readonly IConfirmationPrompt _confirmationPrompt;

    public CommandRunner(IDisplayBackend backend, IConfirmationPrompt? confirmationPrompt = null)
    {
        ArgumentNullException.ThrowIfNull(backend);
        _backend = backend;
        _confirmationPrompt = confirmationPrompt ?? new ConsoleConfirmationPrompt();
    }

    public static string Version { get; } = ReadAssemblyVersion();

    public CommandResult Execute(string[] args, string? baseDir = null, string? appDataDir = null)
    {
        ArgumentNullException.ThrowIfNull(args);

        if (args.Length == 0)
        {
            return Ok(GetUsage());
        }

        string command = args[0].ToLowerInvariant();
        if (command is "-h" or "--help" or "help")
        {
            return Ok(GetUsage());
        }

        if (command is "-v" or "--version" or "version")
        {
            return Ok($"dispctl {Version}");
        }

        var rest = args.Skip(1).ToArray();
        try
        {
            return command switch
            {
                "list" => RunList(rest),
                "profiles" => RunProfiles(rest, baseDir, appDataDir),
                "save" => RunSave(rest, baseDir, appDataDir),
                "apply" => RunApply(rest, baseDir, appDataDir),
                "set" => RunSet(rest, baseDir, appDataDir),
                "shortcut" => RunShortcut(rest, baseDir, appDataDir),
                _ => UsageError($"Unknown command '{args[0]}'.\n\n{GetUsage()}")
            };
        }
        catch (FileNotFoundException ex)
        {
            return UsageError(ex.Message);
        }
        catch (InvalidDataException ex)
        {
            return UsageError(ex.Message);
        }
        catch (ArgumentException ex)
        {
            return UsageError(ex.Message);
        }
        catch (Exception ex)
        {
            return Fail(ex.Message);
        }
    }

    private CommandResult RunList(string[] args)
    {
        var opts = ParseArgs(args, ListFlags, NoValues, maxPositionals: 0);
        bool json = opts.HasFlag("json");
        var displays = _backend.QueryDisplays();

        if (json)
        {
            string payload = JsonSerializer.Serialize(displays.ToList(), DispCtlJsonContext.Default.ListDisplayInfo);
            return Ok(payload);
        }

        var sb = new StringBuilder();
        if (displays.Count == 0)
        {
            sb.AppendLine("No displays detected.");
            return Ok(sb.ToString().TrimEnd());
        }

        foreach (var d in displays)
        {
            string state = d.IsActive ? (d.IsPrimary ? "active, primary" : "active") : "detached";
            string kind = d.IsVirtual ? " [virtual]" : string.Empty;
            sb.AppendLine(CultureInfo.InvariantCulture, $"{d.DisplayLabel}{kind} ({state})");
            sb.AppendLine(CultureInfo.InvariantCulture, $"  GDI   : {(string.IsNullOrWhiteSpace(d.GdiDeviceName) ? "-" : d.GdiDeviceName)}");
            sb.AppendLine(CultureInfo.InvariantCulture, $"  EDID  : {(string.IsNullOrWhiteSpace(d.Edid) ? "-" : d.Edid)}");
            if (d.IsActive)
            {
                string extras = string.Empty;
                if (d.ScalePercent.HasValue)
                {
                    extras += string.Create(CultureInfo.InvariantCulture, $"  scale={d.ScalePercent.Value}%");
                }
                if (d.HdrSupported)
                {
                    extras += $"  hdr={(d.HdrEnabled == true ? "on" : "off")}";
                }

                sb.AppendLine(CultureInfo.InvariantCulture, $"  Mode  : {d.Width}x{d.Height} @ {d.RefreshHz:0.##} Hz  pos=({d.PositionX},{d.PositionY})  rot={d.Rotation}deg{extras}");
            }
            if (!string.IsNullOrWhiteSpace(d.DevicePath))
            {
                sb.AppendLine(CultureInfo.InvariantCulture, $"  Path  : {d.DevicePath}");
            }
        }

        return Ok(sb.ToString().TrimEnd());
    }

    private CommandResult RunProfiles(string[] args, string? baseDir, string? appDataDir)
    {
        var opts = ParseArgs(args, NoFlags, ConfigValues, maxPositionals: 0);
        string configPath = ProfileStore.ResolveConfigPath(opts.GetValue("config"), baseDir, appDataDir);
        var config = ProfileStore.Load(configPath);

        var sb = new StringBuilder();
        sb.AppendLine(CultureInfo.InvariantCulture, $"Config: {configPath}");
        sb.AppendLine();
        if (config.Profiles.Count == 0)
        {
            sb.AppendLine("No profiles defined.");
            return Ok(sb.ToString().TrimEnd());
        }

        foreach (var kv in config.Profiles)
        {
            sb.AppendLine(CultureInfo.InvariantCulture, $"  {kv.Key}  ({kv.Value.Displays.Count} display(s), unlisted={kv.Value.Unlisted})");
        }

        return Ok(sb.ToString().TrimEnd());
    }

    private CommandResult RunSave(string[] args, string? baseDir, string? appDataDir)
    {
        var opts = ParseArgs(args, NoFlags, ConfigValues, maxPositionals: 1);
        string? profileName = opts.Positionals.FirstOrDefault();
        if (string.IsNullOrWhiteSpace(profileName))
        {
            return UsageError("Usage: dispctl save <profile> [--config <path>]");
        }

        ValidateNoControlChars(profileName, "profile");

        string configPath = ProfileStore.ResolveConfigPath(opts.GetValue("config"), baseDir, appDataDir);
        var displays = _backend.QueryDisplays();
        var config = ProfileStore.SaveSnapshot(configPath, profileName, displays);
        int count = config.Profiles[profileName].Displays.Count;
        return Ok(string.Create(CultureInfo.InvariantCulture, $"Saved profile '{profileName}' ({count} active display(s)) to {configPath}"));
    }

    private CommandResult RunApply(string[] args, string? baseDir, string? appDataDir)
    {
        var opts = ParseArgs(args, ApplyFlags, ConfigValues, maxPositionals: 1, optionalValueFlags: ConfirmOptionalValues);
        string? profileName = opts.Positionals.FirstOrDefault();
        if (string.IsNullOrWhiteSpace(profileName))
        {
            return UsageError("Usage: dispctl apply <profile> [--dry-run] [--confirm [seconds]] [--force] [--config <path>]");
        }

        int? confirmSeconds = ParseConfirmSeconds(opts);
        bool dryRun = opts.HasFlag("dry-run");
        bool force = opts.HasFlag("force");
        string configPath = ProfileStore.ResolveConfigPath(opts.GetValue("config"), baseDir, appDataDir);
        var config = ProfileStore.Load(configPath);
        var displays = _backend.QueryDisplays();
        var plan = ProfilePlanner.BuildProfilePlan(profileName, config, displays, force);

        return ExecutePlan(plan, dryRun, displays, confirmSeconds);
    }

    private CommandResult RunSet(string[] args, string? baseDir, string? appDataDir)
    {
        var opts = ParseArgs(args, SetFlags, SetValues, maxPositionals: 0, optionalValueFlags: ConfirmOptionalValues);
        string? selector = opts.GetValue("monitor");
        if (string.IsNullOrWhiteSpace(selector))
        {
            return UsageError("Usage: dispctl set --monitor <match> [--res <WxH>] [--refresh <hz>] [--pos <X,Y>] [--primary] [--enable|--disable] [--rotation <deg>] [--dry-run] [--confirm [seconds]]");
        }

        int? confirmSeconds = ParseConfirmSeconds(opts);
        bool dryRun = opts.HasFlag("dry-run");
        bool force = opts.HasFlag("force");
        bool enable = opts.HasFlag("enable");
        bool disable = opts.HasFlag("disable");
        if (enable && disable)
        {
            return UsageError("Cannot specify both --enable and --disable.");
        }

        uint? width = null, height = null;
        string? resRaw = opts.GetValue("res");
        if (!string.IsNullOrWhiteSpace(resRaw))
        {
            var parts = resRaw.Split('x', 'X');
            if (parts.Length != 2 ||
                !uint.TryParse(parts[0], NumberStyles.None, CultureInfo.InvariantCulture, out uint w) ||
                !uint.TryParse(parts[1], NumberStyles.None, CultureInfo.InvariantCulture, out uint h) ||
                w == 0 ||
                h == 0)
            {
                return UsageError($"Invalid resolution '{resRaw}'. Expected positive WxH (e.g. 2560x1440).");
            }
            width = w;
            height = h;
        }

        double? refreshHz = null;
        string? refreshRaw = opts.GetValue("refresh");
        if (!string.IsNullOrWhiteSpace(refreshRaw))
        {
            if (!double.TryParse(refreshRaw, NumberStyles.Float, CultureInfo.InvariantCulture, out double hz) ||
                !double.IsFinite(hz) ||
                hz <= 0 ||
                hz > ProfilePlanner.MaxRefreshHz)
            {
                return UsageError($"Invalid refresh rate '{refreshRaw}'. Expected a finite number between 0 and {ProfilePlanner.MaxRefreshHz}.");
            }
            refreshHz = hz;
        }

        int? posX = null, posY = null;
        string? posRaw = opts.GetValue("pos");
        if (!string.IsNullOrWhiteSpace(posRaw))
        {
            var parts = posRaw.Split(',');
            if (parts.Length != 2 ||
                !int.TryParse(parts[0], NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out int x) ||
                !int.TryParse(parts[1], NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out int y))
            {
                return UsageError($"Invalid position '{posRaw}'. Expected X,Y (e.g. 2560,0).");
            }
            posX = x;
            posY = y;
        }

        int? rotation = null;
        string? rotRaw = opts.GetValue("rotation");
        if (!string.IsNullOrWhiteSpace(rotRaw))
        {
            if (!int.TryParse(rotRaw, NumberStyles.None, CultureInfo.InvariantCulture, out int deg) ||
                deg is not (0 or 90 or 180 or 270))
            {
                return UsageError($"Invalid rotation '{rotRaw}'. Expected 0, 90, 180, or 270.");
            }
            rotation = deg;
        }

        bool? hdr = null;
        string? hdrRaw = opts.GetValue("hdr");
        if (!string.IsNullOrWhiteSpace(hdrRaw))
        {
            hdr = hdrRaw.Trim().ToLowerInvariant() switch
            {
                "on" or "true" => true,
                "off" or "false" => false,
                _ => throw new ArgumentException($"Invalid HDR value '{hdrRaw}'. Expected 'on' or 'off'.")
            };
        }

        int? scalePercent = null;
        string? scaleRaw = opts.GetValue("scale");
        if (!string.IsNullOrWhiteSpace(scaleRaw))
        {
            string normalizedScale = scaleRaw.Trim().TrimEnd('%');
            if (!int.TryParse(normalizedScale, NumberStyles.None, CultureInfo.InvariantCulture, out int scale) ||
                !CcdNative.IsValidDpiScale(scale))
            {
                return UsageError($"Invalid scale '{scaleRaw}'. Expected one of {string.Join(", ", CcdNative.SupportedDpiScales)}%.");
            }
            scalePercent = scale;
        }

        string configPath = ProfileStore.ResolveConfigPath(opts.GetValue("config"), baseDir, appDataDir);
        var config = ProfileStore.LoadIfExists(configPath);
        var displays = _backend.QueryDisplays();

        var setOptions = new AdHocSetOptions
        {
            MonitorSelector = selector,
            Width = width,
            Height = height,
            RefreshHz = refreshHz,
            X = posX,
            Y = posY,
            Primary = opts.HasFlag("primary") ? true : null,
            Enabled = disable ? false : (enable ? true : null),
            Rotation = rotation,
            Hdr = hdr,
            ScalePercent = scalePercent,
            Force = force
        };

        var plan = ProfilePlanner.BuildAdHocPlan(setOptions, config, displays);
        return ExecutePlan(plan, dryRun, displays, confirmSeconds);
    }

    private CommandResult RunShortcut(string[] args, string? baseDir, string? appDataDir)
    {
        var opts = ParseArgs(args, NoFlags, ShortcutValues, maxPositionals: 1);
        string? profileName = opts.Positionals.FirstOrDefault();
        if (string.IsNullOrWhiteSpace(profileName))
        {
            return UsageError("Usage: dispctl shortcut <profile> [--out <dir>] [--name <title>] [--icon <path[,index]>] [--config <path>]");
        }

        ValidateNoControlChars(profileName, "profile");

        string? explicitConfig = opts.GetValue("config");
        string resolvedConfig = ProfileStore.ResolveConfigPath(explicitConfig, baseDir, appDataDir);
        var config = ProfileStore.Load(resolvedConfig);
        if (!config.Profiles.ContainsKey(profileName))
        {
            return UsageError($"Profile '{profileName}' not found in '{resolvedConfig}'.");
        }

        string shortcutPath = ShortcutCreator.CreateProfileShortcut(
            profileName,
            opts.GetValue("out"),
            opts.GetValue("name"),
            explicitConfig,
            baseDir,
            opts.GetValue("icon"));

        return Ok($"Created shortcut: {shortcutPath}");
    }

    private CommandResult ExecutePlan(
        ApplyPlan plan,
        bool dryRun,
        IReadOnlyList<DisplayInfo> previousDisplays,
        int? confirmSeconds)
    {
        if (plan.IsBlocked)
        {
            var errSb = new StringBuilder();
            foreach (string w in plan.Warnings)
            {
                errSb.AppendLine(CultureInfo.InvariantCulture, $"WARNING: {w}");
            }
            errSb.Append(plan.BlockingError);
            return UsageError(errSb.ToString());
        }

        var sb = new StringBuilder();
        sb.AppendLine(CultureInfo.InvariantCulture, $"{plan.Description}{(dryRun ? " (dry run)" : string.Empty)}:");
        foreach (string w in plan.Warnings)
        {
            sb.AppendLine(CultureInfo.InvariantCulture, $"  WARNING: {w}");
        }

        foreach (var d in plan.ActiveDisplays)
        {
            string role = d.Primary ? "primary" : "secondary";
            string origin = d.KeptImplicitly ? "kept" : d.MatchTier;
            string extras = string.Empty;
            if (d.Hdr.HasValue)
            {
                extras += $", hdr={(d.Hdr.Value ? "on" : "off")}";
            }
            if (d.ScalePercent.HasValue)
            {
                extras += string.Create(CultureInfo.InvariantCulture, $", scale={d.ScalePercent.Value}%");
            }
            sb.AppendLine(
                CultureInfo.InvariantCulture,
                $"  ACTIVE   {d.Display.DisplayLabel} [{origin}] -> {d.Width}x{d.Height} @ {d.RefreshHz:0.##} Hz, {role} ({d.X},{d.Y}), rot={d.Rotation}deg{extras}");
        }

        foreach (var d in plan.DisabledDisplays)
        {
            sb.AppendLine(CultureInfo.InvariantCulture, $"  DISABLE  {d.DisplayLabel}");
        }

        var result = _backend.ApplyTopology(plan.ActiveDisplays, dryRun);
        foreach (string detail in result.Details)
        {
            sb.AppendLine(CultureInfo.InvariantCulture, $"  DETAIL   {detail}");
        }

        if (!result.Success)
        {
            return new CommandResult
            {
                ExitCode = 1,
                Output = sb.ToString().TrimEnd(),
                Error = result.Message
            };
        }

        sb.AppendLine(CultureInfo.InvariantCulture, $"  RESULT   {result.Message}");

        if (confirmSeconds.HasValue)
        {
            if (dryRun)
            {
                sb.AppendLine(CultureInfo.InvariantCulture, $"  CONFIRM  Would prompt for confirmation ({confirmSeconds.Value}s auto-revert) on a live run.");
                return Ok(sb.ToString().TrimEnd());
            }

            var rollback = ProfilePlanner.CaptureRollbackDisplays(previousDisplays);
            if (rollback.Count == 0)
            {
                sb.AppendLine("  CONFIRM  Skipped rollback prompt (no previously active displays captured).");
                return Ok(sb.ToString().TrimEnd());
            }

            bool keep = _confirmationPrompt.Confirm(confirmSeconds.Value, plan.Description);
            if (keep)
            {
                sb.AppendLine("  CONFIRM  Changes kept.");
                return Ok(sb.ToString().TrimEnd());
            }

            var revertResult = _backend.ApplyTopology(rollback, dryRun: false);
            if (!revertResult.Success)
            {
                return new CommandResult
                {
                    ExitCode = 1,
                    Output = sb.ToString().TrimEnd(),
                    Error = $"Failed to revert display configuration: {revertResult.Message}"
                };
            }

            sb.AppendLine("  CONFIRM  Not confirmed; reverted to previous display configuration.");
            return new CommandResult
            {
                ExitCode = RevertedExitCode,
                Output = sb.ToString().TrimEnd(),
                Error = string.Empty
            };
        }

        return Ok(sb.ToString().TrimEnd());
    }

    private static int? ParseConfirmSeconds(ParsedArgs opts)
    {
        string? raw = opts.GetValue("confirm");
        if (raw is not null)
        {
            if (!int.TryParse(raw, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out int seconds) ||
                seconds < 1 ||
                seconds > MaxConfirmSeconds)
            {
                throw new ArgumentException($"Invalid --confirm timeout '{raw}'. Expected an integer between 1 and {MaxConfirmSeconds} seconds.");
            }

            return seconds;
        }

        return opts.HasFlag("confirm") ? DefaultConfirmSeconds : null;
    }

    private static ParsedArgs ParseArgs(
        string[] args,
        HashSet<string> allowedFlags,
        HashSet<string> allowedValues,
        int maxPositionals,
        HashSet<string>? optionalValueFlags = null)
    {
        var positionals = new List<string>();
        var flags = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var values = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

        for (int i = 0; i < args.Length; i++)
        {
            string arg = args[i];
            if (!arg.StartsWith("--", StringComparison.Ordinal))
            {
                if (positionals.Count >= maxPositionals)
                {
                    throw new ArgumentException($"Unexpected argument '{arg}'.");
                }
                positionals.Add(arg);
                continue;
            }

            string raw = arg[2..];
            int eq = raw.IndexOf('=');
            if (eq >= 0)
            {
                string key = raw[..eq];
                string val = raw[(eq + 1)..];
                bool allowedEq = allowedValues.Contains(key) || (optionalValueFlags?.Contains(key) ?? false);
                if (!allowedEq)
                {
                    throw new ArgumentException($"Unknown option '--{key}'.");
                }
                values[key] = val;
                continue;
            }

            if (optionalValueFlags is not null && optionalValueFlags.Contains(raw))
            {
                if (i + 1 < args.Length &&
                    !args[i + 1].StartsWith("--", StringComparison.Ordinal) &&
                    int.TryParse(args[i + 1], NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out _))
                {
                    values[raw] = args[++i];
                }
                else
                {
                    flags.Add(raw);
                }
                continue;
            }

            if (allowedFlags.Contains(raw))
            {
                flags.Add(raw);
                continue;
            }

            if (!allowedValues.Contains(raw))
            {
                throw new ArgumentException($"Unknown option '--{raw}'.");
            }

            if (i + 1 < args.Length && !args[i + 1].StartsWith("--", StringComparison.Ordinal))
            {
                values[raw] = args[++i];
            }
            else
            {
                throw new ArgumentException($"Option '--{raw}' requires a value.");
            }
        }

        return new ParsedArgs(positionals, flags, values);
    }

    private static void ValidateNoControlChars(string value, string name)
    {
        if (value.IndexOfAny(ForbiddenControlChars) >= 0)
        {
            throw new ArgumentException($"Value for '{name}' cannot contain control characters (CR, LF, or NUL).");
        }
    }

    private static string ReadAssemblyVersion()
    {
        var asm = typeof(CommandRunner).Assembly;
        string? info = asm.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion;
        if (!string.IsNullOrWhiteSpace(info))
        {
            int plusIdx = info.IndexOf('+');
            return plusIdx > 0 ? info[..plusIdx] : info;
        }

        return asm.GetName().Version?.ToString(3) ?? "0.0.0";
    }

    private sealed class ParsedArgs(
        List<string> positionals,
        HashSet<string> flags,
        Dictionary<string, string> values)
    {
        public IReadOnlyList<string> Positionals => positionals;
        public bool HasFlag(string name) => flags.Contains(name);
        public string? GetValue(string name) => values.TryGetValue(name, out var v) ? v : null;
    }

    public static string GetUsage() => """
        dispctl - Native Windows CCD display profile switcher

        Usage:
          dispctl list [--json]
          dispctl profiles [--config <path>]
          dispctl save <profile> [--config <path>]
          dispctl apply <profile> [--dry-run] [--confirm [seconds]] [--force] [--config <path>]
          dispctl set --monitor <match> [--res <WxH>] [--refresh <hz>] [--pos <X,Y>]
                      [--primary] [--enable|--disable] [--rotation <0|90|180|270>]
                      [--hdr <on|off>] [--scale <percent>]
                      [--dry-run] [--confirm [seconds]] [--force] [--config <path>]
          dispctl shortcut <profile> [--out <dir>] [--name <title>] [--icon <path[,index]>] [--config <path>]
          dispctl --version
          dispctl --help
        """;

    private static CommandResult Ok(string output) => new() { ExitCode = 0, Output = output, Error = string.Empty };
    private static CommandResult Fail(string error) => new() { ExitCode = 1, Output = string.Empty, Error = error };
    private static CommandResult UsageError(string error) => new() { ExitCode = 2, Output = string.Empty, Error = error };
}
