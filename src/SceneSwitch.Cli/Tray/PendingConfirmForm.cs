using System.Globalization;
using SceneSwitch.Application.Hotkeys;
using SceneSwitch.Cli.Hotkeys;
using SceneSwitch.Domain.Contracts;

namespace SceneSwitch.Cli.Tray;

/// <summary>
/// Always-on-top countdown confirmation dialog shown during PendingConfirm.
/// Displays the target scene name, a large countdown, and two large buttons for confirm/rollback.
/// The confirm hotkey is registered dynamically only while this dialog is visible.
/// </summary>
public sealed class PendingConfirmForm : Form
{
    private const string ConfirmHotkeyName = "confirm_pending";

    private readonly string _targetSceneName;
    private readonly TimeSpan _timeout;
    private readonly HotkeyBinding? _confirmHotkey;
    private readonly string _confirmHotkeyText;
    private readonly CancellationToken _cancellationToken;
    private readonly Label _titleLabel = new();
    private readonly Label _countdownLabel = new();
    private readonly Label _captionLabel = new();
    private readonly Label _warningLabel = new();
    private readonly Button _keepButton = new();
    private readonly Button _rollbackButton = new();
    private readonly System.Windows.Forms.Timer _countdownTimer = new();
    private readonly List<Font> _ownedFonts = [];

    private GlobalHotkeyWindow? _hotkeyWindow;
    private CancellationTokenRegistration _cancellationRegistration;
    private DateTime _deadlineUtc;
    private int _lastDisplayedSeconds = -1;
    private bool _resolved;
    private ConfirmDecision _decision = ConfirmDecision.Cancelled;

    /// <summary>Creates the topmost countdown dialog for one PendingConfirm gate.</summary>
    public PendingConfirmForm(
        string targetSceneName,
        TimeSpan timeout,
        HotkeyBinding? confirmHotkey,
        string confirmHotkeyText,
        CancellationToken cancellationToken)
    {
        _targetSceneName = string.IsNullOrWhiteSpace(targetSceneName) ? "(unknown scene)" : targetSceneName;
        _timeout = timeout < TimeSpan.Zero ? TimeSpan.Zero : timeout;
        _confirmHotkey = confirmHotkey;
        _confirmHotkeyText = string.IsNullOrWhiteSpace(confirmHotkeyText) ? "不可用" : confirmHotkeyText;
        _cancellationToken = cancellationToken;

        BuildLayout();
    }

    /// <summary>Final decision recorded when the dialog closes.</summary>
    public ConfirmDecision Decision => _decision;

