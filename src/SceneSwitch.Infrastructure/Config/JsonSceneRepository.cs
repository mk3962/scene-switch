using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Serialization;
using SceneSwitch.Domain.Contracts;
using SceneSwitch.Domain.Models;

namespace SceneSwitch.Infrastructure.Config;

/// <summary>Raised when a scene configuration file is missing required fields or uses an unsupported schema.</summary>
public sealed class SceneConfigException : Exception
{
    public SceneConfigException(string message)
        : base(message)
    {
    }

    public SceneConfigException(string message, Exception innerException)
        : base(message, innerException)
    {
    }
}

/// <summary>
/// Loads and saves the declarative scene configuration using System.Text.Json.
/// Validates schema_version == 1 and writes atomically through a same-directory temp file.
/// </summary>
public sealed class JsonSceneRepository : ISceneRepository
{
    private const int SupportedSchemaVersion = 1;

    private static readonly JsonSerializerOptions SerializerOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower,
        PropertyNameCaseInsensitive = true,
        WriteIndented = true,
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
        ReadCommentHandling = JsonCommentHandling.Skip,
        AllowTrailingCommas = true,
    };

    public async Task<SceneConfigFile> LoadAsync(string path, CancellationToken ct)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        ct.ThrowIfCancellationRequested();

        var json = await File.ReadAllTextAsync(path, ct).ConfigureAwait(false);
        SceneConfigDto? dto;
        try
        {
            dto = JsonSerializer.Deserialize<SceneConfigDto>(json, SerializerOptions);
        }
        catch (JsonException ex)
        {
            throw new SceneConfigException($"Failed to parse scene configuration '{path}': {ex.Message}", ex);
        }

        if (dto is null)
        {
            throw new SceneConfigException($"Scene configuration '{path}' is empty.");
        }

        ValidateSchemaVersion(dto.SchemaVersion);

        if (dto.Defaults is null)
        {
            throw new SceneConfigException("Missing required 'defaults' section.");
        }

        if (dto.Hotkeys is null)
        {
            throw new SceneConfigException("Missing required 'hotkeys' section.");
        }

        if (dto.Scenes is null)
        {
            throw new SceneConfigException("Missing required 'scenes' section.");
        }

        var defaults = new TransitionDefaults(
            dto.Defaults.ConfirmTimeoutSecs,
            dto.Defaults.AudioWaitTimeoutSecs,
            dto.Defaults.IgnoreDisplayDrivers?.ToArray() ?? []);

        var hotkeys = new HotkeyBindings(
            dto.Hotkeys.SwitchBedroom ?? string.Empty,
            dto.Hotkeys.SwitchLivingroom ?? string.Empty,
            dto.Hotkeys.ConfirmPending ?? string.Empty);

        var scenes = new Dictionary<string, SceneDefinition>(StringComparer.OrdinalIgnoreCase);
        foreach (var (sceneId, sceneDto) in dto.Scenes)
        {
            if (string.IsNullOrWhiteSpace(sceneId))
            {
                throw new SceneConfigException("Scene IDs cannot be empty.");
            }

            if (sceneDto is null)
            {
                throw new SceneConfigException($"Scene '{sceneId}' is null.");
            }

            if (!scenes.TryAdd(sceneId, MapScene(sceneId, sceneDto)))
            {
                throw new SceneConfigException($"Duplicate scene id '{sceneId}'.");
            }
        }

        return new SceneConfigFile(dto.SchemaVersion!.Value, defaults, hotkeys, scenes);
    }

    public async Task SaveAsync(string path, SceneConfigFile config, CancellationToken ct)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        ArgumentNullException.ThrowIfNull(config);
        ct.ThrowIfCancellationRequested();

        ValidateSchemaVersion(config.SchemaVersion);
        if (config.Defaults is null)
        {
            throw new SceneConfigException("Missing required 'defaults' section.");
        }

        if (config.Hotkeys is null)
        {
            throw new SceneConfigException("Missing required 'hotkeys' section.");
        }

        if (config.Scenes is null)
        {
            throw new SceneConfigException("Missing required 'scenes' section.");
        }

        var json = JsonSerializer.Serialize(MapConfig(config), SerializerOptions) + Environment.NewLine;
        var fullPath = Path.GetFullPath(path);
        var directory = Path.GetDirectoryName(fullPath);
        if (!string.IsNullOrEmpty(directory))
        {
            Directory.CreateDirectory(directory);
        }

        var tempPath = Path.Combine(directory ?? ".", $"{Path.GetFileName(fullPath)}.{Guid.NewGuid():N}.tmp");
        try
        {
            await File.WriteAllTextAsync(tempPath, json, new UTF8Encoding(encoderShouldEmitUTF8Identifier: false), ct).ConfigureAwait(false);
            File.Move(tempPath, fullPath, overwrite: true);
        }
        finally
        {
            if (File.Exists(tempPath))
            {
                try
                {
                    File.Delete(tempPath);
                }
                catch (IOException)
                {
                }
                catch (UnauthorizedAccessException)
                {
                }
            }
        }
    }

    private static void ValidateSchemaVersion(int? schemaVersion)
    {
        if (!schemaVersion.HasValue)
        {
            throw new SceneConfigException("Missing required 'schema_version'; expected schema_version 1.");
        }

        if (schemaVersion.Value != SupportedSchemaVersion)
        {
            throw new SceneConfigException($"Unsupported schema_version {schemaVersion.Value}; expected schema_version {SupportedSchemaVersion}.");
        }
    }

    private static SceneDefinition MapScene(string sceneId, SceneDto dto)
    {
        if (string.IsNullOrWhiteSpace(dto.DisplayName))
        {
            throw new SceneConfigException($"Scene '{sceneId}' is missing required 'display_name'.");
        }

        if (dto.Audio?.Match is null)
        {
            throw new SceneConfigException($"Scene '{sceneId}' is missing required 'audio.match'.");
        }

        if (dto.Steam is null)
        {
            throw new SceneConfigException($"Scene '{sceneId}' is missing required 'steam' section.");
        }

        var displays = new List<DisplayTarget>();
        if (dto.Displays is not null)
        {
            for (var i = 0; i < dto.Displays.Count; i++)
            {
                var displayDto = dto.Displays[i];
                if (displayDto?.Match is null)
                {
                    throw new SceneConfigException($"Scene '{sceneId}' display[{i}] is missing required 'match'.");
                }

                displays.Add(new DisplayTarget(
                    new DisplayMatchCriteria(displayDto.Match.EdidKey, displayDto.Match.FriendlyName, displayDto.Match.MonitorPath),
                    displayDto.Primary,
                    displayDto.Width,
                    displayDto.Height,
                    displayDto.RefreshHz,
                    displayDto.PosX,
                    displayDto.PosY,
                    displayDto.RotationDeg,
                    displayDto.DpiPercent));
            }
        }

        var audio = new AudioTarget(
            new AudioMatchCriteria(dto.Audio.Match.Id, dto.Audio.Match.FriendlyNameCore, dto.Audio.Match.AdapterName),
            dto.Audio.SetCommunicationsRole,
            ValidateVolumePercent(sceneId, dto.Audio.VolumePercent));
        var steam = new SteamPolicy(ParseSteamMode(sceneId, dto.Steam.BigPicture));
        var script = MapScript(sceneId, dto.Script);

        return new SceneDefinition(
            sceneId,
            dto.DisplayName,
            dto.RequireConfirm,
            dto.ConfirmTimeoutSecs,
            displays,
            audio,
            steam,
            script);
    }

    private static SceneConfigDto MapConfig(SceneConfigFile config)
    {
        var scenes = new Dictionary<string, SceneDto>(StringComparer.Ordinal);
        foreach (var (sceneId, scene) in config.Scenes)
        {
            scenes[sceneId] = MapSceneDto(sceneId, scene);
        }

        return new SceneConfigDto
        {
            SchemaVersion = config.SchemaVersion,
            Defaults = new TransitionDefaultsDto
            {
                ConfirmTimeoutSecs = config.Defaults.ConfirmTimeoutSecs,
                AudioWaitTimeoutSecs = config.Defaults.AudioWaitTimeoutSecs,
                IgnoreDisplayDrivers = config.Defaults.IgnoreDisplayDrivers?.ToList() ?? [],
            },
            Hotkeys = new HotkeyBindingsDto
            {
                SwitchBedroom = config.Hotkeys.SwitchBedroom,
                SwitchLivingroom = config.Hotkeys.SwitchLivingroom,
                ConfirmPending = config.Hotkeys.ConfirmPending,
            },
            Scenes = scenes,
        };
    }

    private static SceneDto MapSceneDto(string sceneId, SceneDefinition scene)
    {
        if (scene.Audio?.Match is null)
        {
            throw new SceneConfigException($"Scene '{sceneId}' is missing required 'audio.match'.");
        }

        ValidateVolumePercent(sceneId, scene.Audio.VolumePercent);

        if (scene.Steam is null)
        {
            throw new SceneConfigException($"Scene '{sceneId}' is missing required 'steam' section.");
        }

        ValidateScript(sceneId, scene.Script);

        var displays = new List<DisplayTargetDto>();
        if (scene.Displays is not null)
        {
            for (var i = 0; i < scene.Displays.Count; i++)
            {
                var display = scene.Displays[i];
                if (display.Match is null)
                {
                    throw new SceneConfigException($"Scene '{sceneId}' display[{i}] is missing required 'match'.");
                }

                displays.Add(new DisplayTargetDto
                {
                    Match = new DisplayMatchCriteriaDto
                    {
                        EdidKey = display.Match.EdidKey,
                        FriendlyName = display.Match.FriendlyName,
                        MonitorPath = display.Match.MonitorPath,
                    },
                    Primary = display.Primary,
                    Width = display.Width,
                    Height = display.Height,
                    RefreshHz = display.RefreshHz,
                    PosX = display.PosX,
                    PosY = display.PosY,
                    RotationDeg = display.RotationDeg,
                    DpiPercent = display.DpiPercent,
                });
            }
        }

        return new SceneDto
        {
            DisplayName = scene.DisplayName,
            RequireConfirm = scene.RequireConfirm,
            ConfirmTimeoutSecs = scene.ConfirmTimeoutSecs,
            Displays = displays,
            Audio = new AudioTargetDto
            {
                Match = new AudioMatchCriteriaDto
                {
                    Id = scene.Audio.Match.Id,
                    FriendlyNameCore = scene.Audio.Match.FriendlyNameCore,
                    AdapterName = scene.Audio.Match.AdapterName,
                },
                SetCommunicationsRole = scene.Audio.SetCommunicationsRole,
                VolumePercent = scene.Audio.VolumePercent,
            },
            Steam = new SteamPolicyDto
            {
                BigPicture = FormatSteamMode(sceneId, scene.Steam.BigPicture),
            },
            Script = scene.Script is null
                ? null
                : new ScriptDto
                {
                    Path = scene.Script.Path,
                    Args = scene.Script.Args,
                    TimeoutSecs = scene.Script.TimeoutSecs,
                },
        };
    }

    private static SteamBigPictureMode ParseSteamMode(string sceneId, string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            throw new SceneConfigException($"Scene '{sceneId}' is missing required 'steam.big_picture'.");
        }

        return value.Trim().ToLowerInvariant() switch
        {
            "open" => SteamBigPictureMode.Open,
            "exit_without_killing_games" => SteamBigPictureMode.ExitWithoutKillingGames,
            "none" => SteamBigPictureMode.Keep,
            "keep" => SteamBigPictureMode.Keep,
            _ => throw new SceneConfigException($"Scene '{sceneId}' has unsupported steam.big_picture value '{value}'."),
        };
    }

    private static string FormatSteamMode(string sceneId, SteamBigPictureMode mode) => mode switch
    {
        SteamBigPictureMode.Open => "open",
        SteamBigPictureMode.ExitWithoutKillingGames => "exit_without_killing_games",
        SteamBigPictureMode.Keep => "none",
        _ => throw new SceneConfigException($"Scene '{sceneId}' has unsupported SteamBigPictureMode value '{mode}'."),
    };

    private static int? ValidateVolumePercent(string sceneId, int? volumePercent)
    {
        if (volumePercent is { } value && (value < 0 || value > 100))
        {
            throw new SceneConfigException(
                $"Scene '{sceneId}' has invalid audio.volume_percent {value}; expected an integer between 0 and 100.");
        }

        return volumePercent;
    }

    private static ScriptPolicy? MapScript(string sceneId, ScriptDto? dto)
    {
        if (dto is null)
        {
            return null;
        }

        var path = dto.Path?.Trim();
        if (string.IsNullOrWhiteSpace(path))
        {
            throw new SceneConfigException($"Scene '{sceneId}' has invalid script.path; expected a non-empty file path.");
        }

        var timeoutSecs = dto.TimeoutSecs ?? ScriptPolicy.DefaultTimeoutSecs;
        ValidateScriptTimeout(sceneId, timeoutSecs);

        return new ScriptPolicy(path, dto.Args, timeoutSecs);
    }

    private static void ValidateScript(string sceneId, ScriptPolicy? script)
    {
        if (script is null)
        {
            return;
        }

        if (string.IsNullOrWhiteSpace(script.Path))
        {
            throw new SceneConfigException($"Scene '{sceneId}' has invalid script.path; expected a non-empty file path.");
        }

        ValidateScriptTimeout(sceneId, script.TimeoutSecs);
    }

    private static void ValidateScriptTimeout(string sceneId, int timeoutSecs)
    {
        if (timeoutSecs < 1 || timeoutSecs > 3600)
        {
            throw new SceneConfigException(
                $"Scene '{sceneId}' has invalid script.timeout_secs {timeoutSecs}; expected an integer between 1 and 3600.");
        }
    }
}

