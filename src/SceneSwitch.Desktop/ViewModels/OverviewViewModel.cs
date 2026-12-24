using System.Collections.ObjectModel;
using SceneSwitch.Application.Hotkeys;
using SceneSwitch.Desktop.Services;
using SceneSwitch.Domain.Models;
using SceneSwitch.Infrastructure.Matching;

namespace SceneSwitch.Desktop.ViewModels;

/// <summary>ViewModel for the overview page: scene cards, read-only snapshot summary, and last run banner.</summary>
public sealed class OverviewViewModel : ObservableObject
{
    private readonly MainViewModel _main;
    private readonly DesktopAppServices _services;
    private DesktopHardwareSnapshot? _snapshot;
    private bool _isBusy;
    private string _busyText = string.Empty;
    private string _bannerTitle = string.Empty;
    private string _bannerDetail = string.Empty;
    private bool _bannerIsError;
    private bool _hasBanner;
    private string _inferredSceneText = "尚未推断";
    private string _displaySummary = "（尚未采集）";
    private string _audioSummary = "（尚未采集）";
    private string _steamSummary = "（尚未采集）";
    private string _snapshotStatus = string.Empty;
    private string _configPath = string.Empty;
    private string _logPath = string.Empty;
    private bool _hasScenes;
    private string _emptyScenesMessage = "配置文件中还没有场景。";
    private DesktopRunResult? _lastRunResult;
    private string? _lastRunError;

    public OverviewViewModel(MainViewModel main, DesktopAppServices services)
    {
        ArgumentNullException.ThrowIfNull(main);
        ArgumentNullException.ThrowIfNull(services);
        _main = main;
        _services = services;
        _configPath = services.ConfigPath;
        _logPath = services.LogPath;

        RefreshSnapshotCommand = new AsyncRelayCommand(RefreshSnapshotAsync, () => !IsBusy);
        _main.SwitchCoordinator.TransitionStarted += OnTransitionStarted;
        _main.SwitchCoordinator.TransitionCompleted += OnTransitionCompleted;
    }

    public ObservableCollection<SceneCardViewModel> SceneCards { get; } = [];

    /// <summary>Latest read-only hardware snapshot, or null before the first capture.</summary>
    public DesktopHardwareSnapshot? Snapshot => _snapshot;

    /// <summary>Injects a snapshot directly; intended for headless unit tests only.</summary>
    internal void SetSnapshot(DesktopHardwareSnapshot? snapshot) => _snapshot = snapshot;

    public AsyncRelayCommand RefreshSnapshotCommand { get; }

    public bool IsBusy
    {
        get => _isBusy;
        private set
        {
            if (SetProperty(ref _isBusy, value))
            {
                OnPropertyChanged(nameof(IsIdle));
                RefreshSnapshotCommand.RaiseCanExecuteChanged();
                foreach (var card in SceneCards)
                {
                    card.RaiseCanExecuteChanged();
                }
            }
        }
    }

    public bool IsIdle => !IsBusy;

    public string BusyText
    {
        get => _busyText;
        private set
        {
            if (SetProperty(ref _busyText, value))
            {
                OnPropertyChanged(nameof(HasBusyText));
            }
        }
    }

    public bool HasBusyText => !string.IsNullOrWhiteSpace(BusyText);

    public string BannerTitle
    {
        get => _bannerTitle;
        private set => SetProperty(ref _bannerTitle, value);
    }

    public string BannerDetail
    {
        get => _bannerDetail;
        private set => SetProperty(ref _bannerDetail, value);
    }

    public bool BannerIsError
    {
        get => _bannerIsError;
        private set => SetProperty(ref _bannerIsError, value);
    }

    public bool HasBanner
    {
        get => _hasBanner;
        private set => SetProperty(ref _hasBanner, value);
    }

    public string InferredSceneText
    {
        get => _inferredSceneText;
        private set => SetProperty(ref _inferredSceneText, value);
    }

    public string DisplaySummary
    {
        get => _displaySummary;
        private set => SetProperty(ref _displaySummary, value);
    }

    public string AudioSummary
    {
        get => _audioSummary;
        private set => SetProperty(ref _audioSummary, value);
    }

