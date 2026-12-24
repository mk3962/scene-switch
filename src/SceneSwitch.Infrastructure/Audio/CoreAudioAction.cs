using SceneSwitch.Domain.Contracts;
using SceneSwitch.Domain.Models;

namespace SceneSwitch.Infrastructure.Audio;

/// <summary>
/// Switches the Windows default render endpoint for Console, Multimedia, and optionally
/// Communications roles. Waits for HDMI endpoints that appear only after display switching.
/// </summary>
public sealed class CoreAudioAction : ISwitchAction
{
    private const int DefaultAudioWaitTimeoutSecs = 8;
    private const string SnapshotConsoleKey = "default.console";
    private const string SnapshotMultimediaKey = "default.multimedia";
    private const string SnapshotCommunicationsKey = "default.communications";
    private const string SnapshotEndpointCountKey = "active.count";
    private const string SnapshotVolumeSuffix = "volume_percent";
    private static readonly TimeSpan DefaultPollInterval = TimeSpan.FromMilliseconds(250);

    private readonly IAudioBackend _backend;
    private readonly TimeSpan _pollInterval;
    private readonly TimeProvider _timeProvider;
    private readonly List<AppliedVolumeBackup> _appliedVolumeBackup = [];

    public CoreAudioAction(IAudioBackend backend, TimeSpan? pollInterval = null, TimeProvider? timeProvider = null)
    {
        ArgumentNullException.ThrowIfNull(backend);
        _backend = backend;
        _pollInterval = pollInterval is { } interval && interval > TimeSpan.Zero ? interval : DefaultPollInterval;
        _timeProvider = timeProvider ?? TimeProvider.System;
    }

    public string Id => "audio";

    public ActionPhase Phase => ActionPhase.PreConfirm;

    public int Order => 20;

    public Task<PreflightResult> PreflightAsync(SceneDefinition target, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(target);
        ct.ThrowIfCancellationRequested();

        if (target.Audio?.VolumePercent is { } volumePercent && (volumePercent < 0 || volumePercent > 100))
        {
            return Task.FromResult(PreflightResult.Failed(
                $"audio.volume_percent {volumePercent} is outside the allowed range 0..100."));
        }

        // Audio endpoints (e.g. living room HDMI audio) may only appear after the display switch,
        // so preflight must never block on endpoint availability.
        return Task.FromResult(PreflightResult.Ok());
    }

    public Task<ActionSnapshot> CaptureAsync(CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();

        var defaults = _backend.GetDefaultEndpoints();
        var endpoints = _backend.GetActiveRenderEndpoints();
        var state = new Dictionary<string, string?>(StringComparer.Ordinal)
        {
            [SnapshotConsoleKey] = defaults.ConsoleId,
            [SnapshotMultimediaKey] = defaults.MultimediaId,
            [SnapshotCommunicationsKey] = defaults.CommunicationsId,
            [SnapshotEndpointCountKey] = endpoints.Count.ToString(System.Globalization.CultureInfo.InvariantCulture),
        };

        for (var i = 0; i < endpoints.Count; i++)
        {
            var prefix = $"active.{i}";
            state[$"{prefix}.id"] = endpoints[i].Id;
            state[$"{prefix}.name"] = endpoints[i].FriendlyName;
            state[$"{prefix}.adapter"] = endpoints[i].AdapterName;

            // Volume capture is best-effort: a failing endpoint must never block display/audio capture.
            if (TryGetVolume(endpoints[i].Id) is { } volume)
            {
                state[$"{prefix}.{SnapshotVolumeSuffix}"] = volume.ToString(System.Globalization.CultureInfo.InvariantCulture);
            }
        }

        return Task.FromResult(new ActionSnapshot(Id, state));
    }

    public Task<ActionDiff> DiffAsync(ActionSnapshot current, SceneDefinition target, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(current);
        ArgumentNullException.ThrowIfNull(target);
        ct.ThrowIfCancellationRequested();

        if (target.Audio is null)
        {
            return Task.FromResult(ActionDiff.NoChange(Id, "no_audio_target"));
        }

        var endpoints = ReadEndpoints(current);
        var match = AudioEndpointMatcher.Match(target.Audio.Match, endpoints);

        if (match.IsAmbiguous)
        {
            return Task.FromResult(ActionDiff.Changed(Id, $"ambiguous_endpoint_match: {match.Message}", [match.Message]));
        }

        if (match.IsNotFound)
        {
            return Task.FromResult(ActionDiff.Changed(
                Id,
                "pending_endpoint_online",
                [$"wait for target audio endpoint ({DescribeTarget(target.Audio.Match)})"]));
        }

        var matched = match.Endpoint!;
        var currentConsole = current.State.GetValueOrDefault(SnapshotConsoleKey);
        var currentMultimedia = current.State.GetValueOrDefault(SnapshotMultimediaKey);
        var currentCommunications = current.State.GetValueOrDefault(SnapshotCommunicationsKey);
        var planned = new List<string>();

        AddRoleChange(planned, "console", currentConsole, matched.Id);
        AddRoleChange(planned, "multimedia", currentMultimedia, matched.Id);
        if (target.Audio.SetCommunicationsRole)
        {
            AddRoleChange(planned, "communications", currentCommunications, matched.Id);
        }

        var roleChangeCount = planned.Count;
        if (target.Audio.VolumePercent is { } desiredVolume)
        {
            var currentVolume = ReadCapturedVolume(current, matched.Id);
            if (currentVolume != desiredVolume)
            {
                var currentText = currentVolume is { } knownVolume
                    ? $"{knownVolume.ToString(System.Globalization.CultureInfo.InvariantCulture)}%"
                    : "(unknown)";
                planned.Add($"volume: {currentText} -> {desiredVolume.ToString(System.Globalization.CultureInfo.InvariantCulture)}%");
            }
        }

        if (planned.Count == 0)
        {
            return Task.FromResult(ActionDiff.NoChange(Id, $"already using '{matched.DisplayName}'"));
        }

        var summary = roleChangeCount > 0
            ? $"default audio endpoint -> '{matched.DisplayName}'"
            : $"volume -> {target.Audio.VolumePercent!.Value.ToString(System.Globalization.CultureInfo.InvariantCulture)}%";
        return Task.FromResult(ActionDiff.Changed(Id, summary, planned));
    }