internal sealed class SceneConfigDto
{
    public int? SchemaVersion { get; set; }
    public TransitionDefaultsDto? Defaults { get; set; }
    public HotkeyBindingsDto? Hotkeys { get; set; }
    public Dictionary<string, SceneDto>? Scenes { get; set; }
}

internal sealed class TransitionDefaultsDto
{
    public int ConfirmTimeoutSecs { get; set; }
    public int AudioWaitTimeoutSecs { get; set; }
    public List<string>? IgnoreDisplayDrivers { get; set; }
}

internal sealed class HotkeyBindingsDto
{
    public string? SwitchBedroom { get; set; }
    public string? SwitchLivingroom { get; set; }
    public string? ConfirmPending { get; set; }
}

internal sealed class SceneDto
{
    public string? DisplayName { get; set; }
    public bool RequireConfirm { get; set; }
    public int? ConfirmTimeoutSecs { get; set; }
    public List<DisplayTargetDto>? Displays { get; set; }
    public AudioTargetDto? Audio { get; set; }
    public SteamPolicyDto? Steam { get; set; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public ScriptDto? Script { get; set; }
}

internal sealed class DisplayTargetDto
{
    public DisplayMatchCriteriaDto? Match { get; set; }
    public bool Primary { get; set; }
    public int Width { get; set; }
    public int Height { get; set; }
    public int RefreshHz { get; set; }
    public int PosX { get; set; }
    public int PosY { get; set; }
    public int RotationDeg { get; set; }
    public int DpiPercent { get; set; }
}

internal sealed class DisplayMatchCriteriaDto
{
    public string? EdidKey { get; set; }
    public string? FriendlyName { get; set; }
    public string? MonitorPath { get; set; }
}

internal sealed class AudioTargetDto
{
    public AudioMatchCriteriaDto? Match { get; set; }
    public bool SetCommunicationsRole { get; set; }
    public int? VolumePercent { get; set; }
}

internal sealed class AudioMatchCriteriaDto
{
    public string? Id { get; set; }
    public string? FriendlyNameCore { get; set; }
    public string? AdapterName { get; set; }
}

internal sealed class SteamPolicyDto
{
    public string? BigPicture { get; set; }
}

internal sealed class ScriptDto
{
    public string? Path { get; set; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Args { get; set; }

    public int? TimeoutSecs { get; set; }
}
