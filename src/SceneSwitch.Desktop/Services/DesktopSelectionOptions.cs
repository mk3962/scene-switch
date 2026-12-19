using SceneSwitch.Domain.Models;
using SceneSwitch.Infrastructure.Audio;
using SceneSwitch.Infrastructure.Display;

namespace SceneSwitch.Desktop.Services;

/// <summary>Selectable audio endpoint entry; offline preserved entries keep the original three match keys.</summary>
public sealed record AudioDeviceOption(
    string DisplayText,
    string? Id,
    string? FriendlyNameCore,
    string? AdapterName,
    bool IsOfflinePreserved)
{
    public override string ToString() => DisplayText;
}

/// <summary>Selectable available display entry carrying all physical fields needed to build a target.</summary>
public sealed record DisplayCandidateOption(
    string DisplayText,
    string EdidKey,
    string FriendlyName,
    string MonitorPath,
    bool IsPrimary,
    int Width,
    int Height,
    int RefreshHz,
    int PosX,
    int PosY,
    int RotationDeg,
    int DpiPercent)
{
    public override string ToString() => DisplayText;
}

/// <summary>Steam Big Picture selectable entry pairing the stable machine token with its Chinese label.</summary>
public sealed record SteamModeOption(string Value, string DisplayText)
{
    public override string ToString() => DisplayText;
}

/// <summary>
/// Pure builders for the scene editor dropdowns: audio endpoints (with an offline preserved option),
/// available display candidates, and Steam mode options. No hardware access happens here.
/// </summary>
public static class DesktopSelectionOptions
{
    /// <summary>Suffix appended to an offline preserved audio option.</summary>
    public const string OfflinePreservedSuffix = "（当前离线 / 原配置）";

    /// <summary>Friendly message shown when no display candidate remains for the scene.</summary>
    public const string NoAvailableDisplayText = "没有可添加的新在线显示器";

    private static readonly string[] DefaultIgnoredDrivers = ["Virtual Display Driver"];

    /// <summary>Steam Big Picture options in stable machine-token order.</summary>
    public static IReadOnlyList<SteamModeOption> SteamModeOptions { get; } =
    [
        new("open", DesktopChineseLabels.FormatSteamMode(SteamBigPictureMode.Open)),
        new("exit_without_killing_games", DesktopChineseLabels.FormatSteamMode(SteamBigPictureMode.ExitWithoutKillingGames)),
        new("none", DesktopChineseLabels.FormatSteamMode(SteamBigPictureMode.Keep)),
    ];

    /// <summary>
    /// Builds audio dropdown options from active endpoints plus, when the configured device is not
    /// currently active, one preserved offline entry that retains Id/FriendlyNameCore/AdapterName.
    /// </summary>
    public static IReadOnlyList<AudioDeviceOption> BuildAudioDeviceOptions(
        IReadOnlyList<AudioEndpointInfo> activeEndpoints,
        AudioMatchCriteria? configuredCriteria)
    {
        ArgumentNullException.ThrowIfNull(activeEndpoints);

        var options = new List<AudioDeviceOption>(activeEndpoints.Count + 1);
        foreach (var endpoint in activeEndpoints)
        {
            var display = string.IsNullOrWhiteSpace(endpoint.DisplayName) ? endpoint.Id : endpoint.DisplayName;
            options.Add(new AudioDeviceOption(
                display,
                NullIfBlank(endpoint.Id),
                NullIfBlank(endpoint.CoreName),
                NullIfBlank(endpoint.EffectiveAdapterName),
                IsOfflinePreserved: false));
        }

        if (HasCriteria(configuredCriteria))
        {
            var match = AudioEndpointMatcher.Match(configuredCriteria!, activeEndpoints);
            if (!match.IsMatched)
            {
                options.Add(CreateOfflinePreservedOption(configuredCriteria!));
            }
        }

        return options;
    }

    /// <summary>Finds the option matching the configured criteria, preferring active entries then the preserved entry.</summary>
    public static AudioDeviceOption? SelectAudioOption(
        IReadOnlyList<AudioDeviceOption> options,
        AudioMatchCriteria? criteria)
    {
        ArgumentNullException.ThrowIfNull(options);
        if (!HasCriteria(criteria))
        {
            return null;
        }

        var desired = criteria!;
        var desiredId = NullIfBlank(desired.Id);
        if (desiredId is not null)
        {
            var byId = options.FirstOrDefault(o =>
                !o.IsOfflinePreserved &&
                string.Equals(o.Id, desiredId, StringComparison.OrdinalIgnoreCase));
            if (byId is not null)
            {
                return byId;
            }
        }

        var desiredCore = AudioEndpointMatcher.ExtractCoreName(desired.FriendlyNameCore);
        if (!string.IsNullOrEmpty(desiredCore))
        {
            var desiredAdapter = NullIfBlank(desired.AdapterName);
            var byCore = options.FirstOrDefault(o =>
                !o.IsOfflinePreserved &&
                string.Equals(o.FriendlyNameCore, desiredCore, StringComparison.OrdinalIgnoreCase) &&
                (desiredAdapter is null || string.Equals(o.AdapterName, desiredAdapter, StringComparison.OrdinalIgnoreCase)));
            if (byCore is not null)
            {
                return byCore;
            }
        }

        var preserved = options.FirstOrDefault(o =>
            o.IsOfflinePreserved &&
            string.Equals(o.Id, NullIfBlank(desired.Id), StringComparison.OrdinalIgnoreCase) &&
            string.Equals(o.FriendlyNameCore, NullIfBlank(desired.FriendlyNameCore), StringComparison.OrdinalIgnoreCase) &&
            string.Equals(o.AdapterName, NullIfBlank(desired.AdapterName), StringComparison.OrdinalIgnoreCase));
        return preserved ?? options.FirstOrDefault(o => o.IsOfflinePreserved);
    }

