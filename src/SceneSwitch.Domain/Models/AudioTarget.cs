namespace SceneSwitch.Domain.Models;

/// <summary>Desired default audio endpoint policy for a scene.</summary>
public sealed record AudioTarget(
    AudioMatchCriteria Match,
    bool SetCommunicationsRole,
    int? VolumePercent);
