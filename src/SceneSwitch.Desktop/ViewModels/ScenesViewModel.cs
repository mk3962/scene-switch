using System.Collections.ObjectModel;
using System.Globalization;
using SceneSwitch.Application.Scenes;
using SceneSwitch.Desktop.Services;
using SceneSwitch.Domain.Models;

namespace SceneSwitch.Desktop.ViewModels;

/// <summary>ViewModel for the scene editor page: scene selector, field editors, validation, atomic save, and revert.</summary>
public sealed class ScenesViewModel : ObservableObject
{
    private const string BedroomSceneId = "bedroom-office";
    private const string LivingroomSceneId = "livingroom-game";

    private readonly MainViewModel _main;
    private readonly DesktopAppServices _services;
    private readonly Func<string, string, bool> _confirmDelete;
    private Dictionary<string, SceneDefinition> _workingScenes = new(StringComparer.OrdinalIgnoreCase);
    private string? _selectedSceneId;
    private string _displayName = string.Empty;
    private bool _requireConfirm;
    private string _confirmTimeoutText = string.Empty;
    private AudioDeviceOption? _selectedAudioDevice;
    private bool _setCommunicationsRole = true;
    private double _volumeSliderValue;
    private string _volumeText = "null";
    private bool _volumeIsNull = true;
    private SteamModeOption? _selectedSteamOption;
    private string _statusMessage = string.Empty;
    private bool _statusIsError;
    private bool _hasUnsavedChanges;
    private bool _isBusy;
    private string _newSceneId = string.Empty;
    private string _newSceneDisplayName = string.Empty;
    private bool _hasSelectedScene;
    private DisplayTargetEditorViewModel? _selectedDisplay;
    private DisplayCandidateOption? _selectedDisplayCandidate;
    private string _scriptPath = string.Empty;
    private string _scriptArgs = string.Empty;
    private string _scriptTimeoutText = "30";
    private bool _suppressAudioSelectionSync;

    public ScenesViewModel(
        MainViewModel main,
        DesktopAppServices services,
        Func<string, string, bool>? confirmDelete = null)
    {
        ArgumentNullException.ThrowIfNull(main);
        ArgumentNullException.ThrowIfNull(services);
        _main = main;
        _services = services;
        _confirmDelete = confirmDelete ?? ConfirmDeleteWithDialog;
        _selectedSteamOption = SteamModeOptions[2];

        SaveCommand = new AsyncRelayCommand(SaveAsync, () => HasSelectedScene && !IsBusy);
        RevertCommand = new RelayCommand(Revert, () => HasSelectedScene && !IsBusy);
        DeleteSceneCommand = new AsyncRelayCommand(DeleteSelectedSceneAsync, () => HasSelectedScene && SceneIds.Count > 0 && !IsBusy);
        AddCapturedSceneCommand = new AsyncRelayCommand(AddCapturedSceneAsync, () => !IsBusy);
        SetVolumeNullCommand = new RelayCommand(SetVolumeNull, () => HasSelectedScene);
        AddDisplayCommand = new RelayCommand(AddDisplay, () => HasSelectedScene && SelectedDisplayCandidate is not null);
        RemoveDisplayCommand = new RelayCommand(RemoveSelectedDisplay, () => HasSelectedScene && SelectedDisplay is not null);
        RefreshAudioDevicesCommand = new AsyncRelayCommand(RefreshAudioDevicesAsync, () => !IsBusy);
        RefreshDisplayCandidatesCommand = new AsyncRelayCommand(RefreshDisplayCandidatesAsync, () => !IsBusy);
        BrowseScriptCommand = new RelayCommand(BrowseScript);
        ClearScriptCommand = new RelayCommand(ClearScript);
    }

    public ObservableCollection<string> SceneIds { get; } = [];

    public ObservableCollection<DisplayTargetEditorViewModel> Displays { get; } = [];

    public ObservableCollection<AudioDeviceOption> AudioDeviceOptions { get; } = [];

    public ObservableCollection<DisplayCandidateOption> AvailableDisplayOptions { get; } = [];

    public IReadOnlyList<SteamModeOption> SteamModeOptions => DesktopSelectionOptions.SteamModeOptions;

    public AsyncRelayCommand SaveCommand { get; }

    public RelayCommand RevertCommand { get; }

    public AsyncRelayCommand DeleteSceneCommand { get; }

    public AsyncRelayCommand AddCapturedSceneCommand { get; }

    public RelayCommand SetVolumeNullCommand { get; }

