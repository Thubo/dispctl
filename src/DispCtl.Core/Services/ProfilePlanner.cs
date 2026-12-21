using DispCtl.Core.Interop;
using DispCtl.Core.Models;

namespace DispCtl.Core.Services;

/// <summary>
/// Options for ad-hoc `dispctl set` commands.
/// </summary>
public sealed class AdHocSetOptions
{
    public required string MonitorSelector { get; init; }
    public uint? Width { get; init; }
    public uint? Height { get; init; }
    public double? RefreshHz { get; init; }
    public int? X { get; init; }
    public int? Y { get; init; }
    public bool? Primary { get; init; }
    public bool? Enabled { get; init; }
    public int? Rotation { get; init; }
    public bool? Hdr { get; init; }
    public int? ScalePercent { get; init; }
    public bool Force { get; init; }
}

/// <summary>
/// Resolves profiles and ad-hoc commands into a validated, primary-normalized ApplyPlan.
/// </summary>
public static class ProfilePlanner
{
    public const double MaxRefreshHz = 1000.0;

    public static ApplyPlan BuildProfilePlan(
        string profileName,
        ProfileConfig config,
        IReadOnlyList<DisplayInfo> currentDisplays,
        bool force = false)
    {
        ArgumentNullException.ThrowIfNull(config);
        ArgumentNullException.ThrowIfNull(currentDisplays);

        if (!config.Profiles.TryGetValue(profileName, out var profile))
        {
            return Blocked($"Profile '{profileName}' not found.");
        }

        if (profile.Displays.Count == 0)
        {
            return Blocked($"Profile '{profileName}' does not define any displays.");
        }

        bool keepUnlisted = string.Equals(profile.Unlisted, UnlistedBehaviors.Keep, StringComparison.OrdinalIgnoreCase);
        if (!keepUnlisted && !string.Equals(profile.Unlisted, UnlistedBehaviors.Disable, StringComparison.OrdinalIgnoreCase))
        {
            return Blocked($"Profile '{profileName}' has invalid unlisted value '{profile.Unlisted}'. Expected 'disable' or 'keep'.");
        }

        var claimed = new HashSet<DisplayTargetKey>();
        var planned = new List<PlannedDisplay>();
        var warnings = new List<string>();

        foreach (var entry in profile.Displays)
        {
            if (string.IsNullOrWhiteSpace(entry.Monitor))
            {
                warnings.Add("Skipping profile entry with empty 'monitor' field.");
                continue;
            }

            string? validationError = ValidateModeValues(entry.Width, entry.Height, entry.RefreshHz, entry.Rotation, entry.ScalePercent, $"Profile '{profileName}' entry '{entry.Monitor}'");
            if (validationError is not null)
            {
                return Blocked(validationError);
            }

            var match = MonitorMatcher.Match(entry.Monitor, config, currentDisplays, claimed);
            if (match.Display is null)
            {
                warnings.Add($"Monitor '{entry.Monitor}' was not found among available displays and will be skipped.");
                continue;
            }

            var disp = match.Display;
            claimed.Add(disp.TargetKey);

            if (entry.Hdr == true && disp.IsActive && !disp.HdrSupported)
            {
                warnings.Add($"Monitor '{disp.DisplayLabel}' does not report HDR support; enabling HDR may fail.");
            }

            planned.Add(new PlannedDisplay
            {
                Display = disp,
                Selector = entry.Monitor,
                MatchTier = match.Tier,
                Width = entry.Width ?? disp.Width,
                Height = entry.Height ?? disp.Height,
                RefreshHz = entry.RefreshHz ?? (disp.IsActive ? disp.RefreshHz : 0),
                X = entry.X ?? (disp.IsActive ? disp.PositionX : 0),
                Y = entry.Y ?? (disp.IsActive ? disp.PositionY : 0),
                Primary = entry.Primary ?? false,
                Rotation = entry.Rotation ?? disp.Rotation,
                Hdr = entry.Hdr,
                ScalePercent = entry.ScalePercent,
                KeptImplicitly = false
            });
        }

        if (keepUnlisted)
        {
            foreach (var disp in currentDisplays.Where(d => d.IsActive && !claimed.Contains(d.TargetKey)))
            {
                claimed.Add(disp.TargetKey);
                planned.Add(CreateKeptDisplay(disp, primary: false));
            }
        }

        if (planned.Count == 0 && !force)
        {
            return BlockedWithWarnings(
                $"Profile '{profileName}'",
                warnings,
                [],
                "Refusing to apply: zero matched displays would remain active. Use --force to override.");
        }

        return FinalizePlan($"Profile '{profileName}'", planned, currentDisplays, warnings);
    }

