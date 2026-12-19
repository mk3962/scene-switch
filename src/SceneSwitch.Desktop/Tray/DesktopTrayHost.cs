using System.Diagnostics;
using System.Windows.Threading;
using SceneSwitch.Application.Hotkeys;
using SceneSwitch.Desktop.Interop;
using SceneSwitch.Desktop.Services;
using SceneSwitch.Domain.Contracts;
using SceneSwitch.Domain.Models;

namespace SceneSwitch.Desktop.Tray;

/// <summary>Well-known kinds of entries in the desktop tray context menu.</summary>
public static class TrayMenuKinds
{
    /// <summary>Switches to one configured scene.</summary>
    public const string Scene = "Scene";

    /// <summary>Horizontal separator between scene items and utility items.</summary>
    public const string Separator = "Separator";

    /// <summary>Shows and activates the main window.</summary>
    public const string OpenMainWindow = "OpenMainWindow";

    /// <summary>Opens the log directory in Explorer.</summary>
    public const string OpenLogDirectory = "OpenLogDirectory";

    /// <summary>Exits the resident desktop application.</summary>
    public const string Exit = "Exit";
}

/// <summary>Pure description of one tray context-menu entry; built from configuration and unit-testable.</summary>
public sealed record TrayMenuDescriptor(string Kind, string Text, string? SceneId = null);

/// <summary>Concise tray balloon notification derived from a completed transition report.</summary>
public sealed record TrayOutcomeNotice(string Title, string Body, bool IsWarningOrError);

/// <summary>
/// Owns the resident <see cref="System.Windows.Forms.NotifyIcon"/> tray icon, its dynamic context menu,
/// and balloon notifications. Uses fully qualified WinForms and Drawing types to avoid namespace
/// collisions with WPF; DoubleClick brings the main window back and Exit delegates to the app.
/// </summary>
public sealed class DesktopTrayHost : IDisposable
{
    /// <summary>Tray tooltip text.</summary>
    public const string TrayTooltip = "SceneSwitch";

    private const string BedroomSceneId = "bedroom-office";
    private const string LivingroomSceneId = "livingroom-game";
    private const int BalloonTimeoutMs = 6000;

    private readonly string _logPath;
    private readonly Action _showMainWindow;
    private readonly Action<string> _switchScene;
    private readonly Action _exit;
    private readonly Dispatcher _dispatcher;
    private readonly System.Windows.Forms.NotifyIcon _notifyIcon;
    private System.Drawing.Icon? _ownedIcon;
    private System.Windows.Forms.ContextMenuStrip? _menu;
    private bool _disposed;

    /// <summary>Creates the tray icon and wires callbacks; the menu starts with the empty-config fallback.</summary>
    public DesktopTrayHost(string logPath, Action showMainWindow, Action<string> switchScene, Action exit)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(logPath);
        ArgumentNullException.ThrowIfNull(showMainWindow);
        ArgumentNullException.ThrowIfNull(switchScene);
        ArgumentNullException.ThrowIfNull(exit);

        _logPath = logPath;
        _showMainWindow = showMainWindow;
        _switchScene = switchScene;
        _exit = exit;
        _dispatcher = Dispatcher.CurrentDispatcher;

        var trayIcon = AppIconLoader.TryLoadDrawingIcon(out var ownsTrayIcon);
        if (ownsTrayIcon)
        {
            _ownedIcon = trayIcon;
        }