    public string SteamSummary
    {
        get => _steamSummary;
        private set => SetProperty(ref _steamSummary, value);
    }

    public string SnapshotStatus
    {
        get => _snapshotStatus;
        private set => SetProperty(ref _snapshotStatus, value);
    }

    public string ConfigPath
    {
        get => _configPath;
        private set => SetProperty(ref _configPath, value);
    }

    public string LogPath
    {
        get => _logPath;
        private set => SetProperty(ref _logPath, value);
    }

    public bool HasScenes
    {
        get => _hasScenes;
        private set => SetProperty(ref _hasScenes, value);
    }

    public string EmptyScenesMessage
    {
        get => _emptyScenesMessage;
        private set => SetProperty(ref _emptyScenesMessage, value);
    }

    /// <summary>Result of the most recent real transition run, or null when nothing has run yet.</summary>
    public DesktopRunResult? LastRunResult
    {
        get => _lastRunResult;
        private set => SetProperty(ref _lastRunResult, value);
    }

    /// <summary>Readable error of the most recent run when no result report was produced.</summary>
    public string? LastRunError
    {
        get => _lastRunError;
        private set => SetProperty(ref _lastRunError, value);
    }

    /// <summary>Reloads the scene cards from the current working configuration.</summary>
    public void SyncScenes(SceneConfigFile? config)
    {
        SceneCards.Clear();
        if (config is null)
        {
            HasScenes = false;
            EmptyScenesMessage = "配置文件缺失：请先在顶部引导条复制示例配置或采集当前硬件快照。";
            return;
        }

        var ignoreDrivers = config.Defaults.IgnoreDisplayDrivers;
        var liveState = _snapshot?.ToLiveHardwareState();
        foreach (var scene in config.Scenes.Values)
        {
            var hotkey = ResolveHotkeyText(config, scene.Id);
            var satisfied = liveState is not null &&
                           LiveSceneInference.DisplaysSatisfied(scene, liveState, ignoreDrivers) &&
                           LiveSceneInference.AudioSatisfied(scene, liveState);
            SceneCards.Add(new SceneCardViewModel(
                scene,
                hotkey,
                satisfied,
                RunSceneAsync,
                () => !IsBusy));
        }

        HasScenes = SceneCards.Count > 0;
        EmptyScenesMessage = SceneCards.Count == 0 ? "配置文件中还没有场景。" : string.Empty;
        UpdateInferredScene(config);
    }

