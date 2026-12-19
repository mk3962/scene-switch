using SceneSwitch.Domain.Models;
using SceneSwitch.Infrastructure.Audio;
using SceneSwitch.Infrastructure.Display;

namespace SceneSwitch.Desktop.Services;

/// <summary>
/// Pure read-only inference of which configured scene best matches the live hardware snapshot.
/// Used by the overview page to show the currently active scene without mutating anything.
/// </summary>
public static class DesktopSceneInference
{
    /// <summary>Returns the best matching scene id, or null when no configured scene matches.</summary>
    public static string? InferCurrentScene(SceneConfigFile? config, DesktopHardwareSnapshot? snapshot)
    {
        if (config is null || snapshot is null)
        {
            return null;
        }

        string? bestSceneId = null;
        var bestScore = 0;

        foreach (var scene in config.Scenes.Values)
        {
            var score = ScoreScene(scene, snapshot, config.Defaults.IgnoreDisplayDrivers);
            if (score > bestScore)
            {
                bestScore = score;
                bestSceneId = scene.Id;
            }
        }

        return bestSceneId;
    }

    /// <summary>Returns true when every display target of <paramref name="scene"/> matches the live topology.</summary>
    public static bool DisplaysSatisfied(SceneDefinition scene, DesktopHardwareSnapshot snapshot, IReadOnlyList<string>? ignoreDrivers)
    {
        ArgumentNullException.ThrowIfNull(scene);
        ArgumentNullException.ThrowIfNull(snapshot);

        var active = DisplayMatcher.FilterIgnored(snapshot.ActiveMonitors, ignoreDrivers);
        foreach (var target in scene.Displays)
        {
            var match = DisplayMatcher.Match(target.Match, snapshot.AvailableMonitors.Count > 0 ? snapshot.AvailableMonitors : active, ignoreDrivers);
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
    public static bool AudioSatisfied(SceneDefinition scene, DesktopHardwareSnapshot snapshot)
    {
        ArgumentNullException.ThrowIfNull(scene);
        ArgumentNullException.ThrowIfNull(snapshot);

        if (scene.Audio is null)
        {
            return true;
        }

        var defaultId = snapshot.DefaultAudioEndpoints.ConsoleId;
        if (string.IsNullOrWhiteSpace(defaultId))
        {
            return false;
        }

        var match = AudioEndpointMatcher.Match(scene.Audio.Match, snapshot.AudioEndpoints);
        return match.IsMatched && match.Endpoint is not null &&
               string.Equals(match.Endpoint.Id, defaultId, StringComparison.OrdinalIgnoreCase);
    }

    private static int ScoreScene(SceneDefinition scene, DesktopHardwareSnapshot snapshot, IReadOnlyList<string>? ignoreDrivers)
    {
        var displays = DisplaysSatisfied(scene, snapshot, ignoreDrivers);
        var audio = AudioSatisfied(scene, snapshot);
        if (displays && audio)
        {
            var steamPenalty = scene.Steam.BigPicture == SteamBigPictureMode.Open && !snapshot.SteamBigPictureActive ? 1 : 0;
            return 3 - steamPenalty;
        }

        if (displays)
        {
            return 1;
        }

        return 0;
    }
}
