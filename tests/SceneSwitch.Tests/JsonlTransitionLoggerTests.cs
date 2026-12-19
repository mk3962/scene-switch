using System.Text.Json;
using SceneSwitch.Domain.Contracts;
using SceneSwitch.Domain.Models;
using SceneSwitch.Infrastructure.Logging;

namespace SceneSwitch.Tests;

public sealed class JsonlTransitionLoggerTests : IDisposable
{
    private readonly string _tempDir;

    public JsonlTransitionLoggerTests()
    {
        _tempDir = Path.Combine(Path.GetTempPath(), $"scene-switch-tests-{Guid.NewGuid():N}");
    }

    public void Dispose()
    {
        if (Directory.Exists(_tempDir))
        {
            Directory.Delete(_tempDir, recursive: true);
        }
    }

    private static TransitionReport CreateReport(string transitionId = "abc123def456", TransitionOutcome outcome = TransitionOutcome.Committed) =>
        new(
            TransitionId: transitionId,
            SceneId: "livingroom-game",
            Outcome: outcome,
            Steps:
            [
                new ActionExecutionRecord("display", ActionPhase.PreConfirm, 10, "applied", "topology applied"),
                new ActionExecutionRecord("audio", ActionPhase.PreConfirm, 20, "applied", "endpoint set"),
                new ActionExecutionRecord("confirm", ActionPhase.PreConfirm, int.MaxValue, "confirmed", "Confirmed within 15s."),
            ],
            Warnings: ["audio: waiting"],
            Errors: []);

    [Fact]
    public async Task AppendAsync_WritesSingleLineJsonWithRequiredFields()
    {
        var logPath = Path.Combine(_tempDir, "nested", "transitions.jsonl");
        var logger = new JsonlTransitionLogger(logPath);
        var report = CreateReport();
        var context = new JsonlLogContext("real", "C:\\cfg\\scenes.json", 1234, new DateTimeOffset(2026, 12, 19, 10, 0, 0, TimeSpan.Zero));

        var result = await logger.AppendAsync(report, context, CancellationToken.None);

        Assert.True(result.Succeeded, result.Error);
        Assert.Equal(Path.GetFullPath(logPath), result.Path);
        Assert.True(File.Exists(logPath));

        var lines = await File.ReadAllLinesAsync(logPath);
        Assert.Single(lines);
        using var doc = JsonDocument.Parse(lines[0]);
        var root = doc.RootElement;
        Assert.Equal("abc123def456", root.GetProperty("transition_id").GetString());
        Assert.Equal("livingroom-game", root.GetProperty("scene_id").GetString());
        Assert.Equal("Committed", root.GetProperty("outcome").GetString());
        Assert.Equal(1234, root.GetProperty("duration_ms").GetInt64());
        Assert.Equal("real", root.GetProperty("mode").GetString());
        Assert.Equal("C:\\cfg\\scenes.json", root.GetProperty("config_path").GetString());
        Assert.Equal("2026-12-19T10:00:00.0000000+00:00", root.GetProperty("timestamp").GetString());
        Assert.Equal(3, root.GetProperty("steps").GetArrayLength());
        Assert.Equal("display", root.GetProperty("steps")[0].GetProperty("action_id").GetString());
        Assert.Equal("PreConfirm", root.GetProperty("steps")[0].GetProperty("phase").GetString());
        Assert.Equal(10, root.GetProperty("steps")[0].GetProperty("order").GetInt32());
        Assert.Equal("applied", root.GetProperty("steps")[0].GetProperty("decision").GetString());
        Assert.Single(root.GetProperty("warnings").EnumerateArray());
        Assert.Empty(root.GetProperty("errors").EnumerateArray());
    }

    [Fact]
    public async Task AppendAsync_CalledTwice_AppendsTwoParsableJsonLines()
    {
        var logPath = Path.Combine(_tempDir, "transitions.jsonl");
        var logger = new JsonlTransitionLogger(logPath);
        var context = new JsonlLogContext("mock", null, 10);

        await logger.AppendAsync(CreateReport("first"), context, CancellationToken.None);
        await logger.AppendAsync(CreateReport("second", TransitionOutcome.RolledBackTimeout), context, CancellationToken.None);

        var lines = await File.ReadAllLinesAsync(logPath);
        Assert.Equal(2, lines.Length);
        Assert.All(lines, line => Assert.NotNull(JsonDocument.Parse(line)));
        using var first = JsonDocument.Parse(lines[0]);
        using var second = JsonDocument.Parse(lines[1]);
        Assert.Equal("first", first.RootElement.GetProperty("transition_id").GetString());
        Assert.Equal("second", second.RootElement.GetProperty("transition_id").GetString());
        Assert.Equal("RolledBackTimeout", second.RootElement.GetProperty("outcome").GetString());
    }

    [Fact]
    public async Task AppendAsync_WhenPathIsInvalidDirectory_ReturnsFailedWithoutThrowing()
    {
        // A directory path used as the target file path must fail gracefully instead of throwing.
        var directoryPath = Path.Combine(_tempDir, "is-a-directory");
        Directory.CreateDirectory(directoryPath);
        var logger = new JsonlTransitionLogger(directoryPath);

        var result = await logger.AppendAsync(CreateReport(), new JsonlLogContext("real", null, 5), CancellationToken.None);

        Assert.False(result.Succeeded);
        Assert.False(string.IsNullOrWhiteSpace(result.Error));
    }

    [Fact]
    public void DefaultLogPath_IsUnderLocalApplicationDataSceneSwitchLogs()
    {
        var expected = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "scene-switch",
            "logs",
            "transitions.jsonl");

        Assert.Equal(expected, JsonlTransitionLogger.DefaultLogPath);
    }
}
