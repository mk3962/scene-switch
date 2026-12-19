using SceneSwitch.Domain.Models;

namespace SceneSwitch.Domain.Contracts;

/// <summary>Persists and loads declarative scene configuration files.</summary>
public interface ISceneRepository
{
    Task<SceneConfigFile> LoadAsync(string path, CancellationToken ct);
    Task SaveAsync(string path, SceneConfigFile config, CancellationToken ct);
}
