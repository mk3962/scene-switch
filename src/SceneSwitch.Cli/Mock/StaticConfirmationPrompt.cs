using SceneSwitch.Domain.Contracts;

namespace SceneSwitch.Cli.Mock;

/// <summary>Deterministic confirmation prompt used by the Slice 4.1 Mock CLI.</summary>
public sealed class StaticConfirmationPrompt(ConfirmDecision decision) : IConfirmationPrompt
{
    public Task<ConfirmDecision> WaitForDecisionAsync(
        string targetSceneName,
        TimeSpan timeout,
        CancellationToken ct) =>
        Task.FromResult(decision);
}
