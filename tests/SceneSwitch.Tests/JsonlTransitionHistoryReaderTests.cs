using SceneSwitch.Domain.Contracts;
using SceneSwitch.Domain.Models;
using SceneSwitch.Infrastructure.Logging;

namespace SceneSwitch.Tests;

public sealed class JsonlTransitionHistoryReaderTests : IDisposable
{
    private readonly string _tempDir;

    public JsonlTransitionHistoryReaderTests()
    {
        _tempDir = Path.Combine(Path.GetTempPath(), $"scene-switch-history-tests-{Guid.NewGuid():N}");
        Directory.CreateDirectory(_tempDir);
    }

    public void Dispose()
    {
        if (Directory.Exists(_tempDir))
        {
            Directory.Delete(_tempDir, recursive: true);
        }
    }

    private string LogPath => Path.Combine(_tempDir, "transitions.jsonl");

    private static TransitionReport CreateReport(
        string transitionId = "abc123def456",
        string sceneId = "livingroom-game",
        TransitionOutcome outcome = TransitionOutcome.Committed) =>
        new(
            TransitionId: transitionId,
            SceneId: sceneId,
            Outcome: outcome,
            Steps:
            [
                new ActionExecutionRecord("display", ActionPhase.PreConfirm, 10, "applied", "topology applied"),
                new ActionExecutionRecord("audio", ActionPhase.PreConfirm, 20, "applied", "endpoint set"),
                new ActionExecutionRecord("steam", ActionPhase.PostConfirm, 30, "skipped", "nothing to do"),
            ],
            Warnings: ["audio: waiting", "display: degraded"],
            Errors: ["none"]);

    private async Task AppendAsync(
        string transitionId,
        DateTimeOffset? timestamp = null,
        string sceneId = "livingroom-game",
        TransitionOutcome outcome = TransitionOutcome.Committed,
        string mode = "real",
        string? configPath = "C:\\cfg\\scenes.json",
        long durationMs = 1234)
    {
        var logger = new JsonlTransitionLogger(LogPath);
        var context = new JsonlLogContext(mode, configPath, durationMs, timestamp);
        var result = await logger.AppendAsync(CreateReport(transitionId, sceneId, outcome), context, CancellationToken.None);
        Assert.True(result.Succeeded, result.Error);
    }

    [Fact]
    public void Constructor_DefaultPath_UsesJsonlTransitionLoggerDefaultLogPath()
    {
        var reader = new JsonlTransitionHistoryReader();

        Assert.Equal(JsonlTransitionLogger.DefaultLogPath, reader.LogPath);
    }

    [Fact]
    public async Task ReadAsync_WhenFileMissing_ReturnsFileExistsFalseAndEmptyCollections()
    {
        var reader = new JsonlTransitionHistoryReader(LogPath);

        var result = await reader.ReadAsync();

        Assert.Equal(LogPath, result.LogPath);
        Assert.False(result.FileExists);
        Assert.Empty(result.Entries);
        Assert.Equal(0, result.MalformedLineCount);
        Assert.Empty(result.ParseErrors);
    }

    [Fact]
    public async Task ReadAsync_WhenFileIsEmpty_ReturnsFileExistsTrueAndEmptyEntries()
    {
        await File.WriteAllTextAsync(LogPath, string.Empty);
        var reader = new JsonlTransitionHistoryReader(LogPath);

        var result = await reader.ReadAsync();

        Assert.True(result.FileExists);
        Assert.Empty(result.Entries);
        Assert.Equal(0, result.MalformedLineCount);
        Assert.Empty(result.ParseErrors);
    }

    [Fact]
    public async Task ReadAsync_WhenFileContainsOnlyBlankLines_SkipsBlankLinesWithoutMalformedCount()
    {
        await File.WriteAllTextAsync(LogPath, "\n   \n\t\n\r\n");
        var reader = new JsonlTransitionHistoryReader(LogPath);

        var result = await reader.ReadAsync();

        Assert.True(result.FileExists);
        Assert.Empty(result.Entries);
        Assert.Equal(0, result.MalformedLineCount);
        Assert.Empty(result.ParseErrors);
    }

