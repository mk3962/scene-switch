using SceneSwitch.Domain.Models;

namespace SceneSwitch.Infrastructure.Display;

/// <summary>Classification of a display match attempt.</summary>
public enum DisplayMatchStatus
{
    Matched,
    NotFound,
    Ambiguous,
}

/// <summary>Outcome of matching a scene's display criteria against available monitors.</summary>
public sealed record DisplayMatchResult(
    DisplayMatchStatus Status,
    DisplayMonitorInfo? Monitor,
    IReadOnlyList<DisplayMonitorInfo> Candidates,
    string Message)
{
    public bool IsMatched => Status == DisplayMatchStatus.Matched;

    public bool IsNotFound => Status == DisplayMatchStatus.NotFound;

    public bool IsAmbiguous => Status == DisplayMatchStatus.Ambiguous;

    public static DisplayMatchResult Matched(DisplayMonitorInfo monitor, string message) =>
        new(DisplayMatchStatus.Matched, monitor, [monitor], message);

    public static DisplayMatchResult NotFound(string message) =>
        new(DisplayMatchStatus.NotFound, null, [], message);

    public static DisplayMatchResult Ambiguous(IReadOnlyList<DisplayMonitorInfo> candidates, string message) =>
        new(DisplayMatchStatus.Ambiguous, null, candidates, message);
}

/// <summary>
/// Multi-layer display matcher (decision 3A): exact monitor path first, then EDID key,
/// then friendly name. Ignored display drivers (e.g. Virtual Display Driver) are filtered
/// out before matching, and ambiguity is never resolved by guessing.
/// </summary>
public static class DisplayMatcher
{
    /// <summary>Returns true when any ignore pattern is a case-insensitive substring of the monitor's identity fields.</summary>
    public static bool IsIgnored(DisplayMonitorInfo monitor, IReadOnlyList<string>? ignoreDrivers)
    {
        ArgumentNullException.ThrowIfNull(monitor);

        if (ignoreDrivers is null || ignoreDrivers.Count == 0)
        {
            return false;
        }

        var fields = new[]
        {
            monitor.FriendlyName,
            monitor.DriverHint,
            monitor.MonitorDevicePath,
        };

        foreach (var rawPattern in ignoreDrivers)
        {
            var pattern = rawPattern?.Trim();
            if (string.IsNullOrEmpty(pattern))
            {
                continue;
            }

            foreach (var field in fields)
            {
                if (!string.IsNullOrEmpty(field) && field.Contains(pattern, StringComparison.OrdinalIgnoreCase))
                {
                    return true;
                }
            }
        }

        return false;
    }

    /// <summary>Returns the monitors that are not matched by any ignore pattern, preserving input order.</summary>
    public static IReadOnlyList<DisplayMonitorInfo> FilterIgnored(
        IReadOnlyList<DisplayMonitorInfo> monitors,
        IReadOnlyList<string>? ignoreDrivers)
    {
        ArgumentNullException.ThrowIfNull(monitors);

        if (ignoreDrivers is null || ignoreDrivers.Count == 0)
        {
            return monitors.ToArray();
        }

        return monitors.Where(m => !IsIgnored(m, ignoreDrivers)).ToArray();
    }

    /// <summary>Parses the EDID key segment from a monitor device path such as <c>\\?\DISPLAY#CMT2705#...</c>.</summary>
    public static string ParseEdidKey(string? monitorDevicePath)
    {
        if (string.IsNullOrWhiteSpace(monitorDevicePath))
        {
            return string.Empty;
        }

        var path = monitorDevicePath.Trim();
        var parts = path.Split('#', StringSplitOptions.RemoveEmptyEntries);
        for (var i = 0; i < parts.Length - 1; i++)
        {
            // The first segment may be prefixed with a Win32 device namespace such as \\?\.
            if (parts[i].EndsWith("DISPLAY", StringComparison.OrdinalIgnoreCase))
            {
                return parts[i + 1].Trim();
            }
        }

        return string.Empty;
    }

    /// <summary>Matches <paramref name="criteria"/> against monitors after filtering out ignored drivers.</summary>
    public static DisplayMatchResult Match(
        DisplayMatchCriteria criteria,
        IReadOnlyList<DisplayMonitorInfo> monitors,
        IReadOnlyList<string>? ignoreDrivers = null)
    {
        ArgumentNullException.ThrowIfNull(criteria);
        ArgumentNullException.ThrowIfNull(monitors);

        var candidates = FilterIgnored(monitors, ignoreDrivers);

        if (!string.IsNullOrWhiteSpace(criteria.MonitorPath))
        {
            var desiredPath = criteria.MonitorPath.Trim();
            var pathMatches = candidates
                .Where(m => string.Equals(m.MonitorDevicePath?.Trim(), desiredPath, StringComparison.OrdinalIgnoreCase))
                .ToList();
            var pathResult = ClassifyLayer(pathMatches, "monitor_path", desiredPath, criteria);
            if (pathResult is not null)
            {
                return pathResult;
            }
        }

        if (!string.IsNullOrWhiteSpace(criteria.EdidKey))
        {
            var desiredEdid = criteria.EdidKey.Trim();
            var edidMatches = candidates
                .Where(m => string.Equals(m.EffectiveEdidKey, desiredEdid, StringComparison.OrdinalIgnoreCase))
                .ToList();
            var edidResult = ClassifyLayer(edidMatches, "edid_key", desiredEdid, criteria);
            if (edidResult is not null)
            {
                return edidResult;
            }
        }

        if (!string.IsNullOrWhiteSpace(criteria.FriendlyName))
        {
            var desiredName = criteria.FriendlyName.Trim();
            var nameMatches = candidates
                .Where(m => string.Equals(m.FriendlyName?.Trim(), desiredName, StringComparison.OrdinalIgnoreCase))
                .ToList();
            var nameResult = ClassifyLayer(nameMatches, "friendly_name", desiredName, criteria);
            if (nameResult is not null)
            {
                return nameResult;
            }
        }

        return DisplayMatchResult.NotFound($"No display matched criteria ({DescribeCriteria(criteria)}).");
    }

    private static DisplayMatchResult? ClassifyLayer(
        List<DisplayMonitorInfo> matches,
        string layer,
        string desired,
        DisplayMatchCriteria criteria)
    {
        if (matches.Count == 1)
        {
            var match = matches[0];
            return DisplayMatchResult.Matched(
                match,
                $"Matched '{match.FriendlyName}' ({match.EffectiveEdidKey}) by {layer} '{desired}'.");
        }

        if (matches.Count > 1)
        {
            return DisplayMatchResult.Ambiguous(
                matches,
                $"Ambiguous display match by {layer} '{desired}': {FormatCandidates(matches)}");
        }

        return null;
    }

    private static string FormatCandidates(IReadOnlyList<DisplayMonitorInfo> candidates) =>
        string.Join(", ", candidates.Select(c => $"{c.FriendlyName} [{c.EffectiveEdidKey}] {c.MonitorDevicePath}"));

    private static string DescribeCriteria(DisplayMatchCriteria criteria) =>
        $"monitor_path='{criteria.MonitorPath ?? "(none)"}', edid_key='{criteria.EdidKey ?? "(none)"}', friendly_name='{criteria.FriendlyName ?? "(none)"}'";
}
