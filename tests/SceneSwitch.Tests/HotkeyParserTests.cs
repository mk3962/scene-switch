using SceneSwitch.Application.Hotkeys;

namespace SceneSwitch.Tests;

public sealed class HotkeyParserTests
{
    private const uint ModAlt = 0x0001;
    private const uint ModControl = 0x0002;
    private const uint ModShift = 0x0004;
    private const uint ModWin = 0x0008;
    private const uint ModNoRepeat = 0x4000;

    [Fact]
    public void Parse_CtrlAlt1_ReturnsExpectedModifiersAndVirtualKey()
    {
        var result = HotkeyParser.Parse("Ctrl+Alt+1");

        Assert.True(result.Success, result.Error);
        var binding = Assert.IsType<HotkeyBinding>(result.Binding);
        Assert.Equal(ModControl | ModAlt | ModNoRepeat, binding.Modifiers);
        Assert.Equal((uint)'1', binding.VirtualKey);
        Assert.Equal("Ctrl+Alt+1", binding.Normalized);
    }

    [Fact]
    public void Parse_CtrlAlt2_ReturnsExpectedModifiersAndVirtualKey()
    {
        var result = HotkeyParser.Parse("Ctrl+Alt+2");

        Assert.True(result.Success, result.Error);
        var binding = Assert.IsType<HotkeyBinding>(result.Binding);
        Assert.Equal(ModControl | ModAlt | ModNoRepeat, binding.Modifiers);
        Assert.Equal((uint)'2', binding.VirtualKey);
        Assert.Equal("Ctrl+Alt+2", binding.Normalized);
    }

    [Fact]
    public void Parse_CtrlAltEnter_ReturnsEnterVirtualKeyWithNoRepeat()
    {
        var result = HotkeyParser.Parse("Ctrl+Alt+Enter");

        Assert.True(result.Success, result.Error);
        var binding = Assert.IsType<HotkeyBinding>(result.Binding);
        Assert.Equal(ModControl | ModAlt | ModNoRepeat, binding.Modifiers);
        Assert.Equal(0x0Du, binding.VirtualKey);
        Assert.True((binding.Modifiers & ModNoRepeat) != 0);
        Assert.Equal("Ctrl+Alt+Enter", binding.Normalized);
    }

    [Fact]
    public void Parse_WinShiftF9_ReturnsFunctionKeyVirtualKey()
    {
        var result = HotkeyParser.Parse("Win+Shift+F9");

        Assert.True(result.Success, result.Error);
        var binding = Assert.IsType<HotkeyBinding>(result.Binding);
        Assert.Equal(ModWin | ModShift | ModNoRepeat, binding.Modifiers);
        Assert.Equal(0x78u, binding.VirtualKey);
        Assert.Equal("Win+Shift+F9", binding.Normalized);
    }

    [Fact]
    public void Parse_LowercaseWithSpaces_IsCaseAndWhitespaceInsensitive()
    {
        var result = HotkeyParser.Parse("ctrl + alt + a");

        Assert.True(result.Success, result.Error);
        var binding = Assert.IsType<HotkeyBinding>(result.Binding);
        Assert.Equal(ModControl | ModAlt | ModNoRepeat, binding.Modifiers);
        Assert.Equal((uint)'A', binding.VirtualKey);
        Assert.Equal("Ctrl+Alt+A", binding.Normalized);
    }

