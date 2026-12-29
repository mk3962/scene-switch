using SceneSwitch.Domain.Models;

namespace SceneSwitch.Application.Scenes;

/// <summary>
/// Pure in-process mutations on <see cref="SceneConfigFile"/> that preserve immutability
/// and return explicit validation errors without touching disk or UI state.
/// </summary>
public static class SceneConfigEditor
{
    /// <summary>
    /// Removes the scene identified by <paramref name="sceneId"/> (case-insensitive) from
    /// <paramref name="config"/> and returns a new <see cref="SceneConfigFile"/>.
    /// Allows removing the last remaining scene so <see cref="SceneConfigFile.Scenes"/> becomes empty.
    /// </summary>
    public static SceneValidationResult<SceneConfigFile> RemoveScene(SceneConfigFile config, string sceneId)
    {
        ArgumentNullException.ThrowIfNull(config);

        if (string.IsNullOrWhiteSpace(sceneId))
        {
            return SceneValidationResult<SceneConfigFile>.Fail("场景 ID 不能为空。");
        }

        var trimmedId = sceneId.Trim();
        var updatedScenes = new Dictionary<string, SceneDefinition>(config.Scenes, StringComparer.OrdinalIgnoreCase);
        if (!updatedScenes.Remove(trimmedId))
        {
            return SceneValidationResult<SceneConfigFile>.Fail($"场景 '{trimmedId}' 不存在。");
        }

        return SceneValidationResult<SceneConfigFile>.Ok(config with { Scenes = updatedScenes });
    }
}
