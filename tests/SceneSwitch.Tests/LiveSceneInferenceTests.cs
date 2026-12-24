using SceneSwitch.Domain.Models;
using SceneSwitch.Infrastructure.Audio;
using SceneSwitch.Infrastructure.Display;
using SceneSwitch.Infrastructure.Matching;

namespace SceneSwitch.Tests;

/// <summary>
/// Pure in-memory unit tests for <see cref="LiveSceneInference"/> covering display/audio matching,
/// ignored drivers, extra active monitor rejection, Steam Big Picture scoring, and null handling.
/// </summary>
public sealed class LiveSceneInferenceTests
{
    private const string SpeakerId = "{0.0.0.00000000}.{speaker}";
    private const string TvAudioId = "{0.0.0.00000000}.{mitv}";

    private static readonly DisplayMonitorInfo DeskMonitor = new(
        MonitorDevicePath: @"\\?\DISPLAY#CMT2705#1",
        EdidKey: "CMT2705",
        FriendlyName: "GM27-CQS",
        GdiDeviceName: @"\\.\DISPLAY1",
        AdapterIdLow: 1,
        AdapterIdHigh: 0,
        SourceId: 0,
        TargetId: 1,
        OutputTechnology: 10,
        TargetAvailable: true,
        IsActive: true,
        Width: 2560,
        Height: 1440,
        RefreshHz: 144,
        PosX: 0,
        PosY: 0,
        RotationDeg: 0,
        DpiPercent: 100,
        RecommendedDpiPercent: 100,
        MinDpiRel: 0,
        CurDpiRel: 0,
        MaxDpiRel: 4,
        DriverHint: "AMD Radeon");

    private static readonly DisplayMonitorInfo TvMonitor = new(
        MonitorDevicePath: @"\\?\DISPLAY#XMI4001#2",
        EdidKey: "XMI4001",
        FriendlyName: "Mi TV",
        GdiDeviceName: @"\\.\DISPLAY2",
        AdapterIdLow: 1,
        AdapterIdHigh: 0,
        SourceId: 1,
        TargetId: 2,
        OutputTechnology: 5,
        TargetAvailable: true,
        IsActive: true,
        Width: 3840,
        Height: 2160,
        RefreshHz: 60,
        PosX: 0,
        PosY: 0,
        RotationDeg: 0,
        DpiPercent: 150,
        RecommendedDpiPercent: 150,
        MinDpiRel: 0,
        CurDpiRel: 2,
        MaxDpiRel: 4,
        DriverHint: "AMD Radeon");

    private static readonly DisplayMonitorInfo VirtualMonitor = new(
        MonitorDevicePath: @"\\?\DISPLAY#VDD0001#3",
        EdidKey: "VDD0001",
        FriendlyName: "Virtual Display",
        GdiDeviceName: @"\\.\DISPLAY3",
        AdapterIdLow: 2,
        AdapterIdHigh: 0,
        SourceId: 0,
        TargetId: 3,
        OutputTechnology: 0,
        TargetAvailable: true,
        IsActive: true,
        Width: 1920,
        Height: 1080,
        RefreshHz: 60,
        PosX: 2560,
        PosY: 0,
        RotationDeg: 0,
        DpiPercent: 100,
        RecommendedDpiPercent: 100,
        MinDpiRel: 0,
        CurDpiRel: 0,
        MaxDpiRel: 4,
        DriverHint: "Virtual Display Driver");

    private static readonly AudioEndpointInfo SpeakerEndpoint =
        new(SpeakerId, "扬声器 (HD Audio)", "HD Audio");

    private static readonly AudioEndpointInfo TvAudioEndpoint =
        new(TvAudioId, "Mi TV (AMD HD Audio)", "AMD HD Audio");

    [Fact]
    public void InferCurrentScene_WhenConfigOrStateIsNull_ReturnsNull()
    {
        var state = CreateState([DeskMonitor], SpeakerId);
        var config = CreateConfig([CreateBedroomScene()]);

        Assert.Null(LiveSceneInference.InferCurrentScene(null, state));
        Assert.Null(LiveSceneInference.InferCurrentScene(config, null));
    }

    [Fact]
    public void InferCurrentScene_WhenNoSceneMatches_ReturnsNull()
    {
        var config = CreateConfig([CreateBedroomScene(), CreateLivingRoomScene()]);
        var unrelated = DeskMonitor with { Width = 1920, Height = 1080 };
        var state = CreateState([unrelated], SpeakerId);

        Assert.Null(LiveSceneInference.InferCurrentScene(config, state));
    }

    [Fact]
    public void InferCurrentScene_IgnoresConfiguredDisplayDrivers()
    {
        var config = CreateConfig(
            [CreateBedroomScene()],
            ignoreDrivers: ["Virtual Display Driver"]);
        var state = CreateState([DeskMonitor, VirtualMonitor], SpeakerId);

        Assert.Equal("bedroom", LiveSceneInference.InferCurrentScene(config, state));
    }

    [Fact]
    public void DisplaysSatisfied_WhenExtraUnignoredMonitorActive_ReturnsFalse()
    {
        var scene = CreateBedroomScene();
        var state = CreateState([DeskMonitor, TvMonitor], SpeakerId);

        Assert.False(LiveSceneInference.DisplaysSatisfied(scene, state, ignoreDrivers: []));
    }