    [Theory]
    [InlineData("Ctrl+Alt+Space", 0x20u, "Ctrl+Alt+Space")]
    [InlineData("Ctrl+Alt+Esc", 0x1Bu, "Ctrl+Alt+Esc")]
    [InlineData("Ctrl+Alt+Escape", 0x1Bu, "Ctrl+Alt+Esc")]
    [InlineData("Ctrl+Shift+Return", 0x0Du, "Ctrl+Shift+Enter")]
    [InlineData("Control + Alt + 0", (uint)'0', "Ctrl+Alt+0")]
    public void Parse_AliasKeys_ReturnExpectedVirtualKey(string input, uint expectedVirtualKey, string expectedNormalized)
    {
        var result = HotkeyParser.Parse(input);

        Assert.True(result.Success, result.Error);
        var binding = Assert.IsType<HotkeyBinding>(result.Binding);
        Assert.Equal(expectedVirtualKey, binding.VirtualKey);
        Assert.Equal(expectedNormalized, binding.Normalized);
        Assert.True((binding.Modifiers & ModNoRepeat) != 0);
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData(null)]
    public void Parse_EmptyOrWhitespace_FailsWithReason(string? input)
    {
        var result = HotkeyParser.Parse(input);

        Assert.False(result.Success);
        Assert.Null(result.Binding);
        Assert.False(string.IsNullOrWhiteSpace(result.Error));
        Assert.Contains("empty", result.Error, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void Parse_WithoutModifier_FailsWithReason()
    {
        var result = HotkeyParser.Parse("1");

        Assert.False(result.Success);
        Assert.Null(result.Binding);
        Assert.NotNull(result.Error);
        Assert.Contains("missing a modifier", result.Error, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void Parse_UnknownModifier_FailsWithReason()
    {
        var result = HotkeyParser.Parse("Meta+1");

        Assert.False(result.Success);
        Assert.Null(result.Binding);
        Assert.NotNull(result.Error);
        Assert.Contains("unknown modifier", result.Error, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void Parse_UnknownPrimaryKey_FailsWithReason()
    {
        var result = HotkeyParser.Parse("Ctrl+Alt+Foo");

        Assert.False(result.Success);
        Assert.Null(result.Binding);
        Assert.NotNull(result.Error);
        Assert.Contains("unknown primary key", result.Error, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void TryValidateDistinct_DuplicateHotkeys_AreRejected()
    {
        var result = HotkeyParser.TryValidateDistinct(
            "Ctrl+Alt+1",
            "ctrl + alt + 1",
            out var bedroom,
            out var livingroom);

        Assert.False(result.IsValid);
        Assert.NotNull(result.Error);
        Assert.Contains("same hotkey", result.Error, StringComparison.OrdinalIgnoreCase);
        Assert.NotNull(bedroom);
        Assert.NotNull(livingroom);
    }

    [Fact]
    public void TryValidateDistinct_DistinctHotkeys_AreAccepted()
    {
        var result = HotkeyParser.TryValidateDistinct(
            "Ctrl+Alt+1",
            "Ctrl+Alt+2",
            out var bedroom,
            out var livingroom);

        Assert.True(result.IsValid, result.Error);
        Assert.Null(result.Error);
        Assert.NotNull(bedroom);
        Assert.NotNull(livingroom);
        Assert.Equal(bedroom.Modifiers, livingroom.Modifiers);
        Assert.NotEqual(bedroom.VirtualKey, livingroom.VirtualKey);
    }

    [Fact]
    public void TryValidateDistinct_InvalidHotkey_IsRejectedWithFieldName()
    {
        var result = HotkeyParser.TryValidateDistinct("Ctrl+Alt+1", "not-a-hotkey", out var bedroom, out var livingroom);

        Assert.False(result.IsValid);
        Assert.Null(bedroom);
        Assert.Null(livingroom);
        Assert.NotNull(result.Error);
        Assert.Contains("switch_livingroom", result.Error, StringComparison.Ordinal);
    }

    [Fact]
    public void GetHotkeyStatus_ReportsNormalizedBindingAndRejectsInvalid()
    {
        var valid = HotkeyParser.GetHotkeyStatus("switch_bedroom", "ctrl + alt + 1");
        var invalid = HotkeyParser.GetHotkeyStatus("switch_livingroom", "Ctrl+Alt+Foo");

        Assert.Contains("Ctrl+Alt+1", valid, StringComparison.Ordinal);
        Assert.Contains("invalid", invalid, StringComparison.OrdinalIgnoreCase);
    }
}
