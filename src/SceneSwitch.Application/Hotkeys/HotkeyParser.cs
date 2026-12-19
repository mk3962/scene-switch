using System.Globalization;

namespace SceneSwitch.Application.Hotkeys;

/// <summary>Parsed Win32 global hotkey: modifier flags (including MOD_NOREPEAT), virtual key, and canonical text.</summary>
public sealed record HotkeyBinding(uint Modifiers, uint VirtualKey, string Normalized);

/// <summary>Result of parsing a configured hotkey string.</summary>
public sealed record HotkeyParseResult(bool Success, HotkeyBinding? Binding, string? Error)
{
    public static HotkeyParseResult Ok(HotkeyBinding binding) => new(true, binding, null);

    public static HotkeyParseResult Fail(string error) => new(false, null, error);
}

/// <summary>Result of checking that two configured scene-switch hotkeys do not collide.</summary>
public sealed record HotkeyValidationResult(bool IsValid, string? Error)
{
    public static HotkeyValidationResult Valid => new(true, null);

    public static HotkeyValidationResult Invalid(string error) => new(false, error);
}

/// <summary>
/// Pure, testable parser for configuration hotkey strings such as <c>Ctrl+Alt+1</c> or
/// <c>Win+Shift+F9</c>. Produces Win32 <c>RegisterHotKey</c> modifier flags and virtual-key codes.
/// </summary>
public static class HotkeyParser
{
    /// <summary>Win32 MOD_ALT flag.</summary>
    public const uint ModAlt = 0x0001;

    /// <summary>Win32 MOD_CONTROL flag.</summary>
    public const uint ModControl = 0x0002;

    /// <summary>Win32 MOD_SHIFT flag.</summary>
    public const uint ModShift = 0x0004;

    /// <summary>Win32 MOD_WIN flag.</summary>
    public const uint ModWin = 0x0008;

    /// <summary>Win32 MOD_NOREPEAT flag: suppresses auto-repeat WM_HOTKEY messages while a key is held.</summary>
    public const uint ModNoRepeat = 0x4000;

    private static readonly Dictionary<string, uint> ModifierNames = new(StringComparer.OrdinalIgnoreCase)
    {
        ["CTRL"] = ModControl,
        ["CONTROL"] = ModControl,
        ["ALT"] = ModAlt,
        ["SHIFT"] = ModShift,
        ["WIN"] = ModWin,
        ["WINDOWS"] = ModWin,
    };

    private static readonly Dictionary<string, uint> VirtualKeyNames = BuildVirtualKeyNames();

