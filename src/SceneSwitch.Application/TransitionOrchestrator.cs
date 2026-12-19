using SceneSwitch.Domain.Contracts;
using SceneSwitch.Domain.Models;

namespace SceneSwitch.Application;

/// <summary>
/// Coordinates a single scene transition with single re-entrancy protection,
/// pre-flight checks, snapshot capture, idempotent diffing, PendingConfirm gating,
/// and best-effort reverse rollback of executed PreConfirm actions.
/// </summary>
public sealed class TransitionOrchestrator
{
    private readonly ActionRegistry _registry;
    private readonly IConfirmationPrompt _confirmationPrompt;
    private readonly SemaphoreSlim _gate = new(1, 1);

    public TransitionOrchestrator(ActionRegistry registry, IConfirmationPrompt confirmationPrompt)
    {
        ArgumentNullException.ThrowIfNull(registry);
        ArgumentNullException.ThrowIfNull(confirmationPrompt);

        _registry = registry;
        _confirmationPrompt = confirmationPrompt;
    }

    /// <summary>Executes a transition to <paramref name="target"/> and returns a structured report.</summary>
    public async Task<TransitionReport> ApplyAsync(
        SceneDefinition target,
        TransitionDefaults defaults,
        bool dryRun,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(target);
        ArgumentNullException.ThrowIfNull(defaults);

        var transitionId = Guid.NewGuid().ToString("N")[..12];
        var steps = new List<ActionExecutionRecord>();
        var warnings = new List<string>();
        var errors = new List<string>();

        // Single re-entrancy guard: reject overlapping hotkey/CLI triggers immediately.
        if (!_gate.Wait(0))
        {
            errors.Add("Another transition is already running.");
            return BuildReport(transitionId, target.Id, TransitionOutcome.RejectedBusy, steps, warnings, errors);
        }

        try
        {
            var context = new TransitionContext(target, defaults, dryRun, transitionId);
            var orderedActions = _registry.GetAllOrdered();

            // Step 1: Preflight all registered actions before capturing or mutating system state.
            var preflightFailure = await RunPreflightAsync(orderedActions, target, steps, errors, ct).ConfigureAwait(false);
            if (preflightFailure is not null)
            {
                return BuildReport(transitionId, target.Id, preflightFailure.Value, steps, warnings, errors);
            }

            // Step 2: Capture live state snapshots for all registered actions.
            var snapshots = new Dictionary<string, ActionSnapshot>(StringComparer.OrdinalIgnoreCase);
            var captureFailure = await CaptureSnapshotsAsync(orderedActions, snapshots, steps, errors, ct).ConfigureAwait(false);
            if (captureFailure is not null)
            {
                return BuildReport(transitionId, target.Id, captureFailure.Value, steps, warnings, errors);
            }

            // Step 3: Diff live state against target scene for idempotent reconciliation.
            var diffPlan = await ComputeDiffsAsync(orderedActions, snapshots, target, steps, errors, ct).ConfigureAwait(false);
            if (diffPlan.FailureOutcome is not null)
            {
                return BuildReport(transitionId, target.Id, diffPlan.FailureOutcome.Value, steps, warnings, errors);
            }

            // Step 4: No differences across all actions means the target scene is already satisfied.
            if (diffPlan.DirtyPreConfirm.Count == 0 && diffPlan.DirtyPostConfirm.Count == 0)
            {
                return BuildReport(transitionId, target.Id, TransitionOutcome.NoOpAlreadySatisfied, steps, warnings, errors);
            }

            // Step 5: Dry-run returns the execution plan with zero mutations or confirmation prompts.
            if (dryRun)
            {
                return BuildReport(transitionId, target.Id, TransitionOutcome.DryRunPlanned, steps, warnings, errors);
            }

            // Step 6: Apply only dirty PreConfirm actions in ascending order.
            var preConfirmResult = await ApplyPreConfirmAsync(
                diffPlan.DirtyPreConfirm,
                snapshots,
                target,
                context,
                steps,
                warnings,
                errors,
                ct).ConfigureAwait(false);
            if (preConfirmResult.FailureOutcome is not null)
            {
                return BuildReport(transitionId, target.Id, preConfirmResult.FailureOutcome.Value, steps, warnings, errors);
            }

            // Step 7: Gate behind PendingConfirm only when required and at least one PreConfirm action changed state.
            var confirmationFailure = await WaitForConfirmationAsync(
                target,
                defaults,
                preConfirmResult.Executed,
                steps,
                errors,
                ct).ConfigureAwait(false);
            if (confirmationFailure is not null)
            {
                return BuildReport(transitionId, target.Id, confirmationFailure.Value, steps, warnings, errors);
            }

            // Step 8: Apply only dirty PostConfirm actions in ascending order.
            // PreConfirm changes are already confirmed, so PostConfirm failures surface as warnings/errors
            // without rolling back the confirmed display topology.
            await ApplyPostConfirmAsync(diffPlan.DirtyPostConfirm, target, context, steps, warnings, errors, ct).ConfigureAwait(false);

            // Step 9: Report CommittedWithWarnings if any warnings or post-confirm errors were recorded.
            var finalOutcome = warnings.Count > 0 || errors.Count > 0
                ? TransitionOutcome.CommittedWithWarnings
                : TransitionOutcome.Committed;

            return BuildReport(transitionId, target.Id, finalOutcome, steps, warnings, errors);
        }
        finally
        {
            _gate.Release();
        }
    }

