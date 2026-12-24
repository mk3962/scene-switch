using SceneSwitch.Domain.Models;

namespace SceneSwitch.Application.Scenes;

/// <summary>Pure string/enum mapping helpers for scene editor drafts.</summary>
public static class SceneDraftMapper
{
    public static string? NullIfBlank(string? value) =>
        string.IsNullOrWhiteSpace(value) ? null : value.Trim();

    public static string FormatSteamMode(SteamBigPictureMode mode) => mode switch
    {
        SteamBigPictureMode.Open => "open",
        SteamBigPictureMode.ExitWithoutKillingGames => "exit_without_killing_games",
        _ => "none",
    };

    public static SteamBigPictureMode ParseSteamMode(string? value) => value?.Trim().ToLowerInvariant() switch
    {
        "open" => SteamBigPictureMode.Open,
        "exit_without_killing_games" => SteamBigPictureMode.ExitWithoutKillingGames,
        _ => SteamBigPictureMode.Keep,
    };
}
