using SceneSwitch.Domain.Models;
using SceneSwitch.Infrastructure.Audio;
using SceneSwitch.Tests.Fakes;

namespace SceneSwitch.Tests;

public sealed class CoreAudioActionTests
{
    private const string SpeakerId = "{0.0.0.00000000}.{11111111-1111-4111-8111-111111111111}";
    private const string MiTvId = "{0.0.0.00000000}.{22222222-2222-4222-8222-222222222222}";

    private static readonly AudioEndpointInfo Speaker =
        new(SpeakerId, "扬声器 (High Definition Audio Device)", "High Definition Audio Device");

    private static readonly AudioEndpointInfo MiTv =
        new(MiTvId, "4 - Mi TV (AMD High Definition Audio Device)", "AMD High Definition Audio Device");

    private static readonly AudioEndpointInfo Gm27A =
        new("{0.0.0.00000000}.{gm27-a}", "1 - GM27-CQS (AMD High Definition Audio Device)", "AMD High Definition Audio Device");

    private static readonly AudioEndpointInfo Gm27B =
        new("{0.0.0.00000000}.{gm27-b}", "2 - GM27-CQS (AMD High Definition Audio Device)", "AMD High Definition Audio Device");

    private static SceneDefinition CreateScene(AudioTarget audio) =>
        new(
            Id: "livingroom-game",
            DisplayName: "客厅游戏",
            RequireConfirm: true,
            ConfirmTimeoutSecs: 15,
            Displays: [],
            Audio: audio,
            Steam: new SteamPolicy(SteamBigPictureMode.Open));

    private static TransitionContext CreateContext(SceneDefinition scene, int audioWaitTimeoutSecs = 8) =>
        new(
            scene,
            new TransitionDefaults(15, audioWaitTimeoutSecs, ["Virtual Display Driver"]),
            DryRun: false,
            TransitionId: "test");

    private static AudioTarget MiTvTarget(bool setCommunicationsRole = true, int? volumePercent = null) =>
        new(
            new AudioMatchCriteria(
                Id: "{0.0.0.00000000}.{stale-mitv-id}",
                FriendlyNameCore: "Mi TV",
                AdapterName: "AMD High Definition Audio Device"),
            SetCommunicationsRole: setCommunicationsRole,
            VolumePercent: volumePercent);

    [Fact]
    public async Task Preflight_WithTargetEndpointOffline_ReturnsOk()
    {
        var backend = new FakeAudioBackend
        {
            Endpoints = [Speaker],
            ConsoleId = SpeakerId,
            MultimediaId = SpeakerId,
            CommunicationsId = SpeakerId,
        };
        var action = new CoreAudioAction(backend, TimeSpan.FromMilliseconds(5));

        var result = await action.PreflightAsync(CreateScene(MiTvTarget()), CancellationToken.None);

        Assert.True(result.IsOk);
        Assert.Equal("audio", action.Id);
        Assert.Equal(SceneSwitch.Domain.Contracts.ActionPhase.PreConfirm, action.Phase);
        Assert.Equal(20, action.Order);
    }

    [Fact]
    public async Task Diff_WhenTargetEndpointNotInActiveList_ReturnsPendingEndpointOnlineWithChanges()
    {
        var backend = new FakeAudioBackend
        {
            Endpoints = [Speaker],
            ConsoleId = SpeakerId,
            MultimediaId = SpeakerId,
            CommunicationsId = SpeakerId,
        };
        var action = new CoreAudioAction(backend);
        var scene = CreateScene(MiTvTarget());
        var snapshot = await action.CaptureAsync(CancellationToken.None);

        var diff = await action.DiffAsync(snapshot, scene, CancellationToken.None);

        Assert.True(diff.HasChanges);
        Assert.Equal("pending_endpoint_online", diff.Summary);
        Assert.NotEmpty(diff.PlannedChanges);
    }

