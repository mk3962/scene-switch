using SceneSwitch.Application;
using SceneSwitch.Domain.Contracts;
using SceneSwitch.Domain.Models;
using SceneSwitch.Infrastructure.Audio;
using SceneSwitch.Infrastructure.Display;
using SceneSwitch.Tests.Fakes;

namespace SceneSwitch.Tests;

public sealed class CcdDisplayActionTests
{
    private const string Gm27Path = @"\\?\DISPLAY#CMT2705#7&00000000&0&UID512#{e6f07b5f-ee97-4a90-b076-33f57bf4eaa7}";
    private const string HdmiPath = @"\\?\DISPLAY#IPSFFFF#7&00000000&0&UID520#{e6f07b5f-ee97-4a90-b076-33f57bf4eaa7}";
    private const string MiTvPath = @"\\?\DISPLAY#XMD00EA#7&00000000&0&UID521#{e6f07b5f-ee97-4a90-b076-33f57bf4eaa7}";
    private const string SpeakerId = "{0.0.0.00000000}.{11111111-1111-4111-8111-111111111111}";
    private const string MiTvAudioId = "{0.0.0.00000000}.{22222222-2222-4222-8222-222222222222}";

    private static readonly string[] IgnoreVirtualDriver = ["Virtual Display Driver"];

    private static DisplayMonitorInfo Gm27Active(int dpiPercent = 150, int refreshHz = 170) =>
        Monitor("GM27-CQS", Gm27Path, 512, 0, 2560, 1440, refreshHz, 0, 0, 0, dpiPercent);

    private static DisplayMonitorInfo HdmiActive(int dpiPercent = 125, int refreshHz = 75) =>
        Monitor("HDMI", HdmiPath, 520, 1, 1920, 1080, refreshHz, 2560, 0, 270, dpiPercent);

    private static DisplayMonitorInfo MiTvActive(int dpiPercent = 300, int refreshHz = 60) =>
        Monitor("Mi TV", MiTvPath, 521, 0, 4096, 2160, refreshHz, -4096, 0, 0, dpiPercent);

    private static DisplayMonitorInfo MiTvInactive() =>
        Monitor("Mi TV", MiTvPath, 521, 0, 0, 0, 0, 0, 0, 0, 100, isActive: false);

    private static DisplayMonitorInfo Monitor(
        string friendlyName,
        string path,
        uint targetId,
        uint sourceId,
        int width,
        int height,
        int refreshHz,
        int posX,
        int posY,
        int rotationDeg,
        int dpiPercent,
        bool isActive = true) =>
        new(
            MonitorDevicePath: path,
            EdidKey: string.Empty,
            FriendlyName: friendlyName,
            GdiDeviceName: isActive ? @"\\.\DISPLAY1" : string.Empty,
            AdapterIdLow: 57596,
            AdapterIdHigh: 0,
            SourceId: sourceId,
            TargetId: targetId,
            OutputTechnology: 5,
            TargetAvailable: true,
            IsActive: isActive,
            Width: width,
            Height: height,
            RefreshHz: refreshHz,
            PosX: posX,
            PosY: posY,
            RotationDeg: rotationDeg,
            DpiPercent: dpiPercent,
            RecommendedDpiPercent: 100,
            MinDpiRel: 0,
            CurDpiRel: 0,
            MaxDpiRel: 5,
            DriverHint: "tech=HDMI");

    private static DisplayTarget Target(
        DisplayMonitorInfo monitor,
        bool primary,
        int width,
        int height,
        int refreshHz,
        int posX,
        int posY,
        int rotationDeg,
        int dpiPercent) =>
        new(
            new DisplayMatchCriteria(
                monitor.EffectiveEdidKey,
                monitor.FriendlyName,
                monitor.MonitorDevicePath),
            primary,
            width,
            height,
            refreshHz,
            posX,
            posY,
            rotationDeg,
            dpiPercent);

    private static DisplayTarget Gm27Target(int dpiPercent = 150, int refreshHz = 170) =>
        Target(Gm27Active(), true, 2560, 1440, refreshHz, 0, 0, 0, dpiPercent);

    private static DisplayTarget HdmiTarget(int dpiPercent = 125, int refreshHz = 75) =>
        Target(HdmiActive(), false, 1920, 1080, refreshHz, 2560, 0, 270, dpiPercent);

