using System.Diagnostics;
using SceneSwitch.Application.Hotkeys;
using SceneSwitch.Desktop.Services;
using SceneSwitch.Domain.Models;
using SceneSwitch.Infrastructure.Logging;
using SceneSwitch.Infrastructure.Startup;

namespace SceneSwitch.Desktop.ViewModels;

/// <summary>ViewModel for the settings page: paths, reload, hotkey editing with validation, and autostart toggle.</summary>
public sealed class SettingsViewModel : ObservableObject
{
    private readonly MainViewModel _main;
    private readonly DesktopAppServices _services;
    private readonly IAutostartService _autostart;
    private readonly Func<string?> _resolveExecutablePath;
    private string _switchBedroomHotkey = string.Empty;
    private string _switchLivingroomHotkey = string.Empty;
    private string _confirmPendingHotkey = string.Empty;
    private string _hotkeyValidationMessage = string.Empty;
    private bool _hotkeysValid;
    private bool _autostartEnabled;
    private string _autostartStatusMessage = string.Empty;
    private string _statusMessage = string.Empty;
    private bool _statusIsError;
    private string _configPath = string.Empty;
    private string _logPath = string.Empty;
    private string _pendingConfirmText = string.Empty;
    private bool _isBusy;
    private bool _autostartNeedsRepair;

    public SettingsViewModel(
        MainViewModel main,
        DesktopAppServices services,
        Func<string?>? resolveExecutablePath = null)
    {
        ArgumentNullException.ThrowIfNull(main);
        ArgumentNullException.ThrowIfNull(services);
        _main = main;
        _services = services;
        _autostart = services.AutostartService;
        _resolveExecutablePath = resolveExecutablePath ?? (() => Environment.ProcessPath ?? Process.GetCurrentProcess().MainModule?.FileName);
        _configPath = services.ConfigPath;
        _logPath = services.LogPath;
        _pendingConfirmText = FormatPendingConfirm(services.ConfirmationPrompt);

        OpenConfigDirectoryCommand = new RelayCommand(OpenConfigDirectory);
        OpenLogDirectoryCommand = new RelayCommand(OpenLogDirectory);
        ReloadConfigCommand = new AsyncRelayCommand(ReloadConfigAsync, () => !IsBusy);
        SaveHotkeysCommand = new AsyncRelayCommand(SaveHotkeysAsync, () => !IsBusy && HotkeysValid);
        ToggleAutostartCommand = new RelayCommand(ToggleAutostart, () => !IsBusy);
        RepairAutostartCommand = new RelayCommand(RepairAutostart, () => !IsBusy && AutostartNeedsRepair);
    }

    public RelayCommand OpenConfigDirectoryCommand { get; }

    public RelayCommand OpenLogDirectoryCommand { get; }

    public AsyncRelayCommand ReloadConfigCommand { get; }

    public AsyncRelayCommand SaveHotkeysCommand { get; }

    public RelayCommand ToggleAutostartCommand { get; }

    public RelayCommand RepairAutostartCommand { get; }

    /// <summary>True when the enabled autostart entry lacks --minimized or points at another executable.</summary>
    public bool AutostartNeedsRepair
    {
        get => _autostartNeedsRepair;
        private set
        {
            if (SetProperty(ref _autostartNeedsRepair, value))
            {
                RepairAutostartCommand.RaiseCanExecuteChanged();
            }
        }
    }

    public string ConfigPath { get => _configPath; private set => SetProperty(ref _configPath, value); }

    public string LogPath { get => _logPath; private set => SetProperty(ref _logPath, value); }

    public string SwitchBedroomHotkey
    {
        get => _switchBedroomHotkey;
        set
        {
            if (SetProperty(ref _switchBedroomHotkey, value))
            {
                ValidateHotkeys();
            }
        }
    }

    public string SwitchLivingroomHotkey
    {
        get => _switchLivingroomHotkey;
        set
        {
            if (SetProperty(ref _switchLivingroomHotkey, value))
            {
                ValidateHotkeys();
            }
        }
    }

    public string ConfirmPendingHotkey
    {
        get => _confirmPendingHotkey;
        set
        {
            if (SetProperty(ref _confirmPendingHotkey, value))
            {
                ValidateHotkeys();
            }
        }
    }

    public string HotkeyValidationMessage { get => _hotkeyValidationMessage; private set => SetProperty(ref _hotkeyValidationMessage, value); }

    public bool HotkeysValid
    {
        get => _hotkeysValid;
        private set
        {
            if (SetProperty(ref _hotkeysValid, value))
            {
                OnPropertyChanged(nameof(HotkeysInvalid));
                SaveHotkeysCommand.RaiseCanExecuteChanged();
            }
        }
    }

