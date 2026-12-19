namespace SceneSwitch.Domain.Models;

/// <summary>Optional custom script executed after a transition is confirmed.</summary>
public sealed record ScriptPolicy(string Path, string? Args = null, int TimeoutSecs = 30)
{
    /// <summary>Default script timeout in seconds when timeout_secs is omitted.</summary>
    public const int DefaultTimeoutSecs = 30;
}
