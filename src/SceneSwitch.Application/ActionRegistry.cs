using SceneSwitch.Domain.Contracts;

namespace SceneSwitch.Application;

/// <summary>
/// Holds registered switch actions, enforces unique IDs, and provides deterministic
/// execution order sorted by <see cref="ActionPhase"/>, <see cref="ISwitchAction.Order"/>, and ID.
/// </summary>
public sealed class ActionRegistry
{
    private readonly Dictionary<string, ISwitchAction> _actionsById = new(StringComparer.OrdinalIgnoreCase);

    public ActionRegistry()
    {
    }

    public ActionRegistry(IEnumerable<ISwitchAction> actions)
    {
        ArgumentNullException.ThrowIfNull(actions);

        foreach (var action in actions)
        {
            Register(action);
        }
    }

    /// <summary>Registers an action, throwing if its ID is null/whitespace or already registered.</summary>
    public ActionRegistry Register(ISwitchAction action)
    {
        ArgumentNullException.ThrowIfNull(action);

        if (string.IsNullOrWhiteSpace(action.Id))
        {
            throw new ArgumentException("Action ID cannot be null or whitespace.", nameof(action));
        }

        if (!_actionsById.TryAdd(action.Id, action))
        {
            throw new InvalidOperationException($"An action with ID '{action.Id}' is already registered.");
        }

        return this;
    }

    /// <summary>Returns actions belonging to the specified phase in ascending execution order.</summary>
    public IReadOnlyList<ISwitchAction> GetActions(ActionPhase phase) =>
        _actionsById.Values
            .Where(a => a.Phase == phase)
            .OrderBy(a => a.Order)
            .ThenBy(a => a.Id, StringComparer.Ordinal)
            .ToArray();

    /// <summary>Returns all registered actions ordered by phase, order, and ID.</summary>
    public IReadOnlyList<ISwitchAction> GetAllOrdered() =>
        _actionsById.Values
            .OrderBy(a => a.Phase)
            .ThenBy(a => a.Order)
            .ThenBy(a => a.Id, StringComparer.Ordinal)
            .ToArray();
}
