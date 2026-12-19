namespace SceneSwitch.Domain.Contracts;

/// <summary>Determines when an action runs relative to the PendingConfirm safety gate.</summary>
public enum ActionPhase
{
    /// <summary>Runs before PendingConfirm (e.g., Display, Audio) and participates in rollback.</summary>
    PreConfirm = 1,

    /// <summary>Runs only after the transition is confirmed or requires no confirm (e.g., Steam Big Picture).</summary>
    PostConfirm = 2,
}
