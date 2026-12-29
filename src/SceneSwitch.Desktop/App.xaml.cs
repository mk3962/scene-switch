using System.Windows;
using System.Windows.Threading;
using SceneSwitch.Application.Hotkeys;
using SceneSwitch.Desktop.Interop;
using SceneSwitch.Desktop.Services;
using SceneSwitch.Desktop.Tray;
using SceneSwitch.Desktop.ViewModels;
using SceneSwitch.Domain.Models;

namespace SceneSwitch.Desktop;

/// <summary>
/// Application entry point and manual composition root. Enforces the shared single-instance mutex,
/// wires real services and the tray/hotkey lifecycle, creates the hidden shell window, and installs
/// friendly unhandled-exception handlers so the app never exits silently.
/// </summary>
public partial class App : System.Windows.Application
{
    private const string BedroomHotkeyName = "switch_bedroom";
    private const string LivingroomHotkeyName = "switch_livingroom";
    private const string BedroomSceneId = "bedroom-office";
    private const string LivingroomSceneId = "livingroom-game";

    private SingleInstanceGuard? _instanceGuard;
    private GlobalHotkeyHost? _hotkeyHost;
    private DesktopTrayHost? _trayHost;
    private MainViewModel? _viewModel;
    private MainWindow? _window;
    private readonly Dictionary<int, string> _sceneByHotkeyId = new();
    private readonly List<int> _ownedSwitchHotkeyIds = new();
    private bool _isExiting;
    private bool _isSilentLaunch;
    private DesktopStartupLogger _startupLogger = new(DesktopStartupLogger.ResolveLogPath(null));

