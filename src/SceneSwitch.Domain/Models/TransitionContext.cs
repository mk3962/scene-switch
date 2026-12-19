namespace SceneSwitch.Domain.Models;

/// <summary>Execution context passed to actions during a single transition.</summary>
public sealed record TransitionContext(
    SceneDefinition Scene,
    TransitionDefaults Defaults,
    bool DryRun,
    string TransitionId);
