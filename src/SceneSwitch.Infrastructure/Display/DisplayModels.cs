using System.Text.Json.Serialization;

namespace SceneSwitch.Infrastructure.Display;

/// <summary>Read-only description of one display path as reported by the Windows CCD API.</summary>
/// <param name="MonitorDevicePath">PnP monitor device path, e.g. <c>\\?\DISPLAY#CMT2705#...</c>.</param>
/// <param name="EdidKey">EDID key parsed from <paramref name="MonitorDevicePath"/>, e.g. <c>CMT2705</c>.</param>
/// <param name="FriendlyName">Monitor friendly name reported by <c>DISPLAYCONFIG_TARGET_DEVICE_NAME</c>.</param>
/// <param name="GdiDeviceName">GDI device name reported by <c>DISPLAYCONFIG_SOURCE_DEVICE_NAME</c>, e.g. <c>\\.\DISPLAY1</c>.</param>
/// <param name="AdapterIdLow">Low 32 bits of the source adapter LUID (used by DPI packets).</param>
/// <param name="AdapterIdHigh">High 32 bits of the source adapter LUID (used by DPI packets).</param>
/// <param name="SourceId">CCD source identifier of this path.</param>
/// <param name="TargetId">CCD target identifier of this path.</param>
/// <param name="OutputTechnology"><c>DISPLAYCONFIG_VIDEO_OUTPUT_TECHNOLOGY</c> value (e.g. 5 = HDMI, 10 = DisplayPort).</param>
/// <param name="TargetAvailable">Whether the CCD target is currently available (connected).</param>
/// <param name="IsActive">Whether the path is active in the current topology.</param>
/// <param name="Width">Target active width in pixels.</param>
/// <param name="Height">Target active height in pixels.</param>
/// <param name="RefreshHz">Rounded vertical refresh rate in hertz.</param>
/// <param name="PosX">Desktop X coordinate of the source top-left corner.</param>
/// <param name="PosY">Desktop Y coordinate of the source top-left corner.</param>
/// <param name="RotationDeg">Rotation in degrees (0, 90, 180, or 270).</param>
/// <param name="DpiPercent">Current per-monitor DPI scaling percentage.</param>
/// <param name="RecommendedDpiPercent">Recommended DPI scaling percentage reported by the driver.</param>
/// <param name="MinDpiRel">Raw minimum relative DPI scale index (<c>DISPLAYCONFIG_SOURCE_DPI_SCALE_GET</c>).</param>
/// <param name="CurDpiRel">Raw current relative DPI scale index (<c>DISPLAYCONFIG_SOURCE_DPI_SCALE_GET</c>).</param>
/// <param name="MaxDpiRel">Raw maximum relative DPI scale index (<c>DISPLAYCONFIG_SOURCE_DPI_SCALE_GET</c>).</param>
/// <param name="DriverHint">Human-readable driver hint used for ignore-list substring matching.</param>
public sealed record DisplayMonitorInfo(
    string MonitorDevicePath,
    string EdidKey,
    string FriendlyName,
    string GdiDeviceName,
    uint AdapterIdLow,
    int AdapterIdHigh,
    uint SourceId,
    uint TargetId,
    int OutputTechnology,
    bool TargetAvailable,
    bool IsActive,
    int Width,
    int Height,
    int RefreshHz,
    int PosX,
    int PosY,
    int RotationDeg,
    int DpiPercent,
    int RecommendedDpiPercent,
    int MinDpiRel,
    int CurDpiRel,
    int MaxDpiRel,
    string DriverHint)
{
    /// <summary>True when this monitor sits at the desktop origin, which is the Windows primary display.</summary>
    [JsonIgnore]
    public bool IsPrimary => PosX == 0 && PosY == 0;

    /// <summary>EDID key supplied by the backend, or parsed from the monitor device path when missing.</summary>
    [JsonIgnore]
    public string EffectiveEdidKey =>
        string.IsNullOrWhiteSpace(EdidKey) ? DisplayMatcher.ParseEdidKey(MonitorDevicePath) : EdidKey;
}

/// <summary>Snapshot of the current active and available display topology.</summary>
public sealed record DisplayTopologySnapshot(
    IReadOnlyList<DisplayMonitorInfo> ActiveMonitors,
    IReadOnlyList<DisplayMonitorInfo> AvailableMonitors);

/// <summary>Desired topology parameters for one physical monitor.</summary>
public sealed record DisplayApplySpec(
    DisplayMonitorInfo Monitor,
    bool Primary,
    int Width,
    int Height,
    int RefreshHz,
    int PosX,
    int PosY,
    int RotationDeg,
    int DpiPercent);

/// <summary>Anti-corruption boundary around the Windows CCD API and internal per-monitor DPI packets.</summary>
public interface IDisplayBackend
{
    /// <summary>Lists all connected (active and inactive) monitors.</summary>
    IReadOnlyList<DisplayMonitorInfo> GetAvailableMonitors();

    /// <summary>Lists currently active monitors in the desktop topology.</summary>
    IReadOnlyList<DisplayMonitorInfo> GetActiveMonitors();

    /// <summary>Applies the requested display topology (activation, mode, position, rotation).</summary>
    void ApplyTopology(IReadOnlyList<DisplayApplySpec> targets);

    /// <summary>Sets the per-monitor DPI scaling percentage for an active monitor.</summary>
    void SetDpiPercent(DisplayMonitorInfo monitor, int dpiPercent);
}
