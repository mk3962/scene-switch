namespace SceneSwitch.Domain.Models;

/// <summary>Application policy controlling Steam Big Picture during a transition.</summary>
public sealed record SteamPolicy(SteamBigPictureMode BigPicture);
