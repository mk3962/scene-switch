using SceneSwitch.Application.Hotkeys;
using SceneSwitch.Cli.Mock;
using SceneSwitch.Cli.Tray;
using SceneSwitch.Domain.Contracts;
using SceneSwitch.Domain.Models;

namespace SceneSwitch.Tests;

public sealed class TrayLogicTests
{
    [Fact]
    public void ValidateForTray_ExampleConfig_IsValid()
    {
        var config = MockData.CreateSampleConfig();

        var error = TrayRunner.ValidateForTray(config);

        Assert.Null(error);
    }

    [Fact]
    public void ValidateForTray_DuplicateHotkeys_ReturnsError()
    {
        var config = MockData.CreateSampleConfig();
        var conflicted = config with
        {
            Hotkeys = config.Hotkeys with { SwitchLivingroom = "ctrl + alt + 1" },
        };

        var error = TrayRunner.ValidateForTray(conflicted);

        Assert.NotNull(error);
        Assert.Contains("same hotkey", error, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void ValidateForTray_MissingLivingroomScene_ReturnsError()
    {
        var config = MockData.CreateSampleConfig();
        var scenes = new Dictionary<string, SceneDefinition>(config.Scenes, StringComparer.OrdinalIgnoreCase);
        scenes.Remove("livingroom-game");
        var incomplete = config with { Scenes = scenes };

        var error = TrayRunner.ValidateForTray(incomplete);

        Assert.NotNull(error);
        Assert.Contains("livingroom-game", error, StringComparison.Ordinal);
    }

    [Fact]
    public void ValidateForTray_InvalidSwitchHotkey_ReturnsError()
    {
        var config = MockData.CreateSampleConfig();
        var invalid = config with
        {
            Hotkeys = config.Hotkeys with { SwitchBedroom = "Ctrl+Alt+Foo" },
        };

        var error = TrayRunner.ValidateForTray(invalid);

        Assert.NotNull(error);
        Assert.Contains("switch_bedroom", error, StringComparison.Ordinal);
    }

    [Fact]
    public void FormatSceneMenuLabel_IncludesNormalizedHotkeyWhenAvailable()
    {
        var binding = HotkeyParser.Parse("Ctrl+Alt+1").Binding;

        Assert.Equal("切换到卧室办公 (Ctrl+Alt+1)", TrayApplicationContext.FormatSceneMenuLabel("卧室办公", binding));
        Assert.Equal("切换到卧室办公", TrayApplicationContext.FormatSceneMenuLabel("卧室办公", null));
    }

    [Theory]
    [InlineData(TransitionOutcome.RejectedBusy, "RejectedBusy")]
    [InlineData(TransitionOutcome.PreflightFailed, "PreflightFailed")]
    [InlineData(TransitionOutcome.RolledBackTimeout, "RolledBackTimeout")]
    [InlineData(TransitionOutcome.CommittedWithWarnings, "CommittedWithWarnings")]
    [InlineData(TransitionOutcome.Committed, "Committed")]
    public void DescribeOutcome_ReportsOutcomeNameForEveryKeyState(TransitionOutcome outcome, string expectedName)
    {
        var report = new TransitionReport(
            "abc123456789",
            "livingroom-game",
            outcome,
            [],
            ["audio: degraded"],
            outcome == TransitionOutcome.RejectedBusy ? ["Another transition is already running."] : []);

        var summary = TrayApplicationContext.DescribeOutcome(report);

        Assert.Contains(expectedName, summary.Title, StringComparison.Ordinal);
        Assert.False(string.IsNullOrWhiteSpace(summary.Body));
    }
}
