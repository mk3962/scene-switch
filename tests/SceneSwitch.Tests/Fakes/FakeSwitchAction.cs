using SceneSwitch.Domain.Contracts;
using SceneSwitch.Domain.Models;

namespace SceneSwitch.Tests.Fakes;

/// <summary>Configurable in-memory switch action that records every lifecycle invocation.</summary>
public sealed class FakeSwitchAction(
    string id,
    ActionPhase phase,
    int order,
    List<string>? eventLog = null) : ISwitchAction
{
    public string Id { get; } = id;
    public ActionPhase Phase { get; } = phase;
    public int Order { get; } = order;

    public PreflightResult PreflightResponse { get; set; } = PreflightResult.Ok();
    public bool HasChanges { get; set; } = true;
    public Func<CancellationToken, Task<ActionApplyResult>>? ApplyHandler { get; set; }
    public Func<ActionSnapshot, CancellationToken, Task<ActionRollbackResult>>? RollbackHandler { get; set; }

    public int PreflightCalls { get; private set; }
    public int CaptureCalls { get; private set; }
    public int DiffCalls { get; private set; }
    public int ApplyCalls { get; private set; }
    public int RollbackCalls { get; private set; }
    public ActionSnapshot? LastRollbackSnapshot { get; private set; }

    public Task<PreflightResult> PreflightAsync(SceneDefinition target, CancellationToken ct)
    {
        PreflightCalls++;
        eventLog?.Add($"preflight:{Id}");
        return Task.FromResult(PreflightResponse);
    }

    public Task<ActionSnapshot> CaptureAsync(CancellationToken ct)
    {
        CaptureCalls++;
        eventLog?.Add($"capture:{Id}");
        return Task.FromResult(new ActionSnapshot(Id, new Dictionary<string, string?> { ["origin"] = $"snapshot-{Id}" }));
    }

    public Task<ActionDiff> DiffAsync(ActionSnapshot current, SceneDefinition target, CancellationToken ct)
    {
        DiffCalls++;
        eventLog?.Add($"diff:{Id}");
        return Task.FromResult(HasChanges
            ? ActionDiff.Changed(Id, $"change-{Id}", [$"apply {Id}"])
            : ActionDiff.NoChange(Id));
    }

    public Task<ActionApplyResult> ApplyAsync(SceneDefinition target, TransitionContext ctx, CancellationToken ct)
    {
        ApplyCalls++;
        eventLog?.Add($"apply:{Id}");
        return ApplyHandler is not null
            ? ApplyHandler(ct)
            : Task.FromResult(ActionApplyResult.Succeeded($"applied-{Id}"));
    }

    public Task<ActionRollbackResult> RollbackAsync(ActionSnapshot previous, CancellationToken ct)
    {
        RollbackCalls++;
        LastRollbackSnapshot = previous;
        eventLog?.Add($"rollback:{Id}");
        return RollbackHandler is not null
            ? RollbackHandler(previous, ct)
            : Task.FromResult(ActionRollbackResult.Succeeded($"rolled-back-{Id}"));
    }
}
