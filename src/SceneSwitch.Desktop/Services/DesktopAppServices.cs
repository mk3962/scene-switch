using SceneSwitch.Desktop.Interop;
using SceneSwitch.Domain.Contracts;
using SceneSwitch.Infrastructure.Config;
using SceneSwitch.Infrastructure.Logging;
using SceneSwitch.Infrastructure.Startup;

namespace SceneSwitch.Desktop.Services;

/// <summary>
/// Hand-wired composition root for the desktop shell (no DI container). Holds resolved config and
/// log paths plus the real repository, snapshot collector, autostart service, history reader, and
/// transition runner. Construction performs no filesystem or registry access.
/// </summary>
public sealed class DesktopAppServices
{
    private string _confirmPendingHotkeyText = DesktopConfigFactory.DefaultConfirmPendingHotkey;

    public DesktopAppServices(
        DesktopLaunchOptions options,
        string? bundledExamplePath = null,
        GlobalHotkeyHost? hotkeyHost = null)
        : this(
            options,
            bundledExamplePath,
            hotkeyHost,
            repository: null,
            snapshotService: null,
            autostartService: null,
            historyReader: null,
            logger: null,
            confirmationPrompt: null,
            transitionRunner: null)
    {
    }

    /// <summary>
    /// Creates a composition root with optional dependency overrides for hardware-free testing.
    /// </summary>
    public DesktopAppServices(
        DesktopLaunchOptions options,
        string? bundledExamplePath,
        GlobalHotkeyHost? hotkeyHost,
        ISceneRepository? repository = null,
        DesktopSnapshotService? snapshotService = null,
        IAutostartService? autostartService = null,
        JsonlTransitionHistoryReader? historyReader = null,
        JsonlTransitionLogger? logger = null,
        DesktopConfirmationPrompt? confirmationPrompt = null,
        DesktopTransitionRunner? transitionRunner = null)
    {
        ArgumentNullException.ThrowIfNull(options);

        ConfigPath = SceneConfigPaths.Resolve(options.ConfigPath);
        LogPath = string.IsNullOrWhiteSpace(options.LogFilePath)
            ? JsonlTransitionLogger.DefaultLogPath
            : Path.GetFullPath(options.LogFilePath);
        Minimized = options.Minimized;
        BundledExamplePath = bundledExamplePath;
        Repository = repository ?? new JsonSceneRepository();
        SnapshotService = snapshotService ?? new DesktopSnapshotService(
            new SceneSwitch.Infrastructure.Display.CcdDisplayBackend(),
            new SceneSwitch.Infrastructure.Audio.CoreAudioBackend(),
            new SceneSwitch.Infrastructure.Steam.SteamWin32Backend());
        AutostartService = autostartService ?? new WindowsRegistryAutostartService();
        HistoryReader = historyReader ?? new JsonlTransitionHistoryReader(LogPath);
        Logger = logger ?? new JsonlTransitionLogger(LogPath);
        ConfirmationPrompt = confirmationPrompt ?? new DesktopConfirmationPrompt(() => ConfirmPendingHotkeyText, hotkeyHost);
        TransitionRunner = transitionRunner ?? new DesktopTransitionRunner(Logger, ConfirmationPrompt, ConfigPath);
    }

    /// <summary>Resolved configuration file path (<c>--config</c> wins, otherwise the default path).</summary>
    public string ConfigPath { get; }

    /// <summary>Resolved JSONL transition history path.</summary>
    public string LogPath { get; }

    /// <summary>True when the app was launched with <c>--minimized</c>.</summary>
    public bool Minimized { get; }

    /// <summary>Optional bundled example template path discovered near the executable.</summary>
    public string? BundledExamplePath { get; }

    /// <summary>Latest configured confirm_pending hotkey text; read fresh by each PendingConfirm window.</summary>
    public string ConfirmPendingHotkeyText
    {
        get => Volatile.Read(ref _confirmPendingHotkeyText);
        set => Volatile.Write(ref _confirmPendingHotkeyText, value ?? string.Empty);
    }

    public ISceneRepository Repository { get; }

    public DesktopSnapshotService SnapshotService { get; }

    public IAutostartService AutostartService { get; }

    public JsonlTransitionHistoryReader HistoryReader { get; }

    public JsonlTransitionLogger Logger { get; }

    public DesktopConfirmationPrompt ConfirmationPrompt { get; }

    public DesktopTransitionRunner TransitionRunner { get; }
}