    [Fact]
    public void DisplaysSatisfied_WhenResolutionOrDpiDiffers_ReturnsFalse()
    {
        var scene = CreateBedroomScene();
        var wrongDpi = DeskMonitor with { DpiPercent = 125 };
        var state = CreateState([wrongDpi], SpeakerId);

        Assert.False(LiveSceneInference.DisplaysSatisfied(scene, state, ignoreDrivers: []));
    }

    [Fact]
    public void AudioSatisfied_WhenSceneAudioIsNull_ReturnsTrue()
    {
        var scene = CreateBedroomScene() with { Audio = null! };
        var state = CreateState([DeskMonitor], consoleId: null);

        Assert.True(LiveSceneInference.AudioSatisfied(scene, state));
    }

    [Fact]
    public void AudioSatisfied_WhenDefaultConsoleIdEmpty_ReturnsFalse()
    {
        var scene = CreateBedroomScene();
        var state = CreateState([DeskMonitor], consoleId: "");

        Assert.False(LiveSceneInference.AudioSatisfied(scene, state));
    }

    [Fact]
    public void InferCurrentScene_SteamBigPictureScoring_PrefersActiveMatchWhenTied()
    {
        var withSteam = CreateLivingRoomScene(id: "tv-steam", steamMode: SteamBigPictureMode.Open);
        var withoutSteam = CreateLivingRoomScene(id: "tv-plain", steamMode: SteamBigPictureMode.Keep);
        var config = CreateConfig([withoutSteam, withSteam]);

        // When Steam Big Picture is active, both score 3 (first wins: tv-plain).
        // When Steam Big Picture is inactive, tv-steam is penalized to 2 while tv-plain stays 3.
        var inactiveState = CreateState([TvMonitor], TvAudioId, steamActive: false);
        Assert.Equal("tv-plain", LiveSceneInference.InferCurrentScene(config, inactiveState));

        // Reverse order to prove active match beats inactive penalty:
        var configReversed = CreateConfig([withSteam, withoutSteam]);
        Assert.Equal("tv-plain", LiveSceneInference.InferCurrentScene(configReversed, inactiveState));

        var activeState = CreateState([TvMonitor], TvAudioId, steamActive: true);
        Assert.Equal("tv-steam", LiveSceneInference.InferCurrentScene(configReversed, activeState));
    }

    [Fact]
    public void InferCurrentScene_WhenOnlyDisplayMatches_StillOutscoresNonMatch()
    {
        var bedroom = CreateBedroomScene();
        var livingRoom = CreateLivingRoomScene();
        var config = CreateConfig([bedroom, livingRoom]);
        var state = CreateState([DeskMonitor], TvAudioId);

        Assert.Equal("bedroom", LiveSceneInference.InferCurrentScene(config, state));
    }

    private static LiveHardwareState CreateState(
        IReadOnlyList<DisplayMonitorInfo> activeMonitors,
        string? consoleId,
        bool steamActive = false) => new(
        ActiveMonitors: activeMonitors,
        AvailableMonitors: activeMonitors,
        AudioEndpoints: [SpeakerEndpoint, TvAudioEndpoint],
        DefaultAudioEndpoints: new AudioDefaultEndpoints(consoleId, consoleId, consoleId),
        SteamBigPictureActive: steamActive);

    private static SceneConfigFile CreateConfig(
        IReadOnlyList<SceneDefinition> scenes,
        IReadOnlyList<string>? ignoreDrivers = null) => new(
        SchemaVersion: 1,
        Defaults: new TransitionDefaults(15, 8, ignoreDrivers ?? []),
        Hotkeys: new HotkeyBindings("Ctrl+Alt+1", "Ctrl+Alt+2", "Ctrl+Alt+Enter"),
        Scenes: scenes.ToDictionary(s => s.Id, StringComparer.OrdinalIgnoreCase));

    private static SceneDefinition CreateBedroomScene() => new(
        Id: "bedroom",
        DisplayName: "卧室办公",
        RequireConfirm: false,
        ConfirmTimeoutSecs: 15,
        Displays:
        [
            new DisplayTarget(
                new DisplayMatchCriteria("CMT2705", "GM27-CQS", null),
                Primary: true,
                Width: 2560,
                Height: 1440,
                RefreshHz: 144,
                PosX: 0,
                PosY: 0,
                RotationDeg: 0,
                DpiPercent: 100),
        ],
        Audio: new AudioTarget(new AudioMatchCriteria(SpeakerId, "扬声器", "HD Audio"), true, null),
        Steam: new SteamPolicy(SteamBigPictureMode.Keep));

    private static SceneDefinition CreateLivingRoomScene(
        string id = "livingroom",
        SteamBigPictureMode steamMode = SteamBigPictureMode.Open) => new(
        Id: id,
        DisplayName: "客厅游戏",
        RequireConfirm: true,
        ConfirmTimeoutSecs: 15,
        Displays:
        [
            new DisplayTarget(
                new DisplayMatchCriteria("XMI4001", "Mi TV", null),
                Primary: true,
                Width: 3840,
                Height: 2160,
                RefreshHz: 60,
                PosX: 0,
                PosY: 0,
                RotationDeg: 0,
                DpiPercent: 150),
        ],
        Audio: new AudioTarget(new AudioMatchCriteria(TvAudioId, "Mi TV", "AMD HD Audio"), true, null),
        Steam: new SteamPolicy(steamMode));
}
