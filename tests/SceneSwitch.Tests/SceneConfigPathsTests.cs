using SceneSwitch.Infrastructure.Config;

namespace SceneSwitch.Tests;

public sealed class SceneConfigPathsTests
{
    [Fact]
    public void DefaultDirectory_IsUnderLocalApplicationDataSceneSwitch()
    {
        var expected = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "scene-switch");

        Assert.Equal(expected, SceneConfigPaths.DefaultDirectory);
    }

    [Fact]
    public void DefaultConfigPath_IsScenesJsonUnderDefaultDirectory()
    {
        Assert.Equal(Path.Combine(SceneConfigPaths.DefaultDirectory, "scenes.json"), SceneConfigPaths.DefaultConfigPath);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("\t\r\n")]
    public void Resolve_WhenExplicitPathIsBlank_FallsBackToDefaultConfigPath(string? explicitPath)
    {
        Assert.Equal(SceneConfigPaths.DefaultConfigPath, SceneConfigPaths.Resolve(explicitPath));
    }

    [Fact]
    public void Resolve_WithRelativePath_ReturnsFullPath()
    {
        var result = SceneConfigPaths.Resolve(Path.Combine("docs", "examples", "scenes.example.json"));

        Assert.Equal(Path.GetFullPath(Path.Combine("docs", "examples", "scenes.example.json")), result);
        Assert.True(Path.IsPathFullyQualified(result));
    }

    [Fact]
    public void Resolve_WithAbsolutePath_ReturnsNormalizedPath()
    {
        var absolute = Path.Combine(Path.GetTempPath(), "scene-switch-tests", "..", "scene-switch-tests", "custom.json");

        var result = SceneConfigPaths.Resolve(absolute);

        Assert.Equal(Path.GetFullPath(absolute), result);
        Assert.DoesNotContain("..", result, StringComparison.Ordinal);
    }

    [Fact]
    public void Resolve_WithExplicitPath_IgnoresBaseDirectory()
    {
        var baseDirectory = Path.Combine(Path.GetTempPath(), "scene-switch-base");
        var explicitPath = Path.Combine("relative", "custom.json");

        var result = SceneConfigPaths.Resolve(explicitPath, baseDirectory);

        Assert.Equal(Path.GetFullPath(explicitPath), result);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("  ")]
    public void Resolve_WithBaseDirectory_WhenExplicitPathIsBlank_FallsBackUnderBaseDirectory(string? explicitPath)
    {
        var baseDirectory = Path.Combine(Path.GetTempPath(), "scene-switch-base");

        var result = SceneConfigPaths.Resolve(explicitPath, baseDirectory);

        Assert.Equal(Path.Combine(Path.GetFullPath(baseDirectory), "scene-switch", "scenes.json"), result);
    }

    [Fact]
    public void GetDefaultDirectory_WithBaseDirectory_AppendsSceneSwitch()
    {
        var baseDirectory = Path.Combine(Path.GetTempPath(), "scene-switch-base");

        var directory = SceneConfigPaths.GetDefaultDirectory(baseDirectory);
        var configPath = SceneConfigPaths.GetDefaultConfigPath(baseDirectory);

        Assert.Equal(Path.Combine(Path.GetFullPath(baseDirectory), "scene-switch"), directory);
        Assert.Equal(Path.Combine(directory, "scenes.json"), configPath);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    public void GetDefaultDirectory_WhenBaseDirectoryIsBlank_Throws(string? baseDirectory)
    {
        Assert.ThrowsAny<ArgumentException>(() => SceneConfigPaths.GetDefaultDirectory(baseDirectory!));
    }
}
