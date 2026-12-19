using SceneSwitch.Domain.Models;
using SceneSwitch.Infrastructure.Config;

namespace SceneSwitch.Tests;

public sealed class JsonSceneRepositoryTests
{
    private static string ExamplePath =>
        Path.Combine(FindRepositoryRoot(), "docs", "examples", "scenes.example.json");

    private static string FindRepositoryRoot()
    {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        while (directory is not null)
        {
            if (File.Exists(Path.Combine(directory.FullName, "scene-switch.sln")))
            {
                return directory.FullName;
            }

            directory = directory.Parent;
        }

        throw new DirectoryNotFoundException("Could not locate repository root containing scene-switch.sln.");
    }

    private static string CreateTempDirectory()
    {
        var dir = Path.Combine(Path.GetTempPath(), "scene-switch-tests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        return dir;
    }

    [Fact]
    public async Task LoadAsync_ExampleFile_ParsesSchemaVersionAndScenes()
    {
        var repository = new JsonSceneRepository();
        var config = await repository.LoadAsync(ExamplePath, CancellationToken.None);

        Assert.Equal(1, config.SchemaVersion);
        Assert.Equal(15, config.Defaults.ConfirmTimeoutSecs);
        Assert.Equal(8, config.Defaults.AudioWaitTimeoutSecs);
        Assert.Equal(["Virtual Display Driver"], config.Defaults.IgnoreDisplayDrivers);
        Assert.Equal("Ctrl+Alt+1", config.Hotkeys.SwitchBedroom);
        Assert.Equal("Ctrl+Alt+2", config.Hotkeys.SwitchLivingroom);
        Assert.Equal("Ctrl+Alt+Enter", config.Hotkeys.ConfirmPending);
        Assert.Equal(2, config.Scenes.Count);

        var bedroom = config.Scenes["bedroom-office"];
        Assert.Equal("卧室办公", bedroom.DisplayName);
        Assert.False(bedroom.RequireConfirm);
        Assert.Null(bedroom.ConfirmTimeoutSecs);
        Assert.Equal(2, bedroom.Displays.Count);
        Assert.Equal("CMT2705", bedroom.Displays[0].Match.EdidKey);
        Assert.Equal(2560, bedroom.Displays[0].Width);
        Assert.Equal(170, bedroom.Displays[0].RefreshHz);
        Assert.Equal(270, bedroom.Displays[1].RotationDeg);
        Assert.Equal(125, bedroom.Displays[1].DpiPercent);
        Assert.True(bedroom.Audio.SetCommunicationsRole);
        Assert.Null(bedroom.Audio.VolumePercent);
        Assert.Equal("扬声器", bedroom.Audio.Match.FriendlyNameCore);
        Assert.Equal(SteamBigPictureMode.ExitWithoutKillingGames, bedroom.Steam.BigPicture);

        var livingroom = config.Scenes["livingroom-game"];
        Assert.Equal("客厅游戏", livingroom.DisplayName);
        Assert.True(livingroom.RequireConfirm);
        Assert.Equal(15, livingroom.ConfirmTimeoutSecs);
        Assert.Equal(4096, livingroom.Displays[0].Width);
        Assert.Equal(2160, livingroom.Displays[0].Height);
        Assert.Equal(60, livingroom.Displays[0].RefreshHz);
        Assert.Equal(300, livingroom.Displays[0].DpiPercent);
        Assert.Equal("Mi TV", livingroom.Audio.Match.FriendlyNameCore);
        Assert.Equal("AMD High Definition Audio Device", livingroom.Audio.Match.AdapterName);
        Assert.Null(livingroom.Audio.VolumePercent);
        Assert.Equal(SteamBigPictureMode.Open, livingroom.Steam.BigPicture);
    }

    [Fact]
    public async Task SaveAsync_ThenLoadAsync_RoundTripsCompleteConfiguration()
    {
        var dir = CreateTempDirectory();
        try
        {
            var repository = new JsonSceneRepository();
            var original = await repository.LoadAsync(ExamplePath, CancellationToken.None);
            var target = Path.Combine(dir, "roundtrip.json");

            await repository.SaveAsync(target, original, CancellationToken.None);
            var loaded = await repository.LoadAsync(target, CancellationToken.None);

            Assert.Equal(original.SchemaVersion, loaded.SchemaVersion);
            Assert.Equal(original.Defaults.ConfirmTimeoutSecs, loaded.Defaults.ConfirmTimeoutSecs);
            Assert.Equal(original.Defaults.AudioWaitTimeoutSecs, loaded.Defaults.AudioWaitTimeoutSecs);
            Assert.Equal(original.Defaults.IgnoreDisplayDrivers, loaded.Defaults.IgnoreDisplayDrivers);
            Assert.Equal(original.Hotkeys, loaded.Hotkeys);
            Assert.Equal(original.Scenes.Count, loaded.Scenes.Count);

            foreach (var (sceneId, originalScene) in original.Scenes)
            {
                var loadedScene = loaded.Scenes[sceneId];
                Assert.Equal(originalScene.DisplayName, loadedScene.DisplayName);
                Assert.Equal(originalScene.RequireConfirm, loadedScene.RequireConfirm);
                Assert.Equal(originalScene.ConfirmTimeoutSecs, loadedScene.ConfirmTimeoutSecs);
                Assert.Equal(originalScene.Steam, loadedScene.Steam);
                Assert.Equal(originalScene.Audio, loadedScene.Audio);
                Assert.Equal(originalScene.Displays, loadedScene.Displays);
            }

            var json = await File.ReadAllTextAsync(target);
            Assert.Contains("\"schema_version\": 1", json, StringComparison.Ordinal);
            Assert.Contains("\"volume_percent\": null", json, StringComparison.Ordinal);
            Assert.Contains("\"exit_without_killing_games\"", json, StringComparison.Ordinal);
            Assert.DoesNotContain(".tmp", string.Join(Environment.NewLine, Directory.GetFiles(dir)), StringComparison.Ordinal);
        }
        finally
        {
            Directory.Delete(dir, recursive: true);
        }
    }

    [Fact]
    public async Task LoadAsync_MissingSchemaVersion_ThrowsReadableException()
    {
        var dir = CreateTempDirectory();
        try
        {
            var path = Path.Combine(dir, "missing-version.json");
            await File.WriteAllTextAsync(path, "{ \"defaults\": {}, \"hotkeys\": {}, \"scenes\": {} }");
            var repository = new JsonSceneRepository();

            var ex = await Assert.ThrowsAsync<SceneConfigException>(() => repository.LoadAsync(path, CancellationToken.None));
            Assert.Contains("schema_version", ex.Message, StringComparison.OrdinalIgnoreCase);
        }
        finally
        {
            Directory.Delete(dir, recursive: true);
        }
    }

    [Fact]
    public async Task LoadAsync_UnsupportedSchemaVersion2_ThrowsReadableException()
    {
        var dir = CreateTempDirectory();
        try
        {
            var path = Path.Combine(dir, "v2.json");
            await File.WriteAllTextAsync(path, "{ \"schema_version\": 2, \"defaults\": {}, \"hotkeys\": {}, \"scenes\": {} }");
            var repository = new JsonSceneRepository();

            var ex = await Assert.ThrowsAsync<SceneConfigException>(() => repository.LoadAsync(path, CancellationToken.None));
            Assert.Contains("schema_version", ex.Message, StringComparison.OrdinalIgnoreCase);
            Assert.Contains("2", ex.Message, StringComparison.Ordinal);
        }
        finally
        {
            Directory.Delete(dir, recursive: true);
        }
    }

    [Theory]
    [InlineData(0)]
    [InlineData(100)]
    public async Task SaveAndLoadAsync_WithBoundaryVolumePercent_RoundTripsValue(int volumePercent)
    {
        var dir = CreateTempDirectory();
        try
        {
            var repository = new JsonSceneRepository();
            var original = await repository.LoadAsync(ExamplePath, CancellationToken.None);
            var sceneId = "livingroom-game";
            var scene = original.Scenes[sceneId];
            var updatedScene = scene with { Audio = scene.Audio with { VolumePercent = volumePercent } };
            var scenes = new Dictionary<string, SceneDefinition>(StringComparer.OrdinalIgnoreCase);
            foreach (var (id, value) in original.Scenes)
            {
                scenes[id] = string.Equals(id, sceneId, StringComparison.OrdinalIgnoreCase) ? updatedScene : value;
            }

            var updated = original with { Scenes = scenes };
            var target = Path.Combine(dir, $"volume-{volumePercent}.json");
            await repository.SaveAsync(target, updated, CancellationToken.None);
            var loaded = await repository.LoadAsync(target, CancellationToken.None);

            Assert.Equal(volumePercent, loaded.Scenes[sceneId].Audio.VolumePercent);
            Assert.Null(loaded.Scenes["bedroom-office"].Audio.VolumePercent);
            var json = await File.ReadAllTextAsync(target);
            Assert.Contains($"\"volume_percent\": {volumePercent}", json, StringComparison.Ordinal);
        }
        finally
        {
            Directory.Delete(dir, recursive: true);
        }
    }

    [Theory]
    [InlineData(-1)]
    [InlineData(101)]
    public async Task LoadAsync_WithOutOfRangeVolumePercent_ThrowsSceneConfigException(int volumePercent)
    {
        var dir = CreateTempDirectory();
        try
        {
            var path = Path.Combine(dir, $"invalid-volume-{volumePercent}.json");
            var json = await File.ReadAllTextAsync(ExamplePath);
            var marker = "\"volume_percent\": null";
            var index = json.LastIndexOf(marker, StringComparison.Ordinal);
            Assert.True(index >= 0);
            var invalidJson = string.Concat(
                json.AsSpan(0, index),
                $"\"volume_percent\": {volumePercent}",
                json.AsSpan(index + marker.Length));
            await File.WriteAllTextAsync(path, invalidJson);
            var repository = new JsonSceneRepository();

            var ex = await Assert.ThrowsAsync<SceneConfigException>(() => repository.LoadAsync(path, CancellationToken.None));
            Assert.Contains("livingroom-game", ex.Message, StringComparison.Ordinal);
            Assert.Contains(volumePercent.ToString(System.Globalization.CultureInfo.InvariantCulture), ex.Message, StringComparison.Ordinal);
            Assert.Contains("volume_percent", ex.Message, StringComparison.OrdinalIgnoreCase);
        }
        finally
        {
            Directory.Delete(dir, recursive: true);
        }
    }

    [Theory]
    [InlineData(-1)]
    [InlineData(101)]
    public async Task SaveAsync_WithOutOfRangeVolumePercent_ThrowsSceneConfigException(int volumePercent)
    {
        var dir = CreateTempDirectory();
        try
        {
            var repository = new JsonSceneRepository();
            var original = await repository.LoadAsync(ExamplePath, CancellationToken.None);
            var scene = original.Scenes["bedroom-office"];
            var updatedScene = scene with { Audio = scene.Audio with { VolumePercent = volumePercent } };
            var scenes = new Dictionary<string, SceneDefinition>(StringComparer.OrdinalIgnoreCase)
            {
                ["bedroom-office"] = updatedScene,
            };
            var updated = original with { Scenes = scenes };
            var target = Path.Combine(dir, $"invalid-save-{volumePercent}.json");

            var ex = await Assert.ThrowsAsync<SceneConfigException>(() => repository.SaveAsync(target, updated, CancellationToken.None));
            Assert.Contains("bedroom-office", ex.Message, StringComparison.Ordinal);
            Assert.Contains(volumePercent.ToString(System.Globalization.CultureInfo.InvariantCulture), ex.Message, StringComparison.Ordinal);
            Assert.False(File.Exists(target));
        }
        finally
        {
            Directory.Delete(dir, recursive: true);
        }
    }

    private static string CreateMinimalSceneJson(string sceneBody) =>
        "{" + Environment.NewLine +
        "  \"schema_version\": 1," + Environment.NewLine +
        "  \"defaults\": { \"confirm_timeout_secs\": 15, \"audio_wait_timeout_secs\": 8, \"ignore_display_drivers\": [] }," + Environment.NewLine +
        "  \"hotkeys\": { \"switch_bedroom\": \"Ctrl+Alt+1\", \"switch_livingroom\": \"Ctrl+Alt+2\", \"confirm_pending\": \"Ctrl+Alt+Enter\" }," + Environment.NewLine +
        "  \"scenes\": {" + Environment.NewLine +
        "    \"bedroom-office\": {" + Environment.NewLine +
        "      \"display_name\": \"卧室办公\"," + Environment.NewLine +
        "      \"require_confirm\": false," + Environment.NewLine +
        "      \"audio\": { \"match\": { \"friendly_name_core\": \"扬声器\" }, \"set_communications_role\": true }," + Environment.NewLine +
        "      \"steam\": { \"big_picture\": \"none\" }" + Environment.NewLine +
        (string.IsNullOrEmpty(sceneBody) ? string.Empty : "," + Environment.NewLine + sceneBody + Environment.NewLine) +
        "    }" + Environment.NewLine +
        "  }" + Environment.NewLine +
        "}";

    private static string ScriptBody(string path, string? args = null, int? timeoutSecs = null)
    {
        var parts = new List<string> { $"\"path\": {System.Text.Json.JsonSerializer.Serialize(path)}" };
        if (args is not null)
        {
            parts.Add($"\"args\": {System.Text.Json.JsonSerializer.Serialize(args)}");
        }

        if (timeoutSecs is not null)
        {
            parts.Add($"\"timeout_secs\": {timeoutSecs.Value}");
        }

        return "      \"script\": { " + string.Join(", ", parts) + " }";
    }

    [Fact]
    public async Task LoadAsync_WithoutScriptSection_LeavesScriptNullAndOmitsScriptOnSave()
    {
        var dir = CreateTempDirectory();
        try
        {
            var repository = new JsonSceneRepository();
            var config = await repository.LoadAsync(ExamplePath, CancellationToken.None);

            Assert.All(config.Scenes.Values, scene => Assert.Null(scene.Script));

            var target = Path.Combine(dir, "no-script.json");
            await repository.SaveAsync(target, config, CancellationToken.None);
            var json = await File.ReadAllTextAsync(target);
            var reloaded = await repository.LoadAsync(target, CancellationToken.None);

            Assert.DoesNotContain("\"script\"", json, StringComparison.Ordinal);
            Assert.All(reloaded.Scenes.Values, scene => Assert.Null(scene.Script));
        }
        finally
        {
            Directory.Delete(dir, recursive: true);
        }
    }

    [Fact]
    public async Task LoadAsync_WithScriptPolicy_UsesSpecifiedTimeoutAndArgs()
    {
        var dir = CreateTempDirectory();
        try
        {
            var path = Path.Combine(dir, "with-script.json");
            await File.WriteAllTextAsync(path, CreateMinimalSceneJson(ScriptBody(@"C:\scripts\switch.ps1", "-Profile gaming", 45)));
            var repository = new JsonSceneRepository();

            var config = await repository.LoadAsync(path, CancellationToken.None);

            var script = config.Scenes["bedroom-office"].Script;
            Assert.NotNull(script);
            Assert.Equal(@"C:\scripts\switch.ps1", script!.Path);
            Assert.Equal("-Profile gaming", script.Args);
            Assert.Equal(45, script.TimeoutSecs);
        }
        finally
        {
            Directory.Delete(dir, recursive: true);
        }
    }

    [Fact]
    public async Task LoadAsync_WithScriptMissingTimeout_DefaultsToThirtySeconds()
    {
        var dir = CreateTempDirectory();
        try
        {
            var path = Path.Combine(dir, "default-timeout.json");
            await File.WriteAllTextAsync(path, CreateMinimalSceneJson(ScriptBody(@"C:\scripts\switch.bat")));
            var repository = new JsonSceneRepository();

            var config = await repository.LoadAsync(path, CancellationToken.None);

            var script = config.Scenes["bedroom-office"].Script;
            Assert.NotNull(script);
            Assert.Equal(30, script!.TimeoutSecs);
            Assert.Null(script.Args);
        }
        finally
        {
            Directory.Delete(dir, recursive: true);
        }
    }

    [Fact]
    public async Task SaveAsync_ThenLoadAsync_WithScript_RoundTripsScriptPolicy()
    {
        var dir = CreateTempDirectory();
        try
        {
            var repository = new JsonSceneRepository();
            var original = await repository.LoadAsync(ExamplePath, CancellationToken.None);
            var scene = original.Scenes["livingroom-game"];
            var script = new ScriptPolicy(@"C:\scripts\enter-game.ps1", "-Fullscreen", 60);
            var updatedScene = scene with { Script = script };
            var scenes = new Dictionary<string, SceneDefinition>(StringComparer.OrdinalIgnoreCase);
            foreach (var (id, value) in original.Scenes)
            {
                scenes[id] = string.Equals(id, "livingroom-game", StringComparison.OrdinalIgnoreCase) ? updatedScene : value;
            }

            var updated = original with { Scenes = scenes };
            var target = Path.Combine(dir, "script-roundtrip.json");
            await repository.SaveAsync(target, updated, CancellationToken.None);
            var json = await File.ReadAllTextAsync(target);
            var loaded = await repository.LoadAsync(target, CancellationToken.None);

            Assert.Contains("\"script\"", json, StringComparison.Ordinal);
            Assert.Equal(1, loaded.SchemaVersion);
            Assert.Equal(script, loaded.Scenes["livingroom-game"].Script);
            Assert.Null(loaded.Scenes["bedroom-office"].Script);
            Assert.Equal("livingroom-game", loaded.Scenes["livingroom-game"].Id);
        }
        finally
        {
            Directory.Delete(dir, recursive: true);
        }
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    public async Task LoadAsync_WithEmptyScriptPath_ThrowsReadableSceneConfigException(string scriptPath)
    {
        var dir = CreateTempDirectory();
        try
        {
            var path = Path.Combine(dir, "empty-script-path.json");
            await File.WriteAllTextAsync(path, CreateMinimalSceneJson(ScriptBody(scriptPath)));
            var repository = new JsonSceneRepository();

            var ex = await Assert.ThrowsAsync<SceneConfigException>(() => repository.LoadAsync(path, CancellationToken.None));
            Assert.Contains("bedroom-office", ex.Message, StringComparison.Ordinal);
            Assert.Contains("script.path", ex.Message, StringComparison.OrdinalIgnoreCase);
        }
        finally
        {
            Directory.Delete(dir, recursive: true);
        }
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    [InlineData(3601)]
    public async Task LoadAsync_WithInvalidScriptTimeout_ThrowsReadableSceneConfigException(int timeoutSecs)
    {
        var dir = CreateTempDirectory();
        try
        {
            var path = Path.Combine(dir, $"bad-timeout-{timeoutSecs}.json");
            await File.WriteAllTextAsync(path, CreateMinimalSceneJson(ScriptBody(@"C:\scripts\switch.ps1", null, timeoutSecs)));
            var repository = new JsonSceneRepository();

            var ex = await Assert.ThrowsAsync<SceneConfigException>(() => repository.LoadAsync(path, CancellationToken.None));
            Assert.Contains("bedroom-office", ex.Message, StringComparison.Ordinal);
            Assert.Contains("script.timeout_secs", ex.Message, StringComparison.OrdinalIgnoreCase);
            Assert.Contains(timeoutSecs.ToString(System.Globalization.CultureInfo.InvariantCulture), ex.Message, StringComparison.Ordinal);
        }
        finally
        {
            Directory.Delete(dir, recursive: true);
        }
    }

    [Fact]
    public async Task SaveAsync_WithEmptyScriptPath_ThrowsSceneConfigException()
    {
        var dir = CreateTempDirectory();
        try
        {
            var repository = new JsonSceneRepository();
            var original = await repository.LoadAsync(ExamplePath, CancellationToken.None);
            var scene = original.Scenes["bedroom-office"];
            var updated = original with
            {
                Scenes = new Dictionary<string, SceneDefinition>(StringComparer.OrdinalIgnoreCase)
                {
                    ["bedroom-office"] = scene with { Script = new ScriptPolicy("  ") },
                },
            };
            var target = Path.Combine(dir, "invalid-script-save.json");

            var ex = await Assert.ThrowsAsync<SceneConfigException>(() => repository.SaveAsync(target, updated, CancellationToken.None));
            Assert.Contains("bedroom-office", ex.Message, StringComparison.Ordinal);
            Assert.Contains("script.path", ex.Message, StringComparison.OrdinalIgnoreCase);
            Assert.False(File.Exists(target));
        }
        finally
        {
            Directory.Delete(dir, recursive: true);
        }
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-5)]
    [InlineData(3601)]
    public async Task SaveAsync_WithInvalidScriptTimeout_ThrowsSceneConfigException(int timeoutSecs)
    {
        var dir = CreateTempDirectory();
        try
        {
            var repository = new JsonSceneRepository();
            var original = await repository.LoadAsync(ExamplePath, CancellationToken.None);
            var scene = original.Scenes["bedroom-office"];
            var updated = original with
            {
                Scenes = new Dictionary<string, SceneDefinition>(StringComparer.OrdinalIgnoreCase)
                {
                    ["bedroom-office"] = scene with { Script = new ScriptPolicy(@"C:\scripts\switch.ps1", null, timeoutSecs) },
                },
            };
            var target = Path.Combine(dir, $"invalid-script-timeout-{timeoutSecs}.json");

            var ex = await Assert.ThrowsAsync<SceneConfigException>(() => repository.SaveAsync(target, updated, CancellationToken.None));
            Assert.Contains("bedroom-office", ex.Message, StringComparison.Ordinal);
            Assert.Contains("script.timeout_secs", ex.Message, StringComparison.OrdinalIgnoreCase);
            Assert.False(File.Exists(target));
        }
        finally
        {
            Directory.Delete(dir, recursive: true);
        }
    }
}
