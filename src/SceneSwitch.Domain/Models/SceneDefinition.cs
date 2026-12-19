namespace SceneSwitch.Domain.Models;

/// <summary>Target hardware and application state preset for a named environment.</summary>
public sealed record SceneDefinition(
    string Id,
    string DisplayName,
    bool RequireConfirm,
    int? ConfirmTimeoutSecs,
    IReadOnlyList<DisplayTarget> Displays,
    AudioTarget Audio,
    SteamPolicy Steam,
    ScriptPolicy? Script = null);
