using System.Reflection;
using SceneSwitch.Application;
using SceneSwitch.Desktop.Services;
using SceneSwitch.Desktop.ViewModels;
using SceneSwitch.Domain.Contracts;
using SceneSwitch.Domain.Models;
using SceneSwitch.Infrastructure.Logging;
using SceneSwitch.Infrastructure.Startup;
using SceneSwitch.Tests.Fakes;

namespace SceneSwitch.Tests;

/// <summary>
/// Pure in-memory unit tests for <see cref="ScenesViewModel"/> scene deletion, draft isolation,
/// empty-config reset, and standard hotkey scene degradation (ADR-0004).
/// </summary>
public sealed class SceneDeletionViewModelTests
{
    [Fact]
    public async Task DeleteSelectedScene_PersistedScene_SavesAndRefreshesWithoutWritingUnrelatedDirtyDraft()
    {
        var tempDir = CreateTempDir();
        try
        {
            var persisted = CreateConfig(
                CreateScene("bedroom-office", "卧室办公"),
                CreateScene("custom-scene", "自定义场景"));
            var repository = new InMemorySceneRepository(persisted);
            string? capturedMessage = null;

            var (main, scenesVm) = CreateHarness(
                tempDir,
                repository,
                (_, message) =>
                {
                    capturedMessage = message;
                    return true;
                });
            main.ApplyConfigFromEditor(persisted);

            // Inject an unsaved draft scene directly into the working dictionary and mark the current scene dirty.
            var workingScenes = GetWorkingScenes(scenesVm);
            workingScenes["unsaved-draft"] = CreateScene("unsaved-draft", "未保存草稿");
            scenesVm.SceneIds.Add("unsaved-draft");
            scenesVm.SelectedSceneId = "custom-scene";
            scenesVm.DisplayName = "未保存编辑";

            Assert.True(scenesVm.HasUnsavedChanges);
            await ExecuteAsyncCommand(scenesVm.DeleteSceneCommand);

            Assert.NotNull(capturedMessage);
            Assert.Contains("未保存的草稿改动", capturedMessage!, StringComparison.Ordinal);
            Assert.Equal(1, repository.SaveCalls);
            Assert.NotNull(repository.LastSaved);
            Assert.Single(repository.LastSaved!.Scenes);
            Assert.True(repository.LastSaved.Scenes.ContainsKey("bedroom-office"));
            Assert.False(repository.LastSaved.Scenes.ContainsKey("custom-scene"));
            Assert.False(repository.LastSaved.Scenes.ContainsKey("unsaved-draft"));

            Assert.Single(main.Config!.Scenes);
            Assert.Single(main.Overview.SceneCards);
            Assert.Equal(["bedroom-office"], scenesVm.SceneIds);
        }
        finally
        {
            TryDeleteDir(tempDir);
        }
    }

    [Fact]
    public async Task DeleteSelectedScene_CancelledByUser_DoesNotSaveOrMutate()
    {
        var tempDir = CreateTempDir();
        try
        {
            var persisted = CreateConfig(CreateScene("bedroom-office", "卧室办公"));
            var repository = new InMemorySceneRepository(persisted);
            var (main, scenesVm) = CreateHarness(tempDir, repository, (_, _) => false);
            main.ApplyConfigFromEditor(persisted);
            scenesVm.SelectedSceneId = "bedroom-office";

            await ExecuteAsyncCommand(scenesVm.DeleteSceneCommand);

            Assert.Equal(0, repository.SaveCalls);
            Assert.Single(main.Config!.Scenes);
            Assert.Equal(["bedroom-office"], scenesVm.SceneIds);
            Assert.Equal("bedroom-office", scenesVm.SelectedSceneId);
        }
        finally
        {
            TryDeleteDir(tempDir);
        }
    }

