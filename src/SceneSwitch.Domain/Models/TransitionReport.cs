using SceneSwitch.Domain.Contracts;

namespace SceneSwitch.Domain.Models;

/// <summary>Final structured report produced by TransitionOrchestrator for one transition.</summary>
public sealed record TransitionReport(
    string TransitionId,
    string SceneId,
    TransitionOutcome Outcome,
    IReadOnlyList<ActionExecutionRecord> Steps,
    IReadOnlyList<string> Warnings,
    IReadOnlyList<string> Errors);
