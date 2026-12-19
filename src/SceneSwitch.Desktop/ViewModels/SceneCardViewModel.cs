using SceneSwitch.Desktop.Services;
using SceneSwitch.Domain.Models;

namespace SceneSwitch.Desktop.ViewModels;

/// <summary>Presentation wrapper for one scene card on the overview page with its own run commands.</summary>
public sealed class SceneCardViewModel : ObservableObject
{
    private bool _isSatisfied;

    public SceneCardViewModel(
        SceneDefinition scene,
        string? hotkeyText,
        bool isSatisfied,
        Func<SceneCardViewModel, bool, Task> runAsync,
        Func<bool> canRun)
    {
        ArgumentNullException.ThrowIfNull(scene);
        ArgumentNullException.ThrowIfNull(runAsync);
        ArgumentNullException.ThrowIfNull(canRun);
        Scene = scene;
        HotkeyText = hotkeyText ?? string.Empty;
        _isSatisfied = isSatisfied;
        DryRunCommand = new AsyncRelayCommand(() => runAsync(this, true), canRun);
        SwitchCommand = new AsyncRelayCommand(() => runAsync(this, false), canRun);
    }

    public SceneDefinition Scene { get; }

    public string Id => Scene.Id;

    public string DisplayName => Scene.DisplayName;

    public string Subtitle => $"{Scene.Id} · {Scene.Displays.Count} 显示器 · Steam {DesktopChineseLabels.FormatSteamMode(Scene.Steam.BigPicture)}";

    public string ConfirmText => Scene.RequireConfirm
        ? $"需确认（{Scene.ConfirmTimeoutSecs?.ToString() ?? "默认"} 秒）"
        : "无需确认";

    public string AudioText
    {
        get
        {
            var name = Scene.Audio.Match.FriendlyNameCore ?? Scene.Audio.Match.Id ?? "（未配置音频）";
            var volume = Scene.Audio.VolumePercent is { } v ? $"音量 {v}%" : "不改音量";
            return $"音频: {name} · {volume}";
        }
    }

    public string DisplayText => Scene.Displays.Count == 0
        ? "显示器: （无目标）"
        : "显示器: " + string.Join(" | ", Scene.Displays.Select(d =>
            $"{(d.Match.FriendlyName ?? d.Match.EdidKey ?? "?")} {d.Width}x{d.Height}@{d.RefreshHz}Hz {(d.Primary ? "主屏" : $"({d.PosX},{d.PosY})")}"));

    public string HotkeyText { get; }

    public bool HasHotkey => !string.IsNullOrWhiteSpace(HotkeyText);

    public bool IsSatisfied
    {
        get => _isSatisfied;
        set
        {
            if (SetProperty(ref _isSatisfied, value))
            {
                OnPropertyChanged(nameof(MatchBadgeText));
            }
        }
    }

    public string MatchBadgeText => IsSatisfied ? "与当前硬件匹配" : string.Empty;

    public AsyncRelayCommand DryRunCommand { get; }

    public AsyncRelayCommand SwitchCommand { get; }

    public void RaiseCanExecuteChanged()
    {
        DryRunCommand.RaiseCanExecuteChanged();
        SwitchCommand.RaiseCanExecuteChanged();
    }

}
