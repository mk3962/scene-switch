namespace SceneSwitch.Domain.Contracts;

/// <summary>Prompts the user to confirm or cancel a transition before the timeout expires.</summary>
public interface IConfirmationPrompt
{
    /// <summary>Shows a countdown dialog/notification bound to the global confirm hotkey.</summary>
    Task<ConfirmDecision> WaitForDecisionAsync(
        string targetSceneName,
        TimeSpan timeout,
        CancellationToken ct);
}
