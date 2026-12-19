using SceneSwitch.Application.Hotkeys;
using SceneSwitch.Domain.Contracts;

namespace SceneSwitch.Cli.Tray;

/// <summary>
/// Tray-mode implementation of <see cref="IConfirmationPrompt"/> that shows a topmost
/// countdown dialog on the WinForms UI thread and dynamically binds the confirm hotkey while visible.
/// </summary>
public sealed class TrayConfirmationPrompt : IConfirmationPrompt
{
    private readonly Control? _uiControl;
    private readonly SynchronizationContext? _uiContext;
    private readonly HotkeyBinding? _confirmHotkey;
    private readonly string _confirmHotkeyText;

    /// <summary>Creates a prompt that marshals dialog creation onto the thread that owns <paramref name="uiControl"/>.</summary>
    public TrayConfirmationPrompt(Control uiControl, HotkeyBinding? confirmHotkey, string confirmHotkeyText)
    {
        ArgumentNullException.ThrowIfNull(uiControl);
        _uiControl = uiControl;
        _confirmHotkey = confirmHotkey;
        _confirmHotkeyText = confirmHotkeyText;
    }

    /// <summary>Creates a prompt that posts dialog creation through <paramref name="uiContext"/>.</summary>
    public TrayConfirmationPrompt(SynchronizationContext uiContext, HotkeyBinding? confirmHotkey, string confirmHotkeyText)
    {
        ArgumentNullException.ThrowIfNull(uiContext);
        _uiContext = uiContext;
        _confirmHotkey = confirmHotkey;
        _confirmHotkeyText = confirmHotkeyText;
    }

    /// <inheritdoc />
    public Task<ConfirmDecision> WaitForDecisionAsync(
        string targetSceneName,
        TimeSpan timeout,
        CancellationToken ct)
    {
        if (ct.IsCancellationRequested)
        {
            return Task.FromResult(ConfirmDecision.Cancelled);
        }

        var completion = new TaskCompletionSource<ConfirmDecision>(TaskCreationOptions.RunContinuationsAsynchronously);

        void ShowDialogOnUiThread()
        {
            if (ct.IsCancellationRequested)
            {
                completion.TrySetResult(ConfirmDecision.Cancelled);
                return;
            }

            try
            {
                using var form = new PendingConfirmForm(
                    targetSceneName,
                    timeout,
                    _confirmHotkey,
                    _confirmHotkeyText,
                    ct);
                form.ShowDialog();
                var decision = form.Decision;
                completion.TrySetResult(ct.IsCancellationRequested ? ConfirmDecision.Cancelled : decision);
            }
            catch (Exception)
            {
                // A UI failure must never crash the background transition; treat it as a cancel.
                completion.TrySetResult(ConfirmDecision.Cancelled);
            }
        }

        try
        {
            if (_uiControl is not null)
            {
                if (_uiControl.IsDisposed || !_uiControl.IsHandleCreated)
                {
                    completion.TrySetResult(ConfirmDecision.Cancelled);
                }
                else
                {
                    _uiControl.BeginInvoke(new Action(ShowDialogOnUiThread));
                }
            }
            else if (_uiContext is not null)
            {
                _uiContext.Post(_ => ShowDialogOnUiThread(), null);
            }
            else
            {
                completion.TrySetResult(ConfirmDecision.Cancelled);
            }
        }
        catch (Exception)
        {
            // Marshaling may fail when the UI thread is shutting down; resolve safely as cancel.
            completion.TrySetResult(ConfirmDecision.Cancelled);
        }

        return completion.Task;
    }
}
