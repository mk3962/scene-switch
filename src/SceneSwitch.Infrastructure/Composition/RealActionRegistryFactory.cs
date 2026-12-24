using SceneSwitch.Domain.Contracts;
using SceneSwitch.Infrastructure.Audio;
using SceneSwitch.Infrastructure.Display;
using SceneSwitch.Infrastructure.Script;
using SceneSwitch.Infrastructure.Steam;

namespace SceneSwitch.Infrastructure.Composition;

/// <summary>
/// Shared composition factory that builds the canonical set of real switch actions
/// for both CLI and Desktop hosts so action registrations never drift.
/// </summary>
public static class RealActionRegistryFactory
{
    /// <summary>
    /// Creates all four real switch actions: display, audio, Steam Big Picture,
    /// and the optional post-confirm custom script action.
    /// </summary>
    public static IReadOnlyList<ISwitchAction> Create(IReadOnlyList<string>? ignoreDisplayDrivers = null) =>
    [
        new CcdDisplayAction(new CcdDisplayBackend(), ignoreDisplayDrivers),
        new CoreAudioAction(new CoreAudioBackend()),
        new SteamBigPictureAction(new SteamWin32Backend()),
        new CustomScriptAction(new ProcessScriptRunner()),
    ];
}