    public RelayCommand AddDisplayCommand { get; }

    public RelayCommand RemoveDisplayCommand { get; }

    public AsyncRelayCommand RefreshAudioDevicesCommand { get; }

    public AsyncRelayCommand RefreshDisplayCandidatesCommand { get; }

    public RelayCommand BrowseScriptCommand { get; }

    public RelayCommand ClearScriptCommand { get; }

    public string? SelectedSceneId
    {
        get => _selectedSceneId;
        set
        {
            if (SetProperty(ref _selectedSceneId, value))
            {
                LoadSelectedScene();
            }
        }
    }

    public DisplayTargetEditorViewModel? SelectedDisplay
    {
        get => _selectedDisplay;
        set
        {
            if (SetProperty(ref _selectedDisplay, value))
            {
                OnPropertyChanged(nameof(SelectedDisplayDetail));
                OnPropertyChanged(nameof(HasSelectedDisplayDetail));
                RemoveDisplayCommand.RaiseCanExecuteChanged();
            }
        }
    }

    /// <summary>Read-only detail line for the selected display row (EDID and device path).</summary>
    public string SelectedDisplayDetail => SelectedDisplay is null
        ? string.Empty
        : $"EDID: {(string.IsNullOrWhiteSpace(SelectedDisplay.EdidKey) ? "（未设置）" : SelectedDisplay.EdidKey)}  ·  设备路径: {(string.IsNullOrWhiteSpace(SelectedDisplay.MonitorPath) ? "（未设置）" : SelectedDisplay.MonitorPath)}";

    public bool HasSelectedDisplayDetail => SelectedDisplay is not null;

    public DisplayCandidateOption? SelectedDisplayCandidate
    {
        get => _selectedDisplayCandidate;
        set
        {
            if (SetProperty(ref _selectedDisplayCandidate, value))
            {
                AddDisplayCommand.RaiseCanExecuteChanged();
            }
        }
    }

    public bool HasAvailableDisplayCandidates => AvailableDisplayOptions.Count > 0;

    public bool HasNoAvailableDisplayCandidates => AvailableDisplayOptions.Count == 0;

    public bool ShowNoAvailableDisplayHint => HasSelectedScene && AvailableDisplayOptions.Count == 0;

    public string DisplayCandidateHint => AvailableDisplayOptions.Count == 0
        ? DesktopSelectionOptions.NoAvailableDisplayText
        : string.Empty;

    public string DisplayName { get => _displayName; set { if (SetProperty(ref _displayName, value)) { MarkDirty(); } } }

    public bool RequireConfirm { get => _requireConfirm; set { if (SetProperty(ref _requireConfirm, value)) { MarkDirty(); } } }

    public string ConfirmTimeoutText { get => _confirmTimeoutText; set { if (SetProperty(ref _confirmTimeoutText, value)) { MarkDirty(); } } }

    public AudioDeviceOption? SelectedAudioDevice
    {
        get => _selectedAudioDevice;
        set
        {
            if (SetProperty(ref _selectedAudioDevice, value))
            {
                // Preserve the configured set_communications_role (defaults to true for new scenes).
                if (!_suppressAudioSelectionSync)
                {
                    MarkDirty();
                }
            }
        }
    }

    public bool SetCommunicationsRole { get => _setCommunicationsRole; set { if (SetProperty(ref _setCommunicationsRole, value)) { MarkDirty(); } } }

    public double VolumeSliderValue
    {
        get => _volumeSliderValue;
        set
        {
            var clamped = Math.Clamp(value, 0, 100);
            if (SetProperty(ref _volumeSliderValue, clamped))
            {
                if (!VolumeIsNull)
                {
                    _volumeText = ((int)Math.Round(clamped)).ToString(CultureInfo.InvariantCulture);
                    OnPropertyChanged(nameof(VolumeText));
                }

                MarkDirty();
            }
        }
    }

    public string VolumeText
    {
        get => _volumeText;
        set
        {
            if (SetProperty(ref _volumeText, value))
            {
                if (SceneConfigValidation.TryParseVolumePercent(value, out var parsed, out _))
                {
                    VolumeIsNull = parsed is null;
                    if (parsed is { } v)
                    {
                        _volumeSliderValue = v;
                        OnPropertyChanged(nameof(VolumeSliderValue));
                    }
                }

                MarkDirty();
            }
        }
    }

