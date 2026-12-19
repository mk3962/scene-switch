using SceneSwitch.Infrastructure.Display;

namespace SceneSwitch.Tests.Fakes;

/// <summary>
/// In-memory fake <see cref="IDisplayBackend"/> that simulates a mutable active topology,
/// records ApplyTopology / SetDpiPercent call order, and allows scripted failures.
/// </summary>
public sealed class FakeDisplayBackend : IDisplayBackend
{
    private readonly List<DisplayMonitorInfo> _available = [];
    private readonly List<DisplayMonitorInfo> _active = [];
    private readonly List<string> _calls = [];

    /// <summary>Ordered call log using entries like <c>apply_topology:2</c> and <c>set_dpi:GM27-CQS=150</c>.</summary>
    public List<string> Calls => _calls;

    public int ApplyTopologyCalls { get; private set; }

    public List<(string FriendlyName, int DpiPercent)> SetDpiCalls { get; } = [];

    public List<(string FriendlyName, int DpiPercent)> DpiSnapshots { get; } = [];

    public Exception? ApplyTopologyException { get; set; }

    public Func<DisplayMonitorInfo, int, Exception?>? SetDpiExceptionFactory { get; set; }

    public DisplayMonitorInfo[] AvailableMonitors
    {
        get => _available.ToArray();
        init
        {
            _available.Clear();
            _available.AddRange(value);
        }
    }

    public DisplayMonitorInfo[] ActiveMonitors
    {
        get => _active.ToArray();
        init
        {
            _active.Clear();
            _active.AddRange(value);
            SyncAvailableWithActive();
        }
    }

    /// <summary>Extra connected but inactive monitors exposed only through <see cref="GetAvailableMonitors"/>.</summary>
    public DisplayMonitorInfo[] InactiveMonitors
    {
        init
        {
            foreach (var monitor in value)
            {
                _available.Add(monitor with { IsActive = false });
            }
        }
    }

    public IReadOnlyList<DisplayMonitorInfo> GetAvailableMonitors() => _available.ToArray();

    public IReadOnlyList<DisplayMonitorInfo> GetActiveMonitors() =>
        _active.Select(a => a with { IsActive = true }).ToArray();

    public void ApplyTopology(IReadOnlyList<DisplayApplySpec> targets)
    {
        ApplyTopologyCalls++;
        _calls.Add($"apply_topology:{targets.Count}");
        if (ApplyTopologyException is not null)
        {
            throw ApplyTopologyException;
        }

        _active.Clear();
        foreach (var spec in targets)
        {
            // Real SetDisplayConfig does not change per-monitor DPI, so the monitor keeps the DPI
            // it had before the topology change (spec.Monitor is the pre-apply monitor record).
            var monitor = spec.Monitor with
            {
                IsActive = true,
                Width = spec.Width,
                Height = spec.Height,
                RefreshHz = spec.RefreshHz,
                PosX = spec.PosX,
                PosY = spec.PosY,
                RotationDeg = spec.RotationDeg,
            };
            _active.Add(monitor);
        }

        // Reflect the new active set in the available list as well.
        foreach (var active in _active)
        {
            var index = _available.FindIndex(a => IsSame(a, active));
            if (index >= 0)
            {
                _available[index] = active;
            }
            else
            {
                _available.Add(active);
            }
        }
    }

    public void SetDpiPercent(DisplayMonitorInfo monitor, int dpiPercent)
    {
        _calls.Add($"set_dpi:{monitor.FriendlyName}={dpiPercent}");
        SetDpiCalls.Add((monitor.FriendlyName, dpiPercent));
        DpiSnapshots.Add((monitor.FriendlyName, dpiPercent));

        var exception = SetDpiExceptionFactory?.Invoke(monitor, dpiPercent);
        if (exception is not null)
        {
            throw exception;
        }

        var activeIndex = _active.FindIndex(a => IsSame(a, monitor));
        if (activeIndex >= 0)
        {
            _active[activeIndex] = _active[activeIndex] with { DpiPercent = dpiPercent };
        }

        var availableIndex = _available.FindIndex(a => IsSame(a, monitor));
        if (availableIndex >= 0)
        {
            _available[availableIndex] = _available[availableIndex] with { DpiPercent = dpiPercent };
        }
    }

    private static bool IsSame(DisplayMonitorInfo left, DisplayMonitorInfo right) =>
        (!string.IsNullOrEmpty(left.MonitorDevicePath) &&
         string.Equals(left.MonitorDevicePath, right.MonitorDevicePath, StringComparison.OrdinalIgnoreCase)) ||
        (left.TargetId == right.TargetId &&
         left.AdapterIdLow == right.AdapterIdLow &&
         left.AdapterIdHigh == right.AdapterIdHigh);

    private void SyncAvailableWithActive()
    {
        foreach (var active in _active)
        {
            if (!_available.Any(a => IsSame(a, active)))
            {
                _available.Add(active);
            }
        }
    }
}