    public static ApplyPlan BuildAdHocPlan(
        AdHocSetOptions options,
        ProfileConfig? config,
        IReadOnlyList<DisplayInfo> currentDisplays)
    {
        ArgumentNullException.ThrowIfNull(options);
        ArgumentNullException.ThrowIfNull(currentDisplays);

        string? validationError = ValidateModeValues(options.Width, options.Height, options.RefreshHz, options.Rotation, options.ScalePercent, $"Set '{options.MonitorSelector}'");
        if (validationError is not null)
        {
            return Blocked(validationError);
        }

        var claimed = new HashSet<DisplayTargetKey>();
        var warnings = new List<string>();
        var match = MonitorMatcher.Match(options.MonitorSelector, config, currentDisplays, claimed);

        if (match.Display is null)
        {
            return Blocked($"Monitor '{options.MonitorSelector}' not found among available displays.");
        }

        var target = match.Display;
        bool willEnable = options.Enabled ?? true;

        if (willEnable && options.Hdr == true && target.IsActive && !target.HdrSupported)
        {
            warnings.Add($"Monitor '{target.DisplayLabel}' does not report HDR support; enabling HDR may fail.");
        }

        var planned = new List<PlannedDisplay>();
        foreach (var disp in currentDisplays)
        {
            if (disp.TargetKey == target.TargetKey)
            {
                if (!willEnable)
                {
                    continue;
                }

                planned.Add(new PlannedDisplay
                {
                    Display = disp,
                    Selector = options.MonitorSelector,
                    MatchTier = match.Tier,
                    Width = options.Width ?? disp.Width,
                    Height = options.Height ?? disp.Height,
                    RefreshHz = options.RefreshHz ?? (disp.IsActive ? disp.RefreshHz : 0),
                    X = options.X ?? (disp.IsActive ? disp.PositionX : 0),
                    Y = options.Y ?? (disp.IsActive ? disp.PositionY : 0),
                    Primary = options.Primary ?? disp.IsPrimary,
                    Rotation = options.Rotation ?? disp.Rotation,
                    Hdr = options.Hdr,
                    ScalePercent = options.ScalePercent,
                    KeptImplicitly = false
                });
            }
            else if (disp.IsActive)
            {
                planned.Add(CreateKeptDisplay(disp, primary: options.Primary != true && disp.IsPrimary));
            }
        }

        if (planned.Count == 0 && !options.Force)
        {
            return BlockedWithWarnings(
                $"Set '{options.MonitorSelector}'",
                warnings,
                currentDisplays.ToList(),
                "Refusing to disable the last active display. Use --force to override.");
        }

        return FinalizePlan($"Set '{options.MonitorSelector}'", planned, currentDisplays, warnings);
    }

    /// <summary>
    /// Captures all currently active displays as a rollback plan for --confirm auto-revert.
    /// </summary>
    public static IReadOnlyList<PlannedDisplay> CaptureRollbackDisplays(IReadOnlyList<DisplayInfo> currentDisplays)
    {
        ArgumentNullException.ThrowIfNull(currentDisplays);

        return currentDisplays
            .Where(d => d.IsActive)
            .Select(d => CreateKeptDisplay(d, primary: d.IsPrimary) with
            {
                Hdr = d.HdrSupported ? d.HdrEnabled : null,
                ScalePercent = d.ScalePercent
            })
            .OrderByDescending(d => d.Primary)
            .ToList();
    }

