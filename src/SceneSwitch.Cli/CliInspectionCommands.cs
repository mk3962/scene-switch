using SceneSwitch.Domain.Models;
using SceneSwitch.Infrastructure.Display;

namespace SceneSwitch.Cli;

/// <summary>Read-only console views for display and audio discovery and capture previews.</summary>
public static class CliInspectionCommands
{
    /// <summary>Prints active, available (inactive), and ignored displays using the real CCD backend.</summary>
    public static void PrintDisplayList(TransitionDefaults defaults)
    {
        ArgumentNullException.ThrowIfNull(defaults);

        var backend = new CcdDisplayBackend();
        var active = backend.GetActiveMonitors();
        var available = backend.GetAvailableMonitors();
        var ignoreList = defaults.IgnoreDisplayDrivers;

        var ignored = available.Where(m => DisplayMatcher.IsIgnored(m, ignoreList)).ToArray();
        var activeSet = active.ToArray();

        Console.WriteLine($"Active monitors: {activeSet.Length}");
        foreach (var monitor in activeSet)
        {
            PrintMonitor(monitor, active: true);
        }

        var inactive = available
            .Where(m => !DisplayMatcher.IsIgnored(m, ignoreList))
            .Where(m => !activeSet.Any(a => IsSameMonitor(m, a)))
            .ToArray();
        Console.WriteLine();
        Console.WriteLine($"Available (inactive) monitors: {inactive.Length}");
        foreach (var monitor in inactive)
        {
            PrintMonitor(monitor, active: false);
        }

        Console.WriteLine();
        Console.WriteLine($"Ignored monitors: {ignored.Length} (ignore rules: {(ignoreList.Count > 0 ? string.Join(", ", ignoreList) : "(none)")})");
        foreach (var monitor in ignored)
        {
            Console.WriteLine($"  - {monitor.FriendlyName} ({monitor.EffectiveEdidKey}) path={monitor.MonitorDevicePath} driver={monitor.DriverHint}");
        }
    }

    private static void PrintMonitor(DisplayMonitorInfo monitor, bool active)
    {
        var state = active ? "ACTIVE" : "INACTIVE";
        var gdi = string.IsNullOrWhiteSpace(monitor.GdiDeviceName) ? "(inactive)" : monitor.GdiDeviceName;
        Console.WriteLine($"  - [{state}] {monitor.FriendlyName} | gdi={gdi} | edid={monitor.EffectiveEdidKey}");
        Console.WriteLine($"      mode    : {monitor.Width}x{monitor.Height} @ {monitor.RefreshHz}Hz pos=({monitor.PosX},{monitor.PosY}) rot={monitor.RotationDeg}deg");
        Console.WriteLine($"      dpi     : {monitor.DpiPercent}% (recommended {monitor.RecommendedDpiPercent}%, rel min/cur/max={monitor.MinDpiRel}/{monitor.CurDpiRel}/{monitor.MaxDpiRel})");
        Console.WriteLine($"      tech    : {DisplayOutputTechnology.GetName(monitor.OutputTechnology)} ({monitor.OutputTechnology})");
        Console.WriteLine($"      ids     : adapter={monitor.AdapterIdLow}/{monitor.AdapterIdHigh} source={monitor.SourceId} target={monitor.TargetId}");
        Console.WriteLine($"      path    : {monitor.MonitorDevicePath}");
    }

    private static bool IsSameMonitor(DisplayMonitorInfo left, DisplayMonitorInfo right) =>
        (!string.IsNullOrEmpty(left.MonitorDevicePath) &&
         string.Equals(left.MonitorDevicePath, right.MonitorDevicePath, StringComparison.OrdinalIgnoreCase)) ||
        (left.TargetId == right.TargetId &&
         left.AdapterIdLow == right.AdapterIdLow &&
         left.AdapterIdHigh == right.AdapterIdHigh);
}