    private static async Task<TransitionOutcome?> RunPreflightAsync(
        IReadOnlyList<ISwitchAction> orderedActions,
        SceneDefinition target,
        List<ActionExecutionRecord> steps,
        List<string> errors,
        CancellationToken ct)
    {
        foreach (var action in orderedActions)
        {
            var (preflight, error) = await TryInvokeAsync(() => action.PreflightAsync(target, ct)).ConfigureAwait(false);
            if (error is not null)
            {
                preflight = PreflightResult.Failed($"Unexpected preflight error: {error.Message}");
            }

            if (!preflight.IsOk)
            {
                var reason = preflight.Reason ?? "preflight_failed";
                steps.Add(Record(action, "preflight_failed", reason));
                errors.Add($"{action.Id}: {reason}");
                return TransitionOutcome.PreflightFailed;
            }

            steps.Add(Record(action, "preflight_ok", "ok"));
        }

        return null;
    }

    private static async Task<TransitionOutcome?> CaptureSnapshotsAsync(
        IReadOnlyList<ISwitchAction> orderedActions,
        Dictionary<string, ActionSnapshot> snapshots,
        List<ActionExecutionRecord> steps,
        List<string> errors,
        CancellationToken ct)
    {
        foreach (var action in orderedActions)
        {
            var (snapshot, error) = await TryInvokeAsync(() => action.CaptureAsync(ct)).ConfigureAwait(false);
            if (error is not null)
            {
                var message = $"Unexpected capture error: {error.Message}";
                steps.Add(Record(action, "capture_failed", message));
                errors.Add($"{action.Id}: {message}");
                return TransitionOutcome.PreflightFailed;
            }

            snapshots[action.Id] = snapshot;
            steps.Add(Record(action, "captured", "snapshot_captured"));
        }

        return null;
    }

    private static async Task<DiffPlan> ComputeDiffsAsync(
        IReadOnlyList<ISwitchAction> orderedActions,
        IReadOnlyDictionary<string, ActionSnapshot> snapshots,
        SceneDefinition target,
        List<ActionExecutionRecord> steps,
        List<string> errors,
        CancellationToken ct)
    {
        var dirtyPreConfirm = new List<ISwitchAction>();
        var dirtyPostConfirm = new List<ISwitchAction>();

        foreach (var action in orderedActions)
        {
            var (diff, error) = await TryInvokeAsync(() => action.DiffAsync(snapshots[action.Id], target, ct)).ConfigureAwait(false);
            if (error is not null)
            {
                var message = $"Unexpected diff error: {error.Message}";
                steps.Add(Record(action, "diff_failed", message));
                errors.Add($"{action.Id}: {message}");
                return new DiffPlan([], [], TransitionOutcome.PreflightFailed);
            }

            if (!diff.HasChanges)
            {
                steps.Add(Record(action, "skipped: already_satisfied", diff.Summary));
                continue;
            }

            var detail = diff.PlannedChanges.Count > 0
                ? $"{diff.Summary} [{string.Join("; ", diff.PlannedChanges)}]"
                : diff.Summary;

            steps.Add(Record(action, "planned", detail));

            if (action.Phase == ActionPhase.PreConfirm)
            {
                dirtyPreConfirm.Add(action);
            }
            else
            {
                dirtyPostConfirm.Add(action);
            }
        }

        return new DiffPlan(dirtyPreConfirm, dirtyPostConfirm);
    }

