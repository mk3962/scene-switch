using SceneSwitch.Domain.Contracts;
using SceneSwitch.Domain.Models;
using SceneSwitch.Infrastructure.Steam;
using SceneSwitch.Tests.Fakes;

namespace SceneSwitch.Tests;

public sealed class SteamBigPictureActionTests
{
    private static SceneDefinition CreateScene(SteamBigPictureMode mode) =>
        new(
            Id: mode == SteamBigPictureMode.Open ? "livingroom-game" : "bedroom-office",
            DisplayName: mode == SteamBigPictureMode.Open ? "客厅游戏" : "卧室办公",
            RequireConfirm: mode == SteamBigPictureMode.Open,
            ConfirmTimeoutSecs: 15,
            Displays: [],
            Audio: new AudioTarget(new AudioMatchCriteria(null, "Speaker", null), true, null),
            Steam: new SteamPolicy(mode));

    private static TransitionContext CreateContext(SceneDefinition scene) =>
        new(scene, new TransitionDefaults(15, 8, ["Virtual Display Driver"]), DryRun: false, TransitionId: "test");

    private static SteamWindowInfo Window(IntPtr handle, string title, string className, string processName) =>
        new(handle, title, className, 4242, processName);

    [Fact]
    public async Task Open_WhenBigPictureNotOpen_LaunchesSteamBigPictureUri()
    {
        var backend = new FakeSteamBackend { SteamProcessRunning = false };
        var action = new SteamBigPictureAction(backend);
        var scene = CreateScene(SteamBigPictureMode.Open);

        Assert.Equal("steam", action.Id);
        Assert.Equal(ActionPhase.PostConfirm, action.Phase);
        Assert.Equal(10, action.Order);

        var diff = await action.DiffAsync(ActionSnapshot.Empty("steam"), scene, CancellationToken.None);
        Assert.True(diff.HasChanges);

        var result = await action.ApplyAsync(scene, CreateContext(scene), CancellationToken.None);

        Assert.Equal(ActionApplyStatus.Succeeded, result.Status);
        Assert.Equal(1, backend.OpenBigPictureCalls);
        Assert.Empty(backend.ClosedWindows);
    }

