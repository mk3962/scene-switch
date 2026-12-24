using SceneSwitch.Application;
using SceneSwitch.Desktop.Services;
using SceneSwitch.Desktop.ViewModels;
using SceneSwitch.Domain.Contracts;
using SceneSwitch.Domain.Models;
using SceneSwitch.Infrastructure.Logging;
using SceneSwitch.Tests.Fakes;

namespace SceneSwitch.Tests;

/// <summary>
/// Pure in-memory unit tests for <see cref="DesktopSwitchCoordinator"/> and
/// <see cref="MainViewModel.SwitchSceneByIdAsync"/> without requiring Overview cards or real hardware.
/// </summary>
public sealed class DesktopSwitchCoordinatorTests
{
    [Fact]
    public async Task SwitchSceneAsync_EmptyNullConfigOrMissingScene_ReturnsErrorWithoutRaisingEvents()
    {
        var tempRoot = CreateTempDir();
        try
        {
            var runner = CreateRunner(tempRoot, _ => new FakeSwitchAction("display", ActionPhase.PreConfirm, 10));
            var startedCount = 0;
            var completedCount = 0;
            SceneConfigFile? config = null;
            var coordinator = new DesktopSwitchCoordinator(runner, () => config);
            coordinator.TransitionStarted += (_, _) => startedCount++;
            coordinator.TransitionCompleted += (_, _) => completedCount++;

            var emptyResult = await coordinator.SwitchSceneAsync("   ");
            Assert.Null(emptyResult.RunResult);
            Assert.False(emptyResult.RejectedBusy);
            Assert.NotNull(emptyResult.ErrorMessage);

            var nullConfigResult = await coordinator.SwitchSceneAsync("bedroom");
            Assert.Null(nullConfigResult.RunResult);
            Assert.False(nullConfigResult.RejectedBusy);
            Assert.NotNull(nullConfigResult.ErrorMessage);

            config = CreateConfig();
            var missingResult = await coordinator.SwitchSceneAsync("does-not-exist");
            Assert.Null(missingResult.RunResult);
            Assert.False(missingResult.RejectedBusy);
            Assert.NotNull(missingResult.ErrorMessage);

            Assert.Equal(0, startedCount);
            Assert.Equal(0, completedCount);
            Assert.False(coordinator.IsSwitching);
        }
        finally
        {
            TryDeleteDirectory(tempRoot);
        }
    }

    [Fact]
    public async Task SwitchSceneAsync_ValidScene_TogglesIsSwitchingAndRaisesLifecycleEvents()
    {
        var tempRoot = CreateTempDir();
        try
        {
            var entered = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
            var release = new TaskCompletionSource<ConfirmDecision>(TaskCreationOptions.RunContinuationsAsynchronously);
            var prompt = new FakeConfirmationPrompt((_, _, _) =>
            {
                entered.TrySetResult(true);
                return release.Task;
            });
            var action = new FakeSwitchAction("display", ActionPhase.PreConfirm, 10);
            var runner = CreateRunner(tempRoot, _ => action, prompt);
            var config = CreateConfig();
            var coordinator = new DesktopSwitchCoordinator(runner, () => config);

            SwitchTransitionEventArgs? startedArgs = null;
            SwitchTransitionEventArgs? completedArgs = null;
            var wasSwitchingDuringStart = false;
            var wasSwitchingDuringComplete = true;

            coordinator.TransitionStarted += (_, args) =>
            {
                startedArgs = args;
                wasSwitchingDuringStart = coordinator.IsSwitching;
            };
            coordinator.TransitionCompleted += (_, args) =>
            {
                completedArgs = args;
                wasSwitchingDuringComplete = coordinator.IsSwitching;
            };

            var runningTask = coordinator.SwitchSceneAsync("bedroom", dryRun: false);
            await entered.Task.WaitAsync(TimeSpan.FromSeconds(5));

            Assert.True(coordinator.IsSwitching);

            var busyResult = await coordinator.SwitchSceneAsync("bedroom", dryRun: false);
            Assert.True(busyResult.RejectedBusy);
            Assert.Null(busyResult.RunResult);
            Assert.NotNull(busyResult.ErrorMessage);

            release.SetResult(ConfirmDecision.Confirmed);
            var finalResult = await runningTask.WaitAsync(TimeSpan.FromSeconds(5));

            Assert.False(coordinator.IsSwitching);
            Assert.False(finalResult.RejectedBusy);
            Assert.NotNull(finalResult.RunResult);
            Assert.Equal(TransitionOutcome.Committed, finalResult.RunResult!.Report.Outcome);
            Assert.True(wasSwitchingDuringStart);
            Assert.False(wasSwitchingDuringComplete);
            Assert.NotNull(startedArgs);
            Assert.Equal("bedroom", startedArgs!.SceneId);
            Assert.NotNull(completedArgs);
            Assert.Equal(TransitionOutcome.Committed, completedArgs!.Result!.Report.Outcome);
        }
        finally
        {
            TryDeleteDirectory(tempRoot);
        }
    }

