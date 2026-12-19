using System.Text.Json;
using SceneSwitch.Domain.Contracts;
using SceneSwitch.Domain.Models;
using SceneSwitch.Infrastructure.Display;

namespace SceneSwitch.Tests;

public sealed class CcdDisplayInteropLayoutTests
{
    [Fact]
    public void InteropStructSizes_MatchDocumentedX64Layout()
    {
        Assert.Equal(72, System.Runtime.InteropServices.Marshal.SizeOf<CcdNativeMethods.PathInfo>());
        Assert.Equal(64, System.Runtime.InteropServices.Marshal.SizeOf<CcdNativeMethods.ModeInfo>());
        Assert.Equal(20, System.Runtime.InteropServices.Marshal.SizeOf<CcdNativeMethods.DeviceInfoHeader>());
        Assert.Equal(32, System.Runtime.InteropServices.Marshal.SizeOf<CcdNativeMethods.SourceDpiScaleGet>());
        Assert.Equal(24, System.Runtime.InteropServices.Marshal.SizeOf<CcdNativeMethods.SourceDpiScaleSet>());
        Assert.Equal(20, System.Runtime.InteropServices.Marshal.SizeOf<CcdNativeMethods.PathSourceInfo>());
        Assert.Equal(48, System.Runtime.InteropServices.Marshal.SizeOf<CcdNativeMethods.PathTargetInfo>());
        Assert.Equal(20, System.Runtime.InteropServices.Marshal.SizeOf<CcdNativeMethods.SourceMode>());
        Assert.Equal(48, System.Runtime.InteropServices.Marshal.SizeOf<CcdNativeMethods.VideoSignalInfo>());
    }

    [Fact]
    public void PathModeIdxInvalid_MatchesWingdiUint32Sentinel()
    {
        // wingdi.h defines DISPLAYCONFIG_PATH_MODE_IDX_INVALID as 0xFFFFFFFF for the 32-bit modeInfoIdx field.
        Assert.Equal(0xFFFFFFFFu, CcdNativeMethods.PathModeIdxInvalid);
    }

    [Fact]
    public void DpiScaling_RelativeIndicesMatchMeasuredHardwareRanges()
    {
        // Measured spike ranges: GM27 0/2/5 -> 150%, HDMI 0/1/3 -> 125%, Mi TV -7/0/1 -> 300% (recommended 300%).
        Assert.Equal(150, DisplayDpiScaling.PercentFromRelative(0, 2));
        Assert.Equal(100, DisplayDpiScaling.RecommendedPercentFromRelative(0));
        Assert.Equal(125, DisplayDpiScaling.PercentFromRelative(0, 1));
        Assert.Equal(300, DisplayDpiScaling.PercentFromRelative(-7, 0));
        Assert.Equal(300, DisplayDpiScaling.RecommendedPercentFromRelative(-7));

        Assert.Equal(2, DisplayDpiScaling.ScaleRelFromPercent(0, 5, 150));
        Assert.Equal(1, DisplayDpiScaling.ScaleRelFromPercent(0, 3, 125));
        Assert.Equal(0, DisplayDpiScaling.ScaleRelFromPercent(-7, 1, 300));
        Assert.Equal(-7, DisplayDpiScaling.ScaleRelFromPercent(-7, 1, 100));
    }

    [Fact]
    public void DpiScaling_OutOfRangePercent_Throws()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => DisplayDpiScaling.ScaleRelFromPercent(0, 5, 300));
        Assert.Throws<ArgumentOutOfRangeException>(() => DisplayDpiScaling.IndexFromPercent(133));
    }

    [Fact]
    public void SnapshotRoundTrip_PreservesDisplayMonitorFields()
    {
        var monitor = new DisplayMonitorInfo(
            MonitorDevicePath: @"\\?\DISPLAY#XMD00EA#7&00000000&0&UID521#{e6f07b5f-ee97-4a90-b076-33f57bf4eaa7}",
            EdidKey: "XMD00EA",
            FriendlyName: "Mi TV",
            GdiDeviceName: @"\\.\DISPLAY3",
            AdapterIdLow: 57596,
            AdapterIdHigh: 0,
            SourceId: 2,
            TargetId: 521,
            OutputTechnology: 5,
            TargetAvailable: true,
            IsActive: true,
            Width: 4096,
            Height: 2160,
            RefreshHz: 60,
            PosX: -4096,
            PosY: 0,
            RotationDeg: 0,
            DpiPercent: 300,
            RecommendedDpiPercent: 300,
            MinDpiRel: -7,
            CurDpiRel: 0,
            MaxDpiRel: 1,
            DriverHint: "tech=HDMI");

        var json = JsonSerializer.Serialize(monitor, new JsonSerializerOptions { PropertyNamingPolicy = JsonNamingPolicy.CamelCase });
        var restored = JsonSerializer.Deserialize<DisplayMonitorInfo>(json, new JsonSerializerOptions { PropertyNamingPolicy = JsonNamingPolicy.CamelCase });

        Assert.NotNull(restored);
        Assert.Equal(monitor with { EdidKey = monitor.EdidKey }, restored);
    }
}
