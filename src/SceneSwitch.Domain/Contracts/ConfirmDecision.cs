namespace SceneSwitch.Domain.Contracts;

/// <summary>User decision returned by the PendingConfirm safety gate.</summary>
public enum ConfirmDecision
{
    Confirmed,
    Cancelled,
    TimedOut,
}
