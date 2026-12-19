using SceneSwitch.Domain.Models;
using SceneSwitch.Infrastructure.Display;

namespace SceneSwitch.Tests;

public sealed class DisplayMatcherTests
{
    private const string Gm27Path = @"\\?\DISPLAY#CMT2705#7&00000000&0&UID512#{e6f07b5f-ee97-4a90-b076-33f57bf4eaa7}";
    private const string HdmiPath = @"\\?\DISPLAY#IPSFFFF#7&00000000&0&UID520#{e6f07b5f-ee97-4a90-b076-33f57bf4eaa7}";
    private const string MiTvPath = @"\\?\DISPLAY#XMD00EA#7&00000000&0&UID521#{e6f07b5f-ee97-4a90-b076-33f57bf4eaa7}";
    private const string VirtualPath = @"\\?\DISPLAY#VDD0001#7&00000000&0&UID900#{e6f07b5f-ee97-4a90-b076-33f57bf4eaa7}";

    private static readonly string[] IgnoreVirtualDriver = ["Virtual Display Driver"];

    private static DisplayMonitorInfo Monitor(
        string friendlyName,
        string path,
        uint targetId,
        string? driverHint = null,
        string? edidKey = null,
        bool isActive = true) =>
        new(
            MonitorDevicePath: path,
            EdidKey: edidKey ?? string.Empty,
            FriendlyName: friendlyName,
            GdiDeviceName: isActive ? @"\\.\DISPLAY1" : string.Empty,
            AdapterIdLow: 57596,
            AdapterIdHigh: 0,
            SourceId: 0,
            TargetId: targetId,
            OutputTechnology: 5,
            TargetAvailable: true,
            IsActive: isActive,
            Width: 2560,
            Height: 1440,
            RefreshHz: 170,
            PosX: 0,
            PosY: 0,
            RotationDeg: 0,
            DpiPercent: 100,
            RecommendedDpiPercent: 100,
            MinDpiRel: 0,
            CurDpiRel: 0,
            MaxDpiRel: 5,
            DriverHint: driverHint ?? "tech=HDMI");

    private static readonly DisplayMonitorInfo Gm27 = Monitor("GM27-CQS", Gm27Path, 512);
    private static readonly DisplayMonitorInfo Hdmi = Monitor("HDMI", HdmiPath, 520);
    private static readonly DisplayMonitorInfo MiTv = Monitor("Mi TV", MiTvPath, 521);

    [Fact]
    public void ParseEdidKey_WithNamespacePrefix_ReturnsEdidSegment()
    {
        Assert.Equal("CMT2705", DisplayMatcher.ParseEdidKey(Gm27Path));
        Assert.Equal("IPSFFFF", DisplayMatcher.ParseEdidKey(HdmiPath));
        Assert.Equal("XMD00EA", DisplayMatcher.ParseEdidKey(MiTvPath));
    }

    [Fact]
    public void ParseEdidKey_PathWithoutPrefixOrNull_HandlesGracefully()
    {
        Assert.Equal("CMT2705", DisplayMatcher.ParseEdidKey(@"DISPLAY#CMT2705#UID512"));
        Assert.Equal(string.Empty, DisplayMatcher.ParseEdidKey(""));
        Assert.Equal(string.Empty, DisplayMatcher.ParseEdidKey(null));
    }

    [Fact]
    public void FilterIgnored_RemovesVirtualDisplayDriverCaseInsensitively()
    {
        var virtualDisplay = Monitor("Virtual Display Driver", VirtualPath, 900, driverHint: "driver=virtual display driver");
        var monitors = new[] { Gm27, Hdmi, MiTv, virtualDisplay };

        var filtered = DisplayMatcher.FilterIgnored(monitors, IgnoreVirtualDriver);

        Assert.Equal(3, filtered.Count);
        Assert.DoesNotContain(filtered, m => m.FriendlyName == "Virtual Display Driver");
        Assert.True(DisplayMatcher.IsIgnored(virtualDisplay, ["virtual display driver"]));
        Assert.False(DisplayMatcher.IsIgnored(Gm27, IgnoreVirtualDriver));
    }

