namespace SceneSwitch.Domain.Models;

/// <summary>Comparison result between an action's captured live state and the target scene.</summary>
public sealed record ActionDiff(
    string ActionId,
    bool HasChanges,
    string Summary,
    IReadOnlyList<string> PlannedChanges)
{
    public static ActionDiff NoChange(string actionId, string summary = "already_satisfied") =>
        new(actionId, false, summary, []);

    public static ActionDiff Changed(string actionId, string summary, IReadOnlyList<string> plannedChanges) =>
        new(actionId, true, summary, plannedChanges);
}
