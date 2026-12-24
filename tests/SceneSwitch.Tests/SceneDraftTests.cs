using SceneSwitch.Application.Hotkeys;
using SceneSwitch.Application.Scenes;
using SceneSwitch.Domain.Models;

namespace SceneSwitch.Tests;

/// <summary>
/// Pure in-memory unit tests for <see cref="SceneDraftMapper"/> and <see cref="SceneDraftValidator"/>.
/// </summary>
public sealed class SceneDraftTests
{
    [Theory]
    [InlineData(null, null)]
    [InlineData("", null)]
    [InlineData("   ", null)]
    [InlineData("  value  ", "value")]
    public void NullIfBlank_TrimsOrReturnsNull(string? input, string? expected)
    {
        Assert.Equal(expected, SceneDraftMapper.NullIfBlank(input));
    }

    [Theory]
    [InlineData(SteamBigPictureMode.Open, "open")]
    [InlineData(SteamBigPictureMode.ExitWithoutKillingGames, "exit_without_killing_games")]
    [InlineData(SteamBigPictureMode.Keep, "none")]
    public void FormatSteamMode_MapsAllEnumValues(SteamBigPictureMode mode, string expected)
    {
        Assert.Equal(expected, SceneDraftMapper.FormatSteamMode(mode));
    }

    [Theory]
    [InlineData("open", SteamBigPictureMode.Open)]
    [InlineData("  OPEN  ", SteamBigPictureMode.Open)]
    [InlineData("exit_without_killing_games", SteamBigPictureMode.ExitWithoutKillingGames)]
    [InlineData("none", SteamBigPictureMode.Keep)]
    [InlineData("unknown", SteamBigPictureMode.Keep)]
    [InlineData(null, SteamBigPictureMode.Keep)]
    public void ParseSteamMode_HandlesCaseWhitespaceAndFallback(string? input, SteamBigPictureMode expected)
    {
        Assert.Equal(expected, SceneDraftMapper.ParseSteamMode(input));
    }

    [Theory]
    [InlineData(null, true, null)]
    [InlineData("   ", true, null)]
    [InlineData("null", true, null)]
    [InlineData("NULL", true, null)]
    [InlineData("0", true, 0)]
    [InlineData("100", true, 100)]
    [InlineData("55", true, 55)]
    [InlineData("-1", false, null)]
    [InlineData("101", false, null)]
    [InlineData("abc", false, null)]
    public void TryParseVolumePercent_ValidatesRangeAndNullKeyword(string? text, bool expectedOk, int? expectedValue)
    {
        var ok = SceneDraftValidator.TryParseVolumePercent(text, out var value, out var error);

        Assert.Equal(expectedOk, ok);
        Assert.Equal(expectedValue, value);
        Assert.Equal(expectedOk, error is null);
    }

    [Fact]
    public void ValidateVolumePercentValue_FlagsOutOfRangeOnly()
    {
        Assert.Null(SceneDraftValidator.ValidateVolumePercentValue(null));
        Assert.Null(SceneDraftValidator.ValidateVolumePercentValue(0));
        Assert.Null(SceneDraftValidator.ValidateVolumePercentValue(100));
        Assert.NotNull(SceneDraftValidator.ValidateVolumePercentValue(-1));
        Assert.NotNull(SceneDraftValidator.ValidateVolumePercentValue(101));
    }

    [Fact]
    public void TryBuildDisplayTarget_ValidAndInvalidCases()
    {
        var valid = CreateDisplayDraft();
        var okResult = SceneDraftValidator.TryBuildDisplayTarget(valid);
        Assert.True(okResult.IsValid);
        Assert.NotNull(okResult.Value);
        Assert.Equal(2560, okResult.Value!.Width);
        Assert.Equal("CMT2705", okResult.Value.Match.EdidKey);

        var badNumber = valid with { WidthText = "0" };
        Assert.False(SceneDraftValidator.TryBuildDisplayTarget(badNumber).IsValid);

        var missingCriteria = valid with { EdidKey = " ", FriendlyName = null, MonitorPath = "" };
        Assert.False(SceneDraftValidator.TryBuildDisplayTarget(missingCriteria).IsValid);
    }

    [Fact]
    public void TryBuildScriptPolicy_ValidatesBlankDefaultAndRange()
    {
        var none = SceneDraftValidator.TryBuildScriptPolicy("   ", "arg", "9999");
        Assert.True(none.IsValid);
        Assert.Null(none.Value);

        var defaultTimeout = SceneDraftValidator.TryBuildScriptPolicy(@"C:\script.ps1", "  -Flag  ", "");
        Assert.True(defaultTimeout.IsValid);
        Assert.Equal(ScriptPolicy.DefaultTimeoutSecs, defaultTimeout.Value!.TimeoutSecs);
        Assert.Equal("-Flag", defaultTimeout.Value.Args);

        Assert.False(SceneDraftValidator.TryBuildScriptPolicy(@"C:\script.ps1", null, "0").IsValid);
        Assert.False(SceneDraftValidator.TryBuildScriptPolicy(@"C:\script.ps1", null, "3601").IsValid);
        Assert.False(SceneDraftValidator.TryBuildScriptPolicy(@"C:\script.ps1", null, "fast").IsValid);
    }

