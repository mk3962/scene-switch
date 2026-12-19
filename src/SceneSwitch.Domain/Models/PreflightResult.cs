namespace SceneSwitch.Domain.Models;

/// <summary>Result of an action's read-only pre-flight check before state is mutated.</summary>
public sealed record PreflightResult(
    bool IsOk,
    string? Reason = null)
{
    public static PreflightResult Ok() => new(true);

    public static PreflightResult Failed(string reason) => new(false, reason);
}