    private async Task<PreConfirmApplyResult> ApplyPreConfirmAsync(
        IReadOnlyList<ISwitchAction> dirtyPreConfirm,
        IReadOnlyDictionary<string, ActionSnapshot> snapshots,
        SceneDefinition target,
        TransitionContext context,
        List<ActionExecutionRecord> steps,
        List<string> warnings,
        List<string> errors,
        CancellationToken ct)
    {
        var executedPreConfirm = new List<(ISwitchAction Action, ActionSnapshot Snapshot)>();

        foreach (var action in dirtyPreConfirm)
        {
            var (result, error) = await TryInvokeAsync(() => action.ApplyAsync(target, context, ct)).ConfigureAwait(false);
            if (error is not null)
            {
                result = ActionApplyResult.Failed($"Unexpected apply error: {error.Message}");
            }

            if (result.Status == ActionApplyStatus.Succeeded)
            {
                steps.Add(Record(action, "applied", result.Message));
                executedPreConfirm.Add((action, snapshots[action.Id]));
            }
            else if (result.Status == ActionApplyStatus.Degraded)
            {
                // Degraded means a non-fatal limitation (e.g., audio endpoint timed out waiting to appear)
                // without corrupting display state. We record a warning and intentionally do not trigger
                // rollback or gate PendingConfirm on a degraded action that did not complete a mutation.
                steps.Add(Record(action, "degraded", result.Message));
                warnings.Add($"{action.Id}: {result.Message}");
            }
            else
            {
                steps.Add(Record(action, "failed", result.Message));
                errors.Add($"{action.Id}: {result.Message}");

                // The failing action itself is excluded; only previously succeeded actions are rolled back.
                var rollbackOk = await RollbackPreConfirmAsync(executedPreConfirm, steps, errors).ConfigureAwait(false);
                var outcome = rollbackOk ? TransitionOutcome.RolledBackError : TransitionOutcome.RollbackPartialFailure;
                return new PreConfirmApplyResult(executedPreConfirm, outcome);
            }
        }

        return new PreConfirmApplyResult(executedPreConfirm, null);
    }

    private async Task<TransitionOutcome?> WaitForConfirmationAsync(
        SceneDefinition target,
        TransitionDefaults defaults,
        IReadOnlyList<(ISwitchAction Action, ActionSnapshot Snapshot)> executedPreConfirm,
        List<ActionExecutionRecord> steps,
        List<string> errors,
        CancellationToken ct)
    {
        if (!target.RequireConfirm || executedPreConfirm.Count == 0)
        {
            var skipReason = target.RequireConfirm ? "no_pre_confirm_changes" : "require_confirm=false";
            steps.Add(new ActionExecutionRecord("confirm", ActionPhase.PreConfirm, int.MaxValue, "confirm_skipped", skipReason));
            return null;
        }

        var timeoutSecs = target.ConfirmTimeoutSecs ?? defaults.ConfirmTimeoutSecs;
        var timeout = TimeSpan.FromSeconds(timeoutSecs);

        ConfirmDecision decision;
        try
        {
            decision = await _confirmationPrompt.WaitForDecisionAsync(target.DisplayName, timeout, ct).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            decision = ConfirmDecision.Cancelled;
        }

        if (decision == ConfirmDecision.Confirmed)
        {
            steps.Add(new ActionExecutionRecord("confirm", ActionPhase.PreConfirm, int.MaxValue, "confirmed", $"Confirmed within {timeoutSecs}s."));
            return null;
        }

        var isTimeout = decision == ConfirmDecision.TimedOut;
        steps.Add(new ActionExecutionRecord(
            "confirm",
            ActionPhase.PreConfirm,
            int.MaxValue,
            isTimeout ? "timed_out" : "cancelled",
            isTimeout ? $"No confirmation within {timeoutSecs}s; rolling back." : "Cancelled by user; rolling back."));

        var rollbackOk = await RollbackPreConfirmAsync(executedPreConfirm, steps, errors).ConfigureAwait(false);
        return !rollbackOk
            ? TransitionOutcome.RollbackPartialFailure
            : isTimeout
                ? TransitionOutcome.RolledBackTimeout
                : TransitionOutcome.RolledBackCancelled;
    }

