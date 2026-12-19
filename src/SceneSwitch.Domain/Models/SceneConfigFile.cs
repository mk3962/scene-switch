namespace SceneSwitch.Domain.Models;

/// <summary>Root model for the declarative scene configuration file (schema_version: 1).</summary>
public sealed record SceneConfigFile(
    int SchemaVersion,
    TransitionDefaults Defaults,
    HotkeyBindings Hotkeys,
    IReadOnlyDictionary<string, SceneDefinition> Scenes);
