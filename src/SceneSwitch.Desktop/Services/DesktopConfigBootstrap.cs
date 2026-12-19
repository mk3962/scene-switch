namespace SceneSwitch.Desktop.Services;

/// <summary>Result of bootstrapping a missing configuration file from the bundled example.</summary>
public sealed record DesktopConfigBootstrapResult(bool Copied, string? SourcePath, string TargetPath, string Message)
{
    public static DesktopConfigBootstrapResult Ok(string sourcePath, string targetPath) =>
        new(true, sourcePath, targetPath, $"已复制示例配置到 '{targetPath}'。");

    public static DesktopConfigBootstrapResult AlreadyExists(string targetPath) =>
        new(false, null, targetPath, $"配置已存在；拒绝覆盖 '{targetPath}'。");

    public static DesktopConfigBootstrapResult ExampleNotFound(string targetPath) =>
        new(false, null, targetPath, "未找到随仓库提供的示例配置 'docs/examples/scenes.example.json'。");
}

/// <summary>
/// First-run bootstrap helpers: copies the bundled example scene template into the user's config
/// location only after an explicit click, and never silently overwrites an existing file.
/// </summary>
public static class DesktopConfigBootstrap
{
    private static readonly string[] BundledExampleRelativePaths =
    [
        Path.Combine("docs", "examples", "scenes.example.json"),
        Path.Combine("examples", "scenes.example.json"),
    ];

    /// <summary>Returns true when a normal configuration file exists at <paramref name="targetPath"/>.</summary>
    public static bool Exists(string targetPath)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(targetPath);
        return File.Exists(targetPath);
    }

    /// <summary>
    /// Probes <paramref name="baseDirectory"/> and its ancestors for the repository's
    /// <c>docs/examples/scenes.example.json</c> (development and published layouts).
    /// Error callbacks never throw; they return true when a readable file was found.
    /// </summary>
    public static string? FindBundledExamplePath(string baseDirectory)
    {
        if (string.IsNullOrWhiteSpace(baseDirectory))
        {
            return null;
        }

        DirectoryInfo? current;
        try
        {
            current = new DirectoryInfo(Path.GetFullPath(baseDirectory));
        }
        catch (Exception)
        {
            return null;
        }

        while (current is not null)
        {
            foreach (var relativePath in BundledExampleRelativePaths)
            {
                try
                {
                    var candidate = Path.Combine(current.FullName, relativePath);
                    if (File.Exists(candidate))
                    {
                        return candidate;
                    }
                }
                catch (Exception)
                {
                    // Keep probing other candidates; an inaccessible directory must never crash startup.
                }
            }

            current = current.Parent;
        }

        return null;
    }

    /// <summary>
    /// Copies the example configuration from <paramref name="examplePath"/> to <paramref name="targetPath"/>.
    /// Creates parent directories as needed and refuses to overwrite an existing target file.
    /// </summary>
    public static async Task<DesktopConfigBootstrapResult> CopyExampleAsync(
        string examplePath,
        string targetPath,
        CancellationToken ct = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(examplePath);
        ArgumentException.ThrowIfNullOrWhiteSpace(targetPath);
        ct.ThrowIfCancellationRequested();

        var fullTarget = Path.GetFullPath(targetPath);
        if (File.Exists(fullTarget))
        {
            return DesktopConfigBootstrapResult.AlreadyExists(fullTarget);
        }

        var fullExample = Path.GetFullPath(examplePath);
        if (!File.Exists(fullExample))
        {
            return DesktopConfigBootstrapResult.ExampleNotFound(fullTarget);
        }

        var directory = Path.GetDirectoryName(fullTarget);
        if (!string.IsNullOrEmpty(directory))
        {
            Directory.CreateDirectory(directory);
        }

        var content = await File.ReadAllTextAsync(fullExample, ct).ConfigureAwait(false);
        await File.WriteAllTextAsync(fullTarget, content, ct).ConfigureAwait(false);
        return DesktopConfigBootstrapResult.Ok(fullExample, fullTarget);
    }
}