    [Fact]
    public async Task ReadAsync_RoundTripsEntryWrittenByJsonlTransitionLogger()
    {
        var timestamp = new DateTimeOffset(2026, 12, 19, 10, 30, 0, TimeSpan.FromHours(8));
        var logger = new JsonlTransitionLogger(LogPath);
        var report = CreateReport("roundtrip-1", "bedroom-office", TransitionOutcome.CommittedWithWarnings);
        var context = new JsonlLogContext("real", "C:\\cfg\\scenes.json", 4321, timestamp);

        var appendResult = await logger.AppendAsync(report, context, CancellationToken.None);
        var reader = new JsonlTransitionHistoryReader(LogPath);
        var result = await reader.ReadAsync();

        Assert.True(appendResult.Succeeded, appendResult.Error);
        Assert.True(result.FileExists);
        Assert.Equal(0, result.MalformedLineCount);
        Assert.Empty(result.ParseErrors);
        var entry = Assert.Single(result.Entries);
        Assert.Equal(timestamp, entry.Timestamp);
        Assert.Equal("roundtrip-1", entry.TransitionId);
        Assert.Equal("bedroom-office", entry.SceneId);
        Assert.Equal("CommittedWithWarnings", entry.Outcome);
        Assert.Equal(4321, entry.DurationMs);
        Assert.Equal("real", entry.Mode);
        Assert.Equal("C:\\cfg\\scenes.json", entry.ConfigPath);
        Assert.Equal(3, entry.Steps.Count);
        Assert.Equal("display", entry.Steps[0].ActionId);
        Assert.Equal("PreConfirm", entry.Steps[0].Phase);
        Assert.Equal(10, entry.Steps[0].Order);
        Assert.Equal("applied", entry.Steps[0].Decision);
        Assert.Equal("topology applied", entry.Steps[0].Message);
        Assert.Equal("steam", entry.Steps[2].ActionId);
        Assert.Equal("PostConfirm", entry.Steps[2].Phase);
        Assert.Equal(30, entry.Steps[2].Order);
        Assert.Equal(["audio: waiting", "display: degraded"], entry.Warnings);
        Assert.Equal(["none"], entry.Errors);
    }

    [Fact]
    public async Task ReadAsync_RoundTripsNullConfigPathAndEmptyLists()
    {
        var logger = new JsonlTransitionLogger(LogPath);
        var report = new TransitionReport("nullable", "livingroom-game", TransitionOutcome.PreflightFailed, [], [], []);
        await logger.AppendAsync(report, new JsonlLogContext("dry-run", null, 0, DateTimeOffset.UnixEpoch), CancellationToken.None);

        var result = await new JsonlTransitionHistoryReader(LogPath).ReadAsync();

        var entry = Assert.Single(result.Entries);
        Assert.Null(entry.ConfigPath);
        Assert.Empty(entry.Steps);
        Assert.Empty(entry.Warnings);
        Assert.Empty(entry.Errors);
    }

    [Fact]
    public async Task ReadAsync_OrdersByTimestampDescendingAndBreaksTiesByLaterWrittenFirst()
    {
        await AppendAsync("oldest", new DateTimeOffset(2026, 12, 19, 8, 0, 0, TimeSpan.Zero));
        await AppendAsync("tie-first", new DateTimeOffset(2026, 12, 19, 10, 0, 0, TimeSpan.Zero));
        await AppendAsync("newest", new DateTimeOffset(2026, 12, 19, 12, 0, 0, TimeSpan.Zero));
        await AppendAsync("tie-second", new DateTimeOffset(2026, 12, 19, 10, 0, 0, TimeSpan.Zero));

        var result = await new JsonlTransitionHistoryReader(LogPath).ReadAsync();

        Assert.Equal(["newest", "tie-second", "tie-first", "oldest"], result.Entries.Select(e => e.TransitionId).ToArray());
    }