    [Fact]
    public async Task Open_WhenBigPictureWindowAlreadyExists_SkipsLaunch()
    {
        var backend = new FakeSteamBackend { SteamProcessRunning = true };
        backend.Windows.Add(Window(new IntPtr(101), "Steam Big Picture Mode", "SDL_app", "steam"));
        var action = new SteamBigPictureAction(backend);
        var scene = CreateScene(SteamBigPictureMode.Open);

        var diff = await action.DiffAsync(ActionSnapshot.Empty("steam"), scene, CancellationToken.None);
        Assert.False(diff.HasChanges);

        var result = await action.ApplyAsync(scene, CreateContext(scene), CancellationToken.None);

        Assert.Equal(ActionApplyStatus.Succeeded, result.Status);
        Assert.Equal(0, backend.OpenBigPictureCalls);
        Assert.Contains("skipped", result.Message, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task Exit_WhenNoSteamProcessOrBigPictureWindow_IsAlreadySatisfiedAndSkips()
    {
        var backend = new FakeSteamBackend { SteamProcessRunning = false };
        var action = new SteamBigPictureAction(backend);
        var scene = CreateScene(SteamBigPictureMode.ExitWithoutKillingGames);

        var diff = await action.DiffAsync(ActionSnapshot.Empty("steam"), scene, CancellationToken.None);
        Assert.False(diff.HasChanges);

        var result = await action.ApplyAsync(scene, CreateContext(scene), CancellationToken.None);

        Assert.Equal(ActionApplyStatus.Succeeded, result.Status);
        Assert.Empty(backend.ClosedWindows);
        Assert.Equal(0, backend.OpenBigPictureCalls);
    }

    [Fact]
    public async Task Exit_WhenBigPictureWindowDetected_SendsWmCloseWithoutTouchingGameWindow()
    {
        var bigPictureHandle = new IntPtr(202);
        var mainClientHandle = new IntPtr(203);
        var gameHandle = new IntPtr(204);
        var backend = new FakeSteamBackend { SteamProcessRunning = true };
        backend.Windows.Add(Window(bigPictureHandle, "Steam Big Picture Mode", "SDL_app", "steam"));
        backend.Windows.Add(Window(mainClientHandle, "Steam", "CefBrowserWindow", "steamwebhelper"));
        backend.Windows.Add(Window(gameHandle, "Some Game", "UnityWndClass", "game"));
        var action = new SteamBigPictureAction(backend);
        var scene = CreateScene(SteamBigPictureMode.ExitWithoutKillingGames);

        var diff = await action.DiffAsync(ActionSnapshot.Empty("steam"), scene, CancellationToken.None);
        Assert.True(diff.HasChanges);

        var result = await action.ApplyAsync(scene, CreateContext(scene), CancellationToken.None);

        Assert.Equal(ActionApplyStatus.Succeeded, result.Status);
        Assert.Equal([bigPictureHandle], backend.ClosedWindows);
        Assert.DoesNotContain(mainClientHandle, backend.ClosedWindows);
        Assert.DoesNotContain(gameHandle, backend.ClosedWindows);
        Assert.Equal(0, backend.OpenBigPictureCalls);
    }

    [Fact]
    public async Task Exit_WhenSteamProcessRunningButNoUniqueBigPictureWindow_ReturnsDegradedWithCandidateTitles()
    {
        var backend = new FakeSteamBackend { SteamProcessRunning = true };
        backend.Windows.Add(Window(new IntPtr(301), "Steam Friends", "SteamFriendsWindow", "steamwebhelper"));
        backend.Windows.Add(Window(new IntPtr(302), "Steam Settings", "SteamSettingsWindow", "steamwebhelper"));
        var action = new SteamBigPictureAction(backend);
        var scene = CreateScene(SteamBigPictureMode.ExitWithoutKillingGames);

        var diff = await action.DiffAsync(ActionSnapshot.Empty("steam"), scene, CancellationToken.None);
        Assert.True(diff.HasChanges);

        var result = await action.ApplyAsync(scene, CreateContext(scene), CancellationToken.None);

        Assert.Equal(ActionApplyStatus.Degraded, result.Status);
        Assert.Contains("Steam Friends", result.Message, StringComparison.Ordinal);
        Assert.Contains("Steam Settings", result.Message, StringComparison.Ordinal);
        Assert.Empty(backend.ClosedWindows);
    }

    [Fact]
    public async Task Exit_WhenMultipleSuspectedBigPictureWindows_ReturnsDegradedWithoutClosing()
    {
        var backend = new FakeSteamBackend { SteamProcessRunning = true };
        backend.Windows.Add(Window(new IntPtr(311), "Steam Big Picture Mode", "SDL_app", "steam"));
        backend.Windows.Add(Window(new IntPtr(312), "Steam Big Picture Overlay", "SDL_app", "steamwebhelper"));
        var action = new SteamBigPictureAction(backend);
        var scene = CreateScene(SteamBigPictureMode.ExitWithoutKillingGames);

        var result = await action.ApplyAsync(scene, CreateContext(scene), CancellationToken.None);

        Assert.Equal(ActionApplyStatus.Degraded, result.Status);
        Assert.Contains("Steam Big Picture Mode", result.Message, StringComparison.Ordinal);
        Assert.Contains("Steam Big Picture Overlay", result.Message, StringComparison.Ordinal);
        Assert.Empty(backend.ClosedWindows);
    }

    [Fact]
    public async Task Exit_WhenSteamRunningWithOnlyMainClientWindow_SkipsWithoutClosingClient()
    {
        var backend = new FakeSteamBackend { SteamProcessRunning = true };
        backend.Windows.Add(Window(new IntPtr(401), "Steam", "CefBrowserWindow", "steamwebhelper"));
        var action = new SteamBigPictureAction(backend);
        var scene = CreateScene(SteamBigPictureMode.ExitWithoutKillingGames);

        var result = await action.ApplyAsync(scene, CreateContext(scene), CancellationToken.None);

        Assert.Equal(ActionApplyStatus.Succeeded, result.Status);
        Assert.Empty(backend.ClosedWindows);
    }

    [Fact]
    public void Policy_NeverTargetsNonSteamProcessWindows()
    {
        var gameWindow = Window(new IntPtr(501), "Steam Big Picture Mode", "SDL_app", "somegame");

        Assert.False(SteamBigPicturePolicy.IsSteamRelatedWindow(gameWindow));
        Assert.False(SteamBigPicturePolicy.IsBigPictureWindow(gameWindow));
    }

    [Fact]
    public async Task Exit_WithLocalizedChineseBigPictureWindowObservedOnRealHardware_SendsWmCloseOnly()
    {
        // Real-hardware regression: Steam 大屏幕模式 [class=SDL_app, pid=18052, process=steamwebhelper].
        var bigPictureHandle = new IntPtr(601);
        var gameHandle = new IntPtr(602);
        var backend = new FakeSteamBackend { SteamProcessRunning = true };
        backend.Windows.Add(new SteamWindowInfo(bigPictureHandle, "Steam 大屏幕模式", "SDL_app", 18052, "steamwebhelper"));
        backend.Windows.Add(Window(gameHandle, "Some Game", "UnityWndClass", "game"));
        var action = new SteamBigPictureAction(backend);
        var scene = CreateScene(SteamBigPictureMode.ExitWithoutKillingGames);

        var diff = await action.DiffAsync(ActionSnapshot.Empty("steam"), scene, CancellationToken.None);
        Assert.True(diff.HasChanges);

        var result = await action.ApplyAsync(scene, CreateContext(scene), CancellationToken.None);

        Assert.Equal(ActionApplyStatus.Succeeded, result.Status);
        Assert.Equal([bigPictureHandle], backend.ClosedWindows);
        Assert.DoesNotContain(gameHandle, backend.ClosedWindows);
        Assert.Equal(0, backend.OpenBigPictureCalls);
        Assert.Contains("WM_CLOSE", result.Message, StringComparison.Ordinal);
        Assert.Contains("no game process is killed", result.Message, StringComparison.Ordinal);
    }
}
