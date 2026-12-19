using SceneSwitch.Infrastructure.Audio;

namespace SceneSwitch.Tests.Fakes;

/// <summary>In-memory fake IAudioBackend recording default-endpoint changes and allowing scripted endpoint availability.</summary>
public sealed class FakeAudioBackend : IAudioBackend
{
    private readonly List<AudioEndpointInfo> _endpoints = [];
    private readonly Queue<IReadOnlyList<AudioEndpointInfo>> _scriptedEndpointSnapshots = new();
    private readonly Dictionary<string, int> _volumes = new(StringComparer.OrdinalIgnoreCase);

    public List<(string EndpointId, AudioRole Role)> SetCalls { get; } = [];
    public List<string> VolumeReadCalls { get; } = [];
    public List<(string EndpointId, int VolumePercent)> VolumeWriteCalls { get; } = [];
    public int ActiveEndpointQueries { get; private set; }

    public AudioEndpointInfo[] Endpoints
    {
        get => _endpoints.ToArray();
        init
        {
            _endpoints.Clear();
            _endpoints.AddRange(value);
        }
    }

    public string? ConsoleId { get; set; }

    public string? MultimediaId { get; set; }

    public string? CommunicationsId { get; set; }

    public Action<string, AudioRole>? OnSetDefaultEndpoint { get; set; }

    public Func<string, int?>? GetVolumeHandler { get; set; }

    public Action<string, int>? SetVolumeException { get; set; }

    public void SetVolume(string endpointId, int volumePercent)
    {
        _volumes[endpointId] = volumePercent;
    }

    public void ScriptEndpointSnapshots(params IReadOnlyList<AudioEndpointInfo>[] snapshots)
    {
        foreach (var snapshot in snapshots)
        {
            _scriptedEndpointSnapshots.Enqueue(snapshot);
        }
    }

    public IReadOnlyList<AudioEndpointInfo> GetActiveRenderEndpoints()
    {
        ActiveEndpointQueries++;
        if (_scriptedEndpointSnapshots.Count > 0)
        {
            return _scriptedEndpointSnapshots.Dequeue();
        }

        return _endpoints.ToArray();
    }

    public AudioDefaultEndpoints GetDefaultEndpoints() =>
        new(ConsoleId, MultimediaId, CommunicationsId);

    public void SetDefaultEndpoint(string endpointId, AudioRole role)
    {
        SetCalls.Add((endpointId, role));
        OnSetDefaultEndpoint?.Invoke(endpointId, role);
        switch (role)
        {
            case AudioRole.Console:
                ConsoleId = endpointId;
                break;
            case AudioRole.Multimedia:
                MultimediaId = endpointId;
                break;
            case AudioRole.Communications:
                CommunicationsId = endpointId;
                break;
        }
    }

    public int? GetMasterVolumePercent(string endpointId)
    {
        VolumeReadCalls.Add(endpointId);
        if (GetVolumeHandler is not null)
        {
            return GetVolumeHandler(endpointId);
        }

        return _volumes.TryGetValue(endpointId, out var volume) ? volume : null;
    }

    public void SetMasterVolumePercent(string endpointId, int volumePercent)
    {
        if (volumePercent is < 0 or > 100)
        {
            throw new ArgumentOutOfRangeException(nameof(volumePercent), volumePercent, "Volume percent must be between 0 and 100.");
        }

        VolumeWriteCalls.Add((endpointId, volumePercent));
        if (SetVolumeException is not null)
        {
            SetVolumeException(endpointId, volumePercent);
        }

        _volumes[endpointId] = volumePercent;
    }
}
