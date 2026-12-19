namespace SceneSwitch.Domain.Models;

/// <summary>Outcome classification for a single action's ApplyAsync call.</summary>
public enum ActionApplyStatus
{
    Succeeded,
    Degraded,
    Failed,
}

/// <summary>Result returned by an action after attempting to apply target state.</summary>
public sealed record ActionApplyResult(
    ActionApplyStatus Status,
    string Message)
{
    public static ActionApplyResult Succeeded(string message = "applied") =>
        new(ActionApplyStatus.Succeeded, message);

    public static ActionApplyResult Degraded(string message) =>
        new(ActionApplyStatus.Degraded, message);

    public static ActionApplyResult Failed(string message) =>
        new(ActionApplyStatus.Failed, message);
}
