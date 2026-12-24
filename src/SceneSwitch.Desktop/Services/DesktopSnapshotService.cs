using SceneSwitch.Domain.Models;
using SceneSwitch.Infrastructure.Audio;
using SceneSwitch.Infrastructure.Display;
using SceneSwitch.Infrastructure.Matching;
using SceneSwitch.Infrastructure.Steam;

namespace SceneSwitch.Desktop.Services;

/// <summary>Read-only live hardware snapshot collected for the overview and scene recording.</summary>
public sealed record DesktopHardwareSnapshot(
    IReadOnlyList<DisplayMonitorInfo> ActiveMonitors,
    IReadOnlyList<DisplayMonitorInfo> AvailableMonitors,
    IReadOnlyList<AudioEndpointInfo> AudioEndpoints,
    AudioDefaultEndpoints DefaultAudioEndpoints,
    string? DefaultEndpointDisplayName,
    int? DefaultEndpointVolumePercent,
    bool SteamProcessRunning,
    bool SteamBigPictureActive,
    IReadOnlyList<string> Warnings,
    DateTimeOffset CapturedAt)
{
    /// <summary>Compact human-readable display summary for the overview page.</summary>
    public string DisplaySummary
    {
        get
        {
            if (ActiveMonitors.Count == 0)
            {
                return "（未检测到显示器）";
            }

            return string.Join("; ", ActiveMonitors.Select(m =>
                $"{(string.IsNullOrWhiteSpace(m.FriendlyName) ? m.EffectiveEdidKey : m.FriendlyName)} {(m.IsPrimary ? "[主屏] " : string.Empty)}{m.Width}×{m.Height}@{m.RefreshHz}Hz {m.DpiPercent}% 位于 ({m.PosX},{m.PosY}) 旋转 {m.RotationDeg}°"));
        }
    }

    /// <summary>Compact human-readable default audio endpoint summary.</summary>
    public string AudioSummary => DefaultAudioEndpoints.ConsoleId is null
        ? "（没有默认播放设备）"
        : $"{DefaultEndpointDisplayName ?? DefaultAudioEndpoints.ConsoleId}" +
          (DefaultEndpointVolumePercent is { } volume ? $"（音量 {volume}%）" : string.Empty);

    /// <summary>Compact Steam status summary.</summary>
    public string SteamSummary => SteamProcessRunning
        ? SteamBigPictureActive ? "运行中，大屏幕模式已激活" : "运行中，桌面模式"
        : "未运行";

    /// <summary>Projects this snapshot to Infrastructure matching types for live scene inference.</summary>
    public LiveHardwareState ToLiveHardwareState() => new(
        ActiveMonitors,
        AvailableMonitors,
        AudioEndpoints,
        DefaultAudioEndpoints,
        SteamBigPictureActive);
}

/// <summary>
/// Read-only collector over the existing hardware ACLs (display, audio, Steam). It never calls any
/// mutating backend method and never writes the system; failures are captured as warnings so a
/// single unavailable subsystem cannot crash the overview page.
/// </summary>
public sealed class DesktopSnapshotService
{
    private readonly IDisplayBackend _displayBackend;
    private readonly IAudioBackend _audioBackend;
    private readonly ISteamBackend _steamBackend;

    public DesktopSnapshotService(IDisplayBackend displayBackend, IAudioBackend audioBackend, ISteamBackend steamBackend)
    {
        ArgumentNullException.ThrowIfNull(displayBackend);
        ArgumentNullException.ThrowIfNull(audioBackend);
        ArgumentNullException.ThrowIfNull(steamBackend);
        _displayBackend = displayBackend;
        _audioBackend = audioBackend;
        _steamBackend = steamBackend;
    }

