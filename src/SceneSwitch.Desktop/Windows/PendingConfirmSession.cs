using SceneSwitch.Domain.Contracts;

namespace SceneSwitch.Desktop.Windows;

/// <summary>
/// Manages countdown timing and single-shot idempotent decision resolution
/// for a single PendingConfirm dialog session.
/// </summary>
public sealed class PendingConfirmSession
{
    private readonly TimeSpan _timeout;
    private readonly TimeProvider _timeProvider;
    private readonly object _gate = new();
    private long _startTimestamp;
    private bool _started;
    private bool _resolved;
    private ConfirmDecision _decision = ConfirmDecision.Cancelled;

    public PendingConfirmSession(TimeSpan timeout, TimeProvider? timeProvider = null)
    {
        _timeout = timeout < TimeSpan.Zero ? TimeSpan.Zero : timeout;
        _timeProvider = timeProvider ?? TimeProvider.System;
    }

    /// <summary>Configured duration of the confirmation countdown.</summary>
    public TimeSpan Timeout => _timeout;

    /// <summary>Whole seconds shown when the dialog opens.</summary>
    public int InitialSeconds => ToWholeSeconds(_timeout);

    /// <summary>True once a final decision has been recorded.</summary>
    public bool IsResolved
    {
        get
        {
            lock (_gate)
            {
                return _resolved;
            }
        }
    }

    /// <summary>Final decision recorded for this session (defaults to <see cref="ConfirmDecision.Cancelled"/>).</summary>
    public ConfirmDecision Decision
    {
        get
        {
            lock (_gate)
            {
                return _decision;
            }
        }
    }

    /// <summary>Remaining countdown duration relative to the injected <see cref="TimeProvider"/>.</summary>
    public TimeSpan Remaining
    {
        get
        {
            lock (_gate)
            {
                if (!_started)
                {
                    return _timeout;
                }

                var elapsed = _timeProvider.GetElapsedTime(_startTimestamp);
                var remaining = _timeout - elapsed;
                return remaining <= TimeSpan.Zero ? TimeSpan.Zero : remaining;
            }
        }
    }

    /// <summary>Whole seconds remaining, rounded up and clamped at zero.</summary>
    public int SecondsRemaining => ToWholeSeconds(Remaining);

    /// <summary>True once the countdown has reached zero.</summary>
    public bool IsTimedOut => Remaining <= TimeSpan.Zero;

    /// <summary>Starts the countdown clock once; subsequent calls are no-ops.</summary>
    public void Start()
    {
        lock (_gate)
        {
            if (_started)
            {
                return;
            }

            _startTimestamp = _timeProvider.GetTimestamp();
            _started = true;
        }
    }

    /// <summary>
    /// Atomically completes the session as <see cref="ConfirmDecision.TimedOut"/> once the
    /// remaining duration reaches zero.
    /// </summary>
    public bool TryTimeout() => Remaining <= TimeSpan.Zero && TryComplete(ConfirmDecision.TimedOut);

    /// <summary>Attempts to confirm the transition. Returns true only for the winning caller.</summary>
    public bool Confirm() => TryComplete(ConfirmDecision.Confirmed);

    /// <summary>Attempts to cancel/roll back the transition. Returns true only for the winning caller.</summary>
    public bool Cancel() => TryComplete(ConfirmDecision.Cancelled);

    /// <summary>
    /// Atomically records the final decision if the session has not yet resolved.
    /// Returns true only for the first caller that completes the session.
    /// </summary>
    public bool TryComplete(ConfirmDecision decision)
    {
        lock (_gate)
        {
            if (_resolved)
            {
                return false;
            }

            _resolved = true;
            _decision = decision;
            return true;
        }
    }

    private static int ToWholeSeconds(TimeSpan duration) =>
        duration <= TimeSpan.Zero ? 0 : (int)Math.Ceiling(duration.TotalSeconds);
}
