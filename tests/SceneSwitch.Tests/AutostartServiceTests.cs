using SceneSwitch.Infrastructure.Startup;

namespace SceneSwitch.Tests;

public sealed class AutostartServiceTests
{
    private sealed class FakeAutostartRegistryStore : IAutostartRegistryStore
    {
        private readonly Dictionary<string, string> _values = new(StringComparer.Ordinal);

        public int GetCalls { get; private set; }

        public int SetCalls { get; private set; }

        public int DeleteCalls { get; private set; }

        public IReadOnlyDictionary<string, string> Values => _values;

        public string? GetValue(string valueName)
        {
            GetCalls++;
            return _values.TryGetValue(valueName, out var value) ? value : null;
        }

        public void SetValue(string valueName, string commandLine)
        {
            SetCalls++;
            _values[valueName] = commandLine;
        }

        public void DeleteValue(string valueName)
        {
            DeleteCalls++;
            _values.Remove(valueName);
        }
    }

    private readonly FakeAutostartRegistryStore _store = new();

    private WindowsRegistryAutostartService CreateService(string valueName = WindowsRegistryAutostartService.DefaultValueName) =>
        new(_store, valueName);

    [Fact]
    public void Constants_MatchWindowsRunKeyContract()
    {
        Assert.Equal(@"Software\Microsoft\Windows\CurrentVersion\Run", WindowsRegistryAutostartService.RunKeyPath);
        Assert.Equal("SceneSwitch", WindowsRegistryAutostartService.DefaultValueName);
    }

    [Fact]
    public void Constructor_WithFakeStore_DoesNotTouchStore()
    {
        _ = new WindowsRegistryAutostartService(_store, WindowsRegistryAutostartService.DefaultValueName);

        Assert.Equal(0, _store.GetCalls);
        Assert.Equal(0, _store.SetCalls);
        Assert.Equal(0, _store.DeleteCalls);
        Assert.Empty(_store.Values);
    }

    [Fact]
    public void DefaultConstructor_DoesNotThrowOrTouchRegistry()
    {
        var service = new WindowsRegistryAutostartService();

        Assert.NotNull(service);
        var store = new HkcuAutostartRegistryStore();
        Assert.NotNull(store);
    }

    [Fact]
    public void InitiallyDisabled_IsEnabledFalseAndGetCommandNull()
    {
        var service = CreateService();

        Assert.False(service.IsEnabled());
        Assert.Null(service.GetCommand());
    }

    [Fact]
    public void Enable_ExecutablePathWithSpaces_QuotesPath()
    {
        var service = CreateService();
        const string exePath = @"C:\Program Files\SceneSwitch\SceneSwitch.Desktop.exe";

        service.Enable(exePath);

        Assert.True(service.IsEnabled());
        Assert.Equal($"\"{exePath}\"", service.GetCommand());
        Assert.Equal($"\"{exePath}\"", _store.Values[WindowsRegistryAutostartService.DefaultValueName]);
    }

    [Fact]
    public void Enable_WithMinimizedArgument_AppendsArgumentAfterQuotedPath()
    {
        var service = CreateService();
        const string exePath = @"C:\Program Files\SceneSwitch\SceneSwitch.Desktop.exe";

        service.Enable(exePath, "--minimized");

        Assert.Equal($"\"{exePath}\" --minimized", service.GetCommand());
    }

    [Fact]
    public void Enable_WithoutArgument_DoesNotAppendTrailingSpace()
    {
        var service = CreateService();
        const string exePath = @"C:\Apps\SceneSwitch.exe";

        service.Enable(exePath, null);

        Assert.Equal($"\"{exePath}\"", service.GetCommand());
        Assert.False(service.GetCommand()!.EndsWith(' '));
    }

    [Fact]
    public void Enable_WithBlankArgument_IgnoresArgument()
    {
        var service = CreateService();
        const string exePath = @"C:\Apps\SceneSwitch.exe";

        service.Enable(exePath, "   ");

        Assert.Equal($"\"{exePath}\"", service.GetCommand());
    }

    [Fact]
    public void Enable_WithSurroundingQuotesInPath_StripsThenRequotesOnce()
    {
        var service = CreateService();
        const string rawPath = "\"C:\\Program Files\\SceneSwitch\\SceneSwitch.Desktop.exe\"";
        const string expected = "\"C:\\Program Files\\SceneSwitch\\SceneSwitch.Desktop.exe\"";

        service.Enable(rawPath);

        Assert.Equal(expected, service.GetCommand());
    }

    [Fact]
    public void Enable_TrimsArguments()
    {
        var service = CreateService();
        const string exePath = @"C:\Apps\SceneSwitch.exe";

        service.Enable(exePath, "  --minimized --profile livingroom  ");

        Assert.Equal($"\"{exePath}\" --minimized --profile livingroom", service.GetCommand());
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("\"\"")]
    [InlineData(" \" \" ")]
    public void Enable_WhenExecutablePathIsBlank_ThrowsArgumentException(string blankPath)
    {
        var service = CreateService();

        Assert.Throws<ArgumentException>(() => service.Enable(blankPath));
        Assert.False(service.IsEnabled());
        Assert.Empty(_store.Values);
        Assert.Equal(0, _store.SetCalls);
    }

    [Fact]
    public void BuildCommandLine_ReturnsQuotedExecutableAndTrimmedArguments()
    {
        var service = CreateService();

        Assert.Equal("\"C:\\My Apps\\app.exe\"", service.BuildCommandLine(@"C:\My Apps\app.exe"));
        Assert.Equal("\"C:\\My Apps\\app.exe\" --minimized", service.BuildCommandLine(@"C:\My Apps\app.exe", " --minimized "));
    }

    [Fact]
    public void Disable_ClearsValueAndIsIdempotent()
    {
        var service = CreateService();
        service.Enable(@"C:\Apps\SceneSwitch.exe", "--minimized");

        service.Disable();
        Assert.False(service.IsEnabled());
        Assert.Null(service.GetCommand());
        Assert.Empty(_store.Values);

        var exception = Record.Exception(() => service.Disable());

        Assert.Null(exception);
        Assert.Equal(2, _store.DeleteCalls);
        Assert.False(service.IsEnabled());
    }

    [Fact]
    public void Enable_UsesInjectedValueName()
    {
        var service = CreateService("CustomSceneSwitch");

        service.Enable(@"C:\Apps\SceneSwitch.exe");

        Assert.Equal("\"C:\\Apps\\SceneSwitch.exe\"", _store.Values["CustomSceneSwitch"]);
        Assert.DoesNotContain(WindowsRegistryAutostartService.DefaultValueName, _store.Values.Keys);
        Assert.Equal("\"C:\\Apps\\SceneSwitch.exe\"", service.GetCommand());
    }

    [Fact]
    public void Enable_OverwritesExistingValue()
    {
        var service = CreateService();
        service.Enable(@"C:\Old\SceneSwitch.exe");

        service.Enable(@"C:\New\SceneSwitch.exe", "--minimized");

        Assert.Equal("\"C:\\New\\SceneSwitch.exe\" --minimized", service.GetCommand());
        Assert.Single(_store.Values);
        Assert.Equal(2, _store.SetCalls);
    }

    [Fact]
    public void GetCommand_WhenStoreReturnsWhitespace_IsEnabledFalse()
    {
        _store.SetValue(WindowsRegistryAutostartService.DefaultValueName, "   ");
        var service = CreateService();

        Assert.False(service.IsEnabled());
        Assert.Null(service.GetCommand());
    }
}