    /// <summary>Captures a read-only snapshot of the live machine state.</summary>
    public Task<DesktopHardwareSnapshot> CaptureAsync(
        IReadOnlyList<string>? ignoreDisplayDrivers = null,
        CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        var warnings = new List<string>();

        IReadOnlyList<DisplayMonitorInfo> active = [];
        IReadOnlyList<DisplayMonitorInfo> available = [];
        try
        {
            active = DisplayMatcher.FilterIgnored(_displayBackend.GetActiveMonitors(), ignoreDisplayDrivers);
            available = DisplayMatcher.FilterIgnored(_displayBackend.GetAvailableMonitors(), ignoreDisplayDrivers);
        }
        catch (Exception ex)
        {
            warnings.Add($"显示器快照不可用: {ex.Message}");
        }

        IReadOnlyList<AudioEndpointInfo> endpoints = [];
        var defaults = new AudioDefaultEndpoints(null, null, null);
        int? volumePercent = null;
        try
        {
            endpoints = _audioBackend.GetActiveRenderEndpoints();
            defaults = _audioBackend.GetDefaultEndpoints();
            if (!string.IsNullOrWhiteSpace(defaults.ConsoleId))
            {
                volumePercent = _audioBackend.GetMasterVolumePercent(defaults.ConsoleId);
            }
        }
        catch (Exception ex)
        {
            warnings.Add($"音频快照不可用: {ex.Message}");
        }

        var defaultEndpoint = endpoints.FirstOrDefault(e =>
            string.Equals(e.Id, defaults.ConsoleId, StringComparison.OrdinalIgnoreCase));

        var steamRunning = false;
        var bigPictureActive = false;
        try
        {
            steamRunning = _steamBackend.IsSteamProcessRunning();
            var windows = _steamBackend.GetVisibleTopLevelWindows();
            bigPictureActive = windows.Any(SteamBigPicturePolicy.IsBigPictureWindow);
        }
        catch (Exception ex)
        {
            warnings.Add($"Steam 快照不可用: {ex.Message}");
        }

        return Task.FromResult(new DesktopHardwareSnapshot(
            active,
            available,
            endpoints,
            defaults,
            defaultEndpoint?.DisplayName ?? defaultEndpoint?.FriendlyName,
            volumePercent,
            steamRunning,
            bigPictureActive,
            warnings,
            DateTimeOffset.Now));
    }

    /// <summary>
    /// Builds a new <see cref="SceneDefinition"/> draft from the live snapshot so the user can
    /// record the current hardware state as a scene without modifying the system.
    /// </summary>
    public static SceneDefinition BuildSceneDraft(
        string sceneId,
        string displayName,
        DesktopHardwareSnapshot snapshot)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(sceneId);
        ArgumentNullException.ThrowIfNull(snapshot);

        var displays = snapshot.ActiveMonitors
            .OrderByDescending(m => m.IsPrimary)
            .Select(m => new DisplayTarget(
                new DisplayMatchCriteria(m.EffectiveEdidKey, m.FriendlyName, m.MonitorDevicePath),
                m.IsPrimary,
                m.Width,
                m.Height,
                m.RefreshHz,
                m.PosX,
                m.PosY,
                m.RotationDeg,
                m.DpiPercent))
            .ToArray();

        var endpoint = snapshot.AudioEndpoints.FirstOrDefault(e =>
            string.Equals(e.Id, snapshot.DefaultAudioEndpoints.ConsoleId, StringComparison.OrdinalIgnoreCase));

        var audio = new AudioTarget(
            new AudioMatchCriteria(
                snapshot.DefaultAudioEndpoints.ConsoleId,
                endpoint?.CoreName,
                endpoint?.EffectiveAdapterName),
            SetCommunicationsRole: true,
            VolumePercent: null);

        return new SceneDefinition(
            sceneId,
            string.IsNullOrWhiteSpace(displayName) ? sceneId : displayName,
            RequireConfirm: true,
            ConfirmTimeoutSecs: null,
            displays,
            audio,
            new SteamPolicy(snapshot.SteamBigPictureActive ? SteamBigPictureMode.Open : SteamBigPictureMode.Keep));
    }
}
