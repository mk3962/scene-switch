using System.Globalization;
using System.Windows;
using System.Windows.Media;
using System.Windows.Threading;
using SceneSwitch.Application.Hotkeys;
using SceneSwitch.Desktop.Interop;
using SceneSwitch.Domain.Contracts;

namespace SceneSwitch.Desktop.Windows;

/// <summary>
/// Always-on-top Mica PendingConfirm dialog sized for 4K living-room readability: large target scene
/// name, oversized countdown, and two big buttons (keep / rollback). The confirm_pending global hotkey
/// is registered dynamically only while this window is visible and unregistered as soon as it closes.
/// </summary>
public partial class PendingConfirmWindow : Window
{
    private const string ConfirmHotkeyName = "confirm_pending";

    private readonly string _targetSceneName;
    private readonly PendingConfirmSession _session;
    private readonly Func<string> _confirmHotkeyProvider;
    private readonly GlobalHotkeyHost? _hotkeyHost;
    private readonly CancellationToken _cancellationToken;
    private readonly DispatcherTimer _countdownTimer;
    private CancellationTokenRegistration _cancellationRegistration;
    private int _lastDisplayedSeconds;
    private int _registeredHotkeyId;
    private bool _started;

    /// <summary>Creates the topmost confirmation window for one PendingConfirm gate.</summary>
    public PendingConfirmWindow(
        string targetSceneName,
        TimeSpan timeout,
        Func<string> confirmHotkeyProvider,
        GlobalHotkeyHost? hotkeyHost,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(confirmHotkeyProvider);

        _targetSceneName = string.IsNullOrWhiteSpace(targetSceneName) ? "（未知场景）" : targetSceneName;
        _session = new PendingConfirmSession(timeout);
        _confirmHotkeyProvider = confirmHotkeyProvider;
        _hotkeyHost = hotkeyHost;
        _cancellationToken = cancellationToken;

        InitializeComponent();
        Icon = AppIconLoader.TryLoadImageSource();

        SceneNameText.Text = $"目标场景：{_targetSceneName}";
        var hotkeyLabel = ReadConfirmHotkeyLabel();
        KeepButton.Content = string.IsNullOrWhiteSpace(hotkeyLabel) ? "保留 (Enter)" : $"保留 ({hotkeyLabel})";
        _lastDisplayedSeconds = _session.InitialSeconds;
        CountdownText.Text = _lastDisplayedSeconds.ToString(CultureInfo.InvariantCulture);

        _countdownTimer = new DispatcherTimer(DispatcherPriority.Render)
        {
            Interval = TimeSpan.FromMilliseconds(200),
        };
        _countdownTimer.Tick += OnCountdownTick;
    }

    /// <summary>Final decision recorded when the dialog closes; defaults to cancel/rollback.</summary>
    public ConfirmDecision Decision => _session.Decision;

    /// <inheritdoc />
    protected override void OnSourceInitialized(EventArgs e)
    {
        base.OnSourceInitialized(e);
        DwmBackdropHelper.Attach(this, OnMicaApplied);
    }

    /// <inheritdoc />
    protected override void OnContentRendered(EventArgs e)
    {
        base.OnContentRendered(e);
        if (_started)
        {
            return;
        }

        _started = true;
        StartCountdown();
    }

    /// <inheritdoc />
    protected override void OnClosing(System.ComponentModel.CancelEventArgs e)
    {
        _countdownTimer.Stop();
        UnregisterConfirmHotkey();
        _cancellationRegistration.Dispose();
        // Closing with the X button, Alt+F4, or cancellation counts as an explicit rollback.
        _session.Cancel();

        base.OnClosing(e);
    }

    /// <inheritdoc />
    protected override void OnClosed(EventArgs e)
    {
        _countdownTimer.Stop();
        _countdownTimer.Tick -= OnCountdownTick;
        UnregisterConfirmHotkey();
        _cancellationRegistration.Dispose();
        base.OnClosed(e);
    }

    private void OnMicaApplied(bool micaApplied)
    {
        var resourceKey = micaApplied ? "MicaOverlayBrush" : "AppBackgroundBrush";
        if (TryFindResource(resourceKey) is Brush brush)
        {
            RootSurface.Background = brush;
        }
    }

    private void StartCountdown()
    {
        if (_session.IsResolved)
        {
            Close();
            return;
        }

        if (_cancellationToken.IsCancellationRequested)
        {
            Resolve(ConfirmDecision.Cancelled);
            return;
        }

        _session.Start();
        RegisterConfirmHotkey();
        RegisterCancellation();
        if (_session.TryTimeout())
        {
            CountdownText.Text = "0";
            FinishResolved();
            return;
        }

        _countdownTimer.Start();
        KeepButton.Focus();
    }

