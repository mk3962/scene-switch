using SceneSwitch.Application;
using SceneSwitch.Desktop.Services;
using SceneSwitch.Domain.Contracts;
using SceneSwitch.Domain.Models;
using SceneSwitch.Infrastructure.Audio;
using SceneSwitch.Infrastructure.Display;
using SceneSwitch.Infrastructure.Logging;
using SceneSwitch.Infrastructure.Script;
using SceneSwitch.Infrastructure.Steam;
using SceneSwitch.Tests.Fakes;

namespace SceneSwitch.Tests;

/// <summary>
/// Verifies the desktop transition runner adopts the shared real-action registry and keeps a
/// long-lived orchestrator so overlapping runs are rejected as busy without touching hardware.
/// </summary>
public sealed class DesktopTransitionRunnerTests
{
    [Fact]
    public void CreateActionRegistry_BuildsAllFourRealActionsFromConfigDefaults()
    {
        var config = DesktopConfigFactory.CreateEmptyConfig() with
        {
            Defaults = new TransitionDefaults(15, 8, ["Virtual Display Driver", "Spacedesk"]),
        };

        var registry = DesktopTransitionRunner.CreateActionRegistry(config);
        var ordered = registry.GetAllOrdered();

        Assert.Equal(["display", "audio", "steam", "script"], ordered.Select(a => a.Id).ToArray());
        Assert.IsType<CcdDisplayAction>(ordered[0]);
        Assert.IsType<CoreAudioAction>(ordered[1]);
        Assert.IsType<SteamBigPictureAction>(ordered[2]);
        Assert.IsType<CustomScriptAction>(ordered[3]);
    }

    [Fact]
    public async Task RunAsync_WhenCalledConcurrentlyOnSameRunner_SecondCallIsRejectedBusy()
    {
        var tempRoot = Path.Combine(Path.GetTempPath(), "scene-switch-runner-tests", Guid.NewGuid().ToString("N"));
        var configPath = Path.Combine(tempRoot, "scenes.json");
        var logPath = Path.Combine(tempRoot, "logs", "transitions.jsonl");
        var config = DesktopConfigFactory.CreateEmptyConfig();
        var scene = CreateScene();
        var started = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource<ConfirmDecision>(TaskCreationOptions.RunContinuationsAsynchronously);
        var promptCalls = 0;
        var prompt = new FakeConfirmationPrompt((_, _, _) =>
        {
            Interlocked.Increment(ref promptCalls);
            started.TrySetResult(true);
            return release.Task;
        });
        var action = new FakeSwitchAction("display", ActionPhase.PreConfirm, 10);
        var orchestrator = new TransitionOrchestrator(new ActionRegistry([action]), prompt);
        var factoryCalls = 0;
        var logger = new JsonlTransitionLogger(logPath);
        var runner = new DesktopTransitionRunner(
            logger,
            prompt,
            configPath,
            (_, _) =>
            {
                Interlocked.Increment(ref factoryCalls);
                return orchestrator;
            });

        try
        {
            var firstRun = runner.RunAsync(config, scene, dryRun: false);
            await started.Task.WaitAsync(TimeSpan.FromSeconds(5));

            var busyRun = await runner.RunAsync(config, scene, dryRun: false).WaitAsync(TimeSpan.FromSeconds(5));

            Assert.Equal(TransitionOutcome.RejectedBusy, busyRun.Report.Outcome);
            Assert.Contains(
                busyRun.Report.Errors,
                error => error.Contains("Another transition is already running.", StringComparison.Ordinal));
            Assert.Equal(1, action.ApplyCalls);
            Assert.Equal(1, promptCalls);

            release.SetResult(ConfirmDecision.Confirmed);
            var firstResult = await firstRun.WaitAsync(TimeSpan.FromSeconds(5));

            Assert.Equal(TransitionOutcome.Committed, firstResult.Report.Outcome);
            Assert.Equal(1, action.ApplyCalls);
            Assert.Equal(1, promptCalls);
            Assert.True(File.Exists(logPath));

            var followUp = await runner.RunAsync(config, scene, dryRun: false).WaitAsync(TimeSpan.FromSeconds(5));

            Assert.Equal(TransitionOutcome.Committed, followUp.Report.Outcome);
            Assert.Equal(2, action.ApplyCalls);
            Assert.Equal(2, promptCalls);
            Assert.Equal(1, factoryCalls);
        }
        finally
        {
            release.TrySetResult(ConfirmDecision.Confirmed);
            TryDeleteDirectory(tempRoot);
        }
    }

    private static SceneDefinition CreateScene() => new(
        Id: "livingroom-game",
        DisplayName: "客厅游戏",
        RequireConfirm: true,
        ConfirmTimeoutSecs: 15,
        Displays: [],
        Audio: new AudioTarget(new AudioMatchCriteria("{0.0.0.00000000}.{speaker}", "扬声器", "High Definition Audio Device"), true, null),
        Steam: new SteamPolicy(SteamBigPictureMode.Keep));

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