    private static DisplayTarget MiTvTarget(int dpiPercent = 300, int refreshHz = 60) =>
        Target(MiTvActive(), true, 4096, 2160, refreshHz, 0, 0, 0, dpiPercent);

    private static AudioTarget SpeakerAudioTarget() =>
        new(new AudioMatchCriteria(SpeakerId, "扬声器", "High Definition Audio Device"), true, null);

    private static AudioTarget MiTvAudioTarget() =>
        new(new AudioMatchCriteria(MiTvAudioId, "Mi TV", "AMD High Definition Audio Device"), true, null);

    private static SceneDefinition CreateScene(
        string id,
        IReadOnlyList<DisplayTarget> displays,
        AudioTarget? audio = null,
        bool requireConfirm = true,
        SteamBigPictureMode steam = SteamBigPictureMode.Keep) =>
        new(
            Id: id,
            DisplayName: id,
            RequireConfirm: requireConfirm,
            ConfirmTimeoutSecs: 15,
            Displays: displays,
            Audio: audio ?? SpeakerAudioTarget(),
            Steam: new SteamPolicy(steam));

    private static TransitionDefaults Defaults => new(15, 8, IgnoreVirtualDriver);

    private static TransitionContext Context(SceneDefinition scene) =>
        new(scene, Defaults, DryRun: false, TransitionId: "test");

    private static FakeDisplayBackend CreateBedroomBackend()
    {
        var gm27 = Gm27Active();
        var hdmi = HdmiActive();
        return new FakeDisplayBackend
        {
            ActiveMonitors = [gm27, hdmi],
            AvailableMonitors = [gm27, hdmi, MiTvInactive()],
        };
    }

    [Fact]
    public async Task Preflight_WhenTargetDisplayIsOffline_ReturnsFailed()
    {
        var backend = new FakeDisplayBackend
        {
            ActiveMonitors = [Gm27Active(), HdmiActive()],
        };
        var action = new CcdDisplayAction(backend);
        var scene = CreateScene("livingroom-game", [MiTvTarget()]);

        var result = await action.PreflightAsync(scene, CancellationToken.None);

        Assert.False(result.IsOk);
        Assert.Contains("No display matched", result.Reason ?? string.Empty, StringComparison.Ordinal);
        Assert.Equal("display", action.Id);
        Assert.Equal(ActionPhase.PreConfirm, action.Phase);
        Assert.Equal(10, action.Order);
    }

