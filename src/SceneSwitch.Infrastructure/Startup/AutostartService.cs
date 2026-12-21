using Microsoft.Win32;

namespace SceneSwitch.Infrastructure.Startup;

/// <summary>Anti-corruption boundary around the HKCU Run registry value used for autostart.</summary>
public interface IAutostartRegistryStore
{
    /// <summary>Returns the registered command line, or null when the value does not exist.</summary>
    string? GetValue(string valueName);

    /// <summary>Writes or replaces the command line stored under <paramref name="valueName"/>.</summary>
    void SetValue(string valueName, string commandLine);

    /// <summary>Deletes <paramref name="valueName"/> if present; missing values are ignored.</summary>
    void DeleteValue(string valueName);
}

/// <summary>
/// Default <see cref="IAutostartRegistryStore"/> implementation backed by
/// <c>HKCU\Software\Microsoft\Windows\CurrentVersion\Run</c>.
/// Construction performs no registry access; the registry is touched only by method calls.
/// </summary>
public sealed class HkcuAutostartRegistryStore : IAutostartRegistryStore
{
    /// <summary>Returns the current value or null when the Run key or value is missing.</summary>
    public string? GetValue(string valueName)
    {
        using var key = Registry.CurrentUser.OpenSubKey(WindowsRegistryAutostartService.RunKeyPath, writable: false);
        return key?.GetValue(valueName) as string;
    }

    /// <summary>Creates the Run key when missing and writes the command line.</summary>
    public void SetValue(string valueName, string commandLine)
    {
        using var key = Registry.CurrentUser.CreateSubKey(WindowsRegistryAutostartService.RunKeyPath, writable: true);
        key.SetValue(valueName, commandLine, RegistryValueKind.String);
    }

    /// <summary>Removes the value when present and succeeds silently when it is already absent.</summary>
    public void DeleteValue(string valueName)
    {
        using var key = Registry.CurrentUser.OpenSubKey(WindowsRegistryAutostartService.RunKeyPath, writable: true);
        key?.DeleteValue(valueName, throwOnMissingValue: false);
    }
}

/// <summary>Reads and toggles the current user's autostart entry for SceneSwitch.</summary>
public interface IAutostartService
{
    /// <summary>Returns true when a non-blank command line is registered.</summary>
    bool IsEnabled();

    /// <summary>Returns the registered command line, or null when disabled.</summary>
    string? GetCommand();

    /// <summary>Registers <paramref name="executablePath"/> (and optional arguments) for autostart.</summary>
    void Enable(string executablePath, string? arguments = null);

    /// <summary>Removes the autostart entry; calling it when disabled succeeds silently.</summary>
    void Disable();

    /// <summary>Builds a quoted Windows Run command line for the given executable and arguments.</summary>
    string BuildCommandLine(string executablePath, string? arguments = null);
}

/// <summary>
/// Autostart service that stores a quoted command line in the HKCU Run key through
/// <see cref="IAutostartRegistryStore"/>. Registry access is deferred to the store methods so
/// construction and unit tests with a fake store never touch the real registry.
/// </summary>
public sealed class WindowsRegistryAutostartService : IAutostartService
{
    /// <summary>HKCU subkey path holding per-user startup commands.</summary>
    public const string RunKeyPath = @"Software\Microsoft\Windows\CurrentVersion\Run";

    /// <summary>Value name under <see cref="RunKeyPath"/> used by SceneSwitch.</summary>
    public const string DefaultValueName = "SceneSwitch";

    /// <summary>Command-line switch that starts the desktop app hidden in the background tray.</summary>
    public const string SilentLaunchArgument = "--minimized";

    private readonly IAutostartRegistryStore _store;
    private readonly string _valueName;

    /// <summary>Creates the service using the real HKCU Run store and the default value name.</summary>
    public WindowsRegistryAutostartService()
        : this(new HkcuAutostartRegistryStore(), DefaultValueName)
    {
    }

    /// <summary>Creates the service with an injected registry store and value name.</summary>
    public WindowsRegistryAutostartService(IAutostartRegistryStore store, string valueName = DefaultValueName)
    {
        ArgumentNullException.ThrowIfNull(store);
        ArgumentException.ThrowIfNullOrWhiteSpace(valueName);
        _store = store;
        _valueName = valueName;
    }

    /// <inheritdoc />
    public string? GetCommand()
    {
        var command = _store.GetValue(_valueName);
        return string.IsNullOrWhiteSpace(command) ? null : command;
    }

    /// <inheritdoc />
    public bool IsEnabled() => !string.IsNullOrWhiteSpace(GetCommand());

    /// <inheritdoc />
    public void Enable(string executablePath, string? arguments = null)
    {
        var commandLine = BuildCommandLine(executablePath, arguments);
        _store.SetValue(_valueName, commandLine);
    }

    /// <inheritdoc />
    public void Disable() => _store.DeleteValue(_valueName);

    /// <inheritdoc />
    public string BuildCommandLine(string executablePath, string? arguments = null)
    {
        var normalized = NormalizeExecutablePath(executablePath);
        var trimmedArguments = string.IsNullOrWhiteSpace(arguments) ? null : arguments.Trim();
        return trimmedArguments is null
            ? $"\"{normalized}\""
            : $"\"{normalized}\" {trimmedArguments}";
    }

    /// <summary>Trims surrounding quotes from an executable path and rejects blank input.</summary>
    private static string NormalizeExecutablePath(string executablePath)
    {
        if (string.IsNullOrWhiteSpace(executablePath))
        {
            throw new ArgumentException("Executable path must not be blank.", nameof(executablePath));
        }

        var trimmed = executablePath.Trim().Trim('"').Trim();
        if (trimmed.Length == 0)
        {
            throw new ArgumentException("Executable path must not be blank.", nameof(executablePath));
        }

        return trimmed;
    }
}
