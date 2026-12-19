using SceneSwitch.Domain.Contracts;

namespace SceneSwitch.Tests.Fakes;

/// <summary>Configurable in-memory confirmation prompt for orchestrator unit tests.</summary>
public sealed class FakeConfirmationPrompt(Func<string, TimeSpan, CancellationToken, Task<ConfirmDecision>> handler)
    : IConfirmationPrompt
{
    public FakeConfirmationPrompt(ConfirmDecision decision)
        : this((_, _, _) => Task.FromResult(decision))
    {
    }

    public int CallCount { get; private set; }
    public string? LastTargetSceneName { get; private set; }
    public TimeSpan? LastTimeout { get; private set; }

    public Task<ConfirmDecision> WaitForDecisionAsync(string targetSceneName, TimeSpan timeout, CancellationToken ct)
    {
        CallCount++;
        LastTargetSceneName = targetSceneName;
        LastTimeout = timeout;
        return handler(targetSceneName, timeout, ct);
    }
}