    [Fact]
    public async Task DeleteSelectedScene_UnsavedDraft_RemovesFromMemoryWithoutSaving()
    {
        var tempDir = CreateTempDir();
        try
        {
            var persisted = CreateConfig(CreateScene("bedroom-office", "卧室办公"));
            var repository = new InMemorySceneRepository(persisted);
            string? capturedMessage = null;

            var (main, scenesVm) = CreateHarness(
                tempDir,
                repository,
                (_, message) =>
                {
                    capturedMessage = message;
                    return true;
                });
            main.ApplyConfigFromEditor(persisted);

            var workingScenes = GetWorkingScenes(scenesVm);
            workingScenes["draft-only"] = CreateScene("draft-only", "仅草稿");
            scenesVm.SceneIds.Add("draft-only");
            scenesVm.SelectedSceneId = "draft-only";

            await ExecuteAsyncCommand(scenesVm.DeleteSceneCommand);

            Assert.NotNull(capturedMessage);
            Assert.Contains("尚未写入磁盘", capturedMessage!, StringComparison.Ordinal);
            Assert.Equal(0, repository.SaveCalls);
            Assert.Single(main.Config!.Scenes);
            Assert.Equal(["bedroom-office"], scenesVm.SceneIds);
            Assert.Equal("bedroom-office", scenesVm.SelectedSceneId);
            Assert.False(scenesVm.HasUnsavedChanges);
        }
        finally
        {
            TryDeleteDir(tempDir);
        }
    }

    [Fact]
    public async Task DeleteSelectedScene_LastRemainingScene_ResetsEditorAndCommandsSafely()
    {
        var tempDir = CreateTempDir();
        try
        {
            var persisted = CreateConfig(CreateScene("solo", "单独场景", requireConfirm: true, volumePercent: 45));
            var repository = new InMemorySceneRepository(persisted);
            var (main, scenesVm) = CreateHarness(tempDir, repository, (_, _) => true);
            main.ApplyConfigFromEditor(persisted);
            scenesVm.SelectedSceneId = "solo";

            Assert.True(scenesVm.HasSelectedScene);
            Assert.False(scenesVm.HasNoScene);
            Assert.True(scenesVm.DeleteSceneCommand.CanExecute(null));

            await ExecuteAsyncCommand(scenesVm.DeleteSceneCommand);

            Assert.Equal(1, repository.SaveCalls);
            Assert.Empty(repository.LastSaved!.Scenes);
            Assert.Empty(main.Config!.Scenes);
            Assert.Empty(main.Overview.SceneCards);
            Assert.Empty(scenesVm.SceneIds);
            Assert.Null(scenesVm.SelectedSceneId);
            Assert.False(scenesVm.HasSelectedScene);
            Assert.True(scenesVm.HasNoScene);
            Assert.False(scenesVm.SaveCommand.CanExecute(null));
            Assert.False(scenesVm.RevertCommand.CanExecute(null));
            Assert.False(scenesVm.DeleteSceneCommand.CanExecute(null));
            Assert.Equal(string.Empty, scenesVm.DisplayName);
            Assert.False(scenesVm.RequireConfirm);
            Assert.True(scenesVm.VolumeIsNull);
            Assert.Equal("null", scenesVm.VolumeText);
            Assert.Equal(string.Empty, scenesVm.ScriptPath);
        }
        finally
        {
            TryDeleteDir(tempDir);
        }
    }

    [Theory]
    [InlineData("bedroom-office", "Ctrl+Alt+1")]
    [InlineData("livingroom-game", "Ctrl+Alt+2")]
    public async Task DeleteSelectedScene_StandardHotkeyScene_WarnsAndDegradesSafelyOnSwitch(string sceneId, string expectedHotkey)
    {
        var tempDir = CreateTempDir();
        try
        {
            var persisted = CreateConfig(
                CreateScene("bedroom-office", "卧室办公"),
                CreateScene("livingroom-game", "客厅游戏"));
            var repository = new InMemorySceneRepository(persisted);
            string? capturedMessage = null;

            var (main, scenesVm) = CreateHarness(
                tempDir,
                repository,
                (_, message) =>
                {
                    capturedMessage = message;
                    return true;
                });
            main.ApplyConfigFromEditor(persisted);
            scenesVm.SelectedSceneId = sceneId;

            await ExecuteAsyncCommand(scenesVm.DeleteSceneCommand);

            Assert.NotNull(capturedMessage);
            Assert.Contains(expectedHotkey, capturedMessage!, StringComparison.Ordinal);
            Assert.Contains("热键将失效", capturedMessage!, StringComparison.Ordinal);

            // Hotkey bindings remain in config while the scene is removed.
            Assert.Equal(persisted.Hotkeys, main.Config!.Hotkeys);
            Assert.False(main.Config.Scenes.ContainsKey(sceneId));

            // Triggering switch for the deleted standard scene fails gracefully without throwing.
            var switchResult = await main.SwitchSceneByIdAsync(sceneId);
            Assert.Null(switchResult.RunResult);
            Assert.False(switchResult.RejectedBusy);
            Assert.NotNull(switchResult.ErrorMessage);
        }
        finally
        {
            TryDeleteDir(tempDir);
        }
    }