        _notifyIcon = new System.Windows.Forms.NotifyIcon
        {
            Icon = trayIcon,
            Text = TrayTooltip,
        };
        _notifyIcon.DoubleClick += OnDoubleClick;
        ApplyMenu(null);
        _notifyIcon.Visible = true;
    }

    /// <summary>
    /// Builds the pure menu descriptors for <paramref name="config"/>: dynamic scene items with
    /// hotkey annotations for the standard bedroom/livingroom scenes, then the utility entries.
    /// </summary>
    public static IReadOnlyList<TrayMenuDescriptor> BuildMenuDescriptors(SceneConfigFile? config)
    {
        var descriptors = new List<TrayMenuDescriptor>();
        if (config is not null)
        {
            var added = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            AddStandardScene(descriptors, added, config, BedroomSceneId, config.Hotkeys.SwitchBedroom);
            AddStandardScene(descriptors, added, config, LivingroomSceneId, config.Hotkeys.SwitchLivingroom);

            foreach (var (sceneId, scene) in config.Scenes)
            {
                if (!added.Add(sceneId))
                {
                    continue;
                }

                descriptors.Add(new TrayMenuDescriptor(TrayMenuKinds.Scene, FormatSceneLabel(scene.DisplayName, null), sceneId));
            }
        }

        if (descriptors.Count > 0)
        {
            descriptors.Add(new TrayMenuDescriptor(TrayMenuKinds.Separator, string.Empty));
        }

        descriptors.Add(new TrayMenuDescriptor(TrayMenuKinds.OpenMainWindow, "打开主窗口"));
        descriptors.Add(new TrayMenuDescriptor(TrayMenuKinds.OpenLogDirectory, "查看日志目录"));
        descriptors.Add(new TrayMenuDescriptor(TrayMenuKinds.Exit, "退出"));
        return descriptors;
    }

    /// <summary>Formats one scene entry label with an optional normalized hotkey annotation.</summary>
    public static string FormatSceneLabel(string displayName, string? normalizedHotkey) =>
        string.IsNullOrWhiteSpace(normalizedHotkey)
            ? $"切换到{displayName}"
            : $"切换到{displayName} ({normalizedHotkey})";

    /// <summary>Maps a transition report (and optional log failure) to a concise tray balloon notice.</summary>
    public static TrayOutcomeNotice DescribeOutcome(TransitionReport report, string? logError = null)
    {
        ArgumentNullException.ThrowIfNull(report);

        var detail = report.Errors.Count > 0
            ? report.Errors[0]
            : report.Warnings.Count > 0
                ? report.Warnings[0]
                : string.Empty;
        var body = $"场景 {report.SceneId}: {DesktopChineseLabels.FormatOutcomeName(report.Outcome.ToString())}";
        if (!string.IsNullOrWhiteSpace(detail))
        {
            body += $" — {detail}";
        }

        if (!string.IsNullOrWhiteSpace(logError))
        {
            body += $"（日志写入失败: {logError}）";
        }

        var isWarningOrError = DesktopReportFormatter.IsErrorOutcome(report.Outcome) ||
                               report.Outcome == TransitionOutcome.CommittedWithWarnings ||
                               !string.IsNullOrWhiteSpace(logError);
        return new TrayOutcomeNotice($"切换结果 · {DesktopChineseLabels.FormatOutcome(report.Outcome)}", body, isWarningOrError);
    }

    /// <summary>Rebuilds the context menu from the latest configuration; safe to call on any thread.</summary>
    public void UpdateMenu(SceneConfigFile? config)
    {
        if (_disposed)
        {
            return;
        }

        if (_dispatcher.CheckAccess())
        {
            ApplyMenu(config);
        }
        else
        {
            _dispatcher.BeginInvoke(new Action(() => ApplyMenu(config)));
        }
    }

    /// <summary>Shows a balloon notification; marshal-safe and never throws.</summary>
    public void ShowBalloon(string title, string text, bool isWarningOrError)
    {
        if (_disposed)
        {
            return;
        }

        if (!_dispatcher.CheckAccess())
        {
            _dispatcher.BeginInvoke(new Action(() => ShowBalloon(title, text, isWarningOrError)));
            return;
        }

        ShowBalloonCore(title, text, isWarningOrError);
    }

    /// <inheritdoc />
    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        try
        {
            _notifyIcon.DoubleClick -= OnDoubleClick;
            _notifyIcon.Visible = false;
            _notifyIcon.ContextMenuStrip = null;
            var menu = _menu;
            _menu = null;
            menu?.Dispose();
            _notifyIcon.Dispose();
        }
        catch (Exception)
        {
            // Tray teardown during shutdown must never throw.
        }
        finally
        {
            var ownedIcon = _ownedIcon;
            _ownedIcon = null;
            ownedIcon?.Dispose();
        }

        GC.SuppressFinalize(this);
    }

    private static void AddStandardScene(
        List<TrayMenuDescriptor> descriptors,
        HashSet<string> added,
        SceneConfigFile config,
        string sceneId,
        string? hotkeyText)
    {
        if (!config.Scenes.TryGetValue(sceneId, out var scene) || !added.Add(sceneId))
        {
            return;
        }

        var parse = HotkeyParser.Parse(hotkeyText);
        var normalized = parse.Success && parse.Binding is not null ? parse.Binding.Normalized : null;
        descriptors.Add(new TrayMenuDescriptor(TrayMenuKinds.Scene, FormatSceneLabel(scene.DisplayName, normalized), sceneId));
    }

    private void ApplyMenu(SceneConfigFile? config)
    {
        if (_disposed)
        {
            return;
        }

        var menu = new System.Windows.Forms.ContextMenuStrip();
        foreach (var descriptor in BuildMenuDescriptors(config))
        {
            switch (descriptor.Kind)
            {
                case TrayMenuKinds.Separator:
                    menu.Items.Add(new System.Windows.Forms.ToolStripSeparator());
                    break;

                case TrayMenuKinds.Scene:
                    var sceneId = descriptor.SceneId ?? string.Empty;
                    menu.Items.Add(CreateItem(descriptor.Text, () => _switchScene(sceneId)));
                    break;

                case TrayMenuKinds.OpenMainWindow:
                    menu.Items.Add(CreateItem(descriptor.Text, () => _showMainWindow()));
                    break;

                case TrayMenuKinds.OpenLogDirectory:
                    menu.Items.Add(CreateItem(descriptor.Text, OpenLogDirectory));
                    break;

                case TrayMenuKinds.Exit:
                    // Defer exit so the menu is not disposed while its own click handler is still on the stack.
                    menu.Items.Add(CreateItem(descriptor.Text, () => _dispatcher.BeginInvoke(new Action(() => _exit()))));
                    break;
            }
        }

        var previous = _menu;
        _menu = menu;
        _notifyIcon.ContextMenuStrip = menu;
        previous?.Dispose();
    }

    private System.Windows.Forms.ToolStripMenuItem CreateItem(string text, Action onClick)
    {
        var item = new System.Windows.Forms.ToolStripMenuItem(text);
        item.Click += (_, _) =>
        {
            try
            {
                onClick();
            }
            catch (Exception ex)
            {
                ShowBalloon("SceneSwitch 错误", ex.Message, true);
            }
        };
        return item;
    }

    private void OnDoubleClick(object? sender, EventArgs e)
    {
        try
        {
            _showMainWindow();
        }
        catch (Exception ex)
        {
            ShowBalloon("SceneSwitch 错误", ex.Message, true);
        }
    }

    private void OpenLogDirectory()
    {
        try
        {
            var directory = Path.GetDirectoryName(Path.GetFullPath(_logPath));
            if (string.IsNullOrWhiteSpace(directory) || !Directory.Exists(directory))
            {
                ShowBalloon("日志目录不存在", $"尚未生成日志：{_logPath}", false);
                return;
            }

            Process.Start(new ProcessStartInfo
            {
                FileName = "explorer.exe",
                Arguments = $"\"{directory}\"",
                UseShellExecute = true,
            });
        }
        catch (Exception ex)
        {
            ShowBalloon("无法打开日志目录", ex.Message, true);
        }
    }

    private void ShowBalloonCore(string title, string text, bool isWarningOrError)
    {
        if (_disposed || !_notifyIcon.Visible)
        {
            return;
        }

        try
        {
            var icon = isWarningOrError
                ? System.Windows.Forms.ToolTipIcon.Warning
                : System.Windows.Forms.ToolTipIcon.Info;
            _notifyIcon.ShowBalloonTip(BalloonTimeoutMs, Truncate(title, 63), Truncate(text, 255), icon);
        }
        catch (Exception)
        {
            // A failed balloon must never crash a background transition.
        }
    }

    private static string Truncate(string text, int maxLength) =>
        text.Length <= maxLength ? text : text[..(maxLength - 3)] + "...";
}
