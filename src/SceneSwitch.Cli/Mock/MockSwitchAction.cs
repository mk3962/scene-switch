using SceneSwitch.Domain.Contracts;
using SceneSwitch.Domain.Models;

namespace SceneSwitch.Cli.Mock;

/// <summary>
/// In-memory mock implementation of <see cref="ISwitchAction"/> for Slice 4.1 CLI walkthroughs.
/// Starts with a simulated current state equal to <c>bedroom-office</c>.
/// </summary>
public sealed class MockSwitchAction : ISwitchAction
{
    private readonly Func<SceneDefinition, string> _targetSelector;
    private readonly Func<SceneDefinition, IReadOnlyList<string>> _changeDescriber;
    private string _currentState;

    public MockSwitchAction(
        string id,
        ActionPhase phase,
        int order,
        string initialState,
        Func<SceneDefinition, string> targetSelector,
        Func<SceneDefinition, IReadOnlyList<string>> changeDescriber)
    {
        Id = id;
        Phase = phase;
        Order = order;
        _currentState = initialState;
        _targetSelector = targetSelector;
        _changeDescriber = changeDescriber;
    }

    public string Id { get; }
    public ActionPhase Phase { get; }
    public int Order { get; }

    public Task<PreflightResult> PreflightAsync(SceneDefinition target, CancellationToken ct) =>
        Task.FromResult(PreflightResult.Ok());

    public Task<ActionSnapshot> CaptureAsync(CancellationToken ct) =>
        Task.FromResult(new ActionSnapshot(Id, new Dictionary<string, string?> { ["state"] = _currentState }));

    public Task<ActionDiff> DiffAsync(ActionSnapshot current, SceneDefinition target, CancellationToken ct)
    {
        var live = current.State.GetValueOrDefault("state") ?? string.Empty;
        var desired = _targetSelector(target);

        if (string.Equals(live, desired, StringComparison.Ordinal))
        {
            return Task.FromResult(ActionDiff.NoChange(Id, $"already '{live}'"));
        }

        var changes = _changeDescriber(target);
        return Task.FromResult(ActionDiff.Changed(Id, $"'{live}' -> '{desired}'", changes));
    }

    public Task<ActionApplyResult> ApplyAsync(SceneDefinition target, TransitionContext ctx, CancellationToken ct)
    {
        var desired = _targetSelector(target);
        _currentState = desired;
        return Task.FromResult(ActionApplyResult.Succeeded($"mock applied '{desired}'"));
    }

    public Task<ActionRollbackResult> RollbackAsync(ActionSnapshot previous, CancellationToken ct)
    {
        var restored = previous.State.GetValueOrDefault("state") ?? string.Empty;
        _currentState = restored;
        return Task.FromResult(ActionRollbackResult.Succeeded($"mock restored '{restored}'"));
    }

    public static IReadOnlyList<ISwitchAction> CreateDefaultMockActions() =>
    [
        new MockSwitchAction(
            id: "display",
            phase: ActionPhase.PreConfirm,
            order: 10,
            initialState: "bedroom-office",
            targetSelector: s => s.Id,
            changeDescriber: s => s.Displays
                .Select(d => $"{d.Match.FriendlyName ?? d.Match.EdidKey} {d.Width}x{d.Height}@{d.RefreshHz}Hz {d.DpiPercent}% {(d.Primary ? "(primary)" : "")}".Trim())
                .ToArray()),
        new MockSwitchAction(
            id: "audio",
            phase: ActionPhase.PreConfirm,
            order: 20,
            initialState: "bedroom-office",
            targetSelector: s => s.Id,
            changeDescriber: s => [$"endpoint={s.Audio.Match.FriendlyNameCore ?? s.Audio.Match.Id} ({s.Audio.Match.AdapterName})"]),
        new MockSwitchAction(
            id: "steam",
            phase: ActionPhase.PostConfirm,
            order: 10,
            initialState: SteamBigPictureMode.ExitWithoutKillingGames.ToString(),
            targetSelector: s => s.Steam.BigPicture.ToString(),
            changeDescriber: s => [$"big_picture={s.Steam.BigPicture}"]),
    ];
}
