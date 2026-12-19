using SceneSwitch.Application;
using SceneSwitch.Domain.Contracts;
using SceneSwitch.Domain.Models;
using SceneSwitch.Tests.Fakes;

namespace SceneSwitch.Tests;

public sealed class TransitionOrchestratorTests
{
    private static readonly TransitionDefaults DefaultSettings = new(
        ConfirmTimeoutSecs: 15,
        AudioWaitTimeoutSecs: 8,
        IgnoreDisplayDrivers: ["Virtual Display Driver"]);

    private static SceneDefinition CreateScene(string id, bool requireConfirm, int? confirmTimeoutSecs = null) =>
        new(
            Id: id,
            DisplayName: id,
            RequireConfirm: requireConfirm,
            ConfirmTimeoutSecs: confirmTimeoutSecs,
            Displays: [],
            Audio: new AudioTarget(new AudioMatchCriteria(null, "Speaker", null), true, null),
            Steam: new SteamPolicy(requireConfirm ? SteamBigPictureMode.Open : SteamBigPictureMode.ExitWithoutKillingGames));

    [Fact]
    public async Task Apply_WhenDryRun_PlansOnlyWithoutApplying()
    {
        var display = new FakeSwitchAction("display", ActionPhase.PreConfirm, 10);
        var audio = new FakeSwitchAction("audio", ActionPhase.PreConfirm, 20);
        var steam = new FakeSwitchAction("steam", ActionPhase.PostConfirm, 10);
        var prompt = new FakeConfirmationPrompt(ConfirmDecision.Confirmed);
        var orchestrator = new TransitionOrchestrator(new ActionRegistry([display, audio, steam]), prompt);

        var report = await orchestrator.ApplyAsync(CreateScene("livingroom-game", requireConfirm: true), DefaultSettings, dryRun: true);

        Assert.Equal(TransitionOutcome.DryRunPlanned, report.Outcome);
        Assert.Equal(1, display.PreflightCalls);
        Assert.Equal(1, display.CaptureCalls);
        Assert.Equal(1, display.DiffCalls);
        Assert.Equal(0, display.ApplyCalls);
        Assert.Equal(0, audio.ApplyCalls);
        Assert.Equal(0, steam.ApplyCalls);
        Assert.Equal(0, display.RollbackCalls);
        Assert.Equal(0, prompt.CallCount);
    }

    [Fact]
    public async Task Apply_WhenNoDiff_ReturnsNoOpWithoutPromptOrApply()
    {
        var display = new FakeSwitchAction("display", ActionPhase.PreConfirm, 10) { HasChanges = false };
        var audio = new FakeSwitchAction("audio", ActionPhase.PreConfirm, 20) { HasChanges = false };
        var steam = new FakeSwitchAction("steam", ActionPhase.PostConfirm, 10) { HasChanges = false };
        var prompt = new FakeConfirmationPrompt(ConfirmDecision.Confirmed);
        var orchestrator = new TransitionOrchestrator(new ActionRegistry([display, audio, steam]), prompt);

        var report = await orchestrator.ApplyAsync(CreateScene("bedroom-office", requireConfirm: true), DefaultSettings, dryRun: false);

        Assert.Equal(TransitionOutcome.NoOpAlreadySatisfied, report.Outcome);
        Assert.Equal(0, display.ApplyCalls);
        Assert.Equal(0, audio.ApplyCalls);
        Assert.Equal(0, steam.ApplyCalls);
        Assert.Equal(0, prompt.CallCount);
        Assert.Equal(3, report.Steps.Count(s => s.Decision == "skipped: already_satisfied"));
    }

    [Fact]
    public async Task Apply_WhenPartialDiff_AppliesOnlyDirtyActions()
    {
        var display = new FakeSwitchAction("display", ActionPhase.PreConfirm, 10) { HasChanges = false };
        var audio = new FakeSwitchAction("audio", ActionPhase.PreConfirm, 20) { HasChanges = true };
        var steam = new FakeSwitchAction("steam", ActionPhase.PostConfirm, 10) { HasChanges = false };
        var prompt = new FakeConfirmationPrompt(ConfirmDecision.Confirmed);
        var orchestrator = new TransitionOrchestrator(new ActionRegistry([display, audio, steam]), prompt);

        var report = await orchestrator.ApplyAsync(CreateScene("livingroom-game", requireConfirm: true), DefaultSettings, dryRun: false);

        Assert.Equal(TransitionOutcome.Committed, report.Outcome);
        Assert.Equal(0, display.ApplyCalls);
        Assert.Equal(1, audio.ApplyCalls);
        Assert.Equal(0, steam.ApplyCalls);
        Assert.Equal(1, prompt.CallCount);
        Assert.Contains(report.Steps, s => s.ActionId == "display" && s.Decision == "skipped: already_satisfied");
        Assert.Contains(report.Steps, s => s.ActionId == "steam" && s.Decision == "skipped: already_satisfied");
    }

