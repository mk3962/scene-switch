using SceneSwitch.Desktop.Services;
using SceneSwitch.Domain.Contracts;
using SceneSwitch.Domain.Models;
using SceneSwitch.Infrastructure.Config;
using SceneSwitch.Infrastructure.Logging;
using SceneSwitch.Infrastructure.Startup;
using SceneSwitch.Tests.Fakes;

namespace SceneSwitch.Tests;

/// <summary>
/// Verifies the injectable DesktopAppServices composition root accepts hardware-free fakes
/// and resolves explicit paths without constructing default-path or real-hardware behavior.
/// </summary>
public sealed class DesktopAppServicesTests
{
    [Fact]
    public void Constructor_WithDependencyOverrides_ExposesInjectedServicesWithoutSideEffects()
    {
        var tempRoot = Path.Combine(Path.GetTempPath(), "scene-switch-services-tests", Guid.NewGuid().ToString("N"));
        var configPath = Path.Combine(tempRoot, "scenes.json");
        var logPath = Path.Combine(tempRoot, "logs", "transitions.jsonl");
        var options = new DesktopLaunchOptions
        {
            ConfigPath = configPath,
            LogFilePath = logPath,
            Minimized = true,
        };
        var repository = new FakeSceneRepository();
        var displayBackend = new FakeDisplayBackend();
        var audioBackend = new FakeAudioBackend();
        var steamBackend = new FakeSteamBackend();
        var snapshotService = new DesktopSnapshotService(displayBackend, audioBackend, steamBackend);
        var autostart = new FakeAutostartService();
        var historyReader = new JsonlTransitionHistoryReader(logPath);
        var logger = new JsonlTransitionLogger(logPath);
        var confirmationPrompt = new DesktopConfirmationPrompt(() => "Ctrl+Alt+Enter");
        var transitionRunner = new DesktopTransitionRunner(
            logger,
            new FakeConfirmationPrompt(ConfirmDecision.Confirmed),
            configPath);

        var services = new DesktopAppServices(
            options,
            bundledExamplePath: "bundled-scenes.json",
            hotkeyHost: null,
            repository: repository,
            snapshotService: snapshotService,
            autostartService: autostart,
            historyReader: historyReader,
            logger: logger,
            confirmationPrompt: confirmationPrompt,
            transitionRunner: transitionRunner);

        Assert.Equal(Path.GetFullPath(configPath), services.ConfigPath);
        Assert.Equal(Path.GetFullPath(logPath), services.LogPath);
        Assert.NotEqual(SceneConfigPaths.DefaultConfigPath, services.ConfigPath);
        Assert.NotEqual(JsonlTransitionLogger.DefaultLogPath, services.LogPath);
        Assert.True(services.Minimized);
        Assert.Equal("bundled-scenes.json", services.BundledExamplePath);
        Assert.Same(repository, services.Repository);
        Assert.Same(snapshotService, services.SnapshotService);
        Assert.Same(autostart, services.AutostartService);
        Assert.Same(historyReader, services.HistoryReader);
        Assert.Same(logger, services.Logger);
        Assert.Same(confirmationPrompt, services.ConfirmationPrompt);
        Assert.Same(transitionRunner, services.TransitionRunner);
        Assert.Equal(0, repository.LoadCalls);
        Assert.Equal(0, repository.SaveCalls);
        Assert.Equal(0, autostart.GetCalls);
        Assert.Equal(0, autostart.EnableCalls);
        Assert.Equal(0, autostart.DisableCalls);
        Assert.Equal(0, displayBackend.ApplyTopologyCalls);
        Assert.Equal(0, audioBackend.ActiveEndpointQueries);
        Assert.Equal(0, steamBackend.OpenBigPictureCalls);
        Assert.False(File.Exists(configPath));
        Assert.False(File.Exists(logPath));
    }

    [Fact]
    public async Task Constructor_WithPartialOverrides_UsesInjectedRepositoryAndKeepsSafeDefaults()
    {
        var tempRoot = Path.Combine(Path.GetTempPath(), "scene-switch-services-tests", Guid.NewGuid().ToString("N"));
        var configPath = Path.Combine(tempRoot, "scenes.json");
        var logPath = Path.Combine(tempRoot, "logs", "transitions.jsonl");
        var options = new DesktopLaunchOptions
        {
            ConfigPath = configPath,
            LogFilePath = logPath,
        };
        var repository = new FakeSceneRepository();
        var expected = DesktopConfigFactory.CreateEmptyConfig();

        var services = new DesktopAppServices(options, null, null, repository: repository);

        Assert.Same(repository, services.Repository);
        Assert.IsType<WindowsRegistryAutostartService>(services.AutostartService);
        Assert.Equal(Path.GetFullPath(configPath), services.ConfigPath);
        Assert.Equal(Path.GetFullPath(logPath), services.LogPath);
        Assert.False(services.Minimized);

        await services.Repository.SaveAsync(configPath, expected, CancellationToken.None);
        var loaded = await services.Repository.LoadAsync(configPath, CancellationToken.None);

        Assert.Equal(1, repository.SaveCalls);
        Assert.Equal(1, repository.LoadCalls);
        Assert.Same(expected, loaded);
    }

    private sealed class FakeSceneRepository : ISceneRepository
    {
        private SceneConfigFile? _stored;

        public int LoadCalls { get; private set; }

        public int SaveCalls { get; private set; }

        public Task<SceneConfigFile> LoadAsync(string path, CancellationToken ct)
        {
            LoadCalls++;
            ct.ThrowIfCancellationRequested();
            return Task.FromResult(_stored ?? DesktopConfigFactory.CreateEmptyConfig());
        }

        public Task SaveAsync(string path, SceneConfigFile config, CancellationToken ct)
        {
            SaveCalls++;
            ct.ThrowIfCancellationRequested();
            _stored = config;
            return Task.CompletedTask;
        }
    }

    private sealed class FakeAutostartService : IAutostartService
    {
        private string? _command;

        public int GetCalls { get; private set; }

        public int EnableCalls { get; private set; }

        public int DisableCalls { get; private set; }

        public bool IsEnabled()
        {
            GetCalls++;
            return !string.IsNullOrWhiteSpace(_command);
        }

        public string? GetCommand()
        {
            GetCalls++;
            return _command;
        }

        public void Enable(string executablePath, string? arguments = null)
        {
            EnableCalls++;
            _command = BuildCommandLine(executablePath, arguments);
        }

        public void Disable()
        {
            DisableCalls++;
            _command = null;
        }

        public string BuildCommandLine(string executablePath, string? arguments = null) =>
            string.IsNullOrWhiteSpace(arguments)
                ? $"\"{executablePath.Trim().Trim('\"')}\""
                : $"\"{executablePath.Trim().Trim('\"')}\" {arguments.Trim()}";
    }
}
