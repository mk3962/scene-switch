using SceneSwitch.Application.Scenes;
using SceneSwitch.Domain.Models;
using SceneSwitch.Infrastructure.Config;

namespace SceneSwitch.Tests;

/// <summary>
/// Pure unit tests for <see cref="SceneConfigEditor.RemoveScene"/> and zero-scene
/// validation and persistence behavior (ADR-0004).
/// </summary>
public sealed class SceneConfigEditorTests
{
    [Fact]
    public void RemoveScene_ExistingScene_ReturnsNewConfigWithoutTargetAndPreservesOriginal()
    {
        var original = CreateConfig(
            CreateScene("bedroom-office", "卧室办公"),
            CreateScene("livingroom-game", "客厅游戏"));

        var result = SceneConfigEditor.RemoveScene(original, "livingroom-game");

        Assert.True(result.IsValid);
        Assert.NotNull(result.Value);
        Assert.Single(result.Value!.Scenes);
        Assert.True(result.Value.Scenes.ContainsKey("bedroom-office"));
        Assert.False(result.Value.Scenes.ContainsKey("livingroom-game"));

        // Verify original config dictionary was not mutated.
        Assert.Equal(2, original.Scenes.Count);
        Assert.True(original.Scenes.ContainsKey("livingroom-game"));
    }

    [Fact]
    public void RemoveScene_CaseInsensitiveAndTrimmedId_RemovesMatchingScene()
    {
        var original = CreateConfig(
            CreateScene("Bedroom-Office", "卧室办公"),
            CreateScene("livingroom-game", "客厅游戏"));

        var result = SceneConfigEditor.RemoveScene(original, "  bedroom-office  ");

        Assert.True(result.IsValid);
        Assert.NotNull(result.Value);
        Assert.Single(result.Value!.Scenes);
        Assert.False(result.Value.Scenes.ContainsKey("bedroom-office"));
        Assert.True(result.Value.Scenes.ContainsKey("livingroom-game"));
        Assert.Equal(2, original.Scenes.Count);
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("non-existent")]
    public void RemoveScene_BlankOrMissingId_ReturnsFailure(string sceneId)
    {
        var original = CreateConfig(CreateScene("bedroom-office", "卧室办公"));

        var result = SceneConfigEditor.RemoveScene(original, sceneId);

        Assert.False(result.IsValid);
        Assert.Null(result.Value);
        Assert.False(string.IsNullOrWhiteSpace(result.Error));
        Assert.Single(original.Scenes);
    }

    [Fact]
    public void RemoveScene_LastRemainingScene_ProducesEmptyScenesConfig()
    {
        var original = CreateConfig(CreateScene("solo", "单独场景"));

        var result = SceneConfigEditor.RemoveScene(original, "solo");

        Assert.True(result.IsValid);
        Assert.NotNull(result.Value);
        Assert.Empty(result.Value!.Scenes);
        Assert.Equal(original.Hotkeys, result.Value.Hotkeys);
        Assert.Equal(original.Defaults, result.Value.Defaults);
        Assert.Single(original.Scenes);
    }

    [Fact]
    public void ValidateConfig_EmptyScenes_ReturnsNullWhenHotkeysValid()
    {
        var emptyConfig = CreateConfig();

        var error = SceneDraftValidator.ValidateConfig(emptyConfig);

        Assert.Null(error);
    }

    [Fact]
    public async Task JsonSceneRepository_EmptyScenes_SavesAndLoadsAtomically()
    {
        var tempDir = Path.Combine(Path.GetTempPath(), "scene-switch-editor-tests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(tempDir);
        try
        {
            var repository = new JsonSceneRepository();
            var targetPath = Path.Combine(tempDir, "scenes.json");
            var emptyConfig = CreateConfig();

            await repository.SaveAsync(targetPath, emptyConfig, CancellationToken.None);
            var loaded = await repository.LoadAsync(targetPath, CancellationToken.None);

            Assert.Equal(1, loaded.SchemaVersion);
            Assert.Empty(loaded.Scenes);
            Assert.Equal(emptyConfig.Hotkeys, loaded.Hotkeys);
            Assert.DoesNotContain(".tmp", string.Join(Environment.NewLine, Directory.GetFiles(tempDir)), StringComparison.Ordinal);
        }
        finally
        {
            if (Directory.Exists(tempDir))
            {
                Directory.Delete(tempDir, recursive: true);
            }
        }
    }

    private static SceneConfigFile CreateConfig(params SceneDefinition[] scenes)
    {
        var dict = new Dictionary<string, SceneDefinition>(StringComparer.OrdinalIgnoreCase);
        foreach (var scene in scenes)
        {
            dict[scene.Id] = scene;
        }

        return new SceneConfigFile(
            SchemaVersion: 1,
            Defaults: new TransitionDefaults(15, 8, ["Virtual Display Driver"]),
            Hotkeys: new HotkeyBindings("Ctrl+Alt+1", "Ctrl+Alt+2", "Ctrl+Alt+Enter"),
            Scenes: dict);
    }

    private static SceneDefinition CreateScene(string id, string displayName) =>
        new(
            Id: id,
            DisplayName: displayName,
            RequireConfirm: false,
            ConfirmTimeoutSecs: null,
            Displays: [],
            Audio: new AudioTarget(new AudioMatchCriteria(null, "Speakers", null), true, null),
            Steam: new SteamPolicy(SteamBigPictureMode.Keep));
}
