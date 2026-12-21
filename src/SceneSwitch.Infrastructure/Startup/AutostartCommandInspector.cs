namespace SceneSwitch.Infrastructure.Startup;

/// <summary>Assessment of the autostart command currently registered for SceneSwitch.</summary>
/// <param name="IsEnabled">True when a non-blank command line is registered.</param>
/// <param name="HasMinimizedFlag">True when the command contains the exact <c>--minimized</c> argument token.</param>
/// <param name="MatchesCurrentExecutable">True when the registered executable matches the running executable, or when no current path is known.</param>
/// <param name="RegisteredExecutablePath">Executable token parsed from the registered command, or null when no command is registered.</param>
/// <param name="NeedsRepair">True when the entry is enabled and either lacks the silent flag or points at a different executable.</param>
public sealed record AutostartEntryAssessment(
    bool IsEnabled,
    bool HasMinimizedFlag,
    bool MatchesCurrentExecutable,
    string? RegisteredExecutablePath,
    bool NeedsRepair);

/// <summary>Pure parser and evaluator for the registered HKCU Run command line.</summary>
public static class AutostartCommandInspector
{
    private static readonly string SilentFlag = WindowsRegistryAutostartService.SilentLaunchArgument;

    /// <summary>Inspects <paramref name="registeredCommand"/> against <paramref name="currentExecutablePath"/>.</summary>
    public static AutostartEntryAssessment Inspect(string? registeredCommand, string? currentExecutablePath)
    {
        if (string.IsNullOrWhiteSpace(registeredCommand))
        {
            return new AutostartEntryAssessment(false, false, false, null, false);
        }

        var tokens = Tokenize(registeredCommand);
        var executable = tokens.Count > 0 ? tokens[0] : null;
        var hasMinimized = false;
        for (var i = 1; i < tokens.Count; i++)
        {
            if (string.Equals(tokens[i], SilentFlag, StringComparison.OrdinalIgnoreCase))
            {
                hasMinimized = true;
                break;
            }
        }

        var matches = string.IsNullOrWhiteSpace(currentExecutablePath)
            || PathsEqual(executable, currentExecutablePath);
        var needsRepair = !hasMinimized || !matches;
        return new AutostartEntryAssessment(true, hasMinimized, matches, executable, needsRepair);
    }

    private static List<string> Tokenize(string command)
    {
        var tokens = new List<string>();
        var i = 0;
        var length = command.Length;
        while (i < length)
        {
            while (i < length && char.IsWhiteSpace(command[i]))
            {
                i++;
            }

            if (i >= length)
            {
                break;
            }

            if (command[i] == '"')
            {
                i++;
                var start = i;
                while (i < length && command[i] != '"')
                {
                    i++;
                }

                tokens.Add(command[start..i]);
                if (i < length)
                {
                    i++;
                }
            }
            else
            {
                var start = i;
                while (i < length && !char.IsWhiteSpace(command[i]) && command[i] != '"')
                {
                    i++;
                }

                tokens.Add(command[start..i]);
            }
        }

        return tokens;
    }

    private static bool PathsEqual(string? registeredExecutable, string currentExecutablePath)
    {
        if (string.IsNullOrWhiteSpace(registeredExecutable))
        {
            return false;
        }

        var left = NormalizePath(registeredExecutable);
        var right = NormalizePath(currentExecutablePath);
        return string.Equals(left, right, StringComparison.OrdinalIgnoreCase);
    }

    private static string NormalizePath(string path)
    {
        var trimmed = path.Trim().Trim('"').Trim();
        try
        {
            return Path.GetFullPath(trimmed);
        }
        catch (Exception)
        {
            return trimmed;
        }
    }
}