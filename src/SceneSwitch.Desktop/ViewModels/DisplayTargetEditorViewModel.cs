using SceneSwitch.Application.Scenes;
using SceneSwitch.Desktop.Services;
using SceneSwitch.Domain.Models;

namespace SceneSwitch.Desktop.ViewModels;

/// <summary>Editable row view model for one display target in the scene editor.</summary>
public sealed class DisplayTargetEditorViewModel : ObservableObject
{
    private string _edidKey = string.Empty;
    private string _friendlyName = string.Empty;
    private string _monitorPath = string.Empty;
    private bool _primary;
    private string _widthText = "1920";
    private string _heightText = "1080";
    private string _refreshHzText = "60";
    private string _posXText = "0";
    private string _posYText = "0";
    private string _rotationDegText = "0";
    private string _dpiPercentText = "100";

    public DisplayTargetEditorViewModel(DisplayTarget? target = null)
    {
        if (target is not null)
        {
            _edidKey = target.Match.EdidKey ?? string.Empty;
            _friendlyName = target.Match.FriendlyName ?? string.Empty;
            _monitorPath = target.Match.MonitorPath ?? string.Empty;
            _primary = target.Primary;
            _widthText = target.Width.ToString();
            _heightText = target.Height.ToString();
            _refreshHzText = target.RefreshHz.ToString();
            _posXText = target.PosX.ToString();
            _posYText = target.PosY.ToString();
            _rotationDegText = target.RotationDeg.ToString();
            _dpiPercentText = target.DpiPercent.ToString();
        }
    }

    public string EdidKey { get => _edidKey; set => SetProperty(ref _edidKey, value); }

    public string FriendlyName { get => _friendlyName; set => SetProperty(ref _friendlyName, value); }

    public string MonitorPath { get => _monitorPath; set => SetProperty(ref _monitorPath, value); }

    public bool Primary { get => _primary; set => SetProperty(ref _primary, value); }

    public string WidthText { get => _widthText; set => SetProperty(ref _widthText, value); }

    public string HeightText { get => _heightText; set => SetProperty(ref _heightText, value); }

    public string RefreshHzText { get => _refreshHzText; set => SetProperty(ref _refreshHzText, value); }

    public string PosXText { get => _posXText; set => SetProperty(ref _posXText, value); }

    public string PosYText { get => _posYText; set => SetProperty(ref _posYText, value); }

    public string RotationDegText { get => _rotationDegText; set => SetProperty(ref _rotationDegText, value); }

    public string DpiPercentText { get => _dpiPercentText; set => SetProperty(ref _dpiPercentText, value); }

    /// <summary>Creates a textual draft snapshot for pure validation in <see cref="SceneDraftValidator"/>.</summary>
    public DisplayTargetDraft ToDraft() => new(
        EdidKey,
        FriendlyName,
        MonitorPath,
        Primary,
        WidthText,
        HeightText,
        RefreshHzText,
        PosXText,
        PosYText,
        RotationDegText,
        DpiPercentText);

    /// <summary>Converts the edited text fields back into a <see cref="DisplayTarget"/>; returns false on parse errors.</summary>
    public bool TryBuild(out DisplayTarget? target, out string? error)
    {
        var result = SceneDraftValidator.TryBuildDisplayTarget(ToDraft());
        target = result.Value;
        error = result.Error;
        return result.IsValid;
    }
}
