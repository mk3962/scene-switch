using System.Collections.ObjectModel;
using System.Windows;
using SceneSwitch.Desktop.Services;
using SceneSwitch.Domain.Models;
using SceneSwitch.Infrastructure.Config;

namespace SceneSwitch.Desktop.ViewModels;

/// <summary>Result of one tray/hotkey triggered scene switch.</summary>
public sealed record DesktopSwitchTriggerResult(DesktopRunResult? RunResult, string? ErrorMessage, bool RejectedBusy);

/// <summary>Shell view model: navigation, first-run config bootstrap banner, and shared working config.</summary>
public sealed class MainViewModel : ObservableObject
{
    private readonly DesktopAppServices _services;
    private SceneConfigFile? _config;
    private string? _lastConfigError;
    private int _selectedPageIndex;
    private bool _isConfigMissing;
    private string _bootstrapMessage = string.Empty;
    private bool _bootstrapIsError;
    private string _bootstrapPathText = string.Empty;
    private bool _isBusy;
    private Task<bool>? _initializeTask;

    public MainViewModel(DesktopAppServices services)
    {
        ArgumentNullException.ThrowIfNull(services);
        _services = services;
        _bootstrapPathText = services.ConfigPath;

        Overview = new OverviewViewModel(this, services);
        Scenes = new ScenesViewModel(this, services);
        History = new HistoryViewModel(this, services);
        Settings = new SettingsViewModel(this, services);

        Pages =
        [
            new NavigationPageItem("总览", "Overview", Overview),
            new NavigationPageItem("场景配置", "Scenes", Scenes),
            new NavigationPageItem("切换历史", "History", History),
            new NavigationPageItem("设置与托盘", "Settings", Settings),
        ];

        CopyExampleCommand = new AsyncRelayCommand(CopyExampleAsync, () => !IsBusy);
        CaptureInitialSceneCommand = new AsyncRelayCommand(CaptureInitialSceneAsync, () => !IsBusy);
    }

    /// <summary>Raised on the UI thread whenever the working configuration is loaded or saved (null when missing).</summary>
    public event Action<SceneConfigFile?>? ConfigUpdated;

    public DesktopAppServices Services => _services;

    public string ConfigPath => _services.ConfigPath;

    public string LogPath => _services.LogPath;

    public OverviewViewModel Overview { get; }

    public ScenesViewModel Scenes { get; }

    public HistoryViewModel History { get; }

    public SettingsViewModel Settings { get; }

    public IReadOnlyList<NavigationPageItem> Pages { get; }

    public AsyncRelayCommand CopyExampleCommand { get; }

    public AsyncRelayCommand CaptureInitialSceneCommand { get; }

    public SceneConfigFile? Config
    {
        get => _config;
        private set
        {
            if (SetProperty(ref _config, value))
            {
                OnPropertyChanged(nameof(HasConfig));
                OnPropertyChanged(nameof(ConfigStatusText));
            }
        }
    }

    public bool HasConfig => Config is not null;

    public string? LastConfigError
    {
        get => _lastConfigError;
        private set
        {
            if (SetProperty(ref _lastConfigError, value))
            {
                OnPropertyChanged(nameof(ConfigStatusText));
            }
        }
    }

    public string ConfigStatusText => HasConfig
        ? "配置已加载"
        : IsConfigMissing ? "配置不存在" : $"配置加载失败: {LastConfigError}";

    public int SelectedPageIndex
    {
        get => _selectedPageIndex;
        set
        {
            if (SetProperty(ref _selectedPageIndex, value))
            {
                OnPropertyChanged(nameof(SelectedPage));
                OnPropertyChanged(nameof(SelectedPageKey));
            }
        }
    }

    public object? SelectedPage => SelectedPageIndex >= 0 && SelectedPageIndex < Pages.Count ? Pages[SelectedPageIndex].ViewModel : null;

    public string SelectedPageKey => SelectedPageIndex >= 0 && SelectedPageIndex < Pages.Count ? Pages[SelectedPageIndex].Key : "Overview";

    public bool IsConfigMissing
    {
        get => _isConfigMissing;
        private set
        {
            if (SetProperty(ref _isConfigMissing, value))
            {
                OnPropertyChanged(nameof(ShowBootstrapBanner));
                OnPropertyChanged(nameof(ConfigStatusText));
            }
        }
    }