    [Fact]
    public async Task ReadAsync_PlacesEntriesWithoutTimestampAfterTimestampedEntries()
    {
        var lines = new[]
        {
            "{\"timestamp\":\"not-a-date\",\"transition_id\":\"bad-ts-newer-line\",\"scene_id\":\"s\",\"outcome\":\"Committed\",\"duration_ms\":1,\"mode\":\"real\",\"config_path\":null,\"steps\":[],\"warnings\":[],\"errors\":[]}",
            "{\"timestamp\":\"2026-12-19T09:00:00.0000000+00:00\",\"transition_id\":\"timestamped\",\"scene_id\":\"s\",\"outcome\":\"Committed\",\"duration_ms\":1,\"mode\":\"real\",\"config_path\":null,\"steps\":[],\"warnings\":[],\"errors\":[]}",
            "{\"transition_id\":\"missing-ts\",\"scene_id\":\"s\",\"outcome\":\"Committed\",\"duration_ms\":1,\"mode\":\"real\",\"config_path\":null,\"steps\":[],\"warnings\":[],\"errors\":[]}",
        };
        await File.WriteAllLinesAsync(LogPath, lines);

        var result = await new JsonlTransitionHistoryReader(LogPath).ReadAsync();

        Assert.Equal(0, result.MalformedLineCount);
        Assert.Equal(3, result.Entries.Count);
        Assert.Equal("timestamped", result.Entries[0].TransitionId);
        Assert.NotNull(result.Entries[0].Timestamp);
        Assert.Null(result.Entries[1].Timestamp);
        Assert.Null(result.Entries[2].Timestamp);
        Assert.Equal(["missing-ts", "bad-ts-newer-line"], result.Entries.Skip(1).Select(e => e.TransitionId).ToArray());
    }

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    public async Task ReadAsync_WithMaxEntries_ReturnsNewestEntriesUpToLimit(int maxEntries)
    {
        await AppendAsync("first", new DateTimeOffset(2026, 12, 19, 8, 0, 0, TimeSpan.Zero));
        await AppendAsync("second", new DateTimeOffset(2026, 12, 19, 9, 0, 0, TimeSpan.Zero));
        await AppendAsync("third", new DateTimeOffset(2026, 12, 19, 10, 0, 0, TimeSpan.Zero));

        var result = await new JsonlTransitionHistoryReader(LogPath).ReadAsync(maxEntries);

        var expected = new[] { "third", "second", "first" }.Take(maxEntries).ToArray();
        Assert.Equal(expected, result.Entries.Select(e => e.TransitionId).ToArray());
    }

    [Fact]
    public async Task ReadAsync_WithMaxEntriesLargerThanRecordCount_ReturnsAllEntries()
    {
        await AppendAsync("only");

        var result = await new JsonlTransitionHistoryReader(LogPath).ReadAsync(50);

        Assert.Equal("only", Assert.Single(result.Entries).TransitionId);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    [InlineData(int.MinValue)]
    public async Task ReadAsync_WhenMaxEntriesIsNotPositive_ThrowsArgumentOutOfRangeException(int maxEntries)
    {
        var reader = new JsonlTransitionHistoryReader(LogPath);

        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => reader.ReadAsync(maxEntries));
    }

    [Fact]
    public async Task ReadAsync_SkipsMalformedLinesAndReportsLineNumbers()
    {
        await AppendAsync("valid-1", new DateTimeOffset(2026, 12, 19, 8, 0, 0, TimeSpan.Zero));
        await File.AppendAllTextAsync(LogPath, "{not valid json\n");
        await File.AppendAllTextAsync(LogPath, "null\n");
        await AppendAsync("valid-2", new DateTimeOffset(2026, 12, 19, 9, 0, 0, TimeSpan.Zero));
        await File.AppendAllTextAsync(LogPath, "   \n");
        await File.AppendAllTextAsync(LogPath, "\"a string\"\n");

        var result = await new JsonlTransitionHistoryReader(LogPath).ReadAsync();

        Assert.True(result.FileExists);
        Assert.Equal(3, result.MalformedLineCount);
        Assert.Equal(2, result.Entries.Count);
        Assert.Equal(["valid-2", "valid-1"], result.Entries.Select(e => e.TransitionId).ToArray());
        Assert.Equal(3, result.ParseErrors.Count);
        Assert.Contains("Line 2", result.ParseErrors[0], StringComparison.Ordinal);
        Assert.Contains("Line 3", result.ParseErrors[1], StringComparison.Ordinal);
        Assert.Contains("Line 6", result.ParseErrors[2], StringComparison.Ordinal);
    }

