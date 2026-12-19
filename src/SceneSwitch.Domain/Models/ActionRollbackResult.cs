namespace SceneSwitch.Domain.Models;

/// <summary>Result returned by an action after attempting to restore a previous snapshot.</summary>
public sealed record ActionRollbackResult(
    bool Success,
    string Message)
{
    public static ActionRollbackResult Succeeded(string message = "rolled_back") =>
        new(true, message);

    public static ActionRollbackResult Failed(string message) =>
        new(false, message);
}
