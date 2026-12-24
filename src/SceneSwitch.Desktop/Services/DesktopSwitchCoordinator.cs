using SceneSwitch.Domain.Contracts;
using SceneSwitch.Domain.Models;

namespace SceneSwitch.Desktop.Services;

/// <summary>Outcome of one coordinated scene switch or dry-run invocation.</summary>
public sealed record SwitchCoordinatorResult(
    DesktopRunResult? RunResult,
    string? ErrorMessage,
    bool RejectedBusy);

/// <summary>Event payload emitted when a coordinated scene transition starts or completes.</summary>
public sealed record SwitchTransitionEventArgs(
    string SceneId,
    string DisplayName,
    bool DryRun,
    DesktopRunResult? Result,
    string? ErrorMessage,
    bool RejectedBusy);

/// <summary>
/// UI-independent coordinator that serializes scene switch requests from tray menus,
/// global hotkeys, and overview cards through <see cref="DesktopTransitionRunner"/>.
/// </summary>
public sealed class DesktopSwitchCoordinator
{
    private readonly DesktopTransitionRunner _runner;
    private readonly Func<SceneConfigFile?> _configProvider;
    private int _switchingFlag;

    public DesktopSwitchCoordinator(DesktopTransitionRunner runner, Func<SceneConfigFile?> configProvider)
    {
        ArgumentNullException.ThrowIfNull(runner);
        ArgumentNullException.ThrowIfNull(configProvider);
        _runner = runner;
        _configProvider = configProvider;
    }

    /// <summary>True while a coordinated switch or dry-run is actively executing.</summary>
    public bool IsSwitching => Volatile.Read(ref _switchingFlag) != 0;

    /// <summary>Raised when a scene switch or dry-run begins execution.</summary>
    public event EventHandler<SwitchTransitionEventArgs>? TransitionStarted;

    /// <summary>Raised when a scene switch or dry-run finishes (succeeded, failed, or threw).</summary>
    public event EventHandler<SwitchTransitionEventArgs>? TransitionCompleted;

    /// <summary>
    /// Executes the requested scene through <see cref="DesktopTransitionRunner"/> without
    /// coupling callers to any ViewModel card collection. Never throws on operational errors.
    /// </summary>
    public async Task<SwitchCoordinatorResult> SwitchSceneAsync(
        string sceneId,
        bool dryRun = false,
        CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(sceneId))
        {
            return new SwitchCoordinatorResult(null, "场景 ID 为空。", false);
        }

        var config = _configProvider();
        if (config is null)
        {
            return new SwitchCoordinatorResult(null, "配置尚未加载，请先打开主窗口完成配置。", false);
        }

        if (!config.Scenes.TryGetValue(sceneId, out var scene))
        {
            return new SwitchCoordinatorResult(null, $"未找到场景 '{sceneId}'。", false);
        }

        if (Interlocked.CompareExchange(ref _switchingFlag, 1, 0) != 0)
        {
            return new SwitchCoordinatorResult(null, "已有切换正在进行，本次触发已忽略。", true);
        }

        RaiseEvent(TransitionStarted, new SwitchTransitionEventArgs(scene.Id, scene.DisplayName, dryRun, null, null, false));
        DesktopRunResult? runResult = null;
        string? errorMessage = null;
        var rejectedBusy = false;

        try
        {
            runResult = await _runner.RunAsync(config, scene, dryRun, ct: ct).ConfigureAwait(false);
            rejectedBusy = runResult.Report.Outcome == TransitionOutcome.RejectedBusy;
            return new SwitchCoordinatorResult(runResult, null, rejectedBusy);
        }
        catch (Exception ex)
        {
            errorMessage = ex.Message;
            return new SwitchCoordinatorResult(null, errorMessage, false);
        }
        finally
        {
            Volatile.Write(ref _switchingFlag, 0);
            RaiseEvent(
                TransitionCompleted,
                new SwitchTransitionEventArgs(scene.Id, scene.DisplayName, dryRun, runResult, errorMessage, rejectedBusy));
        }
    }

    private void RaiseEvent(EventHandler<SwitchTransitionEventArgs>? handler, SwitchTransitionEventArgs args)
    {
        try
        {
            handler?.Invoke(this, args);
        }
        catch (Exception)
        {
            // Subscriber errors must never leave the coordinator stuck in a busy state.
        }
    }
}