    private static (MainViewModel Main, ScenesViewModel Scenes) CreateHarness(
        string tempDir,
        InMemorySceneRepository repository,
        Func<string, string, bool> confirmDelete)
    {
        var configPath = Path.Combine(tempDir, "scenes.json");
        var logPath = Path.Combine(tempDir, "logs", "transitions.jsonl");
        var options = new DesktopLaunchOptions { ConfigPath = configPath, LogFilePath = logPath };
        var snapshotService = new DesktopSnapshotService(
            new FakeDisplayBackend(),
            new FakeAudioBackend(),
            new FakeSteamBackend());
        var logger = new JsonlTransitionLogger(logPath);
        var runner = new DesktopTransitionRunner(
            logger,
            new FakeConfirmationPrompt(ConfirmDecision.Confirmed),
            configPath,
            (_, p) => new TransitionOrchestrator(new ActionRegistry([new FakeSwitchAction("display", ActionPhase.PreConfirm, 10)]), p));
        var services = new DesktopAppServices(
            options,
            bundledExamplePath: null,
            hotkeyHost: null,
            repository: repository,
            snapshotService: snapshotService,
            autostartService: new FakeAutostartService(),
            historyReader: new JsonlTransitionHistoryReader(logPath),
            logger: logger,
            confirmationPrompt: new DesktopConfirmationPrompt(() => "Ctrl+Alt+Enter"),
            transitionRunner: runner);

        var main = new MainViewModel(services);
        var scenesVm = new ScenesViewModel(main, services, confirmDelete);
        main.ConfigUpdated += _ => scenesVm.LoadFromConfig();
        return (main, scenesVm);
    }

    private static Dictionary<string, SceneDefinition> GetWorkingScenes(ScenesViewModel vm)
    {
        var field = typeof(ScenesViewModel).GetField("_workingScenes", BindingFlags.Instance | BindingFlags.NonPublic);
        Assert.NotNull(field);
        return Assert.IsType<Dictionary<string, SceneDefinition>>(field!.GetValue(vm));
    }

    private static Task ExecuteAsyncCommand(AsyncRelayCommand command)
    {
        var field = typeof(AsyncRelayCommand).GetField("_execute", BindingFlags.Instance | BindingFlags.NonPublic);
        Assert.NotNull(field);
        var delegateFn = Assert.IsType<Func<Task>>(field!.GetValue(command));
        return delegateFn();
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

    private static SceneDefinition CreateScene(
        string id,
        string displayName,
        bool requireConfirm = false,
        int? volumePercent = null) =>
        new(
            Id: id,
            DisplayName: displayName,
            RequireConfirm: requireConfirm,
            ConfirmTimeoutSecs: requireConfirm ? 15 : null,
            Displays: [],
            Audio: new AudioTarget(new AudioMatchCriteria(null, "Speakers", null), true, volumePercent),
            Steam: new SteamPolicy(SteamBigPictureMode.Keep));

    private static string CreateTempDir()
    {
        var dir = Path.Combine(Path.GetTempPath(), "scene-switch-vm-delete-tests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        return dir;
    }

    private static void TryDeleteDir(string dir)
    {
        if (Directory.Exists(dir))
        {
            Directory.Delete(dir, recursive: true);
        }
    }

    private sealed class InMemorySceneRepository(SceneConfigFile initial) : ISceneRepository
    {
        private SceneConfigFile _current = initial;

        public int SaveCalls { get; private set; }

        public SceneConfigFile? LastSaved { get; private set; }

        public Task<SceneConfigFile> LoadAsync(string path, CancellationToken ct) => Task.FromResult(_current);

        public Task SaveAsync(string path, SceneConfigFile config, CancellationToken ct)
        {
            SaveCalls++;
            _current = config;
            LastSaved = config;
            return Task.CompletedTask;
        }
    }

    private sealed class FakeAutostartService : IAutostartService
    {
        public bool IsEnabled() => false;

        public string? GetCommand() => null;

        public void Enable(string executablePath, string? arguments = null)
        {
        }

        public void Disable()
        {
        }

        public string BuildCommandLine(string executablePath, string? arguments = null) =>
            string.IsNullOrWhiteSpace(arguments)
                ? $"\"{executablePath.Trim().Trim('\"')}\""
                : $"\"{executablePath.Trim().Trim('\"')}\" {arguments.Trim()}";
    }
}
