namespace SceneSwitch.Domain.Models;

/// <summary>Global defaults applied to transitions unless overridden by a scene.</summary>
public sealed record TransitionDefaults(
    int ConfirmTimeoutSecs,
    int AudioWaitTimeoutSecs,
    IReadOnlyList<string> IgnoreDisplayDrivers);