    public bool HotkeysInvalid => !HotkeysValid;

    public bool AutostartEnabled { get => _autostartEnabled; private set { if (SetProperty(ref _autostartEnabled, value)) { OnPropertyChanged(nameof(AutostartButtonText)); } } }

    public string AutostartButtonText => AutostartEnabled ? "关闭开机自启" : "开启开机自启";

    public string AutostartStatusMessage { get => _autostartStatusMessage; private set => SetProperty(ref _autostartStatusMessage, value); }

    public string StatusMessage { get => _statusMessage; private set => SetProperty(ref _statusMessage, value); }

    public bool StatusIsError { get => _statusIsError; private set => SetProperty(ref _statusIsError, value); }

    public string PendingConfirmText { get => _pendingConfirmText; private set => SetProperty(ref _pendingConfirmText, value); }

    public bool IsBusy
    {
        get => _isBusy;
        private set
        {
            if (SetProperty(ref _isBusy, value))
            {
                RepairAutostartCommand.RaiseCanExecuteChanged();
            }
        }
    }

    /// <summary>Refreshes editable fields from the active configuration and registry state.</summary>
    public void RefreshFromConfig()
    {
        var config = _main.Config;
        if (config is not null)
        {
            _switchBedroomHotkey = config.Hotkeys.SwitchBedroom;
            _switchLivingroomHotkey = config.Hotkeys.SwitchLivingroom;
            _confirmPendingHotkey = config.Hotkeys.ConfirmPending;
            OnPropertyChanged(nameof(SwitchBedroomHotkey));
            OnPropertyChanged(nameof(SwitchLivingroomHotkey));
            OnPropertyChanged(nameof(ConfirmPendingHotkey));
        }

        ConfigPath = _main.ConfigPath;
        LogPath = _main.LogPath;
        ValidateHotkeys();
        RefreshAutostartState();
    }

    /// <summary>Reads the current autostart state without writing anything.</summary>
    public void RefreshAutostartState()
    {
        try
        {
            AutostartEnabled = _autostart.IsEnabled();
            var command = _autostart.GetCommand();
            var assessment = AutostartCommandInspector.Inspect(command, _resolveExecutablePath());
            AutostartEnabled = assessment.IsEnabled;
            if (!assessment.IsEnabled)
            {
                AutostartNeedsRepair = false;
                AutostartStatusMessage = "当前未启用（默认不自动开启；HKCU\\...\\Run 无 SceneSwitch 值）";
            }
            else if (!assessment.NeedsRepair)
            {
                AutostartNeedsRepair = false;
                AutostartStatusMessage = $"当前已启用静默自启（HKCU\\...\\Run -> {command}）";
            }
            else
            {
                AutostartNeedsRepair = true;
                var reasons = new List<string>();
                if (!assessment.HasMinimizedFlag)
                {
                    reasons.Add("缺少 --minimized 参数");
                }

                if (!assessment.MatchesCurrentExecutable)
                {
                    reasons.Add($"路径与当前程序不一致（注册为 {assessment.RegisteredExecutablePath}）");
                }

                AutostartStatusMessage = $"当前已启用但需修复：{string.Join("；", reasons)}。请点击「修复为静默自启」将 HKCU\\...\\Run 覆盖为当前程序的 --minimized 静默启动。";
            }
        }
        catch (Exception ex)
        {
            AutostartEnabled = false;
            AutostartNeedsRepair = false;
            AutostartStatusMessage = $"读取自启状态失败: {ex.Message}";
        }
    }

    private void RepairAutostart()
    {
        try
        {
            var exePath = _resolveExecutablePath();
            if (string.IsNullOrWhiteSpace(exePath))
            {
                SetStatus("无法确定当前可执行文件路径，未修复开机自启。", isError: true);
                return;
            }

            _autostart.Enable(exePath, WindowsRegistryAutostartService.SilentLaunchArgument);
            SetStatus($"已修复为静默自启（HKCU\\...\\Run -> {_autostart.GetCommand()}）。", isError: false);
        }
        catch (Exception ex)
        {
            SetStatus($"修复开机自启失败: {ex.Message}", isError: true);
        }
        finally
        {
            RefreshAutostartState();
        }
    }

