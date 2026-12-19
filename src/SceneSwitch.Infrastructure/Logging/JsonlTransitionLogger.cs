using System.Globalization;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Serialization;
using SceneSwitch.Domain.Models;

namespace SceneSwitch.Infrastructure.Logging;

/// <summary>Metadata attached to one JSONL transition log record.</summary>
/// <param name="Mode">Execution mode label, e.g. <c>real</c>, <c>mock</c>, or <c>dry-run</c>.</param>
/// <param name="ConfigPath">Configuration file path used for the transition, when available.</param>
/// <param name="DurationMs">Total transition duration in milliseconds.</param>
/// <param name="TimestampUtc">Optional timestamp override; defaults to the current UTC time.</param>
public sealed record JsonlLogContext(
    string Mode,
    string? ConfigPath,
    long DurationMs,
    DateTimeOffset? TimestampUtc = null);

/// <summary>Result of appending one line to the JSONL transition log.</summary>
public sealed record JsonlLogResult(bool Succeeded, string? Error = null, string? Path = null)
{
    public static JsonlLogResult Ok(string path) => new(true, null, path);

    public static JsonlLogResult Failed(string error, string path) => new(false, error, path);
}

/// <summary>
/// Appends each <see cref="TransitionReport"/> as a single-line JSON object to a JSONL log file.
/// Failures are reported through <see cref="JsonlLogResult"/> instead of throwing so that logging
/// can never corrupt a completed transition.
/// </summary>
public sealed class JsonlTransitionLogger
{
    private static readonly JsonSerializerOptions SerializerOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower,
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
        WriteIndented = false,
        DefaultIgnoreCondition = JsonIgnoreCondition.Never,
    };

    private readonly SemaphoreSlim _writeGate = new(1, 1);

    public JsonlTransitionLogger(string? logPath = null)
    {
        LogPath = string.IsNullOrWhiteSpace(logPath) ? DefaultLogPath : Path.GetFullPath(logPath);
    }

    /// <summary>Default JSONL log location under the current user's local application data folder.</summary>
    public static string DefaultLogPath => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "scene-switch",
        "logs",
        "transitions.jsonl");

    /// <summary>Absolute path of the JSONL file written by this logger.</summary>
    public string LogPath { get; }

    /// <summary>Appends <paramref name="report"/> as one compact JSON line, creating parent directories as needed.</summary>
    public async Task<JsonlLogResult> AppendAsync(
        TransitionReport report,
        JsonlLogContext context,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(report);
        ArgumentNullException.ThrowIfNull(context);

        try
        {
            var record = BuildRecord(report, context);
            var line = JsonSerializer.Serialize(record, SerializerOptions);
            var directory = Path.GetDirectoryName(LogPath);
            if (!string.IsNullOrEmpty(directory))
            {
                Directory.CreateDirectory(directory);
            }

            await _writeGate.WaitAsync(ct).ConfigureAwait(false);
            try
            {
                var bytes = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false).GetBytes(line + "\n");
                await using var stream = new FileStream(
                    LogPath,
                    FileMode.Append,
                    FileAccess.Write,
                    FileShare.Read,
                    bufferSize: 4096,
                    useAsync: true);
                await stream.WriteAsync(bytes, ct).ConfigureAwait(false);
                await stream.FlushAsync(ct).ConfigureAwait(false);
            }
            finally
            {
                _writeGate.Release();
            }

            return JsonlLogResult.Ok(LogPath);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException or NotSupportedException or ArgumentException)
        {
            return JsonlLogResult.Failed(ex.Message, LogPath);
        }
    }

    private static object BuildRecord(TransitionReport report, JsonlLogContext context) => new TransitionLogRecord
    {
        Timestamp = (context.TimestampUtc ?? DateTimeOffset.UtcNow).ToString("O", CultureInfo.InvariantCulture),
        TransitionId = report.TransitionId,
        SceneId = report.SceneId,
        Outcome = report.Outcome.ToString(),
        DurationMs = context.DurationMs,
        Mode = context.Mode,
        ConfigPath = context.ConfigPath,
        Steps = report.Steps.Select(s => new TransitionStepRecord
        {
            ActionId = s.ActionId,
            Phase = s.Phase.ToString(),
            Order = s.Order,
            Decision = s.Decision,
            Message = s.Message,
        }).ToArray(),
        Warnings = report.Warnings.ToArray(),
        Errors = report.Errors.ToArray(),
    };

    private sealed class TransitionLogRecord
    {
        public string Timestamp { get; init; } = string.Empty;
        public string TransitionId { get; init; } = string.Empty;
        public string SceneId { get; init; } = string.Empty;
        public string Outcome { get; init; } = string.Empty;
        public long DurationMs { get; init; }
        public string Mode { get; init; } = string.Empty;
        public string? ConfigPath { get; init; }
        public TransitionStepRecord[] Steps { get; init; } = [];
        public string[] Warnings { get; init; } = [];
        public string[] Errors { get; init; } = [];
    }

    private sealed class TransitionStepRecord
    {
        public string ActionId { get; init; } = string.Empty;
        public string Phase { get; init; } = string.Empty;
        public int Order { get; init; }
        public string Decision { get; init; } = string.Empty;
        public string Message { get; init; } = string.Empty;
    }
}