    [Fact]
    public async Task Diff_WhenTargetAlreadyDefaultForAllRoles_ReturnsNoChange()
    {
        var backend = new FakeAudioBackend
        {
            Endpoints = [Speaker, MiTv],
            ConsoleId = MiTvId,
            MultimediaId = MiTvId,
            CommunicationsId = MiTvId,
        };
        var action = new CoreAudioAction(backend);
        var scene = CreateScene(MiTvTarget());
        var snapshot = await action.CaptureAsync(CancellationToken.None);

        var diff = await action.DiffAsync(snapshot, scene, CancellationToken.None);

        Assert.False(diff.HasChanges);
    }

    [Fact]
    public async Task Diff_WhenSetCommunicationsRoleFalse_IgnoresCommunicationsDifference()
    {
        var backend = new FakeAudioBackend
        {
            Endpoints = [Speaker, MiTv],
            ConsoleId = MiTvId,
            MultimediaId = MiTvId,
            CommunicationsId = SpeakerId,
        };
        var action = new CoreAudioAction(backend);
        var scene = CreateScene(MiTvTarget(setCommunicationsRole: false));
        var snapshot = await action.CaptureAsync(CancellationToken.None);

        var diff = await action.DiffAsync(snapshot, scene, CancellationToken.None);

        Assert.False(diff.HasChanges);
    }

    [Fact]
    public async Task Apply_WhenEndpointComesOnlineAfterDelay_SetsAllThreeRoles()
    {
        var backend = new FakeAudioBackend
        {
            Endpoints = [Speaker],
            ConsoleId = SpeakerId,
            MultimediaId = SpeakerId,
            CommunicationsId = SpeakerId,
        };
        backend.ScriptEndpointSnapshots([Speaker], [Speaker], [Speaker, MiTv]);
        var clock = new FakeTimeProvider(autoAdvance: true);
        var action = new CoreAudioAction(backend, TimeSpan.FromMilliseconds(250), clock);
        var scene = CreateScene(MiTvTarget());

        var result = await action.ApplyAsync(scene, CreateContext(scene, audioWaitTimeoutSecs: 2), CancellationToken.None);

        Assert.Equal(ActionApplyStatus.Succeeded, result.Status);
        Assert.True(backend.ActiveEndpointQueries >= 3, $"Expected at least 3 endpoint queries, got {backend.ActiveEndpointQueries}.");
        Assert.True(clock.DelayCount >= 2, $"Expected polling delay to run via injected TimeProvider, got {clock.DelayCount}.");
        Assert.Equal([(MiTvId, AudioRole.Console), (MiTvId, AudioRole.Multimedia), (MiTvId, AudioRole.Communications)], backend.SetCalls);
    }

    [Fact]
    public async Task Apply_WhenSetCommunicationsRoleFalse_SetsOnlyConsoleAndMultimedia()
    {
        var backend = new FakeAudioBackend
        {
            Endpoints = [Speaker, MiTv],
            ConsoleId = SpeakerId,
            MultimediaId = SpeakerId,
            CommunicationsId = SpeakerId,
        };
        var action = new CoreAudioAction(backend, TimeSpan.FromMilliseconds(5));
        var scene = CreateScene(MiTvTarget(setCommunicationsRole: false));

        var result = await action.ApplyAsync(scene, CreateContext(scene), CancellationToken.None);

        Assert.Equal(ActionApplyStatus.Succeeded, result.Status);
        Assert.Equal([(MiTvId, AudioRole.Console), (MiTvId, AudioRole.Multimedia)], backend.SetCalls);
        Assert.Equal(SpeakerId, backend.CommunicationsId);
    }

    [Fact]
    public async Task Apply_WhenEndpointNeverAppears_ReturnsDegradedAfterTimeout()
    {
        var backend = new FakeAudioBackend
        {
            Endpoints = [Speaker],
            ConsoleId = SpeakerId,
            MultimediaId = SpeakerId,
            CommunicationsId = SpeakerId,
        };
        var clock = new FakeTimeProvider(autoAdvance: true);
        var action = new CoreAudioAction(backend, TimeSpan.FromMilliseconds(250), clock);
        var scene = CreateScene(MiTvTarget());

        var result = await action.ApplyAsync(scene, CreateContext(scene, audioWaitTimeoutSecs: 1), CancellationToken.None);

        Assert.Equal(ActionApplyStatus.Degraded, result.Status);
        Assert.Contains("1s", result.Message, StringComparison.Ordinal);
        Assert.Contains("pending_endpoint_online", result.Message, StringComparison.Ordinal);
        Assert.True(clock.DelayCount > 0, "Expected timeout loop to advance through injected TimeProvider.");
        Assert.Empty(backend.SetCalls);
    }

    [Fact]
    public async Task Apply_WhenEndpointMatchAmbiguous_ReturnsFailedWithoutGuessing()
    {
        var backend = new FakeAudioBackend
        {
            Endpoints = [Speaker, Gm27A, Gm27B],
            ConsoleId = SpeakerId,
            MultimediaId = SpeakerId,
            CommunicationsId = SpeakerId,
        };
        var action = new CoreAudioAction(backend, TimeSpan.FromMilliseconds(5));
        var ambiguousTarget = new AudioTarget(
            new AudioMatchCriteria(null, "GM27-CQS", "AMD High Definition Audio Device"),
            SetCommunicationsRole: true,
            VolumePercent: null);
        var scene = CreateScene(ambiguousTarget);

        var result = await action.ApplyAsync(scene, CreateContext(scene), CancellationToken.None);

        Assert.Equal(ActionApplyStatus.Failed, result.Status);
        Assert.Contains("Ambiguous", result.Message, StringComparison.OrdinalIgnoreCase);
        Assert.Empty(backend.SetCalls);
    }

    [Fact]
    public async Task Rollback_RestoresConsoleMultimediaAndCommunicationsFromSnapshot()
    {
        var backend = new FakeAudioBackend
        {
            Endpoints = [Speaker, MiTv],
            ConsoleId = SpeakerId,
            MultimediaId = SpeakerId,
            CommunicationsId = SpeakerId,
        };
        var action = new CoreAudioAction(backend, TimeSpan.FromMilliseconds(5));
        var scene = CreateScene(MiTvTarget());
        var snapshot = await action.CaptureAsync(CancellationToken.None);

        var applyResult = await action.ApplyAsync(scene, CreateContext(scene), CancellationToken.None);
        Assert.Equal(ActionApplyStatus.Succeeded, applyResult.Status);
        Assert.Equal(MiTvId, backend.ConsoleId);
        Assert.Equal(MiTvId, backend.MultimediaId);
        Assert.Equal(MiTvId, backend.CommunicationsId);

        backend.SetCalls.Clear();
        var rollback = await action.RollbackAsync(snapshot, new CancellationToken(canceled: true));

        Assert.True(rollback.Success);
        Assert.Equal(
            [(SpeakerId, AudioRole.Console), (SpeakerId, AudioRole.Multimedia), (SpeakerId, AudioRole.Communications)],
            backend.SetCalls);
        Assert.Equal(SpeakerId, backend.ConsoleId);
        Assert.Equal(SpeakerId, backend.MultimediaId);
        Assert.Equal(SpeakerId, backend.CommunicationsId);
    }

    [Fact]
    public async Task ApplyAndRollback_WhenVolumePercentIsNull_NeverWriteVolume()
    {
        var backend = new FakeAudioBackend
        {
            Endpoints = [Speaker, MiTv],
            ConsoleId = SpeakerId,
            MultimediaId = SpeakerId,
            CommunicationsId = SpeakerId,
        };
        backend.SetVolume(SpeakerId, 35);
        backend.SetVolume(MiTvId, 50);
        var action = new CoreAudioAction(backend, TimeSpan.FromMilliseconds(5));
        var scene = CreateScene(MiTvTarget());
        var snapshot = await action.CaptureAsync(CancellationToken.None);
        backend.VolumeReadCalls.Clear();

        var applyResult = await action.ApplyAsync(scene, CreateContext(scene), CancellationToken.None);
        var rollback = await action.RollbackAsync(snapshot, CancellationToken.None);

        Assert.Equal(ActionApplyStatus.Succeeded, applyResult.Status);
        Assert.True(rollback.Success);
        Assert.Empty(backend.VolumeReadCalls);
        Assert.Empty(backend.VolumeWriteCalls);
        Assert.Equal(50, backend.GetMasterVolumePercent(MiTvId));
        Assert.Equal(35, backend.GetMasterVolumePercent(SpeakerId));
    }

    [Fact]
    public async Task Diff_WhenRolesMatchButVolumeDiffers_ReportsVolumeChangeOnly()
    {
        var backend = new FakeAudioBackend
        {
            Endpoints = [Speaker, MiTv],
            ConsoleId = MiTvId,
            MultimediaId = MiTvId,
            CommunicationsId = MiTvId,
        };
        backend.SetVolume(MiTvId, 40);
        var action = new CoreAudioAction(backend);
        var scene = CreateScene(MiTvTarget(volumePercent: 80));
        var snapshot = await action.CaptureAsync(CancellationToken.None);

        var diff = await action.DiffAsync(snapshot, scene, CancellationToken.None);

        Assert.True(diff.HasChanges);
        Assert.Equal("volume -> 80%", diff.Summary);
        Assert.Equal(["volume: 40% -> 80%"], diff.PlannedChanges);

        backend.SetCalls.Clear();
        backend.VolumeWriteCalls.Clear();
        var applyResult = await action.ApplyAsync(scene, CreateContext(scene), CancellationToken.None);

        Assert.Equal(ActionApplyStatus.Succeeded, applyResult.Status);
        Assert.Equal([(MiTvId, 80)], backend.VolumeWriteCalls);
        Assert.Equal(80, backend.GetMasterVolumePercent(MiTvId));
    }

    [Fact]
    public async Task Diff_WhenRolesAndVolumeMatch_ReturnsNoChange()
    {
        var backend = new FakeAudioBackend
        {
            Endpoints = [Speaker, MiTv],
            ConsoleId = MiTvId,
            MultimediaId = MiTvId,
            CommunicationsId = MiTvId,
        };
        backend.SetVolume(MiTvId, 80);
        var action = new CoreAudioAction(backend);
        var scene = CreateScene(MiTvTarget(volumePercent: 80));
        var snapshot = await action.CaptureAsync(CancellationToken.None);

        var diff = await action.DiffAsync(snapshot, scene, CancellationToken.None);

        Assert.False(diff.HasChanges);
    }

    [Fact]
    public async Task Diff_WhenVolumeWasNotCaptured_ShowsUnknownAndRequestsChange()
    {
        var backend = new FakeAudioBackend
        {
            Endpoints = [Speaker, MiTv],
            ConsoleId = MiTvId,
            MultimediaId = MiTvId,
            CommunicationsId = MiTvId,
        };
        var action = new CoreAudioAction(backend);
        var scene = CreateScene(MiTvTarget(volumePercent: 80));
        var snapshot = await action.CaptureAsync(CancellationToken.None);

        var diff = await action.DiffAsync(snapshot, scene, CancellationToken.None);

        Assert.True(diff.HasChanges);
        Assert.Equal(["volume: (unknown) -> 80%"], diff.PlannedChanges);
    }