    private void ValidateHotkeys()
    {
        var result = SceneConfigValidation.ValidateHotkeys(
            SwitchBedroomHotkey,
            SwitchLivingroomHotkey,
            ConfirmPendingHotkey);
        HotkeysValid = result.IsValid;
        if (result.IsValid)
        {
            HotkeyValidationMessage = $"热键有效：switch_bedroom={HotkeyParser.GetHotkeyStatus(SwitchBedroomHotkey)} | switch_livingroom={HotkeyParser.GetHotkeyStatus(SwitchLivingroomHotkey)} | confirm_pending={HotkeyParser.GetHotkeyStatus(ConfirmPendingHotkey)}";
        }
        else
        {
            HotkeyValidationMessage = $"热键校验失败: {result.Error}";
        }
    }

    private void ToggleAutostart()
    {
        try
        {
            // Autostart is only written after an explicit user action on this button; nothing enables it automatically.
            if (AutostartEnabled)
            {
                _autostart.Disable();
                SetStatus("已关闭开机自启（已从 HKCU\\...\\Run 移除 SceneSwitch 值）。", isError: false);
            }
            else
            {
                var exePath = _resolveExecutablePath();
                if (string.IsNullOrWhiteSpace(exePath))
                {
                    SetStatus("无法确定当前可执行文件路径，未写入开机自启。", isError: true);
                    return;
                }

                // Autostart always launches silently in the background tray; the flag no longer depends on this run's mode.
                _autostart.Enable(exePath, WindowsRegistryAutostartService.SilentLaunchArgument);
                SetStatus($"已开启开机自启（HKCU\\...\\Run -> {_autostart.GetCommand()}）。", isError: false);
            }
        }
        catch (Exception ex)
        {
            SetStatus($"更新开机自启失败: {ex.Message}", isError: true);
        }
        finally
        {
            RefreshAutostartState();
        }
    }

    private async Task ReloadConfigAsync()
    {
        try
        {
            IsBusy = true;
            ReloadConfigCommand.RaiseCanExecuteChanged();
            var ok = await _main.LoadConfigAsync().ConfigureAwait(true);
            RefreshFromConfig();
            SetStatus(ok ? "已重新加载配置。" : $"重新加载失败: {_main.LastConfigError}", isError: !ok);
        }
        finally
        {
            IsBusy = false;
            ReloadConfigCommand.RaiseCanExecuteChanged();
        }
    }

    private async Task SaveHotkeysAsync()
    {
        var config = _main.Config;
        if (config is null)
        {
            SetStatus("配置尚未加载，无法保存热键。", isError: true);
            return;
        }

        try
        {
            IsBusy = true;
            var updated = config with
            {
                Hotkeys = new HotkeyBindings(
                    SwitchBedroomHotkey.Trim(),
                    SwitchLivingroomHotkey.Trim(),
                    ConfirmPendingHotkey.Trim()),
            };
            var validationError = ScenesViewModel.ValidateConfig(updated);
            if (validationError is not null)
            {
                SetStatus($"热键校验失败，未写入: {validationError}", isError: true);
                return;
            }

            await _main.Services.Repository.SaveAsync(_main.ConfigPath, updated, CancellationToken.None).ConfigureAwait(true);
            _main.ApplyConfigFromEditor(updated);
            SetStatus("热键已校验并保存。", isError: false);
        }
        catch (Exception ex)
        {
            SetStatus($"保存热键失败: {ex.Message}", isError: true);
        }
        finally
        {
            IsBusy = false;
            SaveHotkeysCommand.RaiseCanExecuteChanged();
        }
    }

    private void OpenConfigDirectory() => OpenDirectory(ConfigPath, "配置");

    private void OpenLogDirectory() => OpenDirectory(LogPath, "日志");

    private void OpenDirectory(string filePath, string label)
    {
        try
        {
            var directory = Path.GetDirectoryName(Path.GetFullPath(filePath));
            if (string.IsNullOrWhiteSpace(directory))
            {
                SetStatus($"无法解析{label}目录: {filePath}", isError: true);
                return;
            }

            if (!Directory.Exists(directory))
            {
                Directory.CreateDirectory(directory);
            }

            Process.Start(new ProcessStartInfo("explorer.exe", $"\"{directory}\"") { UseShellExecute = true });
        }
        catch (Exception ex)
        {
            SetStatus($"打开{label}目录失败: {ex.Message}", isError: true);
        }
    }

    private void SetStatus(string message, bool isError)
    {
        StatusMessage = message;
        StatusIsError = isError;
    }

    private static string FormatPendingConfirm(SceneSwitch.Domain.Contracts.IConfirmationPrompt prompt)
    {
        var name = prompt.GetType().Name;
        return $"安全确认当前实现: {name}（置顶 Mica 确认窗口，显示期间动态注册 confirm_pending 热键，超时自动回滚）";
    }
}