    [Fact]
    public async Task Apply_WhenPreflightFails_StopsBeforeCaptureAndApply()
    {
        var display = new FakeSwitchAction("display", ActionPhase.PreConfirm, 10)
        {
            PreflightResponse = PreflightResult.Failed("Mi TV offline"),
        };
        var audio = new FakeSwitchAction("audio", ActionPhase.PreConfirm, 20);
        var prompt = new FakeConfirmationPrompt(ConfirmDecision.Confirmed);
        var orchestrator = new TransitionOrchestrator(new ActionRegistry([display, audio]), prompt);

        var report = await orchestrator.ApplyAsync(CreateScene("livingroom-game", requireConfirm: true), DefaultSettings, dryRun: false);

        Assert.Equal(TransitionOutcome.PreflightFailed, report.Outcome);
        Assert.Equal(1, display.PreflightCalls);
        Assert.Equal(0, audio.PreflightCalls);
        Assert.Equal(0, display.CaptureCalls);
        Assert.Equal(0, audio.CaptureCalls);
        Assert.Equal(0, display.ApplyCalls);
        Assert.Equal(0, audio.ApplyCalls);
        Assert.Contains(report.Errors, e => e.Contains("Mi TV offline", StringComparison.Ordinal));
    }

    [Fact]
    public async Task Apply_WhenConfirmTimesOut_RollsBackExecutedPreConfirmInReverseOrder()
    {
        var log = new List<string>();
        var display = new FakeSwitchAction("display", ActionPhase.PreConfirm, 10, log);
        var audio = new FakeSwitchAction("audio", ActionPhase.PreConfirm, 20, log);
        var steam = new FakeSwitchAction("steam", ActionPhase.PostConfirm, 10, log);
        var prompt = new FakeConfirmationPrompt(ConfirmDecision.TimedOut);
        var orchestrator = new TransitionOrchestrator(new ActionRegistry([display, audio, steam]), prompt);

        var report = await orchestrator.ApplyAsync(CreateScene("livingroom-game", requireConfirm: true, confirmTimeoutSecs: 12), DefaultSettings, dryRun: false);

        Assert.Equal(TransitionOutcome.RolledBackTimeout, report.Outcome);
        Assert.Equal(TimeSpan.FromSeconds(12), prompt.LastTimeout);
        Assert.Equal(0, steam.ApplyCalls);
        Assert.Equal(["rollback:audio", "rollback:display"], log.Where(e => e.StartsWith("rollback:", StringComparison.Ordinal)).ToArray());
        Assert.Equal("snapshot-audio", audio.LastRollbackSnapshot?.State["origin"]);
        Assert.Equal("snapshot-display", display.LastRollbackSnapshot?.State["origin"]);
    }

    [Fact]
    public async Task Apply_WhenConfirmCancelled_RollsBackExecutedPreConfirmInReverseOrder()
    {
        var log = new List<string>();
        var display = new FakeSwitchAction("display", ActionPhase.PreConfirm, 10, log);
        var audio = new FakeSwitchAction("audio", ActionPhase.PreConfirm, 20, log);
        var steam = new FakeSwitchAction("steam", ActionPhase.PostConfirm, 10, log);
        var prompt = new FakeConfirmationPrompt(ConfirmDecision.Cancelled);
        var orchestrator = new TransitionOrchestrator(new ActionRegistry([display, audio, steam]), prompt);

        var report = await orchestrator.ApplyAsync(CreateScene("livingroom-game", requireConfirm: true), DefaultSettings, dryRun: false);

        Assert.Equal(TransitionOutcome.RolledBackCancelled, report.Outcome);
        Assert.Equal(0, steam.ApplyCalls);
        Assert.Equal(["rollback:audio", "rollback:display"], log.Where(e => e.StartsWith("rollback:", StringComparison.Ordinal)).ToArray());
    }

    [Fact]
    public async Task Apply_WhenRequireConfirmFalse_SkipsPromptAndRunsPostConfirm()
    {
        var log = new List<string>();
        var display = new FakeSwitchAction("display", ActionPhase.PreConfirm, 10, log);
        var audio = new FakeSwitchAction("audio", ActionPhase.PreConfirm, 20, log);
        var steam = new FakeSwitchAction("steam", ActionPhase.PostConfirm, 10, log);
        var prompt = new FakeConfirmationPrompt(ConfirmDecision.TimedOut);
        var orchestrator = new TransitionOrchestrator(new ActionRegistry([display, audio, steam]), prompt);

        var report = await orchestrator.ApplyAsync(CreateScene("bedroom-office", requireConfirm: false), DefaultSettings, dryRun: false);

        Assert.Equal(TransitionOutcome.Committed, report.Outcome);
        Assert.Equal(0, prompt.CallCount);
        Assert.Equal(["apply:display", "apply:audio", "apply:steam"], log.Where(e => e.StartsWith("apply:", StringComparison.Ordinal)).ToArray());
    }

