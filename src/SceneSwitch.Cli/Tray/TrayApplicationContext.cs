using System.Diagnostics;
using SceneSwitch.Application;
using SceneSwitch.Application.Hotkeys;
using SceneSwitch.Cli.Hotkeys;
using SceneSwitch.Domain.Contracts;
using SceneSwitch.Domain.Models;
using SceneSwitch.Infrastructure.Audio;
using SceneSwitch.Infrastructure.Display;
using SceneSwitch.Infrastructure.Logging;
using SceneSwitch.Infrastructure.Steam;

namespace SceneSwitch.Cli.Tray;

/// <summary>Concise tray balloon notification derived from a completed transition report.</summary>
public sealed record TrayOutcomeSummary(string Title, string Body, ToolTipIcon Icon);

/// <summary>
/// Tray resident application context: owns the tray icon, context menu, global switch hotkeys,
/// background transition execution, JSONL logging, and topmost PendingConfirm dialog integration.
/// </summary>
public sealed class TrayApplicationContext : ApplicationContext
{
    private const string TrayTooltip = "scene-switch";
    private const string BedroomHotkeyName = "switch_bedroom";
    private const string LivingroomHotkeyName = "switch_livingroom";
    private const int BalloonTimeoutMs = 6000;

    private readonly SceneConfigFile _config;
    private readonly string _configPath;
    private readonly JsonlTransitionLogger _logger;
    private readonly NotifyIcon _notifyIcon;
    private readonly ContextMenuStrip _menu;
    private readonly Control _uiMarshalControl;
    private readonly GlobalHotkeyWindow _hotkeyWindow;
    private readonly TransitionOrchestrator _orchestrator;
    private readonly CancellationTokenSource _lifetimeCts = new();
    private readonly HotkeyBinding? _bedroomBinding;
    private readonly HotkeyBinding? _livingroomBinding;
    private int _transitionBusy;
    private bool _disposed;

    /// <summary>Initializes the tray context, registers hotkeys, and shows the tray icon.</summary>
    public TrayApplicationContext(SceneConfigFile config, string configPath, string? logFilePath)
    {
        _config = config ?? throw new ArgumentNullException(nameof(config));
        _configPath = configPath;
        _logger = new JsonlTransitionLogger(logFilePath);

        _uiMarshalControl = new Control();
        _ = _uiMarshalControl.Handle;

        _bedroomBinding = ParseOptionalBinding(config.Hotkeys.SwitchBedroom, out _);
        _livingroomBinding = ParseOptionalBinding(config.Hotkeys.SwitchLivingroom, out _);
        var confirmBinding = ParseOptionalBinding(config.Hotkeys.ConfirmPending, out var confirmError);

        var registry = new ActionRegistry(
        [
            new CcdDisplayAction(new CcdDisplayBackend(), config.Defaults.IgnoreDisplayDrivers),
            new CoreAudioAction(new CoreAudioBackend()),
            new SteamBigPictureAction(new SteamWin32Backend()),
        ]);
        var prompt = new TrayConfirmationPrompt(
            _uiMarshalControl,
            confirmBinding,
            confirmBinding?.Normalized ?? config.Hotkeys.ConfirmPending ?? string.Empty);
        _orchestrator = new TransitionOrchestrator(registry, prompt);

        _menu = BuildContextMenu(config);

        _notifyIcon = new NotifyIcon
        {
            Icon = SystemIcons.Application,
            Text = TrayTooltip,
            Visible = true,
            ContextMenuStrip = _menu,
        };
        _notifyIcon.DoubleClick += (_, _) => ShowBalloon("scene-switch", "请通过右键菜单或全局热键切换场景。");

        _hotkeyWindow = new GlobalHotkeyWindow();
        _hotkeyWindow.HotkeyPressed += OnHotkeyPressed;

        var startupWarnings = new List<string>();
        RegisterSwitchHotkey(BedroomHotkeyName, _bedroomBinding, config.Hotkeys.SwitchBedroom, startupWarnings);
        RegisterSwitchHotkey(LivingroomHotkeyName, _livingroomBinding, config.Hotkeys.SwitchLivingroom, startupWarnings);
        if (confirmBinding is null)
        {
            startupWarnings.Add($"confirm_pending hotkey is invalid: {confirmError}");
        }

        if (startupWarnings.Count > 0)
        {
            ShowBalloon("scene-switch 热键告警", string.Join(" ", startupWarnings), ToolTipIcon.Warning);
        }
        else
        {
            ShowBalloon(
                "scene-switch 已启动",
                $"卧室: {_bedroomBinding?.Normalized}  客厅: {_livingroomBinding?.Normalized}  确认: {confirmBinding?.Normalized}",
                ToolTipIcon.Info);
        }
    }

