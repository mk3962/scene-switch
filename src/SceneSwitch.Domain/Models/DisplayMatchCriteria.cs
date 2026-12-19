namespace SceneSwitch.Domain.Models;

/// <summary>Multi-layer identity criteria used to locate a physical display reliably.</summary>
public sealed record DisplayMatchCriteria(
    string? EdidKey,
    string? FriendlyName,
    string? MonitorPath);