    public bool ShowBootstrapBanner => IsConfigMissing;

    public string BootstrapPathText
    {
        get => _bootstrapPathText;
        private set => SetProperty(ref _bootstrapPathText, value);
    }

    public string BootstrapMessage
    {
        get => _bootstrapMessage;
        private set
        {
            if (SetProperty(ref _bootstrapMessage, value))
            {
                OnPropertyChanged(nameof(HasBootstrapMessage));
            }
        }
    }

    public bool HasBootstrapMessage => !string.IsNullOrWhiteSpace(BootstrapMessage);

    public bool BootstrapIsError
    {
        get => _bootstrapIsError;
        private set => SetProperty(ref _bootstrapIsError, value);
    }

    public bool IsBusy
    {
        get => _isBusy;
        private set
        {
            if (SetProperty(ref _isBusy, value))
            {
                CopyExampleCommand.RaiseCanExecuteChanged();
                CaptureInitialSceneCommand.RaiseCanExecuteChanged();
            }
        }
    }

    /// <summary>
    /// Loads the configuration from disk and refreshes all pages; repeated calls return the same task.
    /// Returns false on load error.
    /// </summary>
    public Task<bool> InitializeAsync() => _initializeTask ??= InitializeCoreAsync();

    private async Task<bool> InitializeCoreAsync()
    {
        var loaded = await LoadConfigAsync().ConfigureAwait(true);
        await Overview.RefreshSnapshotAsync().ConfigureAwait(true);
        if (!_services.Minimized)
        {
            await History.RefreshAsync().ConfigureAwait(true);
        }

        return loaded;
    }

    /// <summary>Reads the configuration file (or marks it missing) and synchronizes dependent view models.</summary>
    public async Task<bool> LoadConfigAsync()
    {
        try
        {
            if (!File.Exists(_services.ConfigPath))
            {
                Config = null;
                LastConfigError = null;
                IsConfigMissing = true;
                SyncAllPages();
                RaiseConfigUpdated();
                return false;
            }

            var loaded = await _services.Repository.LoadAsync(_services.ConfigPath, CancellationToken.None).ConfigureAwait(true);
            Config = loaded;
            LastConfigError = null;
            IsConfigMissing = false;
            SyncAllPages();
            RaiseConfigUpdated();
            return true;
        }
        catch (Exception ex) when (ex is SceneConfigException or IOException or UnauthorizedAccessException or System.Text.Json.JsonException)
        {
            Config = null;
            LastConfigError = ex.Message;
            IsConfigMissing = !File.Exists(_services.ConfigPath);
            SyncAllPages();
            RaiseConfigUpdated();
            return false;
        }
    }

    /// <summary>Updates the working configuration after an editor save and refreshes dependent pages.</summary>
    public void ApplyConfigFromEditor(SceneConfigFile updated)
    {
        ArgumentNullException.ThrowIfNull(updated);
        Config = updated;
        LastConfigError = null;
        IsConfigMissing = false;
        SyncAllPages();
        RaiseConfigUpdated();
    }

    /// <summary>
    /// Runs the configured scene through the existing overview async transition pipeline.
    /// Used by the tray menu and global hotkeys; never throws.
    /// </summary>
    public async Task<DesktopSwitchTriggerResult> SwitchSceneByIdAsync(string sceneId)
    {
        if (string.IsNullOrWhiteSpace(sceneId))
        {
            return new DesktopSwitchTriggerResult(null, "场景 ID 为空。", false);
        }

        var config = Config;
        if (config is null)
        {
            return new DesktopSwitchTriggerResult(null, "配置尚未加载，请先打开主窗口完成配置。", false);
        }

        if (!config.Scenes.ContainsKey(sceneId))
        {
            return new DesktopSwitchTriggerResult(null, $"未找到场景 '{sceneId}'。", false);
        }

        if (Overview.IsBusy)
        {
            return new DesktopSwitchTriggerResult(null, "已有切换正在进行，本次触发已忽略。", true);
        }

        var card = Overview.SceneCards.FirstOrDefault(
            c => string.Equals(c.Id, sceneId, StringComparison.OrdinalIgnoreCase));
        if (card is null)
        {
            card = Overview.RebuildSceneCard(sceneId);
        }

        if (card is null)
        {
            return new DesktopSwitchTriggerResult(null, $"场景 '{sceneId}' 无法在总览页中运行。", false);
        }

        await Overview.RunSceneAsync(card, dryRun: false).ConfigureAwait(true);
        if (Overview.LastRunResult is not null)
        {
            return new DesktopSwitchTriggerResult(Overview.LastRunResult, null, false);
        }

        return new DesktopSwitchTriggerResult(null, Overview.LastRunError ?? "切换未产生结果报告。", false);
    }

