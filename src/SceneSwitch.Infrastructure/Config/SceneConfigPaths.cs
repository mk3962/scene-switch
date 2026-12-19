namespace SceneSwitch.Infrastructure.Config;

/// <summary>
/// Resolves the default configuration directory and file path under
/// <c>%LOCALAPPDATA%\scene-switch</c>, and normalizes explicit <c>--config</c> paths.
/// Pure path helpers: no file system access or directory creation occurs here.
/// </summary>
public static class SceneConfigPaths
{
    private const string AppDirectoryName = "scene-switch";
    private const string ConfigFileName = "scenes.json";

    /// <summary>Default configuration directory: <c>%LOCALAPPDATA%\scene-switch</c>.</summary>
    public static string DefaultDirectory => GetDefaultDirectory(GetLocalApplicationDataDirectory());

    /// <summary>Default configuration file: <c>%LOCALAPPDATA%\scene-switch\scenes.json</c>.</summary>
    public static string DefaultConfigPath => Path.Combine(DefaultDirectory, ConfigFileName);

    /// <summary>Returns the default configuration directory under <paramref name="baseDirectory"/>.</summary>
    public static string GetDefaultDirectory(string baseDirectory)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(baseDirectory);
        return Path.Combine(Path.GetFullPath(baseDirectory), AppDirectoryName);
    }

    /// <summary>Returns the default configuration file path under <paramref name="baseDirectory"/>.</summary>
    public static string GetDefaultConfigPath(string baseDirectory) =>
        Path.Combine(GetDefaultDirectory(baseDirectory), ConfigFileName);

    /// <summary>
    /// Resolves <paramref name="explicitPath"/> when it is non-blank; otherwise returns
    /// <see cref="DefaultConfigPath"/>.
    /// </summary>
    public static string Resolve(string? explicitPath) =>
        string.IsNullOrWhiteSpace(explicitPath)
            ? DefaultConfigPath
            : Path.GetFullPath(explicitPath);

    /// <summary>
    /// Resolves an explicit path or falls back to <c>baseDirectory\scene-switch\scenes.json</c>.
    /// The base-directory overload keeps unit tests independent from the real <c>%LOCALAPPDATA%</c> folder.
    /// </summary>
    public static string Resolve(string? explicitPath, string baseDirectory) =>
        string.IsNullOrWhiteSpace(explicitPath)
            ? GetDefaultConfigPath(baseDirectory)
            : Path.GetFullPath(explicitPath);

    private static string GetLocalApplicationDataDirectory()
    {
        var folder = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        if (string.IsNullOrWhiteSpace(folder))
        {
            throw new InvalidOperationException("LocalApplicationData folder is not available on this machine.");
        }

        return folder;
    }
}