    /// <summary>
    /// Builds display candidates from available monitors, excluding ignored virtual drivers and
    /// monitors already present in the scene.
    /// </summary>
    public static IReadOnlyList<DisplayCandidateOption> BuildAvailableDisplayOptions(
        IReadOnlyList<DisplayMonitorInfo> availableMonitors,
        IEnumerable<DisplayMatchCriteria> existingTargets,
        IReadOnlyList<string>? ignoreDrivers)
    {
        ArgumentNullException.ThrowIfNull(availableMonitors);
        ArgumentNullException.ThrowIfNull(existingTargets);

        var patterns = (ignoreDrivers ?? [])
            .Concat(DefaultIgnoredDrivers)
            .Where(pattern => !string.IsNullOrWhiteSpace(pattern))
            .Select(pattern => pattern.Trim())
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToArray();
        var existing = existingTargets.ToArray();
        var options = new List<DisplayCandidateOption>();

        foreach (var monitor in DisplayMatcher.FilterIgnored(availableMonitors, patterns))
        {
            if (string.IsNullOrWhiteSpace(monitor.FriendlyName) &&
                string.IsNullOrWhiteSpace(monitor.EffectiveEdidKey) &&
                string.IsNullOrWhiteSpace(monitor.MonitorDevicePath))
            {
                continue;
            }

            if (existing.Any(criteria => MatchesMonitor(criteria, monitor)))
            {
                continue;
            }

            var friendly = string.IsNullOrWhiteSpace(monitor.FriendlyName)
                ? monitor.EffectiveEdidKey
                : monitor.FriendlyName.Trim();
            var edid = monitor.EffectiveEdidKey;
            var identity = string.IsNullOrWhiteSpace(edid) ? friendly : $"{friendly} ({edid})";
            var displayText = $"{identity} · {monitor.Width}×{monitor.Height}@{monitor.RefreshHz}Hz";
            options.Add(new DisplayCandidateOption(
                displayText,
                edid,
                friendly,
                monitor.MonitorDevicePath,
                monitor.IsPrimary,
                monitor.Width,
                monitor.Height,
                monitor.RefreshHz,
                monitor.PosX,
                monitor.PosY,
                monitor.RotationDeg,
                monitor.DpiPercent));
        }

        return options;
    }

    private static AudioDeviceOption CreateOfflinePreservedOption(AudioMatchCriteria criteria)
    {
        var core = NullIfBlank(criteria.FriendlyNameCore) ?? NullIfBlank(criteria.Id) ?? "原配置设备";
        var adapter = NullIfBlank(criteria.AdapterName);
        var baseName = adapter is null || core.Contains(adapter, StringComparison.OrdinalIgnoreCase)
            ? core
            : $"{core} ({adapter})";
        return new AudioDeviceOption(
            $"{baseName}{OfflinePreservedSuffix}",
            NullIfBlank(criteria.Id),
            NullIfBlank(criteria.FriendlyNameCore),
            adapter,
            IsOfflinePreserved: true);
    }

    private static bool MatchesMonitor(DisplayMatchCriteria criteria, DisplayMonitorInfo monitor)
    {
        if (!string.IsNullOrWhiteSpace(criteria.MonitorPath) &&
            string.Equals(criteria.MonitorPath.Trim(), monitor.MonitorDevicePath?.Trim(), StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        if (!string.IsNullOrWhiteSpace(criteria.EdidKey) &&
            string.Equals(criteria.EdidKey.Trim(), monitor.EffectiveEdidKey, StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        return !string.IsNullOrWhiteSpace(criteria.FriendlyName) &&
               string.Equals(criteria.FriendlyName.Trim(), monitor.FriendlyName?.Trim(), StringComparison.OrdinalIgnoreCase);
    }

    private static bool HasCriteria(AudioMatchCriteria? criteria) =>
        criteria is not null &&
        (!string.IsNullOrWhiteSpace(criteria.Id) || !string.IsNullOrWhiteSpace(criteria.FriendlyNameCore));

    private static string? NullIfBlank(string? value) =>
        string.IsNullOrWhiteSpace(value) ? null : value.Trim();
}
