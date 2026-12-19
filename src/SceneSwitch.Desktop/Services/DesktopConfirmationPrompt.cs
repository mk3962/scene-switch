using System.Windows.Threading;
using SceneSwitch.Desktop.Interop;
using SceneSwitch.Desktop.Windows;
using SceneSwitch.Domain.Contracts;

namespace SceneSwitch.Desktop.Services;

/// <summary>
/// <see cref="IConfirmationPrompt"/> backed by the always-on-top Mica <see cref="PendingConfirmWindow"/>.
/// The window is created on the WPF dispatcher; the confirm_pending hotkey text is read fresh on every
/// gate and registered dynamically while the window is visible.
/// </summary>
public sealed class DesktopConfirmationPrompt : IConfirmationPrompt
{
    private readonly Func<string> _confirmHotkeyProvider;
    private readonly GlobalHotkeyHost? _hotkeyHost;
    private readonly Dispatcher _dispatcher;

    /// <summary>
    /// Creates a prompt reading the latest confirm_pending hotkey via <paramref name="confirmHotkeyProvider"/>.
    /// <paramref name="hotkeyHost"/> is the shared desktop hotkey host used to register confirm_pending
    /// only while the dialog is visible.
    /// </summary>
    public DesktopConfirmationPrompt(
        Func<string> confirmHotkeyProvider,
        GlobalHotkeyHost? hotkeyHost = null,
        Dispatcher? dispatcher = null)
    {
        ArgumentNullException.ThrowIfNull(confirmHotkeyProvider);
        _confirmHotkeyProvider = confirmHotkeyProvider;
        _hotkeyHost = hotkeyHost;
        _dispatcher = dispatcher ?? Dispatcher.CurrentDispatcher;
    }

    /// <inheritdoc />
    public Task<ConfirmDecision> WaitForDecisionAsync(string targetSceneName, TimeSpan timeout, CancellationToken ct)
    {
        if (ct.IsCancellationRequested || _dispatcher.HasShutdownStarted || _dispatcher.HasShutdownFinished)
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
                var window = new PendingConfirmWindow(targetSceneName, timeout, _confirmHotkeyProvider, _hotkeyHost, ct);
                window.ShowDialog();
                completion.TrySetResult(ct.IsCancellationRequested ? ConfirmDecision.Cancelled : window.Decision);
            }
            catch (Exception)
            {
                // A UI failure must never crash the background transition; treat it as an explicit rollback.
                completion.TrySetResult(ConfirmDecision.Cancelled);
            }
        }

        try
        {
            if (_dispatcher.CheckAccess())
            {
                ShowDialogOnUiThread();
            }
            else
            {
                _dispatcher.BeginInvoke(new Action(ShowDialogOnUiThread));
            }
        }
        catch (Exception)
        {
            // The dispatcher may be shutting down; resolve safely as cancel.
            completion.TrySetResult(ConfirmDecision.Cancelled);
        }

        return completion.Task;
    }
}