    [Fact]
    public async Task Preflight_WhenTargetDisplayIsAmbiguous_ReturnsFailed()
    {
        var duplicateA = Monitor("Mi TV", MiTvPath, 521, 0, 4096, 2160, 60, 0, 0, 0, 300);
        var duplicateB = Monitor("Mi TV Clone", MiTvPath + "-B", 522, 1, 4096, 2160, 60, 0, 0, 0, 300);
        duplicateB = duplicateB with { EdidKey = "XMD00EA" };
        var backend = new FakeDisplayBackend
        {
            ActiveMonitors = [Gm27Active()],
            AvailableMonitors = [Gm27Active(), duplicateA, duplicateB],
        };
        var action = new CcdDisplayAction(backend);
        var ambiguousTarget = new DisplayTarget(
            new DisplayMatchCriteria("XMD00EA", null, null),
            true, 4096, 2160, 60, 0, 0, 0, 300);
        var scene = CreateScene("livingroom-game", [ambiguousTarget]);

        var result = await action.PreflightAsync(scene, CancellationToken.None);

        Assert.False(result.IsOk);
        Assert.Contains("Ambiguous", result.Reason ?? string.Empty, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Preflight_WhenAllTargetsAvailableAndUnambiguous_ReturnsOk()
    {
        var backend = CreateBedroomBackend();
        var action = new CcdDisplayAction(backend);
        var scene = CreateScene("bedroom-office", [Gm27Target(), HdmiTarget()]);

        var result = await action.PreflightAsync(scene, CancellationToken.None);

        Assert.True(result.IsOk);
        Assert.Equal(0, backend.ApplyTopologyCalls);
        Assert.Empty(backend.SetDpiCalls);
    }

    [Fact]
    public async Task Diff_WhenLiveTopologyMatchesTarget_ReturnsNoChange()
    {
        var backend = CreateBedroomBackend();
        var action = new CcdDisplayAction(backend);
        var scene = CreateScene("bedroom-office", [Gm27Target(), HdmiTarget()]);
        var snapshot = await action.CaptureAsync(CancellationToken.None);

        var diff = await action.DiffAsync(snapshot, scene, CancellationToken.None);

        Assert.False(diff.HasChanges);
        Assert.Empty(diff.PlannedChanges);
    }

    [Fact]
    public async Task Diff_WhenOnlyDpiDiffers_TriggersChangeListingDpiPercent()
    {
        var backend = CreateBedroomBackend();
        var action = new CcdDisplayAction(backend);
        var scene = CreateScene("bedroom-office", [Gm27Target(dpiPercent: 125), HdmiTarget()]);
        var snapshot = await action.CaptureAsync(CancellationToken.None);

        var diff = await action.DiffAsync(snapshot, scene, CancellationToken.None);

        Assert.True(diff.HasChanges);
        Assert.Contains(diff.PlannedChanges, c => c.Contains("dpi_percent", StringComparison.Ordinal));
        Assert.Contains(diff.PlannedChanges, c => c.Contains("150 -> 125", StringComparison.Ordinal));
    }

    [Fact]
    public async Task Diff_WhenRefreshDiffersWithinOneHz_ToleratesAndReturnsNoChange()
    {
        var backend = CreateBedroomBackend();
        var action = new CcdDisplayAction(backend);
        var scene = CreateScene("bedroom-office", [Gm27Target(refreshHz: 169), HdmiTarget(refreshHz: 76)]);
        var snapshot = await action.CaptureAsync(CancellationToken.None);

        var diff = await action.DiffAsync(snapshot, scene, CancellationToken.None);

        Assert.False(diff.HasChanges);
    }

    [Fact]
    public async Task Diff_WhenRefreshDiffersByMoreThanOneHz_TriggersChange()
    {
        var backend = CreateBedroomBackend();
        var action = new CcdDisplayAction(backend);
        var scene = CreateScene("bedroom-office", [Gm27Target(refreshHz: 144), HdmiTarget()]);
        var snapshot = await action.CaptureAsync(CancellationToken.None);

        var diff = await action.DiffAsync(snapshot, scene, CancellationToken.None);

        Assert.True(diff.HasChanges);
        Assert.Contains(diff.PlannedChanges, c => c.Contains("refresh_hz", StringComparison.Ordinal));
    }

    [Fact]
    public async Task Diff_WhenExtraActiveDisplayExists_PlansDisable()
    {
        var backend = new FakeDisplayBackend
        {
            ActiveMonitors = [Gm27Active(), HdmiActive(), MiTvActive()],
        };
        var action = new CcdDisplayAction(backend);
        var scene = CreateScene("bedroom-office", [Gm27Target(), HdmiTarget()]);
        var snapshot = await action.CaptureAsync(CancellationToken.None);

        var diff = await action.DiffAsync(snapshot, scene, CancellationToken.None);

        Assert.True(diff.HasChanges);
        Assert.Contains(diff.PlannedChanges, c => c.StartsWith("disable:", StringComparison.Ordinal) && c.Contains("Mi TV", StringComparison.Ordinal));
    }

    [Fact]
    public async Task Diff_WhenTargetDisplayCurrentlyInactive_PlansEnable()
    {
        var backend = CreateBedroomBackend();
        var action = new CcdDisplayAction(backend);
        var scene = CreateScene("livingroom-game", [MiTvTarget()]);
        var snapshot = await action.CaptureAsync(CancellationToken.None);

        var diff = await action.DiffAsync(snapshot, scene, CancellationToken.None);

        Assert.True(diff.HasChanges);
        Assert.Contains(diff.PlannedChanges, c => c.StartsWith("disable:", StringComparison.Ordinal) && c.Contains("GM27-CQS", StringComparison.Ordinal));
        Assert.Contains(diff.PlannedChanges, c => c.StartsWith("disable:", StringComparison.Ordinal) && c.Contains("HDMI", StringComparison.Ordinal));
        Assert.Contains(diff.PlannedChanges, c => c.StartsWith("enable:", StringComparison.Ordinal) && c.Contains("Mi TV", StringComparison.Ordinal));
    }

    [Fact]
    public async Task Apply_AppliesTopologyFirstThenDpiForEveryTarget()
    {
        var backend = CreateBedroomBackend();
        var action = new CcdDisplayAction(backend);
        var scene = CreateScene("livingroom-game", [MiTvTarget(dpiPercent: 300)]);

        var result = await action.ApplyAsync(scene, Context(scene), CancellationToken.None);

        Assert.Equal(ActionApplyStatus.Succeeded, result.Status);
        Assert.Equal(1, backend.ApplyTopologyCalls);
        Assert.Equal("apply_topology:1", backend.Calls[0]);
        Assert.Equal([(MiTvActive().FriendlyName, 300)], backend.SetDpiCalls);
    }

    [Fact]
    public async Task Apply_WhenDpiAlreadyMatches_SkipsSetDpiCall()
    {
        var backend = CreateBedroomBackend();
        var action = new CcdDisplayAction(backend);
        var scene = CreateScene("bedroom-office", [Gm27Target(dpiPercent: 150), HdmiTarget(dpiPercent: 125)]);

        var result = await action.ApplyAsync(scene, Context(scene), CancellationToken.None);

        Assert.Equal(ActionApplyStatus.Succeeded, result.Status);
        Assert.Equal(1, backend.ApplyTopologyCalls);
        Assert.Empty(backend.SetDpiCalls);
    }

    [Fact]
    public async Task Apply_WhenDpiFailsAfterTopology_ReturnsFailed()
    {
        var backend = CreateBedroomBackend();
        backend.SetDpiExceptionFactory = (_, _) => new DisplayConfigException("DPI_SET failed");
        var action = new CcdDisplayAction(backend);
        var scene = CreateScene("livingroom-game", [MiTvTarget()]);

        var result = await action.ApplyAsync(scene, Context(scene), CancellationToken.None);

        Assert.Equal(ActionApplyStatus.Failed, result.Status);
        Assert.Contains("DPI", result.Message, StringComparison.Ordinal);
        Assert.Equal(1, backend.ApplyTopologyCalls);
    }

    [Fact]
    public async Task Apply_WhenTopologyFails_ReturnsFailedWithoutCallingDpi()
    {
        var backend = CreateBedroomBackend();
        backend.ApplyTopologyException = new DisplayConfigException("SetDisplayConfig failed");
        var action = new CcdDisplayAction(backend);
        var scene = CreateScene("livingroom-game", [MiTvTarget()]);

        var result = await action.ApplyAsync(scene, Context(scene), CancellationToken.None);

        Assert.Equal(ActionApplyStatus.Failed, result.Status);
        Assert.Contains("topology", result.Message, StringComparison.OrdinalIgnoreCase);
        Assert.Empty(backend.SetDpiCalls);
    }

    [Fact]
    public async Task Rollback_RestoresPreviousDualMonitorsWithOriginalDpis()
    {
        var backend = CreateBedroomBackend();
        var action = new CcdDisplayAction(backend);
        var livingroom = CreateScene("livingroom-game", [MiTvTarget(dpiPercent: 300)]);
        var snapshot = await action.CaptureAsync(CancellationToken.None);

        var applyResult = await action.ApplyAsync(livingroom, Context(livingroom), CancellationToken.None);
        Assert.Equal(ActionApplyStatus.Succeeded, applyResult.Status);
        Assert.Single(backend.GetActiveMonitors());
        Assert.Equal("Mi TV", backend.GetActiveMonitors()[0].FriendlyName);

        backend.SetDpiCalls.Clear();
        backend.Calls.Clear();
        var rollback = await action.RollbackAsync(snapshot, new CancellationToken(canceled: true));

        Assert.True(rollback.Success);
        var active = backend.GetActiveMonitors();
        Assert.Equal(2, active.Count);
        Assert.Contains(active, m => m.FriendlyName == "GM27-CQS" && m.Width == 2560 && m.Height == 1440 && m.RefreshHz == 170 && m.RotationDeg == 0);
        Assert.Contains(active, m => m.FriendlyName == "HDMI" && m.PosX == 2560 && m.RotationDeg == 270);
        Assert.Equal(
            [("GM27-CQS", 150), ("HDMI", 125)],
            backend.SetDpiCalls);
        Assert.Equal(2, backend.ApplyTopologyCalls);
    }

    [Fact]
    public async Task Orchestrator_EndToEnd_OnConfirmTimeout_RollsBackAudioThenDisplayInReverseOrder()
    {
        var displayBackend = CreateBedroomBackend();
        var speaker = new AudioEndpointInfo(SpeakerId, "扬声器 (High Definition Audio Device)", "High Definition Audio Device");
        var miTvAudio = new AudioEndpointInfo(MiTvAudioId, "4 - Mi TV (AMD High Definition Audio Device)", "AMD High Definition Audio Device");
        var audioBackend = new FakeAudioBackend
        {
            Endpoints = [speaker, miTvAudio],
            ConsoleId = SpeakerId,
            MultimediaId = SpeakerId,
            CommunicationsId = SpeakerId,
        };

        var displayAction = new CcdDisplayAction(displayBackend);
        var audioAction = new CoreAudioAction(audioBackend, TimeSpan.FromMilliseconds(5));
        var steam = new FakeSwitchAction("steam", ActionPhase.PostConfirm, 10);
        var prompt = new FakeConfirmationPrompt(ConfirmDecision.TimedOut);
        var orchestrator = new TransitionOrchestrator(new ActionRegistry([steam, audioAction, displayAction]), prompt);

        var scene = CreateScene(
            "livingroom-game",
            [MiTvTarget(dpiPercent: 300)],
            audio: MiTvAudioTarget(),
            requireConfirm: true,
            steam: SteamBigPictureMode.Open);

        var report = await orchestrator.ApplyAsync(scene, Defaults, dryRun: false);
        var dpiCalls = displayBackend.SetDpiCalls.ToArray();

        Assert.Equal(TransitionOutcome.RolledBackTimeout, report.Outcome);
        var decisions = report.Steps
            .Where(s => (s.ActionId is "display" or "audio") && (s.Decision is "applied" or "rolled_back"))
            .Select(s => $"{s.ActionId}:{s.Decision}")
            .ToArray();
        Assert.Equal(["display:applied", "audio:applied", "audio:rolled_back", "display:rolled_back"], decisions);
        Assert.Equal(0, steam.ApplyCalls);

        // Display and audio state must be restored to the bedroom snapshot.
        var activeDisplays = displayBackend.GetActiveMonitors();
        Assert.Equal(2, activeDisplays.Count);
        Assert.Contains(activeDisplays, m => m.FriendlyName == "GM27-CQS");
        Assert.Contains(activeDisplays, m => m.FriendlyName == "HDMI");
        Assert.Equal(SpeakerId, audioBackend.ConsoleId);
        Assert.Equal(SpeakerId, audioBackend.MultimediaId);
        Assert.Equal(SpeakerId, audioBackend.CommunicationsId);
        Assert.Equal(
            [("Mi TV", 300), ("GM27-CQS", 150), ("HDMI", 125)],
            dpiCalls);
    }

    [Fact]
    public async Task Orchestrator_WhenDisplayPreflightFails_StopsBeforeAnyMutation()
    {
        // Mi TV is offline: neither active nor listed as an available monitor.
        var displayBackend = new FakeDisplayBackend { ActiveMonitors = [Gm27Active(), HdmiActive()] };
        var displayAction = new CcdDisplayAction(displayBackend);
        var audio = new FakeSwitchAction("audio", ActionPhase.PreConfirm, 20);
        var prompt = new FakeConfirmationPrompt(ConfirmDecision.Confirmed);
        var orchestrator = new TransitionOrchestrator(new ActionRegistry([displayAction, audio]), prompt);
        var scene = CreateScene("livingroom-game", [MiTvTarget()]);

        var report = await orchestrator.ApplyAsync(scene, Defaults, dryRun: false);

        Assert.Equal(TransitionOutcome.PreflightFailed, report.Outcome);
        Assert.Equal(0, audio.PreflightCalls);
        Assert.Equal(0, displayBackend.ApplyTopologyCalls);
        Assert.Empty(displayBackend.SetDpiCalls);
        Assert.Equal(0, prompt.CallCount);
    }
}
