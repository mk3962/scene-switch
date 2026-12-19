using SceneSwitch.Domain.Contracts;

namespace SceneSwitch.Domain.Models;

/// <summary>Structured record of a single lifecycle step performed during a transition.</summary>
public sealed record ActionExecutionRecord(
    string ActionId,
    ActionPhase Phase,
    int Order,
    string Decision,
    string Message);