    /// <summary>Formats a context-menu entry for one scene with its configured hotkey label.</summary>
    public static string FormatSceneMenuLabel(string displayName, HotkeyBinding? binding) =>
        binding is null
            ? $"切换到{displayName}"
            : $"切换到{displayName} ({binding.Normalized})";

    /// <summary>Maps a transition report outcome to a concise tray notification.</summary>
    public static TrayOutcomeSummary DescribeOutcome(TransitionReport report)
    {
        ArgumentNullException.ThrowIfNull(report);

        var detail = report.Errors.Count > 0
            ? report.Errors[0]
            : report.Warnings.Count > 0
                ? report.Warnings[0]
                : string.Empty;
        var suffix = string.IsNullOrEmpty(detail) ? string.Empty : $" {detail}";

        return report.Outcome switch
        {
            TransitionOutcome.Committed => new TrayOutcomeSummary(
                "切换完成 (Committed)",
                $"场景 {report.SceneId} 已切换成功。",
                ToolTipIcon.Info),
            TransitionOutcome.CommittedWithWarnings => new TrayOutcomeSummary(
                "切换完成，含告警 (CommittedWithWarnings)",
                $"场景 {report.SceneId} 已切换，但有告警。{suffix}".Trim(),
                ToolTipIcon.Warning),
            TransitionOutcome.NoOpAlreadySatisfied => new TrayOutcomeSummary(
                "无需切换 (NoOpAlreadySatisfied)",
                $"场景 {report.SceneId} 已处于目标状态。",
                ToolTipIcon.Info),
            TransitionOutcome.DryRunPlanned => new TrayOutcomeSummary(
                "演练计划 (DryRunPlanned)",
                $"场景 {report.SceneId} 仅生成计划，未改动系统。",
                ToolTipIcon.Info),
            TransitionOutcome.PreflightFailed => new TrayOutcomeSummary(
                "前置检查失败 (PreflightFailed)",
                $"场景 {report.SceneId} 未切换。{suffix}".Trim(),
                ToolTipIcon.Error),
            TransitionOutcome.RolledBackTimeout => new TrayOutcomeSummary(
                "已回滚：确认超时 (RolledBackTimeout)",
                $"场景 {report.SceneId} 确认超时，已还原先前状态。{suffix}".Trim(),
                ToolTipIcon.Warning),
            TransitionOutcome.RolledBackCancelled => new TrayOutcomeSummary(
                "已回滚：已取消 (RolledBackCancelled)",
                $"场景 {report.SceneId} 已取消并还原先前状态。{suffix}".Trim(),
                ToolTipIcon.Warning),
            TransitionOutcome.RolledBackError => new TrayOutcomeSummary(
                "已回滚：执行失败 (RolledBackError)",
                $"场景 {report.SceneId} 执行失败，已还原先前状态。{suffix}".Trim(),
                ToolTipIcon.Error),
            TransitionOutcome.RollbackPartialFailure => new TrayOutcomeSummary(
                "回滚不完整 (RollbackPartialFailure)",
                $"场景 {report.SceneId} 回滚部分失败，请人工恢复。{suffix}".Trim(),
                ToolTipIcon.Error),
            TransitionOutcome.RejectedBusy => new TrayOutcomeSummary(
                "切换被拒绝 (RejectedBusy)",
                "已有切换正在进行，本次触发已忽略。",
                ToolTipIcon.Warning),
            _ => new TrayOutcomeSummary(
                $"切换结果 ({report.Outcome})",
                $"场景 {report.SceneId}: {report.Outcome}",
                ToolTipIcon.Info),
        };
    }