    public bool VolumeIsNull
    {
        get => _volumeIsNull;
        set
        {
            if (SetProperty(ref _volumeIsNull, value))
            {
                OnPropertyChanged(nameof(VolumeIsEditable));
                OnPropertyChanged(nameof(VolumeSemanticText));
            }
        }
    }

    public bool VolumeIsEditable => !VolumeIsNull;

    public string VolumeSemanticText => VolumeIsNull
        ? "不改音量（切换时不修改当前系统音量）"
        : $"目标音量 {VolumeText}%（0..100 整数）";

    public string VolumeNoticeText => "提醒：音量仅在切换场景时触发一次，不会锁定系统音量。";

    public SteamModeOption? SelectedSteamOption
    {
        get => _selectedSteamOption;
        set
        {
            if (SetProperty(ref _selectedSteamOption, value))
            {
                MarkDirty();
            }
        }
    }

    public string SteamMode
    {
        get => _selectedSteamOption?.Value ?? "none";
        set
        {
            var option = SteamModeOptions.FirstOrDefault(o => string.Equals(o.Value, value, StringComparison.OrdinalIgnoreCase))
                ?? SteamModeOptions[2];
            if (!ReferenceEquals(_selectedSteamOption, option))
            {
                _selectedSteamOption = option;
                OnPropertyChanged(nameof(SelectedSteamOption));
                OnPropertyChanged(nameof(SteamMode));
            }
        }
    }

    public string ScriptPath { get => _scriptPath; set { if (SetProperty(ref _scriptPath, value)) { MarkDirty(); } } }

    public string ScriptArgs { get => _scriptArgs; set { if (SetProperty(ref _scriptArgs, value)) { MarkDirty(); } } }

    public string ScriptTimeoutText { get => _scriptTimeoutText; set { if (SetProperty(ref _scriptTimeoutText, value)) { MarkDirty(); } } }

    public string ScriptNoticeText => "仅在画面与音频确认生效后执行（支持 .ps1 / .bat / .cmd / .exe）；脚本失败或超时仅记录告警，绝不回滚屏幕。可用环境变量：SCENE_SWITCH_SCENE_ID、SCENE_SWITCH_SCENE_NAME、SCENE_SWITCH_TRANSITION_ID。";

    public string StatusMessage { get => _statusMessage; private set => SetProperty(ref _statusMessage, value); }

    public bool StatusIsError { get => _statusIsError; private set => SetProperty(ref _statusIsError, value); }

    public bool HasUnsavedChanges { get => _hasUnsavedChanges; private set { if (SetProperty(ref _hasUnsavedChanges, value)) { OnPropertyChanged(nameof(SaveHintText)); } } }

    public string SaveHintText => HasUnsavedChanges ? "有未保存改动" : "已与磁盘一致";

    public bool IsBusy { get => _isBusy; private set => SetProperty(ref _isBusy, value); }

    public bool HasSelectedScene { get => _hasSelectedScene; private set { if (SetProperty(ref _hasSelectedScene, value)) { OnPropertyChanged(nameof(HasNoScene)); OnPropertyChanged(nameof(ShowNoAvailableDisplayHint)); } } }

    public bool HasNoScene => !HasSelectedScene;

    public string NewSceneId { get => _newSceneId; set => SetProperty(ref _newSceneId, value); }

    public string NewSceneDisplayName { get => _newSceneDisplayName; set => SetProperty(ref _newSceneDisplayName, value); }

    /// <summary>Reloads the working copy from the main configuration.</summary>
    public void LoadFromConfig()
    {
        var config = _main.Config;
        _workingScenes = config is null
            ? new Dictionary<string, SceneDefinition>(StringComparer.OrdinalIgnoreCase)
            : new Dictionary<string, SceneDefinition>(config.Scenes, StringComparer.OrdinalIgnoreCase);
        var previousSelection = SelectedSceneId;
        SceneIds.Clear();
        foreach (var id in _workingScenes.Keys)
        {
            SceneIds.Add(id);
        }

        if (previousSelection is not null && _workingScenes.ContainsKey(previousSelection))
        {
            SelectedSceneId = previousSelection;
        }
        else if (SceneIds.Count > 0)
        {
            SelectedSceneId = SceneIds[0];
        }
        else
        {
            SelectedSceneId = null;
            ClearEditor();
        }

        // Force a refresh even when the selected id did not change so reloads show the latest file contents.
        if (SelectedSceneId is not null)
        {
            LoadSelectedScene();
        }

        HasUnsavedChanges = false;
        RaiseCommandStates();
    }

