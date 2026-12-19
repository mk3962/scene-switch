namespace SceneSwitch.Domain.Models;

/// <summary>Desired topology, mode, position, rotation, and DPI scaling for one monitor.</summary>
public sealed record DisplayTarget(
    DisplayMatchCriteria Match,
    bool Primary,
    int Width,
    int Height,
    int RefreshHz,
    int PosX,
    int PosY,
    int RotationDeg,
    int DpiPercent);