    [Fact]
    public async Task ReadAsync_WithManyMalformedLines_CapsParseErrorsAtTen()
    {
        await File.WriteAllLinesAsync(LogPath, Enumerable.Repeat("{broken", 15));

        var result = await new JsonlTransitionHistoryReader(LogPath).ReadAsync();

        Assert.Equal(15, result.MalformedLineCount);
        Assert.Empty(result.Entries);
        Assert.Equal(JsonlTransitionHistoryReader.MaxReportedParseErrors, result.ParseErrors.Count);
        Assert.Equal(10, result.ParseErrors.Count);
        Assert.Contains("Line 1:", result.ParseErrors[0], StringComparison.Ordinal);
        Assert.Contains("Line 10:", result.ParseErrors[9], StringComparison.Ordinal);
    }

    [Fact]
    public async Task ReadAsync_WhileLoggerKeepsFileOpenForAppend_CanReadConcurrently()
    {
        await AppendAsync("first", new DateTimeOffset(2026, 12, 19, 8, 0, 0, TimeSpan.Zero));
        await using var writerStream = new FileStream(
            LogPath,
            FileMode.Append,
            FileAccess.Write,
            FileShare.Read,
            bufferSize: 4096,
            useAsync: true);
        var reader = new JsonlTransitionHistoryReader(LogPath);

        var result = await reader.ReadAsync();

        Assert.True(result.FileExists);
        Assert.Equal("first", Assert.Single(result.Entries).TransitionId);
    }

    [Fact]
    public async Task ReadAsync_MapsRawSnakeCaseJsonContract()
    {
        var line = "{\"timestamp\":\"2026-12-19T10:00:00.0000000+00:00\",\"transition_id\":\"raw-1\",\"scene_id\":\"bedroom-office\",\"outcome\":\"RolledBackTimeout\",\"duration_ms\":15000,\"mode\":\"mock\",\"config_path\":\"C:\\\\cfg\\\\scenes.json\",\"steps\":[{\"action_id\":\"confirm\",\"phase\":\"PreConfirm\",\"order\":2147483647,\"decision\":\"timed_out\",\"message\":\"no confirmation\"}],\"warnings\":[\"w\"],\"errors\":[\"e\"]}";
        await File.WriteAllTextAsync(LogPath, line + "\n");

        var result = await new JsonlTransitionHistoryReader(LogPath).ReadAsync();

        var entry = Assert.Single(result.Entries);
        Assert.Equal(new DateTimeOffset(2026, 12, 19, 10, 0, 0, TimeSpan.Zero), entry.Timestamp);
        Assert.Equal("raw-1", entry.TransitionId);
        Assert.Equal("bedroom-office", entry.SceneId);
        Assert.Equal("RolledBackTimeout", entry.Outcome);
        Assert.Equal(15000, entry.DurationMs);
        Assert.Equal("mock", entry.Mode);
        Assert.Equal("C:\\cfg\\scenes.json", entry.ConfigPath);
        var step = Assert.Single(entry.Steps);
        Assert.Equal("confirm", step.ActionId);
        Assert.Equal("PreConfirm", step.Phase);
        Assert.Equal(int.MaxValue, step.Order);
        Assert.Equal("timed_out", step.Decision);
        Assert.Equal("no confirmation", step.Message);
        Assert.Equal(["w"], entry.Warnings);
        Assert.Equal(["e"], entry.Errors);
    }

    [Fact]
    public async Task ReadAsync_HonorsCancellationToken()
    {
        await AppendAsync("first");
        var reader = new JsonlTransitionHistoryReader(LogPath);
        using var cts = new CancellationTokenSource();
        cts.Cancel();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => reader.ReadAsync(ct: cts.Token));
    }

    [Fact]
    public async Task ReadAsync_InvalidJsonException_IsReportedInParseErrors()
    {
        await File.WriteAllTextAsync(LogPath, "{\"transition_id\": 123\n");

        var result = await new JsonlTransitionHistoryReader(LogPath).ReadAsync();

        Assert.Equal(1, result.MalformedLineCount);
        var parseError = Assert.Single(result.ParseErrors);
        Assert.StartsWith("Line 1:", parseError, StringComparison.Ordinal);
        Assert.True(parseError.Length > "Line 1:".Length);
    }
}
