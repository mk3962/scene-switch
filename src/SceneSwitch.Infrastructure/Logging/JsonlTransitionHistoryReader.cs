using System.Globalization;
using System.Text;
using System.Text.Json;

namespace SceneSwitch.Infrastructure.Logging;

/// <summary>One step recorded inside a transition history entry.</summary>
public sealed record TransitionHistoryStep(
    string ActionId,
    string Phase,
    int Order,
    string Decision,
    string Message);

/// <summary>Read-only view of one transition record stored in the JSONL history log.</summary>
public sealed record TransitionHistoryEntry(
    DateTimeOffset? Timestamp,
    string TransitionId,
    string SceneId,
    string Outcome,
    long DurationMs,
    string Mode,
    string? ConfigPath,
    IReadOnlyList<TransitionHistoryStep> Steps,
    IReadOnlyList<string> Warnings,
    IReadOnlyList<string> Errors);

/// <summary>Result of reading the JSONL transition history log.</summary>
public sealed record TransitionHistoryReadResult(
    string LogPath,
    bool FileExists,
    IReadOnlyList<TransitionHistoryEntry> Entries,
    int MalformedLineCount,
    IReadOnlyList<string> ParseErrors);

/// <summary>
/// Read-only adapter that parses the JSONL history written by <see cref="JsonlTransitionLogger"/>.
/// Opening the file with <see cref="FileShare.ReadWrite"/> allows reads while the logger appends,
/// and malformed lines are skipped and reported instead of failing the whole read.
/// </summary>
public sealed class JsonlTransitionHistoryReader
{
    /// <summary>Maximum number of parse error summaries retained in <see cref="TransitionHistoryReadResult.ParseErrors"/>.</summary>
    public const int MaxReportedParseErrors = 10;

    private static readonly JsonSerializerOptions SerializerOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower,
        PropertyNameCaseInsensitive = true,
    };

    public JsonlTransitionHistoryReader(string? logPath = null)
    {
        LogPath = string.IsNullOrWhiteSpace(logPath) ? JsonlTransitionLogger.DefaultLogPath : Path.GetFullPath(logPath);
    }

    /// <summary>Absolute path of the JSONL file read by this reader.</summary>
    public string LogPath { get; }

    /// <summary>
    /// Reads the history log and returns entries ordered from newest to oldest.
    /// Entries without a valid timestamp are placed after timestamped entries; equal timestamps
    /// keep the later-written record first. When <paramref name="maxEntries"/> is positive the
    /// result is truncated to that many newest entries.
    /// </summary>
    public async Task<TransitionHistoryReadResult> ReadAsync(int? maxEntries = null, CancellationToken ct = default)
    {
        if (maxEntries is <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(maxEntries), maxEntries, "maxEntries must be greater than zero when specified.");
        }

        ct.ThrowIfCancellationRequested();

        if (!File.Exists(LogPath))
        {
            return CreateMissingResult();
        }

        var entries = new List<TransitionHistoryEntry>();
        var malformedLineCount = 0;
        var parseErrors = new List<string>();

        try
        {
            await using var stream = new FileStream(
                LogPath,
                FileMode.Open,
                FileAccess.Read,
                FileShare.ReadWrite,
                bufferSize: 4096,
                useAsync: true);
            using var reader = new StreamReader(stream, Encoding.UTF8, detectEncodingFromByteOrderMarks: true);
            var lineNumber = 0;
            while (await reader.ReadLineAsync(ct).ConfigureAwait(false) is { } line)
            {
                lineNumber++;
                if (string.IsNullOrWhiteSpace(line))
                {
                    continue;
                }

                try
                {
                    var dto = JsonSerializer.Deserialize<TransitionLogRecordDto>(line, SerializerOptions);
                    if (dto is null)
                    {
                        malformedLineCount++;
                        RecordParseError(parseErrors, lineNumber, "record deserialized to null.");
                        continue;
                    }

                    entries.Add(MapEntry(dto));
                }
                catch (JsonException ex)
                {
                    malformedLineCount++;
                    RecordParseError(parseErrors, lineNumber, ex.Message);
                }
            }
        }
        catch (FileNotFoundException)
        {
            return CreateMissingResult();
        }
        catch (DirectoryNotFoundException)
        {
            return CreateMissingResult();
        }

        var ordered = entries
            .AsEnumerable()
            .Reverse()
            .OrderByDescending(e => e.Timestamp)
            .ToList();

        if (maxEntries is { } limit && ordered.Count > limit)
        {
            ordered = ordered.GetRange(0, limit);
        }

        return new TransitionHistoryReadResult(LogPath, true, ordered, malformedLineCount, parseErrors);
    }

    private TransitionHistoryReadResult CreateMissingResult() =>
        new(LogPath, false, [], 0, []);

    private static void RecordParseError(List<string> parseErrors, int lineNumber, string message)
    {
        if (parseErrors.Count < MaxReportedParseErrors)
        {
            parseErrors.Add(FormattableString.Invariant($"Line {lineNumber}: {message}"));
        }
    }

    private static TransitionHistoryEntry MapEntry(TransitionLogRecordDto dto)
    {
        var steps = (dto.Steps ?? [])
            .Where(step => step is not null)
            .Select(step => new TransitionHistoryStep(
                step!.ActionId ?? string.Empty,
                step.Phase ?? string.Empty,
                step.Order,
                step.Decision ?? string.Empty,
                step.Message ?? string.Empty))
            .ToArray();

        return new TransitionHistoryEntry(
            ParseTimestamp(dto.Timestamp),
            dto.TransitionId ?? string.Empty,
            dto.SceneId ?? string.Empty,
            dto.Outcome ?? string.Empty,
            dto.DurationMs,
            dto.Mode ?? string.Empty,
            dto.ConfigPath,
            steps,
            FilterStrings(dto.Warnings),
            FilterStrings(dto.Errors));
    }

    private static DateTimeOffset? ParseTimestamp(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw))
        {
            return null;
        }

        return DateTimeOffset.TryParse(raw, CultureInfo.InvariantCulture, DateTimeStyles.None, out var parsed)
            ? parsed
            : null;
    }

    private static string[] FilterStrings(string?[]? values) =>
        (values ?? []).Where(value => value is not null).Select(value => value!).ToArray();

    private sealed class TransitionLogRecordDto
    {
        public string? Timestamp { get; set; }
        public string? TransitionId { get; set; }
        public string? SceneId { get; set; }
        public string? Outcome { get; set; }
        public long DurationMs { get; set; }
        public string? Mode { get; set; }
        public string? ConfigPath { get; set; }
        public TransitionLogStepDto?[]? Steps { get; set; }
        public string?[]? Warnings { get; set; }
        public string?[]? Errors { get; set; }
    }

    private sealed class TransitionLogStepDto
    {
        public string? ActionId { get; set; }
        public string? Phase { get; set; }
        public int Order { get; set; }
        public string? Decision { get; set; }
        public string? Message { get; set; }
    }
}
