using System.Globalization;
using SceneSwitch.Application.Hotkeys;
using SceneSwitch.Domain.Models;

namespace SceneSwitch.Application.Scenes;

/// <summary>Textual draft representation of a single display target row.</summary>
public sealed record DisplayTargetDraft(
    string? EdidKey,
    string? FriendlyName,
    string? MonitorPath,
    bool Primary,
    string? WidthText,
    string? HeightText,
    string? RefreshHzText,
    string? PosXText,
    string? PosYText,
    string? RotationDegText,
    string? DpiPercentText);

/// <summary>Textual draft representation of a full scene edited in memory.</summary>
public sealed record SceneDraftInput(
    string SceneId,
    string? DisplayName,
    bool RequireConfirm,
    string? ConfirmTimeoutText,
    AudioMatchCriteria? AudioCriteria,
    bool SetCommunicationsRole,
    bool VolumeIsNull,
    string? VolumeText,
    string? SteamMode,
    IReadOnlyList<DisplayTargetDraft> Displays,
    string? ScriptPath,
    string? ScriptArgs,
    string? ScriptTimeoutText);

/// <summary>Result wrapper for pure draft validation and conversion.</summary>
public sealed record SceneValidationResult<T>(bool IsValid, T? Value, string? Error)
{
    public static SceneValidationResult<T> Ok(T value) => new(true, value, null);

    public static SceneValidationResult<T> Fail(string error) => new(false, default, error);
}

/// <summary>
/// Pure in-process validation and domain conversion module for scene editor drafts
/// and complete scene configuration files. Zero UI or hardware dependencies.
/// </summary>
public static class SceneDraftValidator
{
    /// <summary>
    /// Parses the textual volume editor value: blank or <c>null</c> means leave volume unchanged;
    /// otherwise an integer inside 0..100 is required.
    /// </summary>
    public static bool TryParseVolumePercent(string? text, out int? value, out string? error)
    {
        value = null;
        error = null;

        if (string.IsNullOrWhiteSpace(text))
        {
            return true;
        }

        var trimmed = text.Trim();
        if (string.Equals(trimmed, "null", StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        if (!int.TryParse(trimmed, NumberStyles.Integer, CultureInfo.InvariantCulture, out var parsed))
        {
            error = $"目标音量 '{text}' 必须是 0..100 之间的整数，或填写 'null'（不改音量）。";
            return false;
        }

        if (parsed is < 0 or > 100)
        {
            error = $"目标音量（volume_percent）{parsed} 超出允许范围 0..100。";
            return false;
        }

        value = parsed;
        return true;
    }

    /// <summary>Returns a readable error when <paramref name="volumePercent"/> is non-null and outside 0..100.</summary>
    public static string? ValidateVolumePercentValue(int? volumePercent) =>
        volumePercent is { } value && (value < 0 || value > 100)
            ? $"目标音量（volume_percent）{value} 超出允许范围 0..100。"
            : null;

    /// <summary>Converts a textual display row draft into a <see cref="DisplayTarget"/>.</summary>
    public static SceneValidationResult<DisplayTarget> TryBuildDisplayTarget(DisplayTargetDraft draft)
    {
        ArgumentNullException.ThrowIfNull(draft);

        if (!int.TryParse(draft.WidthText, NumberStyles.Integer, CultureInfo.InvariantCulture, out var width) || width <= 0 ||
            !int.TryParse(draft.HeightText, NumberStyles.Integer, CultureInfo.InvariantCulture, out var height) || height <= 0 ||
            !int.TryParse(draft.RefreshHzText, NumberStyles.Integer, CultureInfo.InvariantCulture, out var refresh) || refresh <= 0 ||
            !int.TryParse(draft.PosXText, NumberStyles.Integer, CultureInfo.InvariantCulture, out var posX) ||
            !int.TryParse(draft.PosYText, NumberStyles.Integer, CultureInfo.InvariantCulture, out var posY) ||
            !int.TryParse(draft.RotationDegText, NumberStyles.Integer, CultureInfo.InvariantCulture, out var rotation) ||
            !int.TryParse(draft.DpiPercentText, NumberStyles.Integer, CultureInfo.InvariantCulture, out var dpi) || dpi <= 0)
        {
            return SceneValidationResult<DisplayTarget>.Fail(
                $"显示器 '{draft.FriendlyName}' 的数值字段无效（宽/高/刷新率/坐标/旋转/DPI 必须为有效数字）。");
        }

        var edid = SceneDraftMapper.NullIfBlank(draft.EdidKey);
        var friendly = SceneDraftMapper.NullIfBlank(draft.FriendlyName);
        var path = SceneDraftMapper.NullIfBlank(draft.MonitorPath);
        if (edid is null && friendly is null && path is null)
        {
            return SceneValidationResult<DisplayTarget>.Fail(
                "显示器目标至少需要一个匹配字段（EDID、名称或设备路径）。");
        }

        return SceneValidationResult<DisplayTarget>.Ok(new DisplayTarget(
            new DisplayMatchCriteria(edid, friendly, path),
            draft.Primary,
            width,
            height,
            refresh,
            posX,
            posY,
            rotation,
            dpi));
    }

    /// <summary>Validates and builds an optional <see cref="ScriptPolicy"/> (blank path means none; timeout 1..3600).</summary>
    public static SceneValidationResult<ScriptPolicy?> TryBuildScriptPolicy(
        string? scriptPath,
        string? scriptArgs,
        string? scriptTimeoutText)
    {
        var path = SceneDraftMapper.NullIfBlank(scriptPath);
        if (path is null)
        {
            return SceneValidationResult<ScriptPolicy?>.Ok(null);
        }

        var timeoutText = scriptTimeoutText?.Trim() ?? string.Empty;
        if (timeoutText.Length == 0)
        {
            timeoutText = ScriptPolicy.DefaultTimeoutSecs.ToString(CultureInfo.InvariantCulture);
        }

        if (!int.TryParse(timeoutText, NumberStyles.Integer, CultureInfo.InvariantCulture, out var timeoutSecs))
        {
            return SceneValidationResult<ScriptPolicy?>.Fail("脚本超时时间必须是 1..3600 之间的整数（秒）。");
        }

        if (timeoutSecs is < 1 or > 3600)
        {
            return SceneValidationResult<ScriptPolicy?>.Fail($"脚本超时时间 {timeoutSecs} 不在允许范围 1..3600 秒内。");
        }

        return SceneValidationResult<ScriptPolicy?>.Ok(
            new ScriptPolicy(path, SceneDraftMapper.NullIfBlank(scriptArgs), timeoutSecs));
    }

    /// <summary>Validates and converts a <see cref="SceneDraftInput"/> into a domain <see cref="SceneDefinition"/>.</summary>
    public static SceneValidationResult<SceneDefinition> TryBuildScene(SceneDraftInput input)
    {
        ArgumentNullException.ThrowIfNull(input);

        if (string.IsNullOrWhiteSpace(input.DisplayName))
        {
            return SceneValidationResult<SceneDefinition>.Fail(
                $"场景 '{input.SceneId}' 的显示名称（display_name）不能为空。");
        }

        int? confirmTimeout = null;
        if (!string.IsNullOrWhiteSpace(input.ConfirmTimeoutText))
        {
            if (!int.TryParse(input.ConfirmTimeoutText.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var parsed) || parsed <= 0)
            {
                return SceneValidationResult<SceneDefinition>.Fail(
                    "确认超时时间（confirm_timeout_secs）必须是正整数，或留空以使用默认值。");
            }

            confirmTimeout = parsed;
        }

        if (input.AudioCriteria is null)
        {
            return SceneValidationResult<SceneDefinition>.Fail("请选择声音设备。");
        }

        int? volumePercent;
        if (input.VolumeIsNull)
        {
            volumePercent = null;
        }
        else if (!TryParseVolumePercent(input.VolumeText, out volumePercent, out var volumeError) || volumePercent is null)
        {
            return SceneValidationResult<SceneDefinition>.Fail(
                volumeError ?? "目标音量必须是 0..100 的整数，或选择「不改音量」。");
        }

        var volumeValueError = ValidateVolumePercentValue(volumePercent);
        if (volumeValueError is not null)
        {
            return SceneValidationResult<SceneDefinition>.Fail(volumeValueError);
        }

        var displays = new List<DisplayTarget>(input.Displays.Count);
        foreach (var displayDraft in input.Displays)
        {
            var displayResult = TryBuildDisplayTarget(displayDraft);
            if (!displayResult.IsValid || displayResult.Value is null)
            {
                return SceneValidationResult<SceneDefinition>.Fail(displayResult.Error ?? "显示器目标无效。");
            }

            displays.Add(displayResult.Value);
        }

        var scriptResult = TryBuildScriptPolicy(input.ScriptPath, input.ScriptArgs, input.ScriptTimeoutText);
        if (!scriptResult.IsValid)
        {
            return SceneValidationResult<SceneDefinition>.Fail(scriptResult.Error ?? "自定义脚本配置无效。");
        }

        var audio = new AudioTarget(input.AudioCriteria, input.SetCommunicationsRole, volumePercent);
        var steam = new SteamPolicy(SceneDraftMapper.ParseSteamMode(input.SteamMode));

        return SceneValidationResult<SceneDefinition>.Ok(new SceneDefinition(
            input.SceneId,
            input.DisplayName.Trim(),
            input.RequireConfirm,
            confirmTimeout,
            displays,
            audio,
            steam,
            scriptResult.Value));
    }

    /// <summary>Validates all scenes and global hotkey bindings before persisting to disk.</summary>
    public static string? ValidateConfig(SceneConfigFile config, Func<string?, string?, string?, HotkeyValidationResult>? hotkeyValidator = null)
    {
        ArgumentNullException.ThrowIfNull(config);

        var hotkeyResult = hotkeyValidator is not null
            ? hotkeyValidator(config.Hotkeys.SwitchBedroom, config.Hotkeys.SwitchLivingroom, config.Hotkeys.ConfirmPending)
            : ValidateHotkeysDefault(config.Hotkeys.SwitchBedroom, config.Hotkeys.SwitchLivingroom, config.Hotkeys.ConfirmPending);
        if (!hotkeyResult.IsValid)
        {
            return hotkeyResult.Error;
        }

        foreach (var (sceneId, scene) in config.Scenes)
        {
            if (string.IsNullOrWhiteSpace(scene.DisplayName))
            {
                return $"场景 '{sceneId}' 缺少必填的显示名称（display_name）。";
            }

            if (scene.Audio?.Match is null ||
                (string.IsNullOrWhiteSpace(scene.Audio.Match.Id) && string.IsNullOrWhiteSpace(scene.Audio.Match.FriendlyNameCore)))
            {
                return $"场景 '{sceneId}' 缺少必填的音频匹配条件（audio.match）。";
            }

            var volumeError = ValidateVolumePercentValue(scene.Audio.VolumePercent);
            if (volumeError is not null)
            {
                return $"场景 '{sceneId}': {volumeError}";
            }

            if (scene.Script is not null)
            {
                if (string.IsNullOrWhiteSpace(scene.Script.Path))
                {
                    return $"场景 '{sceneId}' 的自定义脚本路径不能为空。";
                }

                if (scene.Script.TimeoutSecs is < 1 or > 3600)
                {
                    return $"场景 '{sceneId}' 的自定义脚本超时时间必须在 1..3600 秒之间。";
                }
            }

            foreach (var display in scene.Displays)
            {
                if (display.Match is null ||
                    (string.IsNullOrWhiteSpace(display.Match.EdidKey) &&
                     string.IsNullOrWhiteSpace(display.Match.FriendlyName) &&
                     string.IsNullOrWhiteSpace(display.Match.MonitorPath)))
                {
                    return $"场景 '{sceneId}' 存在缺少匹配条件的显示器目标。";
                }
            }
        }

        return null;
    }

    private static HotkeyValidationResult ValidateHotkeysDefault(
        string? switchBedroom,
        string? switchLivingroom,
        string? confirmPending)
    {
        var distinct = HotkeyParser.TryValidateDistinct(switchBedroom, switchLivingroom, out var bedroom, out var livingroom);
        if (!distinct.IsValid)
        {
            return distinct;
        }

        var confirm = HotkeyParser.Parse(confirmPending);
        if (!confirm.Success || confirm.Binding is null)
        {
            return HotkeyValidationResult.Invalid($"confirm_pending 热键无效: {confirm.Error}");
        }

        if (bedroom is not null && bedroom.Modifiers == confirm.Binding.Modifiers && bedroom.VirtualKey == confirm.Binding.VirtualKey)
        {
            return HotkeyValidationResult.Invalid(
                $"confirm_pending 与 switch_bedroom 使用了相同热键 '{bedroom.Normalized}'。");
        }

        if (livingroom is not null && livingroom.Modifiers == confirm.Binding.Modifiers && livingroom.VirtualKey == confirm.Binding.VirtualKey)
        {
            return HotkeyValidationResult.Invalid(
                $"confirm_pending 与 switch_livingroom 使用了相同热键 '{livingroom.Normalized}'。");
        }

        return HotkeyValidationResult.Valid;
    }
}