    public async Task<ActionApplyResult> ApplyAsync(SceneDefinition target, TransitionContext ctx, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(target);
        ArgumentNullException.ThrowIfNull(ctx);

        // Clear any backup from a previous transition; this apply run owns its own rollback state.
        _appliedVolumeBackup.Clear();

        if (target.Audio is null)
        {
            return ActionApplyResult.Succeeded("no_audio_target");
        }

        var timeoutSecs = ctx.Defaults.AudioWaitTimeoutSecs > 0
            ? ctx.Defaults.AudioWaitTimeoutSecs
            : DefaultAudioWaitTimeoutSecs;
        var timeout = TimeSpan.FromSeconds(timeoutSecs);
        var startTimestamp = _timeProvider.GetTimestamp();

        try
        {
            while (true)
            {
                ct.ThrowIfCancellationRequested();
                var endpoints = _backend.GetActiveRenderEndpoints();
                var match = AudioEndpointMatcher.Match(target.Audio.Match, endpoints);

                if (match.IsAmbiguous)
                {
                    return ActionApplyResult.Failed(match.Message);
                }

                if (match.IsMatched)
                {
                    return SetMatchedEndpoint(match.Endpoint!, target.Audio);
                }

                var remaining = timeout - _timeProvider.GetElapsedTime(startTimestamp);
                if (remaining <= TimeSpan.Zero)
                {
                    return ActionApplyResult.Degraded(
                        $"Target audio endpoint not online within {timeoutSecs}s (pending_endpoint_online; {DescribeTarget(target.Audio.Match)}). Display state is preserved.");
                }

                var delay = remaining < _pollInterval ? remaining : _pollInterval;
                await Task.Delay(delay, _timeProvider, ct).ConfigureAwait(false);
            }
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
            return ActionApplyResult.Degraded("Audio endpoint wait was cancelled internally.");
        }
    }

    public Task<ActionRollbackResult> RollbackAsync(ActionSnapshot previous, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(previous);

        // Rollback is best-effort and intentionally ignores cancellation to restore audio state.
        var failures = new List<string>();
        var restored = new List<string>();

        // Volume was applied after roles, so restore it first (reverse order) and only when this run changed it.
        RestoreVolumes(restored, failures);
        RestoreRole(previous, SnapshotConsoleKey, AudioRole.Console, "console", restored, failures);
        RestoreRole(previous, SnapshotMultimediaKey, AudioRole.Multimedia, "multimedia", restored, failures);
        RestoreRole(previous, SnapshotCommunicationsKey, AudioRole.Communications, "communications", restored, failures);
        _appliedVolumeBackup.Clear();

        if (failures.Count > 0)
        {
            return Task.FromResult(ActionRollbackResult.Failed(
                $"Rollback failed for {string.Join(", ", failures)}; restored {string.Join(", ", restored)}."));
        }

        return Task.FromResult(ActionRollbackResult.Succeeded(
            $"Restored audio state: {(restored.Count > 0 ? string.Join(", ", restored) : "none")}."));
    }