    [Fact]
    public async Task Capture_WhenVolumeReadThrows_StillCapturesEndpointWithoutVolume()
    {
        var backend = new FakeAudioBackend
        {
            Endpoints = [Speaker, MiTv],
            ConsoleId = SpeakerId,
            MultimediaId = SpeakerId,
            CommunicationsId = SpeakerId,
        };
        backend.SetVolume(SpeakerId, 35);
        backend.GetVolumeHandler = id => string.Equals(id, MiTvId, StringComparison.OrdinalIgnoreCase)
            ? throw new InvalidOperationException("volume read exploded")
            : 35;
        var action = new CoreAudioAction(backend);

        var snapshot = await action.CaptureAsync(CancellationToken.None);

        Assert.Equal("2", snapshot.State["active.count"]);
        Assert.Equal("35", snapshot.State["active.0.volume_percent"]);
        Assert.False(snapshot.State.ContainsKey("active.1.volume_percent"));
    }

    [Fact]
    public async Task ApplyAndRollback_WithVolume_RestoresOriginalVolumeOnOnlineEndpoint()
    {
        var backend = new FakeAudioBackend
        {
            Endpoints = [Speaker, MiTv],
            ConsoleId = SpeakerId,
            MultimediaId = SpeakerId,
            CommunicationsId = SpeakerId,
        };
        backend.SetVolume(SpeakerId, 35);
        backend.SetVolume(MiTvId, 55);
        var action = new CoreAudioAction(backend, TimeSpan.FromMilliseconds(5));
        var scene = CreateScene(MiTvTarget(volumePercent: 85));
        var snapshot = await action.CaptureAsync(CancellationToken.None);

        var applyResult = await action.ApplyAsync(scene, CreateContext(scene), CancellationToken.None);
        Assert.Equal(ActionApplyStatus.Succeeded, applyResult.Status);
        Assert.Equal(85, backend.GetMasterVolumePercent(MiTvId));
        Assert.Equal([(MiTvId, 85)], backend.VolumeWriteCalls);

        backend.VolumeWriteCalls.Clear();
        var rollback = await action.RollbackAsync(snapshot, new CancellationToken(canceled: true));

        Assert.True(rollback.Success);
        Assert.Equal([(MiTvId, 55)], backend.VolumeWriteCalls);
        Assert.Equal(55, backend.GetMasterVolumePercent(MiTvId));
        Assert.Equal(SpeakerId, backend.ConsoleId);
        Assert.Equal(SpeakerId, backend.MultimediaId);
        Assert.Equal(SpeakerId, backend.CommunicationsId);
        Assert.Contains("volume", rollback.Message, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task ApplyAndRollback_WithHdmiEndpointOnlineMidSwitch_RestoresLivePreApplyVolume()
    {
        var backend = new FakeAudioBackend
        {
            Endpoints = [Speaker],
            ConsoleId = SpeakerId,
            MultimediaId = SpeakerId,
            CommunicationsId = SpeakerId,
        };
        backend.SetVolume(SpeakerId, 35);
        backend.ScriptEndpointSnapshots([Speaker], [Speaker, MiTv]);
        var clock = new FakeTimeProvider(autoAdvance: true);
        var action = new CoreAudioAction(backend, TimeSpan.FromMilliseconds(250), clock);
        var scene = CreateScene(MiTvTarget(volumePercent: 70));
        var snapshot = await action.CaptureAsync(CancellationToken.None);
        backend.SetVolume(MiTvId, 20);

        var applyResult = await action.ApplyAsync(scene, CreateContext(scene, audioWaitTimeoutSecs: 2), CancellationToken.None);
        Assert.Equal(ActionApplyStatus.Succeeded, applyResult.Status);
        Assert.Equal(70, backend.GetMasterVolumePercent(MiTvId));

        var rollback = await action.RollbackAsync(snapshot, CancellationToken.None);

        Assert.True(rollback.Success);
        Assert.Equal(20, backend.GetMasterVolumePercent(MiTvId));
        Assert.Equal([(MiTvId, 70), (MiTvId, 20)], backend.VolumeWriteCalls);
        Assert.Equal(SpeakerId, backend.ConsoleId);
        Assert.Equal(SpeakerId, backend.MultimediaId);
        Assert.Equal(SpeakerId, backend.CommunicationsId);
    }

    [Fact]
    public async Task Apply_WhenSetVolumeThrows_ReturnsDegradedAndKeepsRoleSwitch()
    {
        var backend = new FakeAudioBackend
        {
            Endpoints = [Speaker, MiTv],
            ConsoleId = SpeakerId,
            MultimediaId = SpeakerId,
            CommunicationsId = SpeakerId,
        };
        backend.SetVolume(MiTvId, 55);
        backend.SetVolumeException = (_, _) => throw new InvalidOperationException("volume endpoint rejected write");
        var action = new CoreAudioAction(backend, TimeSpan.FromMilliseconds(5));
        var scene = CreateScene(MiTvTarget(volumePercent: 80));
        var snapshot = await action.CaptureAsync(CancellationToken.None);

        var applyResult = await action.ApplyAsync(scene, CreateContext(scene), CancellationToken.None);

        Assert.Equal(ActionApplyStatus.Degraded, applyResult.Status);
        Assert.Contains("volume", applyResult.Message, StringComparison.OrdinalIgnoreCase);
        Assert.Equal(MiTvId, backend.ConsoleId);
        Assert.Equal(MiTvId, backend.MultimediaId);
        Assert.Equal(MiTvId, backend.CommunicationsId);
        Assert.Equal(55, backend.GetMasterVolumePercent(MiTvId));

        backend.VolumeWriteCalls.Clear();
        var rollback = await action.RollbackAsync(snapshot, CancellationToken.None);

        Assert.True(rollback.Success);
        Assert.Empty(backend.VolumeWriteCalls);
        Assert.Equal(SpeakerId, backend.ConsoleId);
    }

    [Theory]
    [InlineData(-1)]
    [InlineData(101)]
    public async Task Preflight_WhenVolumePercentOutOfRange_ReturnsFailed(int volumePercent)
    {
        var backend = new FakeAudioBackend();
        var action = new CoreAudioAction(backend);
        var scene = CreateScene(MiTvTarget(volumePercent: volumePercent));

        var result = await action.PreflightAsync(scene, CancellationToken.None);

        Assert.False(result.IsOk);
        Assert.Contains("volume_percent", result.Reason, StringComparison.OrdinalIgnoreCase);
        Assert.Contains(volumePercent.ToString(System.Globalization.CultureInfo.InvariantCulture), result.Reason, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Rollback_WhenVolumeRestoreFails_StillRestoresRolesAndReturnsFailed()
    {
        var backend = new FakeAudioBackend
        {
            Endpoints = [Speaker, MiTv],
            ConsoleId = SpeakerId,
            MultimediaId = SpeakerId,
            CommunicationsId = SpeakerId,
        };
        backend.SetVolume(SpeakerId, 35);
        backend.SetVolume(MiTvId, 55);
        var action = new CoreAudioAction(backend, TimeSpan.FromMilliseconds(5));
        var scene = CreateScene(MiTvTarget(volumePercent: 85));
        var snapshot = await action.CaptureAsync(CancellationToken.None);
        var applyResult = await action.ApplyAsync(scene, CreateContext(scene), CancellationToken.None);
        Assert.Equal(ActionApplyStatus.Succeeded, applyResult.Status);

        backend.SetVolumeException = (_, _) => throw new InvalidOperationException("rollback write rejected");
        backend.SetCalls.Clear();
        var rollback = await action.RollbackAsync(snapshot, CancellationToken.None);

        Assert.False(rollback.Success);
        Assert.Contains("volume", rollback.Message, StringComparison.OrdinalIgnoreCase);
        Assert.Equal(
            [(SpeakerId, AudioRole.Console), (SpeakerId, AudioRole.Multimedia), (SpeakerId, AudioRole.Communications)],
            backend.SetCalls);
        Assert.Equal(SpeakerId, backend.ConsoleId);
        Assert.Equal(SpeakerId, backend.MultimediaId);
        Assert.Equal(SpeakerId, backend.CommunicationsId);
    }
}
