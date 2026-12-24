using SceneSwitch.Domain.Models;
using SceneSwitch.Infrastructure.Audio;
using SceneSwitch.Infrastructure.Display;

namespace SceneSwitch.Infrastructure.Matching;

/// <summary>
/// Hardware state snapshot projected to Infrastructure matching types for pure read-only
/// scene inference without leaking matcher calls into UI view models.
/// </summary>
public sealed record LiveHardwareState(
    IReadOnlyList<DisplayMonitorInfo> ActiveMonitors,
    IReadOnlyList<DisplayMonitorInfo> AvailableMonitors,
    IReadOnlyList<AudioEndpointInfo> AudioEndpoints,
    AudioDefaultEndpoints DefaultAudioEndpoints,
    bool SteamBigPictureActive);

/// <summary>
/// Pure read-only inference of which configured scene best matches the live hardware state.
/// Encapsulates display and audio matcher orchestration inside Infrastructure.
/// </summary>
public static class LiveSceneInference
{
    /// <summary>Returns the best matching scene id, or null when no configured scene matches.</summary>
    public static string? InferCurrentScene(SceneConfigFile? config, LiveHardwareState? state)
    {
        if (config is null || state is null)
        {
            return null;
        }

        string? bestSceneId = null;
        var bestScore = 0;

        foreach (var scene in config.Scenes.Values)
        {
            var score = ScoreScene(scene, state, config.Defaults.IgnoreDisplayDrivers);
            if (score > bestScore)
            {
                bestScore = score;
                bestSceneId = scene.Id;
            }
        }

        return bestSceneId;
    }

    /// <summary>Returns true when every display target of <paramref name="scene"/> matches the live topology.</summary>
    public static bool DisplaysSatisfied(
        SceneDefinition scene,
        LiveHardwareState state,
        IReadOnlyList<string>? ignoreDrivers)
    {
        ArgumentNullException.ThrowIfNull(scene);
        ArgumentNullException.ThrowIfNull(state);

        var active = DisplayMatcher.FilterIgnored(state.ActiveMonitors, ignoreDrivers);
        var candidates = state.AvailableMonitors.Count > 0 ? state.AvailableMonitors : active;
        foreach (var target in scene.Displays)
        {
            var match = DisplayMatcher.Match(target.Match, candidates, ignoreDrivers);
            if (!match.IsMatched || match.Monitor is null)
            {
                return false;
            }

            var live = active.FirstOrDefault(m =>
                string.Equals(m.MonitorDevicePath, match.Monitor.MonitorDevicePath, StringComparison.OrdinalIgnoreCase));
            if (live is null ||
                live.Width != target.Width ||
                live.Height != target.Height ||
                live.RefreshHz != target.RefreshHz ||
                live.PosX != target.PosX ||
                live.PosY != target.PosY ||
                live.RotationDeg != target.RotationDeg ||
                live.DpiPercent != target.DpiPercent ||
                live.IsPrimary != target.Primary)
            {
                return false;
            }
        }

        // Any extra active monitor means the live topology has not been reconciled to the scene yet.
        return active.Count == scene.Displays.Count;
    }

    /// <summary>Returns true when the live default render endpoint satisfies the scene's audio match criteria.</summary>
    public static bool AudioSatisfied(SceneDefinition scene, LiveHardwareState state)
    {
        ArgumentNullException.ThrowIfNull(scene);
        ArgumentNullException.ThrowIfNull(state);

        if (scene.Audio is null)
        {
            return true;
        }

        var defaultId = state.DefaultAudioEndpoints.ConsoleId;
        if (string.IsNullOrWhiteSpace(defaultId))
        {
            return false;
        }

        var match = AudioEndpointMatcher.Match(scene.Audio.Match, state.AudioEndpoints);
        return match.IsMatched && match.Endpoint is not null &&
               string.Equals(match.Endpoint.Id, defaultId, StringComparison.OrdinalIgnoreCase);
    }

    private static int ScoreScene(SceneDefinition scene, LiveHardwareState state, IReadOnlyList<string>? ignoreDrivers)
    {
        var displays = DisplaysSatisfied(scene, state, ignoreDrivers);
        var audio = AudioSatisfied(scene, state);
        if (displays && audio)
        {
            var steamPenalty = scene.Steam.BigPicture == SteamBigPictureMode.Open && !state.SteamBigPictureActive ? 1 : 0;
            return 3 - steamPenalty;
        }

        return displays ? 1 : 0;
    }
}
