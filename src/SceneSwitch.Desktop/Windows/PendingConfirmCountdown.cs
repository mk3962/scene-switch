using SceneSwitch.Domain.Contracts;

namespace SceneSwitch.Desktop.Windows;

/// <summary>Pure countdown state helpers shared by the PendingConfirm dialog and unit tests.</summary>
public static class PendingConfirmCountdown
{
    /// <summary>Whole seconds shown when the dialog opens.</summary>
    public static int InitialSeconds(TimeSpan timeout) =>
        timeout <= TimeSpan.Zero ? 0 : (int)Math.Ceiling(timeout.TotalSeconds);

    /// <summary>Whole seconds remaining, rounded up and clamped at zero.</summary>
    public static int SecondsRemaining(TimeSpan remaining) =>
        remaining <= TimeSpan.Zero ? 0 : (int)Math.Ceiling(remaining.TotalSeconds);

    /// <summary>Returns <see cref="ConfirmDecision.TimedOut"/> once the countdown reaches zero; otherwise null.</summary>
    public static ConfirmDecision? EvaluateTimeout(TimeSpan remaining) =>
        remaining <= TimeSpan.Zero ? ConfirmDecision.TimedOut : null;

    /// <summary>Decision produced by clicking the keep/confirm button.</summary>
    public static ConfirmDecision DecisionForKeep() => ConfirmDecision.Confirmed;

    /// <summary>Decision produced by clicking the rollback button or pressing Esc.</summary>
    public static ConfirmDecision DecisionForRollback() => ConfirmDecision.Cancelled;

    /// <summary>Decision produced by closing the window or cancelling the token.</summary>
    public static ConfirmDecision DecisionForWindowClose() => ConfirmDecision.Cancelled;
}