    private void LoadSelectedScene()
    {
        if (SelectedSceneId is null || !_workingScenes.TryGetValue(SelectedSceneId, out var scene))
        {
            ClearEditor();
            return;
        }

        _suppressAudioSelectionSync = true;
        try
        {
            DisplayName = scene.DisplayName;
            RequireConfirm = scene.RequireConfirm;
            ConfirmTimeoutText = scene.ConfirmTimeoutSecs?.ToString(CultureInfo.InvariantCulture) ?? string.Empty;
            RebuildAudioDeviceOptions(scene.Audio.Match);
            SetCommunicationsRole = scene.Audio.SetCommunicationsRole;
            VolumeIsNull = scene.Audio.VolumePercent is null;
            VolumeText = scene.Audio.VolumePercent?.ToString(CultureInfo.InvariantCulture) ?? "null";
            _volumeSliderValue = scene.Audio.VolumePercent ?? 50;
            OnPropertyChanged(nameof(VolumeSliderValue));
            OnPropertyChanged(nameof(VolumeSemanticText));
            SteamMode = SceneDraftMapper.FormatSteamMode(scene.Steam.BigPicture);

            Displays.Clear();
            foreach (var display in scene.Displays)
            {
                Displays.Add(new DisplayTargetEditorViewModel(display));
            }

            SelectedDisplay = null;
            RebuildDisplayCandidates();

            ScriptPath = scene.Script?.Path ?? string.Empty;
            ScriptArgs = scene.Script?.Args ?? string.Empty;
            ScriptTimeoutText = (scene.Script?.TimeoutSecs ?? ScriptPolicy.DefaultTimeoutSecs).ToString(CultureInfo.InvariantCulture);

            HasSelectedScene = true;
            HasUnsavedChanges = false;
        }
        finally
        {
            _suppressAudioSelectionSync = false;
        }

        RaiseCommandStates();
    }

    private void ClearEditor()
    {
        HasSelectedScene = false;
        _suppressAudioSelectionSync = true;
        try
        {
            _setCommunicationsRole = true;
            OnPropertyChanged(nameof(SetCommunicationsRole));
            Displays.Clear();
            SelectedDisplay = null;
            AudioDeviceOptions.Clear();
            _selectedAudioDevice = null;
            OnPropertyChanged(nameof(SelectedAudioDevice));
            AvailableDisplayOptions.Clear();
            SelectedDisplayCandidate = null;
            RaiseDisplayCandidateStates();
            DisplayName = string.Empty;
            RequireConfirm = false;
            ConfirmTimeoutText = string.Empty;
            VolumeIsNull = true;
            VolumeText = "null";
            _volumeSliderValue = 0;
            OnPropertyChanged(nameof(VolumeSliderValue));
            OnPropertyChanged(nameof(VolumeSemanticText));
            _selectedSteamOption = SteamModeOptions[2];
            OnPropertyChanged(nameof(SelectedSteamOption));
            OnPropertyChanged(nameof(SteamMode));
            ScriptPath = string.Empty;
            ScriptArgs = string.Empty;
            ScriptTimeoutText = ScriptPolicy.DefaultTimeoutSecs.ToString(CultureInfo.InvariantCulture);
        }
        finally
        {
            _suppressAudioSelectionSync = false;
        }

        RaiseCommandStates();
    }

    private void RebuildAudioDeviceOptions(AudioMatchCriteria? configuredCriteria)
    {
        var activeEndpoints = _main.Overview.Snapshot?.AudioEndpoints ?? [];
        var options = DesktopSelectionOptions.BuildAudioDeviceOptions(activeEndpoints, configuredCriteria);
        AudioDeviceOptions.Clear();
        foreach (var option in options)
        {
            AudioDeviceOptions.Add(option);
        }

        var selected = DesktopSelectionOptions.SelectAudioOption(options, configuredCriteria);
        _selectedAudioDevice = selected;
        OnPropertyChanged(nameof(SelectedAudioDevice));
    }

