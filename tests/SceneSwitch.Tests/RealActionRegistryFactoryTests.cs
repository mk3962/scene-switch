using System.Reflection;
using SceneSwitch.Application;
using SceneSwitch.Domain.Contracts;
using SceneSwitch.Infrastructure.Audio;
using SceneSwitch.Infrastructure.Composition;
using SceneSwitch.Infrastructure.Display;
using SceneSwitch.Infrastructure.Script;
using SceneSwitch.Infrastructure.Steam;

namespace SceneSwitch.Tests;

/// <summary>
/// Guards the shared real-action composition root: every host must register the same four
/// concrete actions in a deterministic order, and configured ignore drivers must flow through.
/// </summary>
public sealed class RealActionRegistryFactoryTests
{
    [Fact]
    public void Create_Default_RegistersAllFourRealActionsInCanonicalOrder()
    {
        var actions = RealActionRegistryFactory.Create();

        Assert.Equal(4, actions.Count);
        Assert.Collection(
            actions,
            action =>
            {
                Assert.IsType<CcdDisplayAction>(action);
                Assert.Equal("display", action.Id);
                Assert.Equal(ActionPhase.PreConfirm, action.Phase);
                Assert.Equal(10, action.Order);
            },
            action =>
            {
                Assert.IsType<CoreAudioAction>(action);
                Assert.Equal("audio", action.Id);
                Assert.Equal(ActionPhase.PreConfirm, action.Phase);
                Assert.Equal(20, action.Order);
            },
            action =>
            {
                Assert.IsType<SteamBigPictureAction>(action);
                Assert.Equal("steam", action.Id);
                Assert.Equal(ActionPhase.PostConfirm, action.Phase);
                Assert.Equal(10, action.Order);
            },
            action =>
            {
                Assert.IsType<CustomScriptAction>(action);
                Assert.Equal("script", action.Id);
                Assert.Equal(ActionPhase.PostConfirm, action.Phase);
                Assert.Equal(20, action.Order);
            });

        var ordered = new ActionRegistry(actions).GetAllOrdered();
        Assert.Equal(["display", "audio", "steam", "script"], ordered.Select(a => a.Id).ToArray());
    }

    [Fact]
    public void Create_WithIgnoreDisplayDrivers_ForwardsTheListToDisplayAction()
    {
        string[] ignoreDrivers = ["Virtual Display Driver", "Spacedesk"];

        var actions = RealActionRegistryFactory.Create(ignoreDrivers);
        var display = Assert.IsType<CcdDisplayAction>(actions.Single(a => a.Id == "display"));

        Assert.Equal(ignoreDrivers, ReadIgnoreDrivers(display));
    }

    [Fact]
    public void Create_WithoutIgnoreDisplayDrivers_LeavesDisplayActionIgnoreListEmpty()
    {
        var actions = RealActionRegistryFactory.Create();

        var display = Assert.IsType<CcdDisplayAction>(actions.Single(a => a.Id == "display"));

        Assert.Empty(ReadIgnoreDrivers(display));
    }

    // Reads the private ignore list without invoking IDisplayBackend, so this test never touches hardware.
    private static IReadOnlyList<string> ReadIgnoreDrivers(CcdDisplayAction action)
    {
        var field = typeof(CcdDisplayAction).GetField("_ignoreDrivers", BindingFlags.Instance | BindingFlags.NonPublic);
        Assert.NotNull(field);
        return Assert.IsAssignableFrom<IReadOnlyList<string>>(field!.GetValue(action));
    }
}
