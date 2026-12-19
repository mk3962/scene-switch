using SceneSwitch.Domain.Contracts;
using SceneSwitch.Domain.Models;

namespace SceneSwitch.Infrastructure.Steam;

/// <summary>
/// Post-confirm Steam Big Picture action. Opens Big Picture for living room scenes and
/// exits it without killing games for bedroom scenes, driven by pure policy decisions.
/// </summary>
public sealed class SteamBigPictureAction : ISwitchAction
{
    private readonly ISteamBackend _backend;

    public SteamBigPictureAction(ISteamBackend backend)
    {
        ArgumentNullException.ThrowIfNull(backend);
        _backend = backend;
    }

    public string Id => "steam";

    public ActionPhase Phase => ActionPhase.PostConfirm;

    public int Order => 10;

    public Task<PreflightResult> PreflightAsync(SceneDefinition target, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(target);
        ct.ThrowIfCancellationRequested();
        return Task.FromResult(PreflightResult.Ok());
    }

    public Task<ActionSnapshot> CaptureAsync(CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();

        var processRunning = _backend.IsSteamProcessRunning();
        var windows = _backend.GetVisibleTopLevelWindows();
        var bigPictureWindows = windows.Where(SteamBigPicturePolicy.IsBigPictureWindow).ToList();

        var state = new Dictionary<string, string?>(StringComparer.Ordinal)
        {
            ["process_running"] = processRunning ? "true" : "false",
            ["big_picture_active"] = bigPictureWindows.Count > 0 ? "true" : "false",
            ["big_picture_windows"] = string.Join(" | ", bigPictureWindows.Select(w => w.DisplayText)),
        };

        return Task.FromResult(new ActionSnapshot(Id, state));
    }

    public async Task<ActionDiff> DiffAsync(ActionSnapshot current, SceneDefinition target, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(current);
        ArgumentNullException.ThrowIfNull(target);
        ct.ThrowIfCancellationRequested();

        var mode = target.Steam?.BigPicture ?? SteamBigPictureMode.Keep;
        if (mode == SteamBigPictureMode.Keep)
        {
            return ActionDiff.NoChange(Id, "big_picture policy is none");
        }

        // Read live state rather than trusting the snapshot alone, so a stale registry state cannot mask reality.
        var processRunning = _backend.IsSteamProcessRunning();
        var windows = _backend.GetVisibleTopLevelWindows();
        var decision = SteamBigPicturePolicy.Evaluate(mode, processRunning, windows);

        if (mode == SteamBigPictureMode.Open)
        {
            return decision.IsBigPictureActive
                ? ActionDiff.NoChange(Id, "already_open: Big Picture window detected")
                : ActionDiff.Changed(Id, "open_big_picture", [$"launch {SteamBigPicturePolicy.BigPictureUri}"]);
        }

        if (mode == SteamBigPictureMode.ExitWithoutKillingGames)
        {
            if (decision.Status == SteamPolicyStatus.Degraded)
            {
                return ActionDiff.Changed(Id, "exit_big_picture_with_candidates", [decision.Message]);
            }

            return decision.IsBigPictureActive
                ? ActionDiff.Changed(Id, "exit_big_picture", ["send WM_CLOSE to Big Picture window(s)"])
                : ActionDiff.NoChange(Id, "already_closed: no Big Picture window detected");
        }

        await Task.CompletedTask.ConfigureAwait(false);
        return ActionDiff.NoChange(Id, "already_satisfied");
    }

    public Task<ActionApplyResult> ApplyAsync(SceneDefinition target, TransitionContext ctx, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(target);
        ArgumentNullException.ThrowIfNull(ctx);
        ct.ThrowIfCancellationRequested();

        var mode = target.Steam?.BigPicture ?? SteamBigPictureMode.Keep;
        var processRunning = _backend.IsSteamProcessRunning();
        var windows = _backend.GetVisibleTopLevelWindows();
        var decision = SteamBigPicturePolicy.Evaluate(mode, processRunning, windows);

        if (decision.Status == SteamPolicyStatus.Degraded)
        {
            return Task.FromResult(ActionApplyResult.Degraded(decision.Message));
        }

        try
        {
            switch (decision.Status)
            {
                case SteamPolicyStatus.Skipped:
                    return Task.FromResult(ActionApplyResult.Succeeded($"skipped: {decision.Message}"));

                case SteamPolicyStatus.Succeeded when decision.ShouldOpenBigPicture:
                    _backend.OpenBigPicture();
                    return Task.FromResult(ActionApplyResult.Succeeded(decision.Message));

                case SteamPolicyStatus.Succeeded:
                    foreach (var window in decision.WindowsToClose)
                    {
                        _backend.SendClose(window.Handle);
                    }

                    return Task.FromResult(ActionApplyResult.Succeeded(decision.Message));

                default:
                    return Task.FromResult(ActionApplyResult.Degraded(decision.Message));
            }
        }
        catch (Exception ex)
        {
            return Task.FromResult(ActionApplyResult.Failed($"Steam action failed: {ex.Message}"));
        }
    }

    public Task<ActionRollbackResult> RollbackAsync(ActionSnapshot previous, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(previous);
        // Steam action runs PostConfirm and this application never kills games or forcibly
        // relaunches Steam during rollback; restore is best-effort no-op.
        return Task.FromResult(ActionRollbackResult.Succeeded("Steam rollback is a no-op (no game process is killed)."));
    }
}
