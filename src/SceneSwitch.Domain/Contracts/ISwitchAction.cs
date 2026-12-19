using SceneSwitch.Domain.Models;

namespace SceneSwitch.Domain.Contracts;

/// <summary>Smallest executable unit targeting a single system subdomain (display, audio, steam, etc.).</summary>
public interface ISwitchAction
{
    /// <summary>Unique stable identifier, e.g. "display", "audio", "steam".</summary>
    string Id { get; }

    /// <summary>Execution phase relative to PendingConfirm.</summary>
    ActionPhase Phase { get; }

    /// <summary>Ascending execution order within the phase (e.g., display=10, audio=20).</summary>
    int Order { get; }

    /// <summary>Pre-flight check before touching system state (e.g., target monitor online).</summary>
    Task<PreflightResult> PreflightAsync(SceneDefinition target, CancellationToken ct);

    /// <summary>Captures current live state into the snapshot bucket for this action.</summary>
    Task<ActionSnapshot> CaptureAsync(CancellationToken ct);

    /// <summary>Compares live state against target scene for idempotent reconciliation.</summary>
    Task<ActionDiff> DiffAsync(ActionSnapshot current, SceneDefinition target, CancellationToken ct);

    /// <summary>Applies target state; may return Degraded (warning without triggering rollback).</summary>
    Task<ActionApplyResult> ApplyAsync(SceneDefinition target, TransitionContext ctx, CancellationToken ct);

    /// <summary>Restores the previously captured snapshot state on timeout, cancel, or failure.</summary>
    Task<ActionRollbackResult> RollbackAsync(ActionSnapshot previous, CancellationToken ct);
}