    [Fact]
    public void TryBuildScene_ValidDraftProducesDomainScene()
    {
        var draft = CreateSceneDraft();

        var result = SceneDraftValidator.TryBuildScene(draft);

        Assert.True(result.IsValid);
        var scene = Assert.IsType<SceneDefinition>(result.Value);
        Assert.Equal("bedroom", scene.Id);
        Assert.Equal("卧室办公", scene.DisplayName);
        Assert.Equal(15, scene.ConfirmTimeoutSecs);
        Assert.Equal(60, scene.Audio!.VolumePercent);
        Assert.Equal(SteamBigPictureMode.Open, scene.Steam.BigPicture);
        Assert.Single(scene.Displays);
    }

    [Fact]
    public void TryBuildScene_RejectsInvalidDisplayNameTimeoutAudioAndVolume()
    {
        Assert.False(SceneDraftValidator.TryBuildScene(CreateSceneDraft() with { DisplayName = " " }).IsValid);
        Assert.False(SceneDraftValidator.TryBuildScene(CreateSceneDraft() with { ConfirmTimeoutText = "0" }).IsValid);
        Assert.False(SceneDraftValidator.TryBuildScene(CreateSceneDraft() with { AudioCriteria = null }).IsValid);
        Assert.False(SceneDraftValidator.TryBuildScene(CreateSceneDraft() with { VolumeIsNull = false, VolumeText = "null" }).IsValid);
        Assert.False(SceneDraftValidator.TryBuildScene(CreateSceneDraft() with { VolumeIsNull = false, VolumeText = "120" }).IsValid);
    }

    [Fact]
    public void ValidateConfig_ValidConfigReturnsNullAndInvalidConfigsReturnReadableError()
    {
        var scene = SceneDraftValidator.TryBuildScene(CreateSceneDraft()).Value!;
        var validConfig = new SceneConfigFile(
            SchemaVersion: 1,
            Defaults: new TransitionDefaults(15, 8, []),
            Hotkeys: new HotkeyBindings("Ctrl+Alt+1", "Ctrl+Alt+2", "Ctrl+Alt+Enter"),
            Scenes: new Dictionary<string, SceneDefinition>(StringComparer.OrdinalIgnoreCase) { [scene.Id] = scene });

        Assert.Null(SceneDraftValidator.ValidateConfig(validConfig));

        var customHotkeyError = SceneDraftValidator.ValidateConfig(
            validConfig,
            (_, _, _) => HotkeyValidationResult.Invalid("custom hotkey conflict"));
        Assert.Equal("custom hotkey conflict", customHotkeyError);

        var badScript = validConfig with
        {
            Scenes = new Dictionary<string, SceneDefinition>(StringComparer.OrdinalIgnoreCase)
            {
                [scene.Id] = scene with { Script = new ScriptPolicy("", null, 10) },
            },
        };
        Assert.NotNull(SceneDraftValidator.ValidateConfig(badScript));

        var badScriptTimeout = validConfig with
        {
            Scenes = new Dictionary<string, SceneDefinition>(StringComparer.OrdinalIgnoreCase)
            {
                [scene.Id] = scene with { Script = new ScriptPolicy(@"C:\a.ps1", null, 0) },
            },
        };
        Assert.NotNull(SceneDraftValidator.ValidateConfig(badScriptTimeout));

        var missingDisplayCriteria = validConfig with
        {
            Scenes = new Dictionary<string, SceneDefinition>(StringComparer.OrdinalIgnoreCase)
            {
                [scene.Id] = scene with
                {
                    Displays = [scene.Displays[0] with { Match = new DisplayMatchCriteria(null, null, null) }],
                },
            },
        };
        Assert.NotNull(SceneDraftValidator.ValidateConfig(missingDisplayCriteria));
    }

    private static DisplayTargetDraft CreateDisplayDraft() => new(
        EdidKey: " CMT2705 ",
        FriendlyName: "GM27-CQS",
        MonitorPath: null,
        Primary: true,
        WidthText: "2560",
        HeightText: "1440",
        RefreshHzText: "144",
        PosXText: "0",
        PosYText: "0",
        RotationDegText: "0",
        DpiPercentText: "100");

    private static SceneDraftInput CreateSceneDraft() => new(
        SceneId: "bedroom",
        DisplayName: " 卧室办公 ",
        RequireConfirm: true,
        ConfirmTimeoutText: "15",
        AudioCriteria: new AudioMatchCriteria("{speaker}", "扬声器", "HD Audio"),
        SetCommunicationsRole: true,
        VolumeIsNull: false,
        VolumeText: "60",
        SteamMode: "open",
        Displays: [CreateDisplayDraft()],
        ScriptPath: null,
        ScriptArgs: null,
        ScriptTimeoutText: null);
}