    /// <summary>Signals that the history log may have changed and should reload on next visit.</summary>
    public void NotifyHistoryChanged()
    {
        _ = History.RefreshAsync();
    }

    /// <summary>Explicit first-run action: copies the bundled example template to the resolved config path.</summary>
    private async Task CopyExampleAsync()
    {
        if (IsBusy)
        {
            return;
        }

        try
        {
            IsBusy = true;
            var examplePath = _services.BundledExamplePath ?? DesktopConfigBootstrap.FindBundledExamplePath(AppContext.BaseDirectory);
            if (examplePath is null)
            {
                SetBootstrapMessage("未找到随仓库提供的 docs/examples/scenes.example.json；请改用「从当前硬件采集初始场景」。", isError: true);
                return;
            }

            var result = await DesktopConfigBootstrap.CopyExampleAsync(examplePath, _services.ConfigPath, CancellationToken.None).ConfigureAwait(true);
            if (!result.Copied)
            {
                SetBootstrapMessage(result.Message, isError: true);
                return;
            }

            await ReloadAfterBootstrapAsync().ConfigureAwait(true);
            SetBootstrapMessage(result.Message, isError: false);
        }
        catch (Exception ex)
        {
            SetBootstrapMessage($"复制示例配置失败: {ex.Message}", isError: true);
        }
        finally
        {
            IsBusy = false;
        }
    }

    /// <summary>Explicit first-run action: captures the live hardware snapshot and writes it as the initial scene.</summary>
    private async Task CaptureInitialSceneAsync()
    {
        if (IsBusy)
        {
            return;
        }

        try
        {
            IsBusy = true;
            var snapshot = await _services.SnapshotService.CaptureAsync(["Virtual Display Driver"], CancellationToken.None).ConfigureAwait(true);
            var draft = DesktopSnapshotService.BuildSceneDraft("current-snapshot", "当前硬件快照", snapshot);
            var config = DesktopConfigFactory.CreateConfigWithScene(draft);
            await _services.Repository.SaveAsync(_services.ConfigPath, config, CancellationToken.None).ConfigureAwait(true);
            ApplyConfigFromEditor(config);
            SetBootstrapMessage($"已从当前硬件采集初始场景 'current-snapshot' 并写入 {_services.ConfigPath}", isError: false);
        }
        catch (Exception ex)
        {
            SetBootstrapMessage($"采集初始场景失败: {ex.Message}", isError: true);
        }
        finally
        {
            IsBusy = false;
        }
    }

    private async Task ReloadAfterBootstrapAsync()
    {
        var ok = await LoadConfigAsync().ConfigureAwait(true);
        if (!ok && LastConfigError is not null)
        {
            SetBootstrapMessage($"配置已复制但加载失败: {LastConfigError}", isError: true);
        }
    }

    private void SyncAllPages()
    {
        _services.ConfirmPendingHotkeyText = Config?.Hotkeys.ConfirmPending ?? DesktopConfigFactory.DefaultConfirmPendingHotkey;
        Overview.SyncScenes(Config);
        Scenes.LoadFromConfig();
        Settings.RefreshFromConfig();
    }

    private void RaiseConfigUpdated()
    {
        try
        {
            ConfigUpdated?.Invoke(Config);
        }
        catch (Exception)
        {
            // A tray refresh failure must never break configuration loading or saving.
        }
    }

    private void SetBootstrapMessage(string message, bool isError)
    {
        BootstrapMessage = message;
        BootstrapIsError = isError;
    }
}

/// <summary>One entry in the left navigation rail.</summary>
public sealed record NavigationPageItem(string Title, string Key, object ViewModel);
