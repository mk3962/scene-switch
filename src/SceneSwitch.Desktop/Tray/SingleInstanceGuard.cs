namespace SceneSwitch.Desktop.Tray;

/// <summary>
/// Cross-process single-instance guard backed by the named mutex shared with the CLI tray
/// (<c>Local\SceneSwitch.Tray</c>). Only the instance that owns the mutex may release it.
/// </summary>
public sealed class SingleInstanceGuard : IDisposable
{
    /// <summary>Named mutex shared with <c>SceneSwitch.Cli.Tray.TrayRunner</c>.</summary>
    public const string DefaultMutexName = @"Local\SceneSwitch.Tray";

    private Mutex? _mutex;
    private bool _isAcquired;
    private bool _disposed;

    /// <summary>Creates a guard that competes for <see cref="DefaultMutexName"/>.</summary>
    public SingleInstanceGuard()
        : this(DefaultMutexName)
    {
    }

    /// <summary>Creates a guard that competes for the named <paramref name="mutexName"/> mutex.</summary>
    public SingleInstanceGuard(string mutexName)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(mutexName);
        MutexName = mutexName;
        _mutex = new Mutex(initiallyOwned: false, mutexName, out _);
        try
        {
            _isAcquired = _mutex.WaitOne(0);
        }
        catch (AbandonedMutexException)
        {
            // The previous owner exited without releasing; this instance now owns the mutex.
            _isAcquired = true;
        }
    }

    /// <summary>The mutex name this guard competes for.</summary>
    public string MutexName { get; }

    /// <summary>True when this guard currently owns the mutex.</summary>
    public bool IsAcquired => _isAcquired && !_disposed;

    /// <inheritdoc />
    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        var mutex = _mutex;
        _mutex = null;
        if (mutex is null)
        {
            return;
        }

        if (_isAcquired)
        {
            _isAcquired = false;
            try
            {
                mutex.ReleaseMutex();
            }
            catch (ApplicationException)
            {
                // The mutex was not owned by this thread; nothing left to release.
            }
        }

        mutex.Dispose();
    }
}