    private void RegisterConfirmHotkey()
    {
        WarningText.Text = string.Empty;
        if (_hotkeyHost is null)
        {
            WarningText.Text = "提示：全局确认热键不可用，仍可点击按钮确认或回滚。";
            return;
        }

        var rawText = ReadConfirmHotkeyText();
        var parse = HotkeyParser.Parse(rawText);
        if (!parse.Success || parse.Binding is null)
        {
            WarningText.Text = $"警告：confirm_pending 热键 '{rawText}' 无效，仍可点击按钮。（{parse.Error}）";
            return;
        }

        try
        {
            var result = _hotkeyHost.TryRegister(ConfirmHotkeyName, parse.Binding);
            if (!result.Success)
            {
                WarningText.Text = $"警告：确认热键注册失败，仍可点击按钮。（{result.Error}）";
                return;
            }

            _registeredHotkeyId = result.Id;
            _hotkeyHost.HotkeyPressed += OnHotkeyPressed;
        }
        catch (Exception ex)
        {
            WarningText.Text = $"警告：确认热键不可用，仍可点击按钮。（{ex.Message}）";
            UnregisterConfirmHotkey();
        }
    }

    private void UnregisterConfirmHotkey()
    {
        if (_hotkeyHost is null)
        {
            return;
        }

        _hotkeyHost.HotkeyPressed -= OnHotkeyPressed;
        if (_registeredHotkeyId != 0)
        {
            _hotkeyHost.Unregister(_registeredHotkeyId);
            _registeredHotkeyId = 0;
        }
    }

    private void RegisterCancellation()
    {
        if (!_cancellationToken.CanBeCanceled)
        {
            return;
        }

        try
        {
            _cancellationRegistration = _cancellationToken.Register(
                () => ResolveFromAnyThread(ConfirmDecision.Cancelled));
        }
        catch (ObjectDisposedException)
        {
        }
    }

    private void OnHotkeyPressed(int id)
    {
        if (_registeredHotkeyId == 0 || id != _registeredHotkeyId)
        {
            return;
        }

        if (Dispatcher.CheckAccess())
        {
            Resolve(ConfirmDecision.Confirmed);
        }
        else
        {
            Dispatcher.BeginInvoke(new Action(() => Resolve(ConfirmDecision.Confirmed)));
        }
    }

    private void OnCountdownTick(object? sender, EventArgs e)
    {
        if (_session.TryTimeout())
        {
            CountdownText.Text = "0";
            FinishResolved();
            return;
        }

        var seconds = _session.SecondsRemaining;
        if (seconds != _lastDisplayedSeconds)
        {
            _lastDisplayedSeconds = seconds;
            CountdownText.Text = seconds.ToString(CultureInfo.InvariantCulture);
        }
    }

    private void OnKeepClick(object sender, RoutedEventArgs e) => Resolve(ConfirmDecision.Confirmed);

    private void OnRollbackClick(object sender, RoutedEventArgs e) => Resolve(ConfirmDecision.Cancelled);

    private void OnCloseClick(object sender, RoutedEventArgs e) => Close();

    private void Resolve(ConfirmDecision decision)
    {
        if (!_session.TryComplete(decision))
        {
            return;
        }

        FinishResolved();
    }

    private void FinishResolved()
    {
        _countdownTimer.Stop();
        try
        {
            Close();
        }
        catch (InvalidOperationException)
        {
        }
    }

    private void ResolveFromAnyThread(ConfirmDecision decision)
    {
        try
        {
            if (Dispatcher.HasShutdownStarted || Dispatcher.HasShutdownFinished)
            {
                _session.TryComplete(decision);
                return;
            }

            if (Dispatcher.CheckAccess())
            {
                Resolve(decision);
            }
            else
            {
                Dispatcher.BeginInvoke(new Action(() => Resolve(decision)));
            }
        }
        catch (Exception)
        {
            // The dispatcher may already be shutting down; the dialog result is moot at that point.
        }
    }

    private string ReadConfirmHotkeyText()
    {
        try
        {
            return _confirmHotkeyProvider() ?? string.Empty;
        }
        catch (Exception)
        {
            return string.Empty;
        }
    }

    private string ReadConfirmHotkeyLabel()
    {
        var raw = ReadConfirmHotkeyText();
        var parse = HotkeyParser.Parse(raw);
        if (parse.Success && parse.Binding is not null)
        {
            return parse.Binding.Normalized;
        }

        return string.IsNullOrWhiteSpace(raw) ? "不可用" : raw;
    }
}