    /// <summary>Rebuilds the scene cards from the current configuration and returns the card for <paramref name="sceneId"/>.</summary>
    public SceneCardViewModel? RebuildSceneCard(string sceneId)
    {
        SyncScenes(_main.Config);
        return SceneCards.FirstOrDefault(c => string.Equals(c.Id, sceneId, StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>Collects a fresh read-only snapshot and refreshes the summary text.</summary>
    public async Task RefreshSnapshotAsync()
    {
        try
        {
            IsBusy = true;
            BusyText = "正在采集只读硬件快照…";
            var ignoreDrivers = _main.Config?.Defaults.IgnoreDisplayDrivers;
            _snapshot = await _services.SnapshotService.CaptureAsync(ignoreDrivers).ConfigureAwait(true);
            DisplaySummary = _snapshot.DisplaySummary;
            AudioSummary = _snapshot.AudioSummary;
            SteamSummary = _snapshot.SteamSummary;
            var warningText = _snapshot.Warnings.Count > 0
                ? " 告警: " + string.Join(" | ", _snapshot.Warnings)
                : string.Empty;
            SnapshotStatus = $"采集于 {_snapshot.CapturedAt:HH:mm:ss}{warningText}";
            SyncScenes(_main.Config);
            _main.Scenes.RefreshOptionsFromSnapshot();
        }
        catch (Exception ex)
        {
            SnapshotStatus = $"采集失败: {ex.Message}";
        }
        finally
        {
            BusyText = string.Empty;
            IsBusy = false;
        }
    }

    /// <summary>Runs the requested scene (dry-run or real) through <see cref="DesktopSwitchCoordinator"/>.</summary>
    public async Task RunSceneAsync(SceneCardViewModel card, bool dryRun)
    {
        ArgumentNullException.ThrowIfNull(card);
        if (IsBusy)
        {
            LastRunResult = null;
            LastRunError = "已有切换或预演正在执行，请等待其完成。";
            SetBanner("切换忙（已拒绝）", "已有切换或预演正在执行，请等待其完成。", isError: true);
            return;
        }

        var result = await _main.SwitchCoordinator.SwitchSceneAsync(card.Id, dryRun).ConfigureAwait(true);
        if (result.RunResult is null && result.ErrorMessage is not null)
        {
            LastRunResult = null;
            LastRunError = result.ErrorMessage;
            SetBanner(
                result.RejectedBusy ? "切换忙（已拒绝）" : "无法执行",
                result.ErrorMessage,
                isError: true);
        }
    }

    private void OnTransitionStarted(object? sender, SwitchTransitionEventArgs e) =>
        RunOnUiThread(() =>
        {
            IsBusy = true;
            BusyText = e.DryRun
                ? $"正在预演：{e.DisplayName}…"
                : $"正在切换到 {e.DisplayName}（执行中，其他按钮已禁用）…";
        });

    private void OnTransitionCompleted(object? sender, SwitchTransitionEventArgs e) =>
        RunOnUiThread(() =>
        {
            if (e.Result is not null)
            {
                LastRunResult = e.Result;
                LastRunError = null;
                var title = DesktopReportFormatter.FormatTitle(e.Result.Report, e.DryRun);
                var isError = DesktopReportFormatter.IsErrorOutcome(e.Result.Report.Outcome);
                var detail = DesktopReportFormatter.FormatDetail(e.Result.Report, e.Result.DurationMs, isError);
                if (e.Result.LogError is not null)
                {
                    detail += Environment.NewLine + $"日志写入失败: {e.Result.LogError}";
                }

                SetBanner(title, detail, isError || e.Result.LogError is not null);
            }
            else
            {
                LastRunResult = null;
                LastRunError = e.ErrorMessage ?? "切换未产生结果报告。";
                SetBanner(
                    e.RejectedBusy ? "切换忙（已拒绝）" : e.DryRun ? "预演失败" : "切换失败",
                    LastRunError,
                    isError: true);
            }

            BusyText = string.Empty;
            IsBusy = false;

            if (!e.RejectedBusy)
            {
                _main.NotifyHistoryChanged();
                _ = RefreshSnapshotAsync();
            }
        });

    private static void RunOnUiThread(Action action)
    {
        var dispatcher = System.Windows.Application.Current?.Dispatcher;
        if (dispatcher is not null && !dispatcher.CheckAccess())
        {
            _ = dispatcher.BeginInvoke(action);
            return;
        }

        action();
    }

    private void SetBanner(string title, string detail, bool isError)
    {
        BannerTitle = title;
        BannerDetail = detail;
        BannerIsError = isError;
        HasBanner = true;
    }

    private void UpdateInferredScene(SceneConfigFile config)
    {
        var inferred = LiveSceneInference.InferCurrentScene(config, _snapshot?.ToLiveHardwareState());
        if (inferred is null)
        {
            InferredSceneText = config.Scenes.Count == 0
                ? "配置中没有场景"
                : "未匹配到已配置场景（可刷新快照后查看）";
            return;
        }

        var name = config.Scenes.TryGetValue(inferred, out var scene) ? scene.DisplayName : inferred;
        InferredSceneText = $"{name} ({inferred})";
    }

    private static string ResolveHotkeyText(SceneConfigFile config, string sceneId)
    {
        if (string.Equals(sceneId, "bedroom-office", StringComparison.OrdinalIgnoreCase))
        {
            return HotkeyParser.GetHotkeyStatus(config.Hotkeys.SwitchBedroom);
        }

        if (string.Equals(sceneId, "livingroom-game", StringComparison.OrdinalIgnoreCase))
        {
            return HotkeyParser.GetHotkeyStatus(config.Hotkeys.SwitchLivingroom);
        }

        return string.Empty;
    }
}
