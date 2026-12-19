using System.Text.Json;
using SceneSwitch.Domain.Contracts;
using SceneSwitch.Domain.Models;

namespace SceneSwitch.Infrastructure.Display;

/// <summary>
/// PreConfirm action (order 10) that reconciles the Windows display topology and per-monitor DPI
/// against a target scene. All CCD/DPI interop stays behind <see cref="IDisplayBackend"/>.
/// </summary>
public sealed class CcdDisplayAction : ISwitchAction
{
    private const string SnapshotActiveKey = "active.json";
    private const string SnapshotAvailableKey = "available.json";

    private static readonly JsonSerializerOptions SerializerOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        WriteIndented = false,
    };

    private readonly IDisplayBackend _backend;
    private readonly IReadOnlyList<string> _ignoreDrivers;

    public CcdDisplayAction(IDisplayBackend backend, IReadOnlyList<string>? ignoreDrivers = null)
    {
        ArgumentNullException.ThrowIfNull(backend);
        _backend = backend;
        _ignoreDrivers = ignoreDrivers?.ToArray() ?? [];
    }

    public string Id => "display";

    public ActionPhase Phase => ActionPhase.PreConfirm;

    public int Order => 10;

    public Task<PreflightResult> PreflightAsync(SceneDefinition target, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(target);
        ct.ThrowIfCancellationRequested();

        if (target.Displays.Count == 0)
        {
            return Task.FromResult(PreflightResult.Ok());
        }

        var available = DisplayMatcher.FilterIgnored(_backend.GetAvailableMonitors(), _ignoreDrivers);
        var failures = target.Displays
            .Select(t => DisplayMatcher.Match(t.Match, available, _ignoreDrivers))
            .Where(r => !r.IsMatched)
            .Select(r => r.Message)
            .ToArray();

        return Task.FromResult(failures.Length == 0
            ? PreflightResult.Ok()
            : PreflightResult.Failed(string.Join("; ", failures)));
    }

    public Task<ActionSnapshot> CaptureAsync(CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();

        var active = DisplayMatcher.FilterIgnored(_backend.GetActiveMonitors(), _ignoreDrivers);
        var available = DisplayMatcher.FilterIgnored(_backend.GetAvailableMonitors(), _ignoreDrivers);
        var state = new Dictionary<string, string?>(StringComparer.Ordinal)
        {
            [SnapshotActiveKey] = JsonSerializer.Serialize(active, SerializerOptions),
            [SnapshotAvailableKey] = JsonSerializer.Serialize(available, SerializerOptions),
        };

        return Task.FromResult(new ActionSnapshot(Id, state));
    }

    public Task<ActionDiff> DiffAsync(ActionSnapshot current, SceneDefinition target, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(current);
        ArgumentNullException.ThrowIfNull(target);
        ct.ThrowIfCancellationRequested();

        var active = ReadActiveMonitors(current);
        var available = ReadAvailableMonitors(current);
        var pool = available.Count > 0 ? available : active;
        var matches = MatchTargets(target.Displays, pool);
        var unmatched = matches.Where(m => !m.Result.IsMatched).ToArray();
        if (unmatched.Length > 0)
        {
            var failures = unmatched.Select(m => m.Result.Message).ToArray();
            return Task.FromResult(ActionDiff.Changed(Id, "display_targets_unmatched", failures));
        }

        var matchedMonitors = matches.Select(m => m.Result.Monitor!).ToArray();
        var planned = new List<string>();

        foreach (var extra in active.Where(a => !matchedMonitors.Any(m => IsSamePath(m, a))))
        {
            planned.Add($"disable: {DescribeMonitor(extra)}");
        }

        for (var i = 0; i < target.Displays.Count; i++)
        {
            var desired = target.Displays[i];
            var actual = matchedMonitors[i];
            var live = active.FirstOrDefault(a => IsSamePath(a, actual));
            if (live is null)
            {
                planned.Add($"enable: {DescribeMonitor(actual)} ({desired.Width}x{desired.Height}@{desired.RefreshHz}Hz {desired.DpiPercent}% at ({desired.PosX},{desired.PosY}) rot {desired.RotationDeg})");
                continue;
            }

            AddPropertyDiffs(planned, desired, live);
        }

        if (planned.Count > 0)
        {
            return Task.FromResult(ActionDiff.Changed(Id, $"display topology differs from scene '{target.Id}'", planned));
        }

        return Task.FromResult(ActionDiff.NoChange(Id, "already_satisfied"));
    }

    public Task<ActionApplyResult> ApplyAsync(SceneDefinition target, TransitionContext ctx, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(target);
        ArgumentNullException.ThrowIfNull(ctx);
        ct.ThrowIfCancellationRequested();

        if (target.Displays.Count == 0)
        {
            return Task.FromResult(ActionApplyResult.Succeeded("no_display_targets"));
        }

        var available = DisplayMatcher.FilterIgnored(_backend.GetAvailableMonitors(), _ignoreDrivers);
        var matches = MatchTargets(target.Displays, available);
        var unmatched = matches.Where(m => !m.Result.IsMatched).ToArray();
        if (unmatched.Length > 0)
        {
            return Task.FromResult(ActionApplyResult.Failed(string.Join("; ", unmatched.Select(m => m.Result.Message))));
        }

        var specs = new List<DisplayApplySpec>(target.Displays.Count);
        for (var i = 0; i < target.Displays.Count; i++)
        {
            var desired = target.Displays[i];
            specs.Add(new DisplayApplySpec(
                matches[i].Result.Monitor!,
                desired.Primary,
                desired.Width,
                desired.Height,
                desired.RefreshHz,
                desired.PosX,
                desired.PosY,
                desired.RotationDeg,
                desired.DpiPercent));
        }

        try
        {
            _backend.ApplyTopology(specs);
        }
        catch (Exception ex)
        {
            return Task.FromResult(ActionApplyResult.Failed($"Failed to apply display topology: {ex.Message}"));
        }

        // DPI scaling must be applied after the topology is live, one monitor at a time.
        var dpiFailures = new List<string>();
        var liveAfterApply = TryGetActiveMonitors();
        foreach (var spec in specs)
        {
            try
            {
                var liveMonitor = FindMatchingLiveMonitor(spec.Monitor, liveAfterApply) ?? spec.Monitor;
                if (liveMonitor.DpiPercent == spec.DpiPercent)
                {
                    continue;
                }

                _backend.SetDpiPercent(liveMonitor, spec.DpiPercent);
            }
            catch (Exception ex)
            {
                dpiFailures.Add($"{spec.Monitor.FriendlyName} ({spec.DpiPercent}%): {ex.Message}");
            }
        }

        if (dpiFailures.Count > 0)
        {
            return Task.FromResult(ActionApplyResult.Failed(
                $"Display topology applied, but DPI update failed: {string.Join("; ", dpiFailures)}"));
        }

        return Task.FromResult(ActionApplyResult.Succeeded(
            $"Display topology applied for {specs.Count} monitor(s): {string.Join(", ", specs.Select(DescribeSpec))}."));
    }

    public Task<ActionRollbackResult> RollbackAsync(ActionSnapshot previous, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(previous);

        // Rollback is best-effort and intentionally ignores cancellation so the previous topology can be restored.
        var previousActive = ReadActiveMonitors(previous);
        if (previousActive.Count == 0)
        {
            return Task.FromResult(ActionRollbackResult.Failed("Previous display snapshot is empty; cannot restore topology."));
        }

        var failures = new List<string>();
        var restored = new List<string>();

        var specs = previousActive
            .Select(m => new DisplayApplySpec(
                m,
                m.IsPrimary,
                m.Width,
                m.Height,
                m.RefreshHz,
                m.PosX,
                m.PosY,
                m.RotationDeg,
                m.DpiPercent))
            .ToList();

        try
        {
            _backend.ApplyTopology(specs);
            restored.Add($"topology({specs.Count})");
        }
        catch (Exception ex)
        {
            failures.Add($"topology ({ex.Message})");
        }

        var liveActive = TryGetActiveMonitors();
        foreach (var spec in specs)
        {
            try
            {
                var liveMonitor = FindMatchingLiveMonitor(spec.Monitor, liveActive) ?? spec.Monitor;
                _backend.SetDpiPercent(liveMonitor, spec.DpiPercent);
                restored.Add($"dpi:{spec.Monitor.FriendlyName}={spec.DpiPercent}%");
            }
            catch (Exception ex)
            {
                failures.Add($"dpi {spec.Monitor.FriendlyName} ({ex.Message})");
            }
        }

        if (failures.Count > 0)
        {
            return Task.FromResult(ActionRollbackResult.Failed(
                $"Display rollback failed for {string.Join("; ", failures)}; restored {string.Join(", ", restored)}."));
        }

        return Task.FromResult(ActionRollbackResult.Succeeded($"Restored display topology ({string.Join(", ", restored)})."));
    }

    private IReadOnlyList<(DisplayTarget Target, DisplayMatchResult Result)> MatchTargets(
        IReadOnlyList<DisplayTarget> targets,
        IReadOnlyList<DisplayMonitorInfo> candidates) =>
        targets.Select(t => (t, DisplayMatcher.Match(t.Match, candidates, _ignoreDrivers))).ToArray();

    private static void AddPropertyDiffs(List<string> planned, DisplayTarget desired, DisplayMonitorInfo actual)
    {
        if (desired.Primary != actual.IsPrimary)
        {
            planned.Add($"{DescribeMonitor(actual)} primary: {actual.IsPrimary} -> {desired.Primary}");
        }

        if (desired.Width != actual.Width || desired.Height != actual.Height)
        {
            planned.Add($"{DescribeMonitor(actual)} resolution: {actual.Width}x{actual.Height} -> {desired.Width}x{desired.Height}");
        }

        if (Math.Abs(desired.RefreshHz - actual.RefreshHz) > 1)
        {
            planned.Add($"{DescribeMonitor(actual)} refresh_hz: {actual.RefreshHz} -> {desired.RefreshHz}");
        }

        if (desired.PosX != actual.PosX || desired.PosY != actual.PosY)
        {
            planned.Add($"{DescribeMonitor(actual)} position: ({actual.PosX},{actual.PosY}) -> ({desired.PosX},{desired.PosY})");
        }

        if (desired.RotationDeg != actual.RotationDeg)
        {
            planned.Add($"{DescribeMonitor(actual)} rotation_deg: {actual.RotationDeg} -> {desired.RotationDeg}");
        }

        if (desired.DpiPercent != actual.DpiPercent)
        {
            planned.Add($"{DescribeMonitor(actual)} dpi_percent: {actual.DpiPercent} -> {desired.DpiPercent}");
        }
    }

    private static bool IsSamePath(DisplayMonitorInfo left, DisplayMonitorInfo right) =>
        (!string.IsNullOrEmpty(left.MonitorDevicePath) &&
         string.Equals(left.MonitorDevicePath, right.MonitorDevicePath, StringComparison.OrdinalIgnoreCase)) ||
        (left.TargetId == right.TargetId &&
         left.AdapterIdLow == right.AdapterIdLow &&
         left.AdapterIdHigh == right.AdapterIdHigh);

    private static DisplayMonitorInfo? FindMatchingLiveMonitor(
        DisplayMonitorInfo expected,
        IReadOnlyList<DisplayMonitorInfo> live)
    {
        var byPath = live.FirstOrDefault(l => IsSamePath(l, expected));
        if (byPath is not null)
        {
            return byPath;
        }

        var byEdid = expected.EffectiveEdidKey.Length == 0
            ? null
            : live.FirstOrDefault(l => string.Equals(l.EffectiveEdidKey, expected.EffectiveEdidKey, StringComparison.OrdinalIgnoreCase));
        if (byEdid is not null)
        {
            return byEdid;
        }

        return live.FirstOrDefault(l => string.Equals(l.FriendlyName, expected.FriendlyName, StringComparison.OrdinalIgnoreCase));
    }

    private IReadOnlyList<DisplayMonitorInfo> TryGetActiveMonitors()
    {
        try
        {
            return _backend.GetActiveMonitors();
        }
        catch (Exception)
        {
            return [];
        }
    }

    private static IReadOnlyList<DisplayMonitorInfo> ReadActiveMonitors(ActionSnapshot snapshot) =>
        ReadMonitors(snapshot, SnapshotActiveKey);

    private static IReadOnlyList<DisplayMonitorInfo> ReadAvailableMonitors(ActionSnapshot snapshot) =>
        ReadMonitors(snapshot, SnapshotAvailableKey);

    private static IReadOnlyList<DisplayMonitorInfo> ReadMonitors(ActionSnapshot snapshot, string key)
    {
        if (!snapshot.State.TryGetValue(key, out var json) || string.IsNullOrWhiteSpace(json))
        {
            return [];
        }

        return JsonSerializer.Deserialize<List<DisplayMonitorInfo>>(json, SerializerOptions) ?? [];
    }

    private static string DescribeMonitor(DisplayMonitorInfo monitor) =>
        $"{monitor.FriendlyName} ({monitor.EffectiveEdidKey})";

    private static string DescribeSpec(DisplayApplySpec spec) =>
        $"{spec.Monitor.FriendlyName} {spec.Width}x{spec.Height}@{spec.RefreshHz}Hz at ({spec.PosX},{spec.PosY}) rot {spec.RotationDeg} dpi {spec.DpiPercent}%";
}