    /// <summary>True once startup finished wiring the tray host so exit logic can tear it down.</summary>
    internal bool HasTrayHost => _trayHost is not null;

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);

        _isSilentLaunch = DesktopStartupLogger.ContainsMinimizedFlag(e.Args);
        _startupLogger = new DesktopStartupLogger(
            DesktopStartupLogger.ResolveLogPath(DesktopStartupLogger.TryExtractLogFileArg(e.Args)));

        DispatcherUnhandledException += OnDispatcherUnhandledException;
        AppDomain.CurrentDomain.UnhandledException += OnDomainUnhandledException;
        TaskScheduler.UnobservedTaskException += OnUnobservedTaskException;

        var parseResult = DesktopLaunchOptionsParser.Parse(e.Args);
        if (!parseResult.Success || parseResult.Options is null)
        {
            _startupLogger.Write("ERROR", $"启动参数无效: {parseResult.Error}");
            if (!_isSilentLaunch)
            {
                MessageBox.Show(
                    $"启动参数无效: {parseResult.Error}\n\n用法: SceneSwitch.Desktop [--config <路径>] [--log-file <路径>] [--minimized]",
                    "SceneSwitch",
                    MessageBoxButton.OK,
                    MessageBoxImage.Error);
            }

            Shutdown(2);
            return;
        }

        // Acquire the shared single-instance mutex before touching any UI or tray state.
        SingleInstanceGuard guard;
        try
        {
            guard = new SingleInstanceGuard();
        }
        catch (Exception ex)
        {
            _startupLogger.Write("ERROR", $"无法创建单实例互斥锁 '{SingleInstanceGuard.DefaultMutexName}'", ex);
            if (!_isSilentLaunch)
            {
                MessageBox.Show(
                    $"无法创建单实例互斥锁 '{SingleInstanceGuard.DefaultMutexName}': {ex.Message}",
                    "SceneSwitch",
                    MessageBoxButton.OK,
                    MessageBoxImage.Error);
            }

            Shutdown(1);
            return;
        }

        if (!guard.IsAcquired)
        {
            guard.Dispose();
            if (_isSilentLaunch)
            {
                _startupLogger.Write("INFO", "检测到已有 SceneSwitch 实例在运行，静默启动退出。");
                Shutdown(0);
                return;
            }

            MessageBox.Show(
                "SceneSwitch 已在运行（共享单实例 'Local\\SceneSwitch.Tray'）。\n\n请使用现有托盘图标或主窗口；如需重启，请先在托盘菜单选择「退出」。",
                "SceneSwitch",
                MessageBoxButton.OK,
                MessageBoxImage.Information);
            Shutdown(1);
            return;
        }

        _instanceGuard = guard;
        ShutdownMode = ShutdownMode.OnExplicitShutdown;

        try
        {
            var examplePath = DesktopConfigBootstrap.FindBundledExamplePath(AppContext.BaseDirectory);
            _hotkeyHost = new GlobalHotkeyHost();
            _hotkeyHost.HotkeyPressed += OnHotkeyPressed;

            var services = new DesktopAppServices(parseResult.Options, examplePath, _hotkeyHost);
            _startupLogger = new DesktopStartupLogger(DesktopStartupLogger.ResolveLogPath(services.LogPath));
            _viewModel = new MainViewModel(services);
            _window = new MainWindow(_viewModel);
            _window.HiddenToTray += OnWindowHiddenToTray;
            MainWindow = _window;

            _trayHost = new DesktopTrayHost(
                services.LogPath,
                ShowMainWindow,
                OnTraySceneRequested,
                ExitApplication);
            _viewModel.ConfigUpdated += OnConfigUpdated;

            if (!parseResult.Options.Minimized)
            {
                _window.Show();
            }

            // Load configuration and register hotkeys even when the window stays hidden in the tray.
            _ = _viewModel.InitializeAsync();

            if (parseResult.Options.Minimized)
            {
                _startupLogger.Write("INFO", "静默启动完成，已驻留后台托盘。");
            }
        }
        catch (Exception ex)
        {
            _startupLogger.Write("ERROR", "启动 SceneSwitch.Desktop 失败", ex);
            if (_isSilentLaunch)
            {
                TryShowErrorBalloon($"启动 SceneSwitch.Desktop 失败: {ex.Message}");
            }
            else
            {
                MessageBox.Show(
                    $"启动 SceneSwitch.Desktop 失败: {ex.Message}",
                    "SceneSwitch",
                    MessageBoxButton.OK,
                    MessageBoxImage.Error);
            }

            ExitApplication();
        }
    }

    private void OnConfigUpdated(SceneConfigFile? config)
    {
        _trayHost?.UpdateMenu(config);
        RefreshHotkeys(config);
    }

    private void RefreshHotkeys(SceneConfigFile? config)
    {
        if (_hotkeyHost is null || _isExiting)
        {
            return;
        }

        _sceneByHotkeyId.Clear();
        // Only release the switch hotkeys owned here; a visible PendingConfirm window keeps its confirm_pending id.
        foreach (var id in _ownedSwitchHotkeyIds.ToArray())
        {
            _hotkeyHost.Unregister(id);
        }

        _ownedSwitchHotkeyIds.Clear();
        if (config is null)
        {
            return;
        }

        var warnings = new List<string>();
        if (config.Scenes.ContainsKey(BedroomSceneId))
        {
            RegisterSwitchHotkey(BedroomHotkeyName, BedroomSceneId, config.Hotkeys.SwitchBedroom, warnings);
        }

        if (config.Scenes.ContainsKey(LivingroomSceneId))
        {
            RegisterSwitchHotkey(LivingroomHotkeyName, LivingroomSceneId, config.Hotkeys.SwitchLivingroom, warnings);
        }

        if (warnings.Count > 0)
        {
            var warningText = string.Join(" ", warnings);
            _startupLogger.Write("WARN", $"热键告警: {warningText}");
            _trayHost?.ShowBalloon("SceneSwitch 热键告警", warningText, true);
        }
    }

    private void RegisterSwitchHotkey(string name, string sceneId, string? configuredText, List<string> warnings)
    {
        if (_hotkeyHost is null)
        {
            return;
        }

        var parse = HotkeyParser.Parse(configuredText);
        if (!parse.Success || parse.Binding is null)
        {
            warnings.Add($"{name} 热键 '{configuredText}' 无效: {parse.Error}");
            return;
        }

        var result = _hotkeyHost.TryRegister(name, parse.Binding);
        if (!result.Success)
        {
            warnings.Add($"{name} ({parse.Binding.Normalized}) 注册失败: {result.Error}");
            return;
        }

        _sceneByHotkeyId[result.Id] = sceneId;
        _ownedSwitchHotkeyIds.Add(result.Id);
    }

    private void OnHotkeyPressed(int id)
    {
        if (_isExiting || !_sceneByHotkeyId.TryGetValue(id, out var sceneId))
        {
            return;
        }

        OnTraySceneRequested(sceneId);
    }

    private void OnTraySceneRequested(string sceneId)
    {
        if (_viewModel is null || _isExiting)
        {
            return;
        }

        _ = RunSceneSwitchAsync(sceneId);
    }

    private async Task RunSceneSwitchAsync(string sceneId)
    {
        try
        {
            var trigger = await _viewModel!.SwitchSceneByIdAsync(sceneId).ConfigureAwait(true);
            if (trigger.RejectedBusy)
            {
                _trayHost?.ShowBalloon("切换忙（已拒绝）", trigger.ErrorMessage ?? "已有切换正在进行，本次触发已忽略。", true);
                return;
            }

            if (trigger.RunResult is null)
            {
                _trayHost?.ShowBalloon("切换失败", trigger.ErrorMessage ?? "切换未能执行。", true);
                return;
            }

            var notice = DesktopTrayHost.DescribeOutcome(trigger.RunResult.Report, trigger.RunResult.LogError);
            _trayHost?.ShowBalloon(notice.Title, notice.Body, notice.IsWarningOrError);
        }
        catch (Exception ex)
        {
            _trayHost?.ShowBalloon("切换异常", ex.Message, true);
        }
    }

    private void ShowMainWindow()
    {
        if (_isExiting || _window is null)
        {
            return;
        }

        _window.ShowFromTray();
    }

    private void OnWindowHiddenToTray()
    {
        _trayHost?.ShowBalloon("SceneSwitch", "仍在后台托盘运行，双击托盘图标或右键菜单可恢复主窗口。", false);
    }

    private void ExitApplication()
    {
        if (_isExiting)
        {
            return;
        }

        _isExiting = true;
        if (_viewModel is not null)
        {
            _viewModel.ConfigUpdated -= OnConfigUpdated;
        }

        if (_hotkeyHost is not null)
        {
            _hotkeyHost.HotkeyPressed -= OnHotkeyPressed;
            _sceneByHotkeyId.Clear();
            _ownedSwitchHotkeyIds.Clear();
            _hotkeyHost.Dispose();
            _hotkeyHost = null;
        }

        if (_trayHost is not null)
        {
            _trayHost.Dispose();
            _trayHost = null;
        }

        if (_window is not null)
        {
            _window.AllowExit = true;
            _window.HiddenToTray -= OnWindowHiddenToTray;
            try
            {
                _window.Close();
            }
            catch (Exception)
            {
                // The window may already be closed during shutdown.
            }

            _window = null;
        }

        var guard = _instanceGuard;
        _instanceGuard = null;
        guard?.Dispose();

        Shutdown(0);
    }

    private void OnDispatcherUnhandledException(object sender, DispatcherUnhandledExceptionEventArgs e)
    {
        ReportUnhandledError("界面线程发生未处理异常", e.Exception);
        e.Handled = true;
    }

    private void OnDomainUnhandledException(object sender, UnhandledExceptionEventArgs e)
    {
        var exception = e.ExceptionObject as Exception;
        _startupLogger.Write("ERROR", "后台线程发生未处理异常", exception);
        if (_isSilentLaunch)
        {
            TryShowErrorBalloon($"后台线程发生未处理异常: {exception?.Message ?? "未知错误"}");
            return;
        }

        try
        {
            Dispatcher.BeginInvoke(new Action(() => ShowFriendlyError("后台线程发生未处理异常", exception)));
        }
        catch (Exception)
        {
            // The dispatcher may already be shutting down; ignore.
        }
    }

    private void OnUnobservedTaskException(object? sender, UnobservedTaskExceptionEventArgs e)
    {
        e.SetObserved();
        _startupLogger.Write("ERROR", "后台任务发生未观察异常", e.Exception);
        if (_isSilentLaunch)
        {
            TryShowErrorBalloon($"后台任务发生未观察异常: {e.Exception?.Message ?? "未知错误"}");
            return;
        }

        try
        {
            Dispatcher.BeginInvoke(new Action(() => ShowFriendlyError("后台任务发生未观察异常", e.Exception)));
        }
        catch (Exception)
        {
            // The dispatcher may already be shutting down; ignore.
        }
    }

    private void ReportUnhandledError(string title, Exception? exception)
    {
        _startupLogger.Write("ERROR", title, exception);
        if (_isSilentLaunch)
        {
            TryShowErrorBalloon($"{title}: {exception?.Message ?? "未知错误"}");
            return;
        }

        ShowFriendlyError(title, exception);
    }

    private void TryShowErrorBalloon(string message)
    {
        try
        {
            var trayHost = _trayHost;
            if (trayHost is null)
            {
                return;
            }

            if (Dispatcher.CheckAccess())
            {
                trayHost.ShowBalloon("SceneSwitch 异常", message, true);
            }
            else
            {
                Dispatcher.BeginInvoke(new Action(() => trayHost.ShowBalloon("SceneSwitch 异常", message, true)));
            }
        }
        catch (Exception)
        {
            // Never let error reporting throw or block startup/shutdown paths.
        }
    }

    private static void ShowFriendlyError(string title, Exception? exception)
    {
        var detail = exception?.Message ?? "未知错误";
        MessageBox.Show(
            $"{title}: {detail}\n\n应用会继续运行；如果界面失去响应，请关闭后重新启动。",
            "SceneSwitch",
            MessageBoxButton.OK,
            MessageBoxImage.Error);
    }
}