    /// <summary>Parses a configured hotkey string into a <see cref="HotkeyBinding"/>.</summary>
    public static HotkeyParseResult Parse(string? text)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            return HotkeyParseResult.Fail("Hotkey string is empty.");
        }

        var rawParts = text.Split('+');
        var parts = new string[rawParts.Length];
        for (var i = 0; i < rawParts.Length; i++)
        {
            parts[i] = rawParts[i].Trim();
            if (parts[i].Length == 0)
            {
                return HotkeyParseResult.Fail($"Hotkey '{text}' contains an empty token.");
            }
        }

        if (parts.Length < 2)
        {
            return HotkeyParseResult.Fail($"Hotkey '{text}' is missing a modifier key (for example Ctrl, Alt, Shift, or Win).");
        }

        uint modifiers = 0;
        var modifierTokens = new List<string>(parts.Length - 1);
        for (var i = 0; i < parts.Length - 1; i++)
        {
            var token = parts[i];
            if (!ModifierNames.TryGetValue(token, out var flag))
            {
                if (VirtualKeyNames.ContainsKey(token))
                {
                    return HotkeyParseResult.Fail($"Hotkey '{text}' has key '{token}' before the final position; the primary key must be last.");
                }

                return HotkeyParseResult.Fail($"Hotkey '{text}' has unknown modifier key '{token}'.");
            }

            if ((modifiers & flag) != 0)
            {
                return HotkeyParseResult.Fail($"Hotkey '{text}' repeats modifier key '{token}'.");
            }

            modifiers |= flag;
            modifierTokens.Add(CanonicalModifierName(flag));
        }

        if (modifiers == 0)
        {
            return HotkeyParseResult.Fail($"Hotkey '{text}' is missing a modifier key.");
        }

        var keyToken = parts[^1];
        if (ModifierNames.ContainsKey(keyToken))
        {
            return HotkeyParseResult.Fail($"Hotkey '{text}' has no primary key after modifier '{keyToken}'.");
        }

        if (!VirtualKeyNames.TryGetValue(keyToken, out var virtualKey))
        {
            return HotkeyParseResult.Fail($"Hotkey '{text}' has unknown primary key '{keyToken}'.");
        }

        var normalized = string.Join("+", modifierTokens) + "+" + CanonicalKeyName(virtualKey);
        return HotkeyParseResult.Ok(new HotkeyBinding(modifiers | ModNoRepeat, virtualKey, normalized));
    }

    /// <summary>Convenience wrapper returning true when <paramref name="text"/> parses successfully.</summary>
    public static bool TryParse(string? text, out HotkeyBinding? binding)
    {
        var result = Parse(text);
        binding = result.Binding;
        return result.Success;
    }

    /// <summary>Convenience wrapper returning true and exposing the failure reason when parsing fails.</summary>
    public static bool TryParse(string? text, out HotkeyBinding? binding, out string? error)
    {
        var result = Parse(text);
        binding = result.Binding;
        error = result.Error;
        return result.Success;
    }

    /// <summary>Validates that the two scene-switch hotkeys parse and resolve to different key combinations.</summary>
    public static HotkeyValidationResult TryValidateDistinct(string? switchBedroom, string? switchLivingroom) =>
        TryValidateDistinct(switchBedroom, switchLivingroom, out _, out _);

    /// <summary>Validates scene-switch hotkeys supplied as a <see cref="SceneSwitch.Domain.Models.HotkeyBindings"/> record.</summary>
    public static HotkeyValidationResult TryValidateDistinct(
        SceneSwitch.Domain.Models.HotkeyBindings bindings,
        out HotkeyBinding? bedroomBinding,
        out HotkeyBinding? livingroomBinding)
    {
        ArgumentNullException.ThrowIfNull(bindings);
        return TryValidateDistinct(bindings.SwitchBedroom, bindings.SwitchLivingroom, out bedroomBinding, out livingroomBinding);
    }

    /// <summary>
    /// Parses both scene-switch hotkeys and verifies they are valid and do not collide.
    /// </summary>
    public static HotkeyValidationResult TryValidateDistinct(
        string? switchBedroom,
        string? switchLivingroom,
        out HotkeyBinding? bedroomBinding,
        out HotkeyBinding? livingroomBinding)
    {
        bedroomBinding = null;
        livingroomBinding = null;

        var bedroom = Parse(switchBedroom);
        if (!bedroom.Success || bedroom.Binding is null)
        {
            return HotkeyValidationResult.Invalid($"switch_bedroom: {bedroom.Error}");
        }

        var livingroom = Parse(switchLivingroom);
        if (!livingroom.Success || livingroom.Binding is null)
        {
            return HotkeyValidationResult.Invalid($"switch_livingroom: {livingroom.Error}");
        }

        bedroomBinding = bedroom.Binding;
        livingroomBinding = livingroom.Binding;

        if (bedroomBinding.Modifiers == livingroomBinding.Modifiers &&
            bedroomBinding.VirtualKey == livingroomBinding.VirtualKey)
        {
            return HotkeyValidationResult.Invalid(
                $"switch_bedroom and switch_livingroom resolve to the same hotkey '{bedroomBinding.Normalized}'.");
        }

        return HotkeyValidationResult.Valid;
    }

    /// <summary>
    /// Returns a human-readable status line for a configured hotkey, suitable for tests and tray menus.
    /// </summary>
    public static string GetHotkeyStatus(string? label, string? text)
    {
        var displayLabel = string.IsNullOrWhiteSpace(label) ? "(unlabeled)" : label;
        var result = Parse(text);
        if (result.Success && result.Binding is not null)
        {
            return $"{displayLabel}: {result.Binding.Normalized} (modifiers=0x{result.Binding.Modifiers:X4}, vk=0x{result.Binding.VirtualKey:X2})";
        }

        return $"{displayLabel}: invalid ({result.Error})";
    }

    /// <summary>Returns a human-readable status line for a hotkey string without a separate label.</summary>
    public static string GetHotkeyStatus(string? text)
    {
        var result = Parse(text);
        return result.Success && result.Binding is not null
            ? result.Binding.Normalized
            : $"invalid ({result.Error})";
    }

    private static string CanonicalModifierName(uint flag) => flag switch
    {
        ModControl => "Ctrl",
        ModAlt => "Alt",
        ModShift => "Shift",
        ModWin => "Win",
        _ => throw new ArgumentOutOfRangeException(nameof(flag), flag, "Unsupported modifier flag."),
    };

    private static string CanonicalKeyName(uint virtualKey)
    {
        if (virtualKey is >= '0' and <= '9')
        {
            return ((char)virtualKey).ToString(CultureInfo.InvariantCulture);
        }

        if (virtualKey is >= 'A' and <= 'Z')
        {
            return ((char)virtualKey).ToString(CultureInfo.InvariantCulture);
        }

        if (virtualKey is >= 0x70 and <= 0x7B)
        {
            return "F" + ((int)(virtualKey - 0x70) + 1).ToString(CultureInfo.InvariantCulture);
        }

        return virtualKey switch
        {
            0x0D => "Enter",
            0x20 => "Space",
            0x1B => "Esc",
            _ => "0x" + virtualKey.ToString("X2", CultureInfo.InvariantCulture),
        };
    }

    private static Dictionary<string, uint> BuildVirtualKeyNames()
    {
        var map = new Dictionary<string, uint>(StringComparer.OrdinalIgnoreCase);
        for (var digit = 0; digit <= 9; digit++)
        {
            var ch = (char)('0' + digit);
            map[ch.ToString()] = (uint)ch;
        }

        for (var letter = 'A'; letter <= 'Z'; letter++)
        {
            map[letter.ToString()] = (uint)letter;
        }

        for (var f = 1; f <= 12; f++)
        {
            map["F" + f.ToString(CultureInfo.InvariantCulture)] = (uint)(0x70 + f - 1);
        }

        map["ENTER"] = 0x0D;
        map["RETURN"] = 0x0D;
        map["SPACE"] = 0x20;
        map["ESCAPE"] = 0x1B;
        map["ESC"] = 0x1B;
        return map;
    }
}