    /// <summary>
    /// Returns the name of the first profile whose expected active displays match the current live state,
    /// or null if no saved profile matches.
    /// </summary>
    public static string? FindMatchingProfileName(ProfileConfig config, IReadOnlyList<DisplayInfo> currentDisplays)
    {
        ArgumentNullException.ThrowIfNull(config);
        ArgumentNullException.ThrowIfNull(currentDisplays);

        var activeKeys = currentDisplays
            .Where(d => d.IsActive)
            .Select(d => d.TargetKey)
            .ToHashSet();

        if (activeKeys.Count == 0)
        {
            return null;
        }

        foreach (var (name, profile) in config.Profiles)
        {
            if (profile.Displays.Count == 0)
            {
                continue;
            }

            if (MatchesProfile(profile, config, currentDisplays, activeKeys))
            {
                return name;
            }
        }

        return null;
    }

    private static bool MatchesProfile(
        DisplayProfile profile,
        ProfileConfig config,
        IReadOnlyList<DisplayInfo> currentDisplays,
        HashSet<DisplayTargetKey> activeKeys)
    {
        var primaryEntry = profile.Displays.FirstOrDefault(e => e.Primary == true);
        int shiftX = primaryEntry?.X ?? 0;
        int shiftY = primaryEntry?.Y ?? 0;

        var claimed = new HashSet<DisplayTargetKey>();

        foreach (var entry in profile.Displays)
        {
            if (string.IsNullOrWhiteSpace(entry.Monitor))
            {
                return false;
            }

            var match = MonitorMatcher.Match(entry.Monitor, config, currentDisplays, claimed);
            if (match.Display is not { IsActive: true } disp)
            {
                return false;
            }

            claimed.Add(disp.TargetKey);

            if (entry.Primary.HasValue && entry.Primary.Value != disp.IsPrimary)
            {
                return false;
            }

            if (entry.Width.HasValue && entry.Width.Value != disp.Width)
            {
                return false;
            }

            if (entry.Height.HasValue && entry.Height.Value != disp.Height)
            {
                return false;
            }

            if (entry.X.HasValue && (entry.X.Value - shiftX) != disp.PositionX)
            {
                return false;
            }

            if (entry.Y.HasValue && (entry.Y.Value - shiftY) != disp.PositionY)
            {
                return false;
            }

            if (entry.Rotation.HasValue && entry.Rotation.Value != disp.Rotation)
            {
                return false;
            }

            if (entry.RefreshHz.HasValue &&
                entry.RefreshHz.Value > 0 &&
                Math.Abs(entry.RefreshHz.Value - disp.RefreshHz) > 1.5)
            {
                return false;
            }

            if (entry.Hdr.HasValue && disp.HdrEnabled != entry.Hdr.Value)
            {
                return false;
            }

            if (entry.ScalePercent.HasValue && disp.ScalePercent != entry.ScalePercent.Value)
            {
                return false;
            }
        }

        return claimed.SetEquals(activeKeys);
    }

    /// <summary>
    /// Validates a single display profile definition without matching it against live hardware.
    /// Returns null if valid, or a descriptive error message otherwise.
    /// </summary>
    public static string? ValidateProfile(string profileName, DisplayProfile? profile)
    {
        if (profile is null)
        {
            return $"Profile '{profileName}' cannot be null.";
        }

        string unlisted = profile.Unlisted ?? UnlistedBehaviors.Disable;
        if (!string.Equals(unlisted, UnlistedBehaviors.Disable, StringComparison.OrdinalIgnoreCase) &&
            !string.Equals(unlisted, UnlistedBehaviors.Keep, StringComparison.OrdinalIgnoreCase))
        {
            return $"Profile '{profileName}' has invalid unlisted value '{unlisted}'. Expected 'disable' or 'keep'.";
        }

        if (profile.Displays is null || profile.Displays.Count == 0)
        {
            return $"Profile '{profileName}' must define at least one display.";
        }

        for (int i = 0; i < profile.Displays.Count; i++)
        {
            var entry = profile.Displays[i];
            if (entry is null)
            {
                return $"Profile '{profileName}' display entry #{i + 1} cannot be null.";
            }

            if (string.IsNullOrWhiteSpace(entry.Monitor))
            {
                return $"Profile '{profileName}' display entry #{i + 1} must have a non-empty 'monitor' field.";
            }

            if (entry.Monitor.Contains('\0') || entry.Monitor.Contains('\r') || entry.Monitor.Contains('\n'))
            {
                return $"Profile '{profileName}' display entry #{i + 1} 'monitor' field cannot contain control characters.";
            }

            string? error = ValidateModeValues(
                entry.Width,
                entry.Height,
                entry.RefreshHz,
                entry.Rotation,
                entry.ScalePercent,
                $"Profile '{profileName}' entry '{entry.Monitor}'");
            if (error is not null)
            {
                return error;
            }
        }

        return null;
    }

