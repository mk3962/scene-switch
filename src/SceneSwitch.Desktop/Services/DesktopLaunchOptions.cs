namespace SceneSwitch.Desktop.Services;

/// <summary>Parsed command-line options for <c>SceneSwitch.Desktop</c>.</summary>
public sealed record DesktopLaunchOptions
{
    /// <summary>Optional explicit <c>--config</c> path; null means use the default path.</summary>
    public string? ConfigPath { get; init; }

    /// <summary>Optional explicit <c>--log-file</c> path; null means use the default log path.</summary>
    public string? LogFilePath { get; init; }

    /// <summary>When true the window starts hidden/minimized (used by autostart).</summary>
    public bool Minimized { get; init; }

    /// <summary>Builds the default options (all paths resolved by their services).</summary>
    public static DesktopLaunchOptions Default => new();
}

/// <summary>Result of parsing desktop launch arguments.</summary>
public sealed record DesktopLaunchOptionsParseResult(bool Success, DesktopLaunchOptions? Options, string? Error)
{
    public static DesktopLaunchOptionsParseResult Ok(DesktopLaunchOptions options) => new(true, options, null);

    public static DesktopLaunchOptionsParseResult Fail(string error) => new(false, null, error);
}

/// <summary>
/// Pure parser for desktop command-line arguments. Unknown options and options without a value are
/// reported as readable errors instead of throwing.
/// </summary>
public static class DesktopLaunchOptionsParser
{
    /// <summary>Parses <paramref name="args"/> into <see cref="DesktopLaunchOptions"/>.</summary>
    public static DesktopLaunchOptionsParseResult Parse(IReadOnlyList<string>? args)
    {
        string? configPath = null;
        string? logFilePath = null;
        var minimized = false;

        if (args is null)
        {
            return DesktopLaunchOptionsParseResult.Ok(DesktopLaunchOptions.Default);
        }

        for (var i = 0; i < args.Count; i++)
        {
            var arg = args[i];
            switch (arg)
            {
                case "--config":
                    if (!TryReadValue(args, ref i, "--config", out var configValue, out var configError))
                    {
                        return DesktopLaunchOptionsParseResult.Fail(configError!);
                    }

                    configPath = configValue;
                    break;

                case "--log-file":
                    if (!TryReadValue(args, ref i, "--log-file", out var logValue, out var logError))
                    {
                        return DesktopLaunchOptionsParseResult.Fail(logError!);
                    }

                    logFilePath = logValue;
                    break;

                case "--minimized":
                    minimized = true;
                    break;

                default:
                    return DesktopLaunchOptionsParseResult.Fail($"未知的桌面端启动参数 '{arg}'。");
            }
        }

        return DesktopLaunchOptionsParseResult.Ok(new DesktopLaunchOptions
        {
            ConfigPath = configPath,
            LogFilePath = logFilePath,
            Minimized = minimized,
        });
    }

    private static bool TryReadValue(
        IReadOnlyList<string> args,
        ref int index,
        string option,
        out string? value,
        out string? error)
    {
        value = null;
        error = null;

        if (index + 1 >= args.Count)
        {
            error = $"选项 '{option}' 需要一个参数值。";
            return false;
        }

        var candidate = args[index + 1];
        if (string.IsNullOrWhiteSpace(candidate) || candidate.StartsWith("--", StringComparison.Ordinal))
        {
            error = $"选项 '{option}' 需要一个参数值。";
            return false;
        }

        index++;
        value = candidate;
        return true;
    }
}