    private ContextMenuStrip BuildContextMenu(SceneConfigFile config)
    {
        var menu = new ContextMenuStrip();
        var sceneEntries = new (string SceneId, HotkeyBinding? Binding)[]
        {
            ("bedroom-office", _bedroomBinding),
            ("livingroom-game", _livingroomBinding),
        };

        var added = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var (sceneId, binding) in sceneEntries)
        {
            if (!config.Scenes.TryGetValue(sceneId, out var scene))
            {
                continue;
            }

            added.Add(sceneId);
            var label = FormatSceneMenuLabel(scene.DisplayName, binding);
            var item = new ToolStripMenuItem(label);
            item.Click += (_, _) => StartTransition(sceneId, scene.DisplayName);
            menu.Items.Add(item);
        }

        foreach (var (sceneId, scene) in config.Scenes)
        {
            if (added.Contains(sceneId))
            {
                continue;
            }

            var item = new ToolStripMenuItem(FormatSceneMenuLabel(scene.DisplayName, null));
            item.Click += (_, _) => StartTransition(sceneId, scene.DisplayName);
            menu.Items.Add(item);
        }

        menu.Items.Add(new ToolStripSeparator());

        var openLogItem = new ToolStripMenuItem("查看日志目录");
        openLogItem.Click += (_, _) => OpenLogDirectory();
        menu.Items.Add(openLogItem);