    [Fact]
    public async Task SwitchSceneAsync_SubscriberExceptionsDoNotLeaveCoordinatorStuckBusy()
    {
        var tempRoot = CreateTempDir();
        try
        {
            var runner = CreateRunner(tempRoot, _ => new FakeSwitchAction("display", ActionPhase.PreConfirm, 10));
            var config = CreateConfig();
            var coordinator = new DesktopSwitchCoordinator(runner, () => config);
            coordinator.TransitionStarted += (_, _) => throw new InvalidOperationException("start boom");
            coordinator.TransitionCompleted += (_, _) => throw new InvalidOperationException("complete boom");

            var result = await coordinator.SwitchSceneAsync("bedroom", dryRun: true);

            Assert.False(coordinator.IsSwitching);
            Assert.NotNull(result.RunResult);
            Assert.Equal(TransitionOutcome.DryRunPlanned, result.RunResult!.Report.Outcome);
        }
        finally
        {
            TryDeleteDirectory(tempRoot);
        }
    }

    [Fact]
    public async Task MainViewModel_SwitchSceneByIdAsync_WorksWithoutOverviewCards()
    {
        var tempRoot = CreateTempDir();
        try
        {
            var configPath = Path.Combine(tempRoot, "scenes.json");
            var logPath = Path.Combine(tempRoot, "logs", "transitions.jsonl");
            var action = new FakeSwitchAction("display", ActionPhase.PreConfirm, 10);
            var prompt = new FakeConfirmationPrompt((_, _, _) => Task.FromResult(ConfirmDecision.Confirmed));
            var logger = new JsonlTransitionLogger(logPath);
            var runner = new DesktopTransitionRunner(
                logger,
                prompt,
                configPath,
                (_, _) => new TransitionOrchestrator(new ActionRegistry([action]), prompt));
            var options = new DesktopLaunchOptions { ConfigPath = configPath, LogFilePath = logPath, Minimized = false };
            var services = new DesktopAppServices(
                options,
                bundledExamplePath: null,
                hotkeyHost: null,
                logger: logger,
                transitionRunner: runner);
            var viewModel = new MainViewModel(services);
            viewModel.ApplyConfigFromEditor(CreateConfig());

            // Explicitly clear Overview cards to verify SwitchSceneByIdAsync does not depend on them.
            viewModel.Overview.SceneCards.Clear();
            Assert.Empty(viewModel.Overview.SceneCards);

            var result = await viewModel.SwitchSceneByIdAsync("bedroom");

            Assert.False(result.RejectedBusy);
            Assert.Null(result.ErrorMessage);
            Assert.NotNull(result.RunResult);
            Assert.Equal(TransitionOutcome.Committed, result.RunResult!.Report.Outcome);
            Assert.Equal(1, action.ApplyCalls);
        }
        finally
        {
            TryDeleteDirectory(tempRoot);
        }
    }

    private static DesktopTransitionRunner CreateRunner(
        string tempRoot,
        Func<SceneConfigFile, ISwitchAction> actionFactory,
        FakeConfirmationPrompt? prompt = null)
    {
        var configPath = Path.Combine(tempRoot, "scenes.json");
        var logPath = Path.Combine(tempRoot, "logs", "transitions.jsonl");
        var effectivePrompt = prompt ?? new FakeConfirmationPrompt((_, _, _) => Task.FromResult(ConfirmDecision.Confirmed));
        var logger = new JsonlTransitionLogger(logPath);
        return new DesktopTransitionRunner(
            logger,
            effectivePrompt,
            configPath,
            (cfg, p) => new TransitionOrchestrator(new ActionRegistry([actionFactory(cfg)]), p));
    }

    private static SceneConfigFile CreateConfig()
    {
        var scene = new SceneDefinition(
            Id: "bedroom",
            DisplayName: "卧室办公",
            RequireConfirm: true,
            ConfirmTimeoutSecs: 15,
            Displays: [],
            Audio: new AudioTarget(new AudioMatchCriteria("{speaker}", "扬声器", "HD Audio"), true, null),
            Steam: new SteamPolicy(SteamBigPictureMode.Keep));
        return new SceneConfigFile(
            SchemaVersion: 1,
            Defaults: new TransitionDefaults(15, 8, []),
            Hotkeys: new HotkeyBindings("Ctrl+Alt+1", "Ctrl+Alt+2", "Ctrl+Alt+Enter"),
            Scenes: new Dictionary<string, SceneDefinition>(StringComparer.OrdinalIgnoreCase) { [scene.Id] = scene });
    }

    private static string CreateTempDir() =>
        Path.Combine(Path.GetTempPath(), "scene-switch-coordinator-tests", Guid.NewGuid().ToString("N"));

    private static void TryDeleteDirectory(string path)
    {
        try
        {
            if (Directory.Exists(path))
            {
                Directory.Delete(path, recursive: true);
            }
        }
        catch (IOException)
        {
        }
        catch (UnauthorizedAccessException)
        {
        }
    }
}