    [Fact]
    public async Task Apply_WhenPreConfirmDegraded_RecordsWarningAndDoesNotRollback()
    {
        var display = new FakeSwitchAction("display", ActionPhase.PreConfirm, 10);
        var audio = new FakeSwitchAction("audio", ActionPhase.PreConfirm, 20)
        {
            ApplyHandler = _ => Task.FromResult(ActionApplyResult.Degraded("Audio endpoint not online after 8s")),
        };
        var steam = new FakeSwitchAction("steam", ActionPhase.PostConfirm, 10);
        var prompt = new FakeConfirmationPrompt(ConfirmDecision.Confirmed);
        var orchestrator = new TransitionOrchestrator(new ActionRegistry([display, audio, steam]), prompt);

        var report = await orchestrator.ApplyAsync(CreateScene("livingroom-game", requireConfirm: true), DefaultSettings, dryRun: false);

        Assert.Equal(TransitionOutcome.CommittedWithWarnings, report.Outcome);
        Assert.Single(report.Warnings);
        Assert.Contains("8s", report.Warnings[0], StringComparison.Ordinal);
        Assert.Equal(0, display.RollbackCalls);
        Assert.Equal(0, audio.RollbackCalls);
        Assert.Equal(1, steam.ApplyCalls);
    }

    [Fact]
    public async Task Apply_WhenPreConfirmFails_RollsBackPreviouslyExecutedOnly()
    {
        var log = new List<string>();
        var display = new FakeSwitchAction("display", ActionPhase.PreConfirm, 10, log);
        var audio = new FakeSwitchAction("audio", ActionPhase.PreConfirm, 20, log)
        {
            ApplyHandler = _ => Task.FromResult(ActionApplyResult.Failed("COM failure")),
        };
        var steam = new FakeSwitchAction("steam", ActionPhase.PostConfirm, 10, log);
        var prompt = new FakeConfirmationPrompt(ConfirmDecision.Confirmed);
        var orchestrator = new TransitionOrchestrator(new ActionRegistry([display, audio, steam]), prompt);

        var report = await orchestrator.ApplyAsync(CreateScene("livingroom-game", requireConfirm: true), DefaultSettings, dryRun: false);

        Assert.Equal(TransitionOutcome.RolledBackError, report.Outcome);
        Assert.Equal(1, display.RollbackCalls);
        Assert.Equal(0, audio.RollbackCalls);
        Assert.Equal(0, steam.ApplyCalls);
        Assert.Equal(0, prompt.CallCount);
    }

    [Fact]
    public async Task Apply_WhenRollbackPartiallyFails_ContinuesRemainingAndReportsPartialFailure()
    {
        var log = new List<string>();
        var display = new FakeSwitchAction("display", ActionPhase.PreConfirm, 10, log);
        var audio = new FakeSwitchAction("audio", ActionPhase.PreConfirm, 20, log)
        {
            RollbackHandler = (_, _) => Task.FromResult(ActionRollbackResult.Failed("endpoint vanished")),
        };
        var prompt = new FakeConfirmationPrompt(ConfirmDecision.TimedOut);
        var orchestrator = new TransitionOrchestrator(new ActionRegistry([display, audio]), prompt);

        var report = await orchestrator.ApplyAsync(CreateScene("livingroom-game", requireConfirm: true), DefaultSettings, dryRun: false);

        Assert.Equal(TransitionOutcome.RollbackPartialFailure, report.Outcome);
        Assert.Equal(["rollback:audio", "rollback:display"], log.Where(e => e.StartsWith("rollback:", StringComparison.Ordinal)).ToArray());
        Assert.Contains(report.Errors, e => e.Contains("endpoint vanished", StringComparison.Ordinal));
    }

    [Fact]
    public async Task Apply_WhenTransitionAlreadyRunning_ReturnsRejectedBusy()
    {
        var enteredPrompt = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        var releasePrompt = new TaskCompletionSource<ConfirmDecision>(TaskCreationOptions.RunContinuationsAsynchronously);

        var display = new FakeSwitchAction("display", ActionPhase.PreConfirm, 10);
        var prompt = new FakeConfirmationPrompt((_, _, _) =>
        {
            enteredPrompt.TrySetResult(true);
            return releasePrompt.Task;
        });

        var orchestrator = new TransitionOrchestrator(new ActionRegistry([display]), prompt);

        var firstTask = orchestrator.ApplyAsync(CreateScene("livingroom-game", requireConfirm: true), DefaultSettings, dryRun: false);
        await enteredPrompt.Task;

        var secondReport = await orchestrator.ApplyAsync(CreateScene("bedroom-office", requireConfirm: false), DefaultSettings, dryRun: false);
        Assert.Equal(TransitionOutcome.RejectedBusy, secondReport.Outcome);

        releasePrompt.SetResult(ConfirmDecision.Confirmed);
        var firstReport = await firstTask;
        Assert.Equal(TransitionOutcome.Committed, firstReport.Outcome);
    }
}