    private void RebuildDisplayCandidates()
    {
        var snapshot = _main.Overview.Snapshot;
        var ignoreDrivers = _main.Config?.Defaults.IgnoreDisplayDrivers ?? ["Virtual Display Driver"];
        var existingCriteria = Displays.Select(d => new DisplayMatchCriteria(
            SceneDraftMapper.NullIfBlank(d.EdidKey),
            SceneDraftMapper.NullIfBlank(d.FriendlyName),
            SceneDraftMapper.NullIfBlank(d.MonitorPath)));
        var candidates = DesktopSelectionOptions.BuildAvailableDisplayOptions(
            snapshot?.AvailableMonitors ?? [],
            existingCriteria,
            ignoreDrivers);
        var previous = SelectedDisplayCandidate;
        AvailableDisplayOptions.Clear();
        foreach (var candidate in candidates)
        {
            AvailableDisplayOptions.Add(candidate);
        }

        SelectedDisplayCandidate = previous is not null
            ? AvailableDisplayOptions.FirstOrDefault(c =>
                string.Equals(c.MonitorPath, previous.MonitorPath, StringComparison.OrdinalIgnoreCase) &&
                string.Equals(c.EdidKey, previous.EdidKey, StringComparison.OrdinalIgnoreCase))
                ?? AvailableDisplayOptions.FirstOrDefault()
            : AvailableDisplayOptions.FirstOrDefault();
        RaiseDisplayCandidateStates();
    }

    /// <summary>Rebuilds dropdown options from the latest hardware snapshot without marking the scene dirty.</summary>
    public void RefreshOptionsFromSnapshot()
    {
        if (!HasSelectedScene)
        {
            return;
        }

        _suppressAudioSelectionSync = true;
        try
        {
            RebuildAudioDeviceOptions(CurrentAudioSelectionCriteria());
            RebuildDisplayCandidates();
        }
        finally
        {
            _suppressAudioSelectionSync = false;
        }
    }

    private void RaiseDisplayCandidateStates()
    {
        OnPropertyChanged(nameof(HasAvailableDisplayCandidates));
        OnPropertyChanged(nameof(HasNoAvailableDisplayCandidates));
        OnPropertyChanged(nameof(ShowNoAvailableDisplayHint));
        OnPropertyChanged(nameof(DisplayCandidateHint));
        AddDisplayCommand.RaiseCanExecuteChanged();
    }

    private void SetVolumeNull()
    {
        VolumeIsNull = true;
        VolumeText = "null";
        OnPropertyChanged(nameof(VolumeSemanticText));
        MarkDirty();
    }

    private void AddDisplay()
    {
        if (!HasSelectedScene || SelectedDisplayCandidate is not { } candidate)
        {
            return;
        }

        // Inactive monitors may report zero geometry; fall back to a usable default so the row remains valid.
        var target = new DisplayTarget(
            new DisplayMatchCriteria(
                SceneDraftMapper.NullIfBlank(candidate.EdidKey),
                SceneDraftMapper.NullIfBlank(candidate.FriendlyName),
                SceneDraftMapper.NullIfBlank(candidate.MonitorPath)),
            candidate.IsPrimary,
            candidate.Width > 0 ? candidate.Width : 1920,
            candidate.Height > 0 ? candidate.Height : 1080,
            candidate.RefreshHz > 0 ? candidate.RefreshHz : 60,
            candidate.PosX,
            candidate.PosY,
            candidate.RotationDeg,
            candidate.DpiPercent > 0 ? candidate.DpiPercent : 100);
        Displays.Add(new DisplayTargetEditorViewModel(target));
        RebuildDisplayCandidates();
        MarkDirty();
    }

    private void RemoveSelectedDisplay()
    {
        if (SelectedDisplay is null)
        {
            return;
        }

        Displays.Remove(SelectedDisplay);
        SelectedDisplay = null;
        RebuildDisplayCandidates();
        MarkDirty();
    }

    private async Task RefreshAudioDevicesAsync()
    {
        try
        {
            IsBusy = true;
            RaiseCommandStates();
            await _main.Overview.RefreshSnapshotAsync().ConfigureAwait(true);
            _suppressAudioSelectionSync = true;
            try
            {
                RebuildAudioDeviceOptions(CurrentAudioSelectionCriteria());
            }
            finally
            {
                _suppressAudioSelectionSync = false;
            }

            SetStatus("已刷新声音设备列表。", isError: false);
        }
        catch (Exception ex)
        {
            SetStatus($"刷新声音设备失败: {ex.Message}", isError: true);
        }
        finally
        {
            IsBusy = false;
            RaiseCommandStates();
        }
    }

    private async Task RefreshDisplayCandidatesAsync()
    {
        try
        {
            IsBusy = true;
            RaiseCommandStates();
            await _main.Overview.RefreshSnapshotAsync().ConfigureAwait(true);
            RebuildDisplayCandidates();
            SetStatus("已重新探测在线显示器。", isError: false);
        }
        catch (Exception ex)
        {
            SetStatus($"重新探测显示器失败: {ex.Message}", isError: true);
        }
        finally
        {
            IsBusy = false;
            RaiseCommandStates();
        }
    }