    private static async Task ApplyPostConfirmAsync(
        IReadOnlyList<ISwitchAction> dirtyPostConfirm,
        SceneDefinition target,
        TransitionContext context,
        List<ActionExecutionRecord> steps,
        List<string> warnings,
        List<string> errors,
        CancellationToken ct)
    {
        foreach (var action in dirtyPostConfirm)
        {
            var (result, error) = await TryInvokeAsync(() => action.ApplyAsync(target, context, ct)).ConfigureAwait(false);
            if (error is not null)
            {
                result = ActionApplyResult.Failed($"Unexpected post-confirm error: {error.Message}");
            }

            if (result.Status == ActionApplyStatus.Succeeded)
            {
                steps.Add(Record(action, "applied", result.Message));
            }
            else if (result.Status == ActionApplyStatus.Degraded)
            {
                steps.Add(Record(action, "degraded", result.Message));
                warnings.Add($"{action.Id}: {result.Message}");
            }
            else
            {
                steps.Add(Record(action, "failed", result.Message));
                errors.Add($"{action.Id}: {result.Message}");
            }
        }
    }

    private static async Task<bool> RollbackPreConfirmAsync(
        IReadOnlyList<(ISwitchAction Action, ActionSnapshot Snapshot)> executedPreConfirm,
        List<ActionExecutionRecord> steps,
        List<string> errors)
    {
        var allSucceeded = true;

        // Best-effort reverse rollback: use CancellationToken.None so a caller cancellation
        // does not abort restoring the previous display/audio state midway.
        for (var i = executedPreConfirm.Count - 1; i >= 0; i--)
        {
            var (action, snapshot) = executedPreConfirm[i];
            var (rollback, error) = await TryInvokeAsync(() => action.RollbackAsync(snapshot, CancellationToken.None)).ConfigureAwait(false);
            if (error is not null)
            {
                rollback = ActionRollbackResult.Failed($"Unexpected rollback error: {error.Message}");
            }

            if (rollback.Success)
            {
                steps.Add(Record(action, "rolled_back", rollback.Message));
            }
            else
            {
                allSucceeded = false;
                steps.Add(Record(action, "rollback_failed", rollback.Message));
                errors.Add($"{action.Id} rollback failed (manual recovery may be needed): {rollback.Message}");
            }
        }

        return allSucceeded;
    }

    private static async Task<(T Value, Exception? Error)> TryInvokeAsync<T>(Func<Task<T>> operation)
    {
        try
        {
            return (await operation().ConfigureAwait(false), null);
        }
        catch (Exception ex)
        {
            return (default!, ex);
        }
    }

    private static ActionExecutionRecord Record(ISwitchAction action, string decision, string message) =>
        new(action.Id, action.Phase, action.Order, decision, message);

    private static TransitionReport BuildReport(
        string transitionId,
        string sceneId,
        TransitionOutcome outcome,
        List<ActionExecutionRecord> steps,
        List<string> warnings,
        List<string> errors) =>
        new(transitionId, sceneId, outcome, steps.ToArray(), warnings.ToArray(), errors.ToArray());

    private sealed record DiffPlan(
        List<ISwitchAction> DirtyPreConfirm,
        List<ISwitchAction> DirtyPostConfirm,
        TransitionOutcome? FailureOutcome = null);

    private sealed record PreConfirmApplyResult(
        List<(ISwitchAction Action, ActionSnapshot Snapshot)> Executed,
        TransitionOutcome? FailureOutcome);
}