    private static string? ValidateModeValues(uint? width, uint? height, double? refreshHz, int? rotation, int? scalePercent, string context)
    {
        if (width == 0)
        {
            return $"{context}: width must be greater than 0.";
        }

        if (height == 0)
        {
            return $"{context}: height must be greater than 0.";
        }

        if (refreshHz.HasValue && (!double.IsFinite(refreshHz.Value) || refreshHz.Value <= 0 || refreshHz.Value > MaxRefreshHz))
        {
            return $"{context}: refreshHz must be a finite number between 0 and {MaxRefreshHz}.";
        }

        if (rotation.HasValue && rotation.Value is not (0 or 90 or 180 or 270))
        {
            return $"{context}: rotation must be 0, 90, 180, or 270.";
        }

        if (scalePercent.HasValue && !CcdNative.IsValidDpiScale(scalePercent.Value))
        {
            return $"{context}: scale must be one of {string.Join(", ", CcdNative.SupportedDpiScales)}%.";
        }

        return null;
    }

    private static PlannedDisplay CreateKeptDisplay(DisplayInfo disp, bool primary) => new()
    {
        Display = disp,
        Selector = disp.DisplayLabel,
        MatchTier = "kept",
        Width = disp.Width,
        Height = disp.Height,
        RefreshHz = disp.RefreshHz,
        X = disp.PositionX,
        Y = disp.PositionY,
        Primary = primary,
        Rotation = disp.Rotation,
        KeptImplicitly = true
    };

    private static ApplyPlan FinalizePlan(
        string description,
        List<PlannedDisplay> planned,
        IReadOnlyList<DisplayInfo> currentDisplays,
        List<string> warnings)
    {
        var normalized = NormalizePrimaryAndOrigin(planned, warnings);
        var activeKeys = normalized.Select(p => p.Display.TargetKey).ToHashSet();
        var disabled = currentDisplays.Where(d => !activeKeys.Contains(d.TargetKey)).ToList();

        return new ApplyPlan
        {
            Description = description,
            ActiveDisplays = normalized,
            DisabledDisplays = disabled,
            Warnings = warnings
        };
    }

    private static List<PlannedDisplay> NormalizePrimaryAndOrigin(List<PlannedDisplay> displays, List<string> warnings)
    {
        if (displays.Count == 0)
        {
            return displays;
        }

        int primaryIdx = displays.FindIndex(d => d.Primary);
        if (primaryIdx < 0)
        {
            // Prefer a display already positioned at (0,0), otherwise promote the first display.
            primaryIdx = displays.FindIndex(d => d.X == 0 && d.Y == 0);
            if (primaryIdx < 0)
            {
                primaryIdx = 0;
            }
        }
        else if (displays.Count(d => d.Primary) > 1)
        {
            warnings.Add($"Multiple displays marked as primary; keeping '{displays[primaryIdx].Display.DisplayLabel}' as primary.");
        }

        int shiftX = displays[primaryIdx].X;
        int shiftY = displays[primaryIdx].Y;

        var result = new List<PlannedDisplay>(displays.Count);
        for (int i = 0; i < displays.Count; i++)
        {
            var d = displays[i];
            result.Add(d with
            {
                Primary = i == primaryIdx,
                X = d.X - shiftX,
                Y = d.Y - shiftY
            });
        }

        // Order primary first for readable output and predictable source allocation.
        return result
            .OrderByDescending(d => d.Primary)
            .ToList();
    }

    private static ApplyPlan Blocked(string error) => BlockedWithWarnings("Blocked", [], [], error);

    private static ApplyPlan BlockedWithWarnings(
        string description,
        IReadOnlyList<string> warnings,
        IReadOnlyList<DisplayInfo> disabledDisplays,
        string error) => new()
    {
        Description = description,
        ActiveDisplays = [],
        DisabledDisplays = disabledDisplays,
        Warnings = warnings,
        BlockingError = error
    };
}