        var exitItem = new ToolStripMenuItem("退出");
        exitItem.Click += (_, _) => ExitThread();
        menu.Items.Add(exitItem);
        return menu;
    }

    private void RegisterSwitchHotkey(
        string name,
        HotkeyBinding? binding,
        string? configuredText,
        List<string> warnings)
    {
        if (binding is null)
        {
            warnings.Add($"{name} hotkey '{configuredText}' is invalid.");
            return;
        }

        var result = _hotkeyWindow.TryRegister(name, binding);
        if (!result.Success)
        {
            warnings.Add(result.Error ?? $"Failed to register hotkey '{name}'.");
        }
    }

    private void OnHotkeyPressed(string name)
    {
        try
        {
            var sceneId = name switch
            {
                BedroomHotkeyName => "bedroom-office",
                LivingroomHotkeyName => "livingroom-game",
                _ => null,
            };
            if (sceneId is null || !_config.Scenes.TryGetValue(sceneId, out var scene))
            {
                return;
            }

            StartTransition(sceneId, scene.DisplayName);
        }
        catch (Exception ex)
        {
            ShowBalloon("scene-switch 错误", ex.Message, ToolTipIcon.Error);
        }
    }

    private void StartTransition(string sceneId, string displayName)
    {
        if (Volatile.Read(ref _transitionBusy) != 0 ||
            Interlocked.CompareExchange(ref _transitionBusy, 1, 0) != 0)
        {
            ShowBalloon(
                "切换被拒绝 (RejectedBusy)",
                "已有切换正在进行，本次触发已忽略。",
                ToolTipIcon.Warning);
            return;
        }

        if (!_config.Scenes.TryGetValue(sceneId, out var scene))
        {
            Interlocked.Exchange(ref _transitionBusy, 0);
            ShowBalloon("切换失败", $"未找到场景 '{sceneId}'。", ToolTipIcon.Error);
            return;
        }

        _ = Task.Run(async () =>
        {
            var stopwatch = Stopwatch.StartNew();
            TransitionReport report;
            try
            {
                report = await _orchestrator.ApplyAsync(scene, _config.Defaults, dryRun: false, _lifetimeCts.Token).ConfigureAwait(false);
            }
            catch (Exception ex)
            {
                stopwatch.Stop();
                Interlocked.Exchange(ref _transitionBusy, 0);
                ShowBalloonOnUi($"切换异常：{displayName}", ex.Message, ToolTipIcon.Error);
                return;
            }

            stopwatch.Stop();
            string? logError = null;
            try
            {
                var logContext = new JsonlLogContext(
                    Mode: "tray",
                    ConfigPath: _configPath,
                    DurationMs: stopwatch.ElapsedMilliseconds);
                var logResult = await _logger.AppendAsync(report, logContext, CancellationToken.None).ConfigureAwait(false);
                if (!logResult.Succeeded)
                {
                    logError = logResult.Error;
                }
            }
            catch (Exception ex)
            {
                logError = ex.Message;
            }

            Interlocked.Exchange(ref _transitionBusy, 0);

            var summary = DescribeOutcome(report);
            var body = logError is null
                ? summary.Body
                : $"{summary.Body} (日志写入失败: {logError})";
            ShowBalloonOnUi(summary.Title, body, summary.Icon);
        });
    }

    private void OpenLogDirectory()
    {
        try
        {
            var directory = Path.GetDirectoryName(_logger.LogPath);
            if (string.IsNullOrEmpty(directory) || !Directory.Exists(directory))
            {
                ShowBalloon(
                    "日志目录不存在",
                    $"尚未生成日志：{_logger.LogPath}",
                    ToolTipIcon.Info);
                return;
            }

            var startInfo = new ProcessStartInfo
            {
                FileName = "explorer.exe",
                Arguments = $"\"{directory}\"",
                UseShellExecute = true,
            };
            Process.Start(startInfo);
        }
        catch (Exception ex)
        {
            ShowBalloon("无法打开日志目录", ex.Message, ToolTipIcon.Warning);
        }
    }

    private void ShowBalloon(string title, string body, ToolTipIcon icon = ToolTipIcon.Info)
    {
        if (_disposed || _notifyIcon is null || !_notifyIcon.Visible)
        {
            return;
        }

        _notifyIcon.ShowBalloonTip(
            BalloonTimeoutMs,
            Truncate(title, 63),
            Truncate(body, 255),
            icon);
    }

    private void ShowBalloonOnUi(string title, string body, ToolTipIcon icon)
    {
        try
        {
            if (_disposed || _uiMarshalControl.IsDisposed || !_uiMarshalControl.IsHandleCreated)
            {
                return;
            }

            _uiMarshalControl.BeginInvoke(new Action(() => ShowBalloon(title, body, icon)));
        }
        catch (ObjectDisposedException)
        {
        }
        catch (InvalidOperationException)
        {
        }
    }

    private static string Truncate(string text, int maxLength) =>
        text.Length <= maxLength ? text : text[..(maxLength - 3)] + "...";

    private static HotkeyBinding? ParseOptionalBinding(string? configured, out string? error)
    {
        var result = HotkeyParser.Parse(configured);
        error = result.Error;
        return result.Success ? result.Binding : null;
    }

    /// <inheritdoc />
    protected override void Dispose(bool disposing)
    {
        if (!_disposed)
        {
            _disposed = true;
            if (disposing)
            {
                _lifetimeCts.Cancel();
                _hotkeyWindow.HotkeyPressed -= OnHotkeyPressed;
                _hotkeyWindow.Dispose();
                _notifyIcon.Visible = false;
                _notifyIcon.Dispose();
                _menu.Dispose();
                _uiMarshalControl.Dispose();
            }
        }

        base.Dispose(disposing);
    }
}
