namespace SceneSwitch.Domain.Models;

/// <summary>Immutable bucket holding live state captured by one action before mutation.</summary>
public sealed record ActionSnapshot(
    string ActionId,
    IReadOnlyDictionary<string, string?> State)
{
    public static ActionSnapshot Empty(string actionId) =>
        new(actionId, new Dictionary<string, string?>());
}
