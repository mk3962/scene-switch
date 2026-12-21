using System.Globalization;
using System.Text;
using SceneSwitch.Infrastructure.Logging;

namespace SceneSwitch.Desktop.Services;

/// <summary>
/// Appends plain-text desktop startup diagnostics next to the JSONL transition log.
/// Logging failures are swallowed so startup can never fail because of a log write.
/// </summary>
public sealed class DesktopStartupLogger
{
    /// <summary>File name of the plain-text startup log.</summary>
    public const string FileName = "desktop-startup.log";

    private static readonly string SilentFlag = "--minimized";
    private static readonly UTF8Encoding Utf8NoBom = new(encoderShouldEmitUTF8Identifier: false);
    private readonly object _gate = new();

    public DesktopStartupLogger(string? logPath)
    {
        LogPath = string.IsNullOrWhiteSpace(logPath)
            ? Path.Combine(Path.GetDirectoryName(JsonlTransitionLogger.DefaultLogPath) ?? string.Empty, FileName)
            : logPath;
    }

    /// <summary>Absolute path of the plain-text startup log written by this logger.</summary>
    public string LogPath { get; }

    /// <summary>Resolves the startup log path from the directory holding <paramref name="transitionLogPath"/>.</summary>
    public static string ResolveLogPath(string? transitionLogPath)
    {
        var directory = TryGetDirectory(transitionLogPath);
        if (string.IsNullOrWhiteSpace(directory))
        {
            directory = TryGetDirectory(JsonlTransitionLogger.DefaultLogPath);
        }

        return string.IsNullOrWhiteSpace(directory)
            ? FileName
            : Path.Combine(directory, FileName);
    }

    /// <summary>Returns true when <paramref name="args"/> contains the exact <c>--minimized</c> token.</summary>
    public static bool ContainsMinimizedFlag(IReadOnlyList<string>? args)
    {
        if (args is null)
        {
            return false;
        }

        for (var i = 0; i < args.Count; i++)
        {
            if (string.Equals(args[i], SilentFlag, StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>Best-effort extraction of the <c>--log-file</c> value before full argument validation runs.</summary>
    public static string? TryExtractLogFileArg(IReadOnlyList<string>? args)
    {
        if (args is null)
        {
            return null;
        }

        for (var i = 0; i < args.Count; i++)
        {
            if (!string.Equals(args[i], "--log-file", StringComparison.Ordinal))
            {
                continue;
            }

            if (i + 1 >= args.Count)
            {
                return null;
            }

            var candidate = args[i + 1];
            if (string.IsNullOrWhiteSpace(candidate) || candidate.StartsWith("--", StringComparison.Ordinal))
            {
                return null;
            }

            return candidate;
        }

        return null;
    }

    /// <summary>Appends one timestamped line; any I/O failure is swallowed.</summary>
    public void Write(string level, string message, Exception? exception = null)
    {
        try
        {
            var timestamp = DateTimeOffset.Now.ToString("yyyy-MM-ddTHH:mm:ss.fffzzz", CultureInfo.InvariantCulture);
            var builder = new StringBuilder();
            builder.Append(timestamp)
                .Append(" [").Append(string.IsNullOrWhiteSpace(level) ? "INFO" : level).Append("] ")
                .Append(message);
            if (exception is not null)
            {
                builder.AppendLine()
                    .Append("  ").Append(exception.GetType().FullName).Append(": ").Append(exception.Message);
                if (!string.IsNullOrWhiteSpace(exception.StackTrace))
                {
                    builder.AppendLine().Append(exception.StackTrace);
                }
            }

            var line = builder.ToString() + "\n";
            var directory = TryGetDirectory(LogPath);
            lock (_gate)
            {
                if (!string.IsNullOrWhiteSpace(directory))
                {
                    Directory.CreateDirectory(directory);
                }

                File.AppendAllText(LogPath, line, Utf8NoBom);
            }
        }
        catch (Exception)
        {
            // Logging must never break startup; discard I/O and permission failures.
        }
    }

    private static string? TryGetDirectory(string? filePath)
    {
        if (string.IsNullOrWhiteSpace(filePath))
        {
            return null;
        }

        try
        {
            var fullPath = Path.GetFullPath(filePath);
            return Path.GetDirectoryName(fullPath);
        }
        catch (Exception)
        {
            return null;
        }
    }
}