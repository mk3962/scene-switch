using SceneSwitch.Domain.Models;

namespace SceneSwitch.Desktop.Services;

/// <summary>Creates a minimal schema_version 1 configuration skeleton for first-run scene capture.</summary>
public static class DesktopConfigFactory
{
    /// <summary>Default hotkey bindings matching the bundled example configuration.</summary>
    public const string DefaultSwitchBedroomHotkey = "Ctrl+Alt+1";
    public const string DefaultSwitchLivingroomHotkey = "Ctrl+Alt+2";
    public const string DefaultConfirmPendingHotkey = "Ctrl+Alt+Enter";

    /// <summary>Creates an empty configuration with defaults and hotkeys but no scenes.</summary>
    public static SceneConfigFile CreateEmptyConfig() =>
        new(
            SchemaVersion: 1,
            Defaults: new TransitionDefaults(
                ConfirmTimeoutSecs: 15,
                AudioWaitTimeoutSecs: 8,
                IgnoreDisplayDrivers: ["Virtual Display Driver"]),
            Hotkeys: new HotkeyBindings(
                SwitchBedroom: DefaultSwitchBedroomHotkey,
                SwitchLivingroom: DefaultSwitchLivingroomHotkey,
                ConfirmPending: DefaultConfirmPendingHotkey),
            Scenes: new Dictionary<string, SceneDefinition>(StringComparer.OrdinalIgnoreCase));

    /// <summary>Creates an empty configuration that already contains one captured scene.</summary>
    public static SceneConfigFile CreateConfigWithScene(SceneDefinition scene)
    {
        ArgumentNullException.ThrowIfNull(scene);
        var baseConfig = CreateEmptyConfig();
        var scenes = new Dictionary<string, SceneDefinition>(StringComparer.OrdinalIgnoreCase)
        {
            [scene.Id] = scene,
        };
        return baseConfig with { Scenes = scenes };
    }
}