    private void BrowseScript()
    {
        var dialog = new Microsoft.Win32.OpenFileDialog
        {
            Title = "选择自定义脚本",
            Filter = "脚本文件 (*.ps1;*.bat;*.cmd;*.exe)|*.ps1;*.bat;*.cmd;*.exe|所有文件 (*.*)|*.*",
            CheckFileExists = true,
            Multiselect = false,
        };
        if (!string.IsNullOrWhiteSpace(ScriptPath))
        {
            try
            {
                var directory = Path.GetDirectoryName(ScriptPath);
                if (!string.IsNullOrWhiteSpace(directory) && Directory.Exists(directory))
                {
                    dialog.InitialDirectory = directory;
                }
            }
            catch (ArgumentException)
            {
            }
        }

        if (dialog.ShowDialog() == true)
        {
            ScriptPath = dialog.FileName;
        }
    }

    private void ClearScript()
    {
        ScriptPath = string.Empty;
        ScriptArgs = string.Empty;
        ScriptTimeoutText = ScriptPolicy.DefaultTimeoutSecs.ToString(CultureInfo.InvariantCulture);
    }

    private void Revert()
    {
        if (_main.Config is null)
        {
            LoadFromConfig();
            SetStatus("已还原到磁盘上的配置。", isError: false);
            return;
        }

        LoadFromConfig();
        SetStatus("已还原未保存改动。", isError: false);
    }

    private async Task SaveAsync()
    {
        if (IsBusy)
        {
            return;
        }

        try
        {
            IsBusy = true;
            RaiseCommandStates();
            var baseConfig = _main.Config ?? DesktopConfigFactory.CreateEmptyConfig();
            var updatedScenes = new Dictionary<string, SceneDefinition>(_workingScenes, StringComparer.OrdinalIgnoreCase);

            if (SelectedSceneId is not null)
            {
                if (!TryBuildEditedScene(SelectedSceneId, out var edited, out var buildError))
                {
                    SetStatus(buildError!, isError: true);
                    return;
                }

                updatedScenes[SelectedSceneId] = edited!;
            }

            var candidate = baseConfig with { Scenes = updatedScenes };
            var validationError = ValidateConfig(candidate);
            if (validationError is not null)
            {
                SetStatus($"校验失败，未写入: {validationError}", isError: true);
                return;
            }

            await _services.Repository.SaveAsync(_services.ConfigPath, candidate, CancellationToken.None).ConfigureAwait(true);
            _main.ApplyConfigFromEditor(candidate);
            _workingScenes = new Dictionary<string, SceneDefinition>(candidate.Scenes, StringComparer.OrdinalIgnoreCase);
            HasUnsavedChanges = false;
            SetStatus($"已校验并保存到 {_services.ConfigPath}", isError: false);
        }
        catch (Exception ex)
        {
            SetStatus($"保存失败: {ex.Message}", isError: true);
        }
        finally
        {
            IsBusy = false;
            RaiseCommandStates();
        }
    }

    /// <summary>Builds the confirmation dialog text for deleting a scene.</summary>
    public static string BuildDeleteConfirmationMessage(
        string sceneId,
        string displayName,
        SceneConfigFile? savedConfig,
        bool hasUnsavedChanges)
    {
        var lines = new List<string>
        {
            $"确定要删除场景 '{displayName}' ({sceneId}) 吗？此操作会立即写入磁盘且无法撤销。",
        };

        if (string.Equals(sceneId, BedroomSceneId, StringComparison.OrdinalIgnoreCase))
        {
            var hotkey = savedConfig?.Hotkeys.SwitchBedroom;
            var hotkeySuffix = string.IsNullOrWhiteSpace(hotkey) ? string.Empty : $"（当前：{hotkey}）";
            lines.Add($"提醒：'{sceneId}' 绑定了默认切换热键{hotkeySuffix}，删除后该热键将失效。");
        }
        else if (string.Equals(sceneId, LivingroomSceneId, StringComparison.OrdinalIgnoreCase))
        {
            var hotkey = savedConfig?.Hotkeys.SwitchLivingroom;
            var hotkeySuffix = string.IsNullOrWhiteSpace(hotkey) ? string.Empty : $"（当前：{hotkey}）";
            lines.Add($"提醒：'{sceneId}' 绑定了默认切换热键{hotkeySuffix}，删除后该热键将失效。");
        }

        if (hasUnsavedChanges)
        {
            lines.Add("提醒：当前存在未保存的草稿改动。删除将立即生效且只删除该场景，不会保存其他未保存草稿。");
        }

        return string.Join(Environment.NewLine + Environment.NewLine, lines);
    }

