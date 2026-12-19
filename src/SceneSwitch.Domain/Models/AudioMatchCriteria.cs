namespace SceneSwitch.Domain.Models;

/// <summary>Multi-layer identity criteria used to locate an audio endpoint despite prefix drift.</summary>
public sealed record AudioMatchCriteria(
    string? Id,
    string? FriendlyNameCore,
    string? AdapterName);