    private void BuildLayout()
    {
        AutoScaleMode = AutoScaleMode.Dpi;
        AutoScaleDimensions = new SizeF(96F, 96F);
        Text = "scene-switch - 确认切换";
        TopMost = true;
        StartPosition = FormStartPosition.CenterScreen;
        FormBorderStyle = FormBorderStyle.FixedDialog;
        MaximizeBox = false;
        MinimizeBox = false;
        KeyPreview = true;
        ClientSize = new Size(980, 560);
        BackColor = Color.FromArgb(24, 24, 28);
        ForeColor = Color.White;
        Font = CreateOwnedFont("Microsoft YaHei UI", 16F, FontStyle.Regular);

        var titleLabel = _titleLabel;
        titleLabel.Text = $"目标场景：{_targetSceneName}";
        titleLabel.Dock = DockStyle.Fill;
        titleLabel.TextAlign = ContentAlignment.MiddleCenter;
        titleLabel.Font = CreateOwnedFont("Microsoft YaHei UI", 30F, FontStyle.Bold);
        titleLabel.Margin = new Padding(12, 16, 12, 4);

        var countdownLabel = _countdownLabel;
        countdownLabel.Dock = DockStyle.Fill;
        countdownLabel.TextAlign = ContentAlignment.MiddleCenter;
        countdownLabel.Font = CreateOwnedFont("Microsoft YaHei UI", 108F, FontStyle.Bold);
        countdownLabel.ForeColor = Color.FromArgb(255, 208, 64);
        countdownLabel.Margin = new Padding(12, 0, 12, 0);
        countdownLabel.Text = FormatCountdown(InitialSeconds());

        var captionLabel = _captionLabel;
        captionLabel.Text = "秒后自动回滚";
        captionLabel.Dock = DockStyle.Fill;
        captionLabel.TextAlign = ContentAlignment.MiddleCenter;
        captionLabel.Font = CreateOwnedFont("Microsoft YaHei UI", 22F, FontStyle.Regular);
        captionLabel.Margin = new Padding(12, 0, 12, 8);

        var warningLabel = _warningLabel;
        warningLabel.Dock = DockStyle.Fill;
        warningLabel.TextAlign = ContentAlignment.MiddleCenter;
        warningLabel.ForeColor = Color.FromArgb(255, 150, 80);
        warningLabel.Font = CreateOwnedFont("Microsoft YaHei UI", 14F, FontStyle.Bold);
        warningLabel.Text = string.Empty;
        warningLabel.Margin = new Padding(12, 4, 12, 4);

        var keepButton = _keepButton;
        keepButton.Text = $"保留 ({_confirmHotkeyText})";
        keepButton.Dock = DockStyle.Fill;
        keepButton.Font = CreateOwnedFont("Microsoft YaHei UI", 26F, FontStyle.Bold);
        keepButton.BackColor = Color.FromArgb(46, 160, 67);
        keepButton.ForeColor = Color.White;
        keepButton.FlatStyle = FlatStyle.Flat;
        keepButton.Margin = new Padding(18, 12, 9, 18);
        keepButton.Click += (_, _) => Resolve(ConfirmDecision.Confirmed);

        var rollbackButton = _rollbackButton;
        rollbackButton.Text = "立即回滚 (Esc)";
        rollbackButton.Dock = DockStyle.Fill;
        rollbackButton.Font = CreateOwnedFont("Microsoft YaHei UI", 26F, FontStyle.Bold);
        rollbackButton.BackColor = Color.FromArgb(190, 48, 48);
        rollbackButton.ForeColor = Color.White;
        rollbackButton.FlatStyle = FlatStyle.Flat;
        rollbackButton.Margin = new Padding(9, 12, 18, 18);
        rollbackButton.Click += (_, _) => Resolve(ConfirmDecision.Cancelled);

        AcceptButton = keepButton;
        CancelButton = rollbackButton;

        var buttonPanel = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            ColumnCount = 2,
            RowCount = 1,
            Margin = new Padding(0),
            Padding = new Padding(0),
        };
        buttonPanel.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50F));
        buttonPanel.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50F));
        buttonPanel.RowStyles.Add(new RowStyle(SizeType.Percent, 100F));
        buttonPanel.Controls.Add(keepButton, 0, 0);
        buttonPanel.Controls.Add(rollbackButton, 1, 0);

        var layout = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            ColumnCount = 1,
            RowCount = 5,
            Margin = new Padding(0),
            Padding = new Padding(0),
        };
        layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F));
        layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        layout.RowStyles.Add(new RowStyle(SizeType.Percent, 100F));
        layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 150F));
        layout.Controls.Add(titleLabel, 0, 0);
        layout.Controls.Add(countdownLabel, 0, 1);
        layout.Controls.Add(captionLabel, 0, 2);
        layout.Controls.Add(warningLabel, 0, 3);
        layout.Controls.Add(buttonPanel, 0, 4);
        Controls.Add(layout);

        _countdownTimer.Interval = 200;
        _countdownTimer.Tick += OnCountdownTick;

        FormClosing += OnFormClosing;
    }

    private Font CreateOwnedFont(string familyName, float size, FontStyle style)
    {
        // Track every inline Font so GDI handles are released deterministically when the dialog closes.
        var font = new Font(familyName, size, style);
        _ownedFonts.Add(font);
        return font;
    }

    private int InitialSeconds() => (int)Math.Ceiling(_timeout.TotalSeconds);

    private static string FormatCountdown(int seconds) => seconds.ToString(CultureInfo.InvariantCulture);

    protected override void OnShown(EventArgs e)
    {
        base.OnShown(e);

        if (_resolved)
        {
            Close();
            return;
        }

        if (_cancellationToken.IsCancellationRequested)
        {
            Resolve(ConfirmDecision.Cancelled);
            return;
        }

        _deadlineUtc = DateTime.UtcNow + _timeout;
        RegisterConfirmHotkey();
        RegisterCancellation();
        _countdownTimer.Start();
    }

    private void RegisterConfirmHotkey()
    {
        if (_confirmHotkey is null)
        {
            return;
        }

        try
        {
            _hotkeyWindow = new GlobalHotkeyWindow();
            _hotkeyWindow.HotkeyPressed += OnConfirmHotkeyPressed;
            var result = _hotkeyWindow.TryRegister(ConfirmHotkeyName, _confirmHotkey);
            if (!result.Success)
            {
                _warningLabel.Text = $"警告：确认热键注册失败，仍可点击按钮。（{result.Error}）";
            }
        }
        catch (Exception ex)
        {
            _warningLabel.Text = $"警告：确认热键不可用，仍可点击按钮。（{ex.Message}）";
            DisposeHotkeyWindow();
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

    private void OnConfirmHotkeyPressed(string name)
    {
        if (string.Equals(name, ConfirmHotkeyName, StringComparison.Ordinal))
        {
            Resolve(ConfirmDecision.Confirmed);
        }
    }

    private void OnCountdownTick(object? sender, EventArgs e)
    {
        var remaining = _deadlineUtc - DateTime.UtcNow;
        if (remaining <= TimeSpan.Zero)
        {
            _countdownLabel.Text = FormatCountdown(0);
            Resolve(ConfirmDecision.TimedOut);
            return;
        }

        var seconds = (int)Math.Ceiling(remaining.TotalSeconds);
        if (seconds != _lastDisplayedSeconds)
        {
            _lastDisplayedSeconds = seconds;
            _countdownLabel.Text = FormatCountdown(seconds);
        }
    }

    private void Resolve(ConfirmDecision decision)
    {
        if (_resolved)
        {
            return;
        }

        _resolved = true;
        _decision = decision;

        if (!IsDisposed)
        {
            Close();
        }
    }

    private void ResolveFromAnyThread(ConfirmDecision decision)
    {
        try
        {
            if (IsDisposed)
            {
                return;
            }

            if (IsHandleCreated)
            {
                BeginInvoke(new Action(() => Resolve(decision)));
            }
            else
            {
                _resolved = true;
                _decision = decision;
            }
        }
        catch (ObjectDisposedException)
        {
        }
        catch (InvalidOperationException)
        {
        }
    }

    private void OnFormClosing(object? sender, FormClosingEventArgs e)
    {
        if (!_resolved)
        {
            // Closing the window with the X button or Alt+F4 counts as an explicit cancel decision.
            _resolved = true;
            _decision = ConfirmDecision.Cancelled;
        }

        _countdownTimer.Stop();
    }

    protected override void OnFormClosed(FormClosedEventArgs e)
    {
        base.OnFormClosed(e);

        _countdownTimer.Stop();
        _countdownTimer.Tick -= OnCountdownTick;
        _countdownTimer.Dispose();
        _cancellationRegistration.Dispose();
        DisposeHotkeyWindow();

        foreach (var font in _ownedFonts)
        {
            font.Dispose();
        }

        _ownedFonts.Clear();
    }

    private void DisposeHotkeyWindow()
    {
        if (_hotkeyWindow is null)
        {
            return;
        }

        _hotkeyWindow.HotkeyPressed -= OnConfirmHotkeyPressed;
        _hotkeyWindow.Dispose();
        _hotkeyWindow = null;
    }
}