    private async Task DeleteSelectedSceneAsync()
    {
        if (IsBusy || string.IsNullOrWhiteSpace(SelectedSceneId))
        {
            return;
        }

        var targetId = SelectedSceneId;
        var displayName = _workingScenes.TryGetValue(targetId, out var existing)
            ? existing.DisplayName
            : targetId;
        var savedConfig = _main.Config;
        var existsOnDisk = savedConfig is not null && savedConfig.Scenes.ContainsKey(targetId);
        var message = existsOnDisk
            ? BuildDeleteConfirmationMessage(targetId, displayName, savedConfig, HasUnsavedChanges)
            : $"确定要移除未保存的场景草稿 '{displayName}' ({targetId}) 吗？该草稿尚未写入磁盘。";

        if (!_confirmDelete("确认删除场景", message))
        {
            return;
        }

        try
        {
            IsBusy = true;
            RaiseCommandStates();

            if (!existsOnDisk)
            {
                _workingScenes.Remove(targetId);
                SceneIds.Remove(targetId);
                if (SceneIds.Count > 0)
                {
                    SelectedSceneId = SceneIds[0];
                }
                else
                {
                    SelectedSceneId = null;
                    ClearEditor();
                }

                HasUnsavedChanges = !_workingScenes.Keys.ToHashSet(StringComparer.OrdinalIgnoreCase)
                    .SetEquals(savedConfig?.Scenes.Keys ?? []);
                SetStatus($"已移除未保存的场景草稿 '{targetId}'。", isError: false);
                return;
            }

            // Always remove from the persisted config so unrelated dirty drafts are never written accidentally.
            var removeResult = SceneConfigEditor.RemoveScene(savedConfig!, targetId);
            if (!removeResult.IsValid || removeResult.Value is null)
            {
                SetStatus($"删除失败: {removeResult.Error}", isError: true);
                return;
            }

            var updated = removeResult.Value;
            var validationError = ValidateConfig(updated);
            if (validationError is not null)
            {
                SetStatus($"校验失败，未删除: {validationError}", isError: true);
                return;
            }

            await _services.Repository.SaveAsync(_services.ConfigPath, updated, CancellationToken.None).ConfigureAwait(true);
            _main.ApplyConfigFromEditor(updated);
            SetStatus($"已删除场景 '{targetId}'（{displayName}）并保存到 {_services.ConfigPath}。", isError: false);
        }
        catch (Exception ex)
        {
            SetStatus($"删除场景失败: {ex.Message}", isError: true);
        }
        finally
        {
            IsBusy = false;
            RaiseCommandStates();
        }
    }

    private static bool ConfirmDeleteWithDialog(string title, string message) =>
        System.Windows.MessageBox.Show(
            message,
            title,
            System.Windows.MessageBoxButton.YesNo,
            System.Windows.MessageBoxImage.Warning,
            System.Windows.MessageBoxResult.No) == System.Windows.MessageBoxResult.Yes;

    private async Task AddCapturedSceneAsync()
    {
        if (IsBusy)
        {
            return;
        }

        var sceneId = NewSceneId.Trim();
        if (string.IsNullOrWhiteSpace(sceneId))
        {
            SetStatus("请输入新场景 ID（例如 bedroom-office）。", isError: true);
            return;
        }

        if (_workingScenes.ContainsKey(sceneId))
        {
            SetStatus($"场景 ID '{sceneId}' 已存在，请换一个。", isError: true);
            return;
        }

        try
        {
            IsBusy = true;
            RaiseCommandStates();
            var ignoreDrivers = _main.Config?.Defaults.IgnoreDisplayDrivers ?? ["Virtual Display Driver"];
            var snapshot = await _services.SnapshotService.CaptureAsync(ignoreDrivers).ConfigureAwait(true);
            var displayName = string.IsNullOrWhiteSpace(NewSceneDisplayName) ? sceneId : NewSceneDisplayName.Trim();
            var draft = DesktopSnapshotService.BuildSceneDraft(sceneId, displayName, snapshot);
            _workingScenes[sceneId] = draft;
            SceneIds.Add(sceneId);
            SelectedSceneId = sceneId;
            NewSceneId = string.Empty;
            NewSceneDisplayName = string.Empty;
            HasUnsavedChanges = true;
            SetStatus($"已从当前快照录制场景 '{sceneId}'（尚未写入磁盘，请点击「校验并保存 scenes.json」）。", isError: false);
        }
        catch (Exception ex)
        {
            SetStatus($"采集快照失败: {ex.Message}", isError: true);
        }
        finally
        {
            IsBusy = false;
            RaiseCommandStates();
        }
    }

