using System.Globalization;
using SceneSwitch.Application.Hotkeys;

namespace SceneSwitch.Desktop.Services;

/// <summary>
/// Pure validation helpers shared by the scene editor and settings page. Reuses
/// <see cref="HotkeyParser"/> for hotkey parsing and enforces the <c>volume_percent</c> 0..100 range.
/// </summary>
public static class SceneConfigValidation
{
    /// <summary>
    /// Parses the textual volume editor value: blank or <c>null</c> means "leave volume unchanged";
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

    /// <summary>Returns an error message when <paramref name="volumePercent"/> is non-null and outside 0..100.</summary>
    public static string? ValidateVolumePercentValue(int? volumePercent)
    {
        if (volumePercent is { } value && (value < 0 || value > 100))
        {
            return $"目标音量（volume_percent）{value} 超出允许范围 0..100。";
        }

        return null;
    }

    /// <summary>
    /// Validates the three configured hotkeys: the two switch hotkeys must parse and be distinct
    /// through <see cref="HotkeyParser.TryValidateDistinct(string?, string?)"/>, and confirm_pending
    /// must parse and not collide with either switch hotkey.
    /// </summary>
    public static HotkeyValidationResult ValidateHotkeys(string? switchBedroom, string? switchLivingroom, string? confirmPending)
    {
        var distinct = HotkeyParser.TryValidateDistinct(switchBedroom, switchLivingroom, out var bedroom, out var livingroom);
        if (!distinct.IsValid)
        {
            return HotkeyValidationResult.Invalid(LocalizeHotkeyError(distinct.Error));
        }

        var confirm = HotkeyParser.Parse(confirmPending);
        if (!confirm.Success || confirm.Binding is null)
        {
            return HotkeyValidationResult.Invalid($"confirm_pending 热键无效: {confirm.Error}");
        }

        if (bedroom is not null && IsSameBinding(confirm.Binding, bedroom))
        {
            return HotkeyValidationResult.Invalid(
                $"confirm_pending 与 switch_bedroom 使用了相同热键 '{bedroom.Normalized}'。");
        }

        if (livingroom is not null && IsSameBinding(confirm.Binding, livingroom))
        {
            return HotkeyValidationResult.Invalid(
                $"confirm_pending 与 switch_livingroom 使用了相同热键 '{livingroom.Normalized}'。");
        }

        return HotkeyValidationResult.Valid;
    }

    private static bool IsSameBinding(HotkeyBinding left, HotkeyBinding right) =>
        left.Modifiers == right.Modifiers && left.VirtualKey == right.VirtualKey;

    /// <summary>Rewrites a raw hotkey validation error into a Simplified Chinese message keeping machine tokens.</summary>
    private static string LocalizeHotkeyError(string? error)
    {
        if (string.IsNullOrWhiteSpace(error))
        {
            return "热键校验失败。";
        }

        var text = error.Replace(
            "resolve to the same hotkey",
            "使用了相同热键（resolve to the same hotkey）",
            StringComparison.OrdinalIgnoreCase);
        text = text.Replace(
            "switch_bedroom and switch_livingroom",
            "switch_bedroom 与 switch_livingroom",
            StringComparison.OrdinalIgnoreCase);
        text = text.Replace("Hotkey", "热键", StringComparison.OrdinalIgnoreCase);
        return text;
    }
}
