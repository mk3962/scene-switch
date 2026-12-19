namespace SceneSwitch.Domain.Models;

/// <summary>Global keyboard shortcuts bound to transition commands.</summary>
public sealed record HotkeyBindings(
    string SwitchBedroom,
    string SwitchLivingroom,
    string ConfirmPending);