    private ActionApplyResult SetMatchedEndpoint(AudioEndpointInfo endpoint, AudioTarget audio)
    {
        try
        {
            _backend.SetDefaultEndpoint(endpoint.Id, AudioRole.Console);
            _backend.SetDefaultEndpoint(endpoint.Id, AudioRole.Multimedia);
            if (audio.SetCommunicationsRole)
            {
                _backend.SetDefaultEndpoint(endpoint.Id, AudioRole.Communications);
            }
        }
        catch (Exception ex)
        {
            return ActionApplyResult.Failed($"Failed to set default audio endpoint: {ex.Message}");
        }

        if (audio.VolumePercent is not { } desiredVolume)
        {
            return ActionApplyResult.Succeeded($"Default audio endpoint set to '{endpoint.DisplayName}'.");
        }

        // Read live volume after the endpoint is matched so endpoints that only appear after
        // the display switch still get a correct pre-change value for rollback. A read failure
        // degrades the backup to "unknown" but must not block setting the desired volume.
        var previousVolume = TryGetVolume(endpoint.Id);

        if (previousVolume == desiredVolume)
        {
            return ActionApplyResult.Succeeded(
                $"Default audio endpoint set to '{endpoint.DisplayName}' (volume already {desiredVolume}%).");
        }

        try
        {
            _backend.SetMasterVolumePercent(endpoint.Id, desiredVolume);
            if (previousVolume is { } knownPrevious)
            {
                _appliedVolumeBackup.Add(new AppliedVolumeBackup(endpoint.Id, knownPrevious));
            }

            return ActionApplyResult.Succeeded(
                $"Default audio endpoint set to '{endpoint.DisplayName}' and volume set to {desiredVolume}%.");
        }
        catch (Exception ex)
        {
            return ActionApplyResult.Degraded(
                $"Default audio endpoint set to '{endpoint.DisplayName}', but setting volume to {desiredVolume}% failed: {ex.Message}");
        }
    }

    private int? TryGetVolume(string endpointId)
    {
        try
        {
            return _backend.GetMasterVolumePercent(endpointId);
        }
        catch (Exception)
        {
            return null;
        }
    }

    private static int? ReadCapturedVolume(ActionSnapshot snapshot, string endpointId)
    {
        if (!snapshot.State.TryGetValue(SnapshotEndpointCountKey, out var countText) ||
            !int.TryParse(countText, System.Globalization.CultureInfo.InvariantCulture, out var count))
        {
            return null;
        }

        for (var i = 0; i < count; i++)
        {
            var prefix = $"active.{i}";
            var id = snapshot.State.GetValueOrDefault($"{prefix}.id");
            if (!string.Equals(id, endpointId, StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            if (snapshot.State.TryGetValue($"{prefix}.{SnapshotVolumeSuffix}", out var volumeText) &&
                int.TryParse(volumeText, System.Globalization.CultureInfo.InvariantCulture, out var volume))
            {
                return volume;
            }

            return null;
        }

        return null;
    }

    private void RestoreVolumes(List<string> restored, List<string> failures)
    {
        for (var i = _appliedVolumeBackup.Count - 1; i >= 0; i--)
        {
            var backup = _appliedVolumeBackup[i];
            try
            {
                _backend.SetMasterVolumePercent(backup.EndpointId, backup.PreviousPercent);
                restored.Add($"volume[{backup.EndpointId}] -> {backup.PreviousPercent.ToString(System.Globalization.CultureInfo.InvariantCulture)}%");
            }
            catch (Exception ex)
            {
                failures.Add($"volume ({ex.Message})");
            }
        }
    }

    private void RestoreRole(
        ActionSnapshot previous,
        string key,
        AudioRole role,
        string roleName,
        List<string> restored,
        List<string> failures)
    {
        if (!previous.State.TryGetValue(key, out var endpointId) || string.IsNullOrWhiteSpace(endpointId))
        {
            return;
        }

        try
        {
            _backend.SetDefaultEndpoint(endpointId, role);
            restored.Add(roleName);
        }
        catch (Exception ex)
        {
            failures.Add($"{roleName} ({ex.Message})");
        }
    }

    private static IReadOnlyList<AudioEndpointInfo> ReadEndpoints(ActionSnapshot snapshot)
    {
        if (!snapshot.State.TryGetValue(SnapshotEndpointCountKey, out var countText) ||
            !int.TryParse(countText, System.Globalization.CultureInfo.InvariantCulture, out var count))
        {
            return [];
        }

        var endpoints = new List<AudioEndpointInfo>(count);
        for (var i = 0; i < count; i++)
        {
            var prefix = $"active.{i}";
            var id = snapshot.State.GetValueOrDefault($"{prefix}.id");
            var name = snapshot.State.GetValueOrDefault($"{prefix}.name");
            var adapter = snapshot.State.GetValueOrDefault($"{prefix}.adapter");
            if (!string.IsNullOrWhiteSpace(id))
            {
                endpoints.Add(new AudioEndpointInfo(id, name ?? string.Empty, adapter));
            }
        }

        return endpoints;
    }

    private static void AddRoleChange(List<string> planned, string roleName, string? currentId, string desiredId)
    {
        if (!string.Equals(currentId, desiredId, StringComparison.OrdinalIgnoreCase))
        {
            planned.Add($"{roleName}: {currentId ?? "(none)"} -> {desiredId}");
        }
    }

    private static string DescribeTarget(AudioMatchCriteria criteria) =>
        $"id='{criteria.Id ?? "(none)"}', friendly_name_core='{criteria.FriendlyNameCore ?? "(none)"}', adapter_name='{criteria.AdapterName ?? "(none)"}'";

    private sealed record AppliedVolumeBackup(string EndpointId, int PreviousPercent);
}
