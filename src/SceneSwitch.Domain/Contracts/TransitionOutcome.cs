namespace SceneSwitch.Domain.Contracts;

/// <summary>Structured outcome for a single Transition execution.</summary>
public enum TransitionOutcome
{
    NoOpAlreadySatisfied,
    DryRunPlanned,
    PreflightFailed,
    Committed,
    CommittedWithWarnings,
    RolledBackTimeout,
    RolledBackCancelled,
    RolledBackError,
    RollbackPartialFailure,
    RejectedBusy,
}
