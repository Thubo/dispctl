using DispCtl.Core.Models;

namespace DispCtl.Core.Services;

/// <summary>
/// Matches monitor aliases or raw selectors against connected/detached displays
/// using a strict 4-tier priority order without allowing duplicate claims.
/// </summary>
public static class MonitorMatcher
{
    public sealed record MatchResult(DisplayInfo? Display, string Tier);

    public static MatchResult Match(
        string selector,
        ProfileConfig? config,
        IReadOnlyList<DisplayInfo> availableDisplays,
        IReadOnlySet<DisplayTargetKey> alreadyClaimed)
    {
        ArgumentNullException.ThrowIfNull(availableDisplays);
        ArgumentNullException.ThrowIfNull(alreadyClaimed);

        if (string.IsNullOrWhiteSpace(selector))
        {
            return new MatchResult(null, "unmatched");
        }

        var candidates = availableDisplays
            .Where(d => !alreadyClaimed.Contains(d.TargetKey))
            .ToList();

        if (config is not null && config.Monitors.TryGetValue(selector, out var alias))
        {
            return MatchByAlias(alias, candidates);
        }

        // Direct selector fallback (matches devicePath, EDID, friendly name wildcard/substring, or GDI device).
        var directAlias = new MonitorAlias
        {
            DevicePath = selector,
            Edid = selector,
            Name = selector,
            GdiDevice = selector
        };

        return MatchByAlias(directAlias, candidates);
    }

    public static MatchResult MatchByAlias(MonitorAlias alias, IReadOnlyList<DisplayInfo> candidates)
    {
        ArgumentNullException.ThrowIfNull(alias);
        ArgumentNullException.ThrowIfNull(candidates);

        // Tier 1: Exact devicePath match (disambiguates identical dual monitors).
        if (!string.IsNullOrWhiteSpace(alias.DevicePath))
        {
            var exactPath = candidates.FirstOrDefault(d =>
                string.Equals(d.DevicePath, alias.DevicePath, StringComparison.OrdinalIgnoreCase));
            if (exactPath is not null)
            {
                return new MatchResult(exactPath, "devicePath");
            }
        }

        // Tier 2: EDID match (preferring matching connectorInstance if specified).
        if (!string.IsNullOrWhiteSpace(alias.Edid))
        {
            var edidMatches = candidates
                .Where(d => string.Equals(d.Edid, alias.Edid, StringComparison.OrdinalIgnoreCase))
                .ToList();

            if (edidMatches.Count > 0)
            {
                var best = alias.ConnectorInstance.HasValue
                    ? edidMatches.FirstOrDefault(d => d.ConnectorInstance == alias.ConnectorInstance.Value) ?? edidMatches[0]
                    : edidMatches[0];
                return new MatchResult(best, "edid");
            }
        }

        // Tier 3: Friendly name wildcard (* / ?) or case-insensitive substring match.
        if (!string.IsNullOrWhiteSpace(alias.Name))
        {
            var nameMatches = candidates
                .Where(d => MatchesNamePattern(d.FriendlyName, alias.Name))
                .OrderByDescending(d => string.Equals(d.FriendlyName, alias.Name, StringComparison.OrdinalIgnoreCase))
                .ThenByDescending(d => d.IsActive)
                .ToList();

            if (nameMatches.Count > 0)
            {
                return new MatchResult(nameMatches[0], "name");
            }
        }

        // Tier 4: Exact GDI device name (e.g. \\.\DISPLAY1).
        if (!string.IsNullOrWhiteSpace(alias.GdiDevice))
        {
            var gdiMatch = candidates.FirstOrDefault(d =>
                string.Equals(d.GdiDeviceName, alias.GdiDevice, StringComparison.OrdinalIgnoreCase));
            if (gdiMatch is not null)
            {
                return new MatchResult(gdiMatch, "gdiDevice");
            }
        }

        return new MatchResult(null, "unmatched");
    }

    /// <summary>
    /// Case-insensitive wildcard matcher supporting '*' and '?' without regex backtracking (ReDoS-safe).
    /// When the pattern contains no wildcards, performs a case-insensitive substring match.
    /// </summary>
    public static bool MatchesNamePattern(string value, string pattern)
    {
        if (string.IsNullOrWhiteSpace(value) || string.IsNullOrWhiteSpace(pattern))
        {
            return false;
        }

        if (!pattern.Contains('*') && !pattern.Contains('?'))
        {
            return value.Contains(pattern, StringComparison.OrdinalIgnoreCase);
        }

        int v = 0, p = 0;
        int starIdx = -1, matchIdx = 0;

        while (v < value.Length)
        {
            if (p < pattern.Length && (pattern[p] == '?' || char.ToUpperInvariant(pattern[p]) == char.ToUpperInvariant(value[v])))
            {
                v++;
                p++;
            }
            else if (p < pattern.Length && pattern[p] == '*')
            {
                starIdx = p++;
                matchIdx = v;
            }
            else if (starIdx != -1)
            {
                p = starIdx + 1;
                v = ++matchIdx;
            }
            else
            {
                return false;
            }
        }

        while (p < pattern.Length && pattern[p] == '*')
        {
            p++;
        }

        return p == pattern.Length;
    }
}
