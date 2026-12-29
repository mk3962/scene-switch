using System.Diagnostics;
using SceneSwitch.Domain.Models;
using SceneSwitch.Infrastructure.Config;

namespace SceneSwitch.Tests;

/// <summary>
/// End-to-end CLI tests for the <c>delete</c> subcommand and zero-scene <c>list</c> output (ADR-0004).
/// Always runs against isolated temp config files and never touches user AppData.
/// </summary>
public sealed class CliDeleteCommandTests
{
    [Fact]
    public async Task Delete_ExistingScene_RemovesSceneWritesDiskAndReturnsZero()
    {
        var tempDir = CreateTempDir();
        try
        {
            var configPath = Path.Combine(tempDir, "scenes.json");
            var repository = new JsonSceneRepository();
            await repository.SaveAsync(configPath, CreateTwoSceneConfig(), CancellationToken.None);

            var result = await RunCliAsync("delete", "livingroom-game", "--config", configPath);

            Assert.Equal(0, result.ExitCode);
            Assert.Contains("Deleted scene 'livingroom-game'", result.StdOut, StringComparison.Ordinal);
            Assert.Contains("remaining scenes : 1", result.StdOut, StringComparison.Ordinal);

            var reloaded = await repository.LoadAsync(configPath, CancellationToken.None);
            Assert.Single(reloaded.Scenes);
            Assert.True(reloaded.Scenes.ContainsKey("bedroom-office"));
            Assert.False(reloaded.Scenes.ContainsKey("livingroom-game"));
        }
        finally
        {
            TryDeleteDir(tempDir);
        }
    }

    [Fact]
    public async Task Delete_LastScene_ThenList_ReturnsZeroWithEmptyScenesHint()
    {
        var tempDir = CreateTempDir();
        try
        {
            var configPath = Path.Combine(tempDir, "scenes.json");
            var repository = new JsonSceneRepository();
            await repository.SaveAsync(configPath, CreateSingleSceneConfig("solo"), CancellationToken.None);

            var deleteResult = await RunCliAsync("delete", "solo", "--config", configPath);
            Assert.Equal(0, deleteResult.ExitCode);
            Assert.Contains("remaining scenes : 0", deleteResult.StdOut, StringComparison.Ordinal);

            var reloaded = await repository.LoadAsync(configPath, CancellationToken.None);
            Assert.Empty(reloaded.Scenes);

            var listResult = await RunCliAsync("list", "--config", configPath);
            Assert.Equal(0, listResult.ExitCode);
            Assert.Contains("(no scenes configured)", listResult.StdOut, StringComparison.Ordinal);
        }
        finally
        {
            TryDeleteDir(tempDir);
        }
    }

    [Fact]
    public async Task Delete_MissingSceneId_WritesStderrAndReturnsTwo()
    {
        var resultNoArgs = await RunCliAsync("delete");
        Assert.Equal(2, resultNoArgs.ExitCode);
        Assert.Contains("Missing required <scene-id>", resultNoArgs.StdErr, StringComparison.Ordinal);

        var resultFlagFirst = await RunCliAsync("delete", "--config", "ignored.json");
        Assert.Equal(2, resultFlagFirst.ExitCode);
        Assert.Contains("Missing required <scene-id>", resultFlagFirst.StdErr, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Delete_UnknownOption_WritesStderrAndReturnsTwo()
    {
        var result = await RunCliAsync("delete", "bedroom-office", "--bogus");

        Assert.Equal(2, result.ExitCode);
        Assert.Contains("Unknown option", result.StdErr, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Delete_NonExistentScene_WritesStderrAndReturnsTwo()
    {
        var tempDir = CreateTempDir();
        try
        {
            var configPath = Path.Combine(tempDir, "scenes.json");
            var repository = new JsonSceneRepository();
            await repository.SaveAsync(configPath, CreateSingleSceneConfig("bedroom-office"), CancellationToken.None);

            var result = await RunCliAsync("delete", "does-not-exist", "--config", configPath);

            Assert.Equal(2, result.ExitCode);
            Assert.Contains("not found", result.StdErr, StringComparison.Ordinal);

            var reloaded = await repository.LoadAsync(configPath, CancellationToken.None);
            Assert.Single(reloaded.Scenes);
        }
        finally
        {
            TryDeleteDir(tempDir);
        }
    }

    [Fact]
    public async Task Delete_CorruptedConfigFile_WritesStderrAndReturnsTwo()
    {
        var tempDir = CreateTempDir();
        try
        {
            var configPath = Path.Combine(tempDir, "corrupted.json");
            await File.WriteAllTextAsync(configPath, "{ not valid json");

            var result = await RunCliAsync("delete", "bedroom-office", "--config", configPath);

            Assert.Equal(2, result.ExitCode);
            Assert.False(string.IsNullOrWhiteSpace(result.StdErr));
        }
        finally
        {
            TryDeleteDir(tempDir);
        }
    }

    private static async Task<CliRunResult> RunCliAsync(params string[] args)
    {
        var cliDllPath = Path.Combine(AppContext.BaseDirectory, "SceneSwitch.Cli.dll");
        Assert.True(File.Exists(cliDllPath), $"Expected CLI assembly at '{cliDllPath}'.");

        var startInfo = new ProcessStartInfo("dotnet")
        {
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            CreateNoWindow = true,
        };
        startInfo.ArgumentList.Add(cliDllPath);
        foreach (var arg in args)
        {
            startInfo.ArgumentList.Add(arg);
        }

        using var process = Process.Start(startInfo);
        Assert.NotNull(process);

        var stdoutTask = process!.StandardOutput.ReadToEndAsync();
        var stderrTask = process.StandardError.ReadToEndAsync();
        await process.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(15));

        return new CliRunResult(process.ExitCode, await stdoutTask, await stderrTask);
    }

    private static SceneConfigFile CreateTwoSceneConfig() =>
        new(
            SchemaVersion: 1,
            Defaults: new TransitionDefaults(15, 8, ["Virtual Display Driver"]),
            Hotkeys: new HotkeyBindings("Ctrl+Alt+1", "Ctrl+Alt+2", "Ctrl+Alt+Enter"),
            Scenes: new Dictionary<string, SceneDefinition>(StringComparer.OrdinalIgnoreCase)
            {
                ["bedroom-office"] = CreateScene("bedroom-office", "卧室办公"),
                ["livingroom-game"] = CreateScene("livingroom-game", "客厅游戏"),
            });

    private static SceneConfigFile CreateSingleSceneConfig(string sceneId) =>
        new(
            SchemaVersion: 1,
            Defaults: new TransitionDefaults(15, 8, ["Virtual Display Driver"]),
            Hotkeys: new HotkeyBindings("Ctrl+Alt+1", "Ctrl+Alt+2", "Ctrl+Alt+Enter"),
            Scenes: new Dictionary<string, SceneDefinition>(StringComparer.OrdinalIgnoreCase)
            {
                [sceneId] = CreateScene(sceneId, sceneId),
            });

    private static SceneDefinition CreateScene(string id, string displayName) =>
        new(
            Id: id,
            DisplayName: displayName,
            RequireConfirm: false,
            ConfirmTimeoutSecs: null,
            Displays: [],
            Audio: new AudioTarget(new AudioMatchCriteria(null, "Speakers", null), true, null),
            Steam: new SteamPolicy(SteamBigPictureMode.Keep));

    private static string CreateTempDir()
    {
        var dir = Path.Combine(Path.GetTempPath(), "scene-switch-cli-delete-tests", Guid.NewGuid().ToString("N"));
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

    private sealed record CliRunResult(int ExitCode, string StdOut, string StdErr);
}