    /// <summary>Builds the selected scene from the editor fields; returns false with a readable Chinese error.</summary>
    public bool TryBuildEditedScene(string sceneId, out SceneDefinition? scene, out string? error)
    {
        var audioCriteria = ResolveAudioCriteria(out var audioError);
        if (audioCriteria is null)
        {
            scene = null;
            error = audioError;
            return false;
        }

        var draft = new SceneDraftInput(
            sceneId,
            DisplayName,
            RequireConfirm,
            ConfirmTimeoutText,
            audioCriteria,
            _setCommunicationsRole,
            VolumeIsNull,
            VolumeText,
            SteamMode,
            Displays.Select(d => d.ToDraft()).ToArray(),
            ScriptPath,
            ScriptArgs,
            ScriptTimeoutText);

        var result = SceneDraftValidator.TryBuildScene(draft);
        scene = result.Value;
        error = result.Error;
        return result.IsValid;
    }

    /// <summary>Builds the optional script policy: blank path means no script; timeout must be 1..3600.</summary>
    public bool TryBuildScriptPolicy(out ScriptPolicy? script, out string? error)
    {
        var result = SceneDraftValidator.TryBuildScriptPolicy(ScriptPath, ScriptArgs, ScriptTimeoutText);
        script = result.Value;
        error = result.Error;
        return result.IsValid;
    }

    private AudioMatchCriteria? ResolveAudioCriteria(out string? error)
    {
        error = null;
        var selected = SelectedAudioDevice;
        if (selected is null)
        {
            error = "请选择声音设备。";
            return null;
        }

        if (selected.IsOfflinePreserved)
        {
            return new AudioMatchCriteria(selected.Id, selected.FriendlyNameCore, selected.AdapterName);
        }

        var endpoint = _main.Overview.Snapshot?.AudioEndpoints.FirstOrDefault(e =>
            string.Equals(e.Id, selected.Id, StringComparison.OrdinalIgnoreCase));
        return new AudioMatchCriteria(
            selected.Id ?? endpoint?.Id,
            endpoint?.CoreName ?? selected.FriendlyNameCore,
            endpoint?.EffectiveAdapterName ?? selected.AdapterName);
    }

    private AudioMatchCriteria? CurrentAudioSelectionCriteria()
    {
        var selected = SelectedAudioDevice;
        return selected is not null && !selected.IsOfflinePreserved
            ? new AudioMatchCriteria(selected.Id, selected.FriendlyNameCore, selected.AdapterName)
            : SelectedSceneAudioCriteria();
    }

    private AudioMatchCriteria? SelectedSceneAudioCriteria()
    {
        if (SelectedSceneId is not null && _workingScenes.TryGetValue(SelectedSceneId, out var scene))
        {
            return scene.Audio.Match;
        }

        return SelectedAudioDevice is { } option
            ? new AudioMatchCriteria(option.Id, option.FriendlyNameCore, option.AdapterName)
            : null;
    }

    /// <summary>Validates every scene plus the global hotkeys before writing to disk.</summary>
    public static string? ValidateConfig(SceneConfigFile config) =>
        SceneDraftValidator.ValidateConfig(config, SceneConfigValidation.ValidateHotkeys);

    private void MarkDirty()
    {
        if (HasSelectedScene)
        {
            HasUnsavedChanges = true;
        }
    }

    private void SetStatus(string message, bool isError)
    {
        StatusMessage = message;
        StatusIsError = isError;
    }

    private void RaiseCommandStates()
    {
        SaveCommand.RaiseCanExecuteChanged();
        RevertCommand.RaiseCanExecuteChanged();
        DeleteSceneCommand.RaiseCanExecuteChanged();
        AddCapturedSceneCommand.RaiseCanExecuteChanged();
        SetVolumeNullCommand.RaiseCanExecuteChanged();
        AddDisplayCommand.RaiseCanExecuteChanged();
        RemoveDisplayCommand.RaiseCanExecuteChanged();
        RefreshAudioDevicesCommand.RaiseCanExecuteChanged();
        RefreshDisplayCandidatesCommand.RaiseCanExecuteChanged();
    }
}