    [Fact]
    public void Match_PrefersMonitorPathOverEdidKeyAndFriendlyName()
    {
        // The criteria point at the HDMI monitor by path while EDID and name point at Mi TV.
        var criteria = new DisplayMatchCriteria(
            EdidKey: "XMD00EA",
            FriendlyName: "Mi TV",
            MonitorPath: HdmiPath);

        var result = DisplayMatcher.Match(criteria, [Gm27, Hdmi, MiTv], IgnoreVirtualDriver);

        Assert.True(result.IsMatched);
        Assert.Equal("HDMI", result.Monitor!.FriendlyName);
        Assert.Contains("monitor_path", result.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Match_WhenMonitorPathDoesNotMatch_FallsBackToEdidKey()
    {
        var criteria = new DisplayMatchCriteria(
            EdidKey: "XMD00EA",
            FriendlyName: "HDMI",
            MonitorPath: @"\\?\DISPLAY#STALE000#7&00000000&0&UID999#{e6f07b5f-ee97-4a90-b076-33f57bf4eaa7}");

        var result = DisplayMatcher.Match(criteria, [Gm27, Hdmi, MiTv], IgnoreVirtualDriver);

        Assert.True(result.IsMatched);
        Assert.Equal("Mi TV", result.Monitor!.FriendlyName);
        Assert.Contains("edid_key", result.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Match_WhenOnlyFriendlyNameAvailable_FallsBackToFriendlyName()
    {
        var criteria = new DisplayMatchCriteria(EdidKey: null, FriendlyName: "gm27-cqs", MonitorPath: null);

        var result = DisplayMatcher.Match(criteria, [Gm27, Hdmi, MiTv], IgnoreVirtualDriver);

        Assert.True(result.IsMatched);
        Assert.Equal("GM27-CQS", result.Monitor!.FriendlyName);
        Assert.Contains("friendly_name", result.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Match_WhenMonitorNotConnected_ReturnsNotFound()
    {
        var criteria = new DisplayMatchCriteria(
            EdidKey: "XMD00EA",
            FriendlyName: "Mi TV",
            MonitorPath: MiTvPath);

        var result = DisplayMatcher.Match(criteria, [Gm27, Hdmi], IgnoreVirtualDriver);

        Assert.True(result.IsNotFound);
        Assert.Null(result.Monitor);
        Assert.Contains("No display matched", result.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Match_WhenIgnoredDriverWouldMatch_ReturnsNotFoundAndNeverSelectsIt()
    {
        var virtualDisplay = Monitor("Virtual Display Driver", VirtualPath, 900, edidKey: "VDD0001");
        var criteria = new DisplayMatchCriteria(EdidKey: "VDD0001", FriendlyName: "Virtual Display Driver", MonitorPath: VirtualPath);

        var result = DisplayMatcher.Match(criteria, [Gm27, virtualDisplay], IgnoreVirtualDriver);

        Assert.True(result.IsNotFound);
        Assert.Null(result.Monitor);
    }

    [Fact]
    public void Match_WhenMultipleMonitorsShareEdid_ReturnsAmbiguousWithoutGuessing()
    {
        var duplicateA = Monitor("Mi TV", MiTvPath, 521, edidKey: "XMD00EA");
        var duplicateB = Monitor("Mi TV Clone", MiTvPath + "-B", 522, edidKey: "XMD00EA");
        var criteria = new DisplayMatchCriteria(EdidKey: "XMD00EA", FriendlyName: null, MonitorPath: @"\\?\DISPLAY#OTHER#UID999");

        var result = DisplayMatcher.Match(criteria, [Gm27, duplicateA, duplicateB], IgnoreVirtualDriver);

        Assert.True(result.IsAmbiguous);
        Assert.Null(result.Monitor);
        Assert.Equal(2, result.Candidates.Count);
        Assert.Contains("Ambiguous", result.Message, StringComparison.Ordinal);
        Assert.Contains("edid_key", result.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Match_WhenMultipleMonitorsShareFriendlyName_ReturnsAmbiguous()
    {
        var left = Monitor("HDMI", HdmiPath, 520, edidKey: "AAA0001");
        var right = Monitor("HDMI", HdmiPath + "-B", 521, edidKey: "BBB0002");
        var criteria = new DisplayMatchCriteria(EdidKey: null, FriendlyName: "HDMI", MonitorPath: null);

        var result = DisplayMatcher.Match(criteria, [left, right], IgnoreVirtualDriver);

        Assert.True(result.IsAmbiguous);
        Assert.Null(result.Monitor);
        Assert.Contains("friendly_name", result.Message, StringComparison.Ordinal);
    }
}
