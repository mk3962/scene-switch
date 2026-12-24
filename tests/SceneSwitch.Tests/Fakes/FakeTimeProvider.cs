namespace SceneSwitch.Tests.Fakes;

/// <summary>
/// Lightweight deterministic <see cref="TimeProvider"/> for unit tests.
/// When <see cref="AutoAdvance"/> is true, timers advance the virtual clock immediately to
/// eliminate real wall-clock waits in polling loops.
/// </summary>
public sealed class FakeTimeProvider : TimeProvider
{
    private readonly object _gate = new();
    private readonly List<FakeTimer> _timers = [];
    private DateTimeOffset _utcNow;

    public FakeTimeProvider(DateTimeOffset? startUtc = null, bool autoAdvance = false)
    {
        _utcNow = startUtc ?? new DateTimeOffset(2026, 1, 1, 0, 0, 0, TimeSpan.Zero);
        AutoAdvance = autoAdvance;
    }

    public bool AutoAdvance { get; set; }

    public int DelayCount { get; private set; }

    public override long TimestampFrequency => TimeSpan.TicksPerSecond;

    public override DateTimeOffset GetUtcNow()
    {
        lock (_gate)
        {
            return _utcNow;
        }
    }

    public override long GetTimestamp()
    {
        lock (_gate)
        {
            return _utcNow.UtcTicks;
        }
    }

    public void Advance(TimeSpan delta)
    {
        if (delta < TimeSpan.Zero)
        {
            throw new ArgumentOutOfRangeException(nameof(delta), "Cannot move FakeTimeProvider backwards.");
        }

        List<FakeTimer> dueTimers;
        lock (_gate)
        {
            _utcNow = _utcNow.Add(delta);
            var nowTicks = _utcNow.UtcTicks;
            dueTimers = [];
            for (var i = _timers.Count - 1; i >= 0; i--)
            {
                var timer = _timers[i];
                if (timer.IsDisposed)
                {
                    _timers.RemoveAt(i);
                    continue;
                }

                if (timer.DueTicks <= nowTicks)
                {
                    dueTimers.Add(timer);
                    _timers.RemoveAt(i);
                }
            }
        }

        foreach (var timer in dueTimers)
        {
            timer.Fire();
        }
    }

    public override ITimer CreateTimer(TimerCallback callback, object? state, TimeSpan dueTime, TimeSpan period)
    {
        ArgumentNullException.ThrowIfNull(callback);

        var timer = new FakeTimer(this, callback, state);
        if (dueTime == Timeout.InfiniteTimeSpan)
        {
            return timer;
        }

        var safeDue = dueTime < TimeSpan.Zero ? TimeSpan.Zero : dueTime;
        timer.Change(safeDue, period);
        return timer;
    }

    private void ScheduleTimer(FakeTimer timer, TimeSpan dueTime)
    {
        bool fireImmediately;
        lock (_gate)
        {
            DelayCount++;
            if (AutoAdvance)
            {
                _utcNow = _utcNow.Add(dueTime);
                fireImmediately = true;
            }
            else
            {
                timer.DueTicks = _utcNow.Add(dueTime).UtcTicks;
                _timers.Remove(timer);
                _timers.Add(timer);
                fireImmediately = _utcNow.UtcTicks >= timer.DueTicks;
                if (fireImmediately)
                {
                    _timers.Remove(timer);
                }
            }
        }

        if (fireImmediately)
        {
            timer.Fire();
        }
    }

    private void RemoveTimer(FakeTimer timer)
    {
        lock (_gate)
        {
            _timers.Remove(timer);
        }
    }

    private sealed class FakeTimer(FakeTimeProvider owner, TimerCallback callback, object? state) : ITimer
    {
        public long DueTicks { get; set; } = long.MaxValue;

        public bool IsDisposed { get; private set; }

        public bool Change(TimeSpan dueTime, TimeSpan period)
        {
            if (IsDisposed)
            {
                return false;
            }

            if (dueTime == Timeout.InfiniteTimeSpan)
            {
                DueTicks = long.MaxValue;
                owner.RemoveTimer(this);
                return true;
            }

            var safeDue = dueTime < TimeSpan.Zero ? TimeSpan.Zero : dueTime;
            owner.ScheduleTimer(this, safeDue);
            return true;
        }

        public void Fire()
        {
            if (!IsDisposed)
            {
                callback(state);
            }
        }

        public void Dispose()
        {
            IsDisposed = true;
            owner.RemoveTimer(this);
        }

        public ValueTask DisposeAsync()
        {
            Dispose();
            return ValueTask.CompletedTask;
        }
    }
}
