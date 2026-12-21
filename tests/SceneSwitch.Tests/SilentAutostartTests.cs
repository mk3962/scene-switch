using System.Reflection;
using System.Text;
using SceneSwitch.Desktop.Services;
using SceneSwitch.Desktop.ViewModels;
using SceneSwitch.Infrastructure.Logging;
using SceneSwitch.Infrastructure.Startup;

namespace SceneSwitch.Tests;

public sealed class SilentAutostartTests
{
    private sealed class FakeAutostartService : IAutostartService
    {
        private string? _command;

        public int EnableCalls { get; private set; }

        public int DisableCalls { get; private set; }

        public string? LastExecutablePath { get; private set; }

        public string? LastArguments { get; private set; }

        public bool IsEnabled() => !string.IsNullOrWhiteSpace(_command);

        public string? GetCommand() => _command;

        public void Enable(string executablePath, string? arguments = null)
        {
            EnableCalls++;
            LastExecutablePath = executablePath;
            LastArguments = arguments;
            _command = BuildCommandLine(executablePath, arguments);
        }

        public void Disable()
        {
            DisableCalls++;
            _command = null;
        }

        public string BuildCommandLine(string executablePath, string? arguments = null)
        {
            var trimmed = executablePath.Trim().Trim('"');
            return string.IsNullOrWhiteSpace(arguments) ? $"\"{trimmed}\"" : $"\"{trimmed}\" {arguments.Trim()}";
        }

        public void Seed(string? command) => _command = command;
    }

    // --- AutostartCommandInspector ---

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    public void Inspector_BlankCommand_IsDisabledAndHealthy(string? command)
    {
        var result = AutostartCommandInspector.Inspect(command, @"C:\Apps\SceneSwitch.exe");

        Assert.False(result.IsEnabled);
        Assert.False(result.HasMinimizedFlag);
        Assert.False(result.MatchesCurrentExecutable);
        Assert.Null(result.RegisteredExecutablePath);
        Assert.False(result.NeedsRepair);
    }

    [Fact]
    public void Inspector_UnquotedPathWithoutArgs_NeedsRepair()
    {
        var result = AutostartCommandInspector.Inspect(@"C:\Apps\SceneSwitch.exe", @"C:\Apps\SceneSwitch.exe");

        Assert.True(result.IsEnabled);
        Assert.False(result.HasMinimizedFlag);
        Assert.True(result.MatchesCurrentExecutable);
        Assert.Equal(@"C:\Apps\SceneSwitch.exe", result.RegisteredExecutablePath);
        Assert.True(result.NeedsRepair);
    }

    [Fact]
    public void Inspector_QuotedPathWithSpaces_IsParsedAsOneToken()
    {
        var result = AutostartCommandInspector.Inspect(
            "\"C:\\Program Files\\SceneSwitch\\SceneSwitch.Desktop.exe\" --minimized",
            @"c:\program files\sceneswitch\sceneswitch.desktop.exe");

        Assert.Equal(@"C:\Program Files\SceneSwitch\SceneSwitch.Desktop.exe", result.RegisteredExecutablePath);
        Assert.True(result.HasMinimizedFlag);
        Assert.True(result.MatchesCurrentExecutable);
        Assert.False(result.NeedsRepair);
    }

    [Fact]
    public void Inspector_MinimizedFlag_IsCaseInsensitive()
    {
        var result = AutostartCommandInspector.Inspect("\"C:\\Apps\\SceneSwitch.exe\" --MINIMIZED", @"C:\Apps\SceneSwitch.exe");

        Assert.True(result.HasMinimizedFlag);
        Assert.False(result.NeedsRepair);
    }

    [Fact]
    public void Inspector_PseudoPrefixFlag_IsNotRecognized()
    {
        var result = AutostartCommandInspector.Inspect("\"C:\\Apps\\SceneSwitch.exe\" --minimized-foo", @"C:\Apps\SceneSwitch.exe");

        Assert.False(result.HasMinimizedFlag);
        Assert.True(result.NeedsRepair);
    }

    [Fact]
    public void Inspector_MultipleArgsWithMinimized_IsHealthy()
    {
        var result = AutostartCommandInspector.Inspect("\"C:\\Apps\\SceneSwitch.exe\" --profile livingroom --minimized", @"C:\Apps\SceneSwitch.exe");

        Assert.True(result.HasMinimizedFlag);
        Assert.True(result.MatchesCurrentExecutable);
        Assert.False(result.NeedsRepair);
    }

    [Fact]
    public void Inspector_DifferentExecutable_NeedsRepair()
    {
        var result = AutostartCommandInspector.Inspect("\"C:\\Old\\SceneSwitch.exe\" --minimized", @"C:\New\SceneSwitch.exe");

        Assert.True(result.HasMinimizedFlag);
        Assert.False(result.MatchesCurrentExecutable);
        Assert.Equal(@"C:\Old\SceneSwitch.exe", result.RegisteredExecutablePath);
        Assert.True(result.NeedsRepair);
    }

    [Fact]
    public void Inspector_BlankCurrentPath_DoesNotFlagPathMismatch()
    {
        var result = AutostartCommandInspector.Inspect("\"C:\\Anything\\SceneSwitch.exe\" --minimized", "  ");

        Assert.True(result.MatchesCurrentExecutable);
        Assert.False(result.NeedsRepair);
    }

    [Fact]
    public void SilentLaunchArgument_Constant_IsMinimized()
    {
        Assert.Equal("--minimized", WindowsRegistryAutostartService.SilentLaunchArgument);
    }

    // --- DesktopStartupLogger ---

    [Fact]
    public void Logger_ResolveLogPath_UsesTransitionDirectory()
    {
        var path = DesktopStartupLogger.ResolveLogPath(@"C:\Temp\custom\transitions.jsonl");

        Assert.Equal(Path.Combine(@"C:\Temp\custom", DesktopStartupLogger.FileName), path);
        Assert.NotEqual("transitions.jsonl", Path.GetFileName(path));
    }

    [Fact]
    public void Logger_ResolveLogPath_BlankFallsBackToDefaultDirectory()
    {
        var expected = Path.Combine(Path.GetDirectoryName(JsonlTransitionLogger.DefaultLogPath)!, DesktopStartupLogger.FileName);

        Assert.Equal(expected, DesktopStartupLogger.ResolveLogPath(null));
        Assert.Equal(expected, DesktopStartupLogger.ResolveLogPath("   "));
    }

    [Fact]
    public void Logger_ContainsMinimizedFlag_IgnoresOtherInvalidArgs()
    {
        Assert.True(DesktopStartupLogger.ContainsMinimizedFlag(["--minimized", "--bogus"]));
        Assert.True(DesktopStartupLogger.ContainsMinimizedFlag(["--bogus", "--MINIMIZED"]));
        Assert.False(DesktopStartupLogger.ContainsMinimizedFlag(["--minimized-foo"]));
        Assert.False(DesktopStartupLogger.ContainsMinimizedFlag(null));
    }

    [Theory]
    [InlineData(new[] { "--log-file", @"C:\Temp\custom\transitions.jsonl" }, @"C:\Temp\custom\transitions.jsonl")]
    [InlineData(new[] { "--minimized", "--log-file", @"C:\x\t.jsonl", "--bogus" }, @"C:\x\t.jsonl")]
    public void Logger_TryExtractLogFileArg_ReturnsValue(string[] args, string expected)
    {
        Assert.Equal(expected, DesktopStartupLogger.TryExtractLogFileArg(args));
    }

    [Fact]
    public void Logger_TryExtractLogFileArg_MissingOrPlaceholder_ReturnsNull()
    {
        Assert.Null(DesktopStartupLogger.TryExtractLogFileArg(["--log-file"]));
        Assert.Null(DesktopStartupLogger.TryExtractLogFileArg(["--log-file", "--minimized"]));
        Assert.Null(DesktopStartupLogger.TryExtractLogFileArg(["--minimized"]));
        Assert.Null(DesktopStartupLogger.TryExtractLogFileArg(null));
    }

    [Fact]
    public void Logger_Write_AppendsUtf8IsoTimestampAndException()
    {
        var tempRoot = Path.Combine(Path.GetTempPath(), "scene-switch-silent-tests", Guid.NewGuid().ToString("N"));
        var logPath = Path.Combine(tempRoot, "logs", "desktop-startup.log");
        try
        {
            var logger = new DesktopStartupLogger(logPath);
            logger.Write("INFO", "静默启动完成");
            logger.Write("ERROR", "启动失败", new InvalidOperationException("boom"));

            Assert.True(File.Exists(logPath));
            var bytes = File.ReadAllBytes(logPath);
            Assert.False(bytes.Length >= 3 && bytes[0] == 0xEF && bytes[1] == 0xBB && bytes[2] == 0xBF);
            var lines = File.ReadAllLines(logPath, Encoding.UTF8);
            Assert.True(lines.Length >= 3);
            Assert.Matches(@"^\d{4}-\d{2}-\d{2}T\d{2}:\d{2}:\d{2}\.\d{3}[+-]\d{2}:\d{2} \[INFO\] 静默启动完成$", lines[0]);
            Assert.Contains("[ERROR] 启动失败", lines[1]);
            Assert.Contains("InvalidOperationException", lines[2]);
            Assert.Contains("boom", lines[2]);
        }
        finally
        {
            TryDeleteDirectory(tempRoot);
        }
    }

    [Fact]
    public void Logger_Write_UnwritablePath_DoesNotThrow()
    {
        var tempRoot = Path.Combine(Path.GetTempPath(), "scene-switch-silent-tests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(tempRoot);
        var blockingFile = Path.Combine(tempRoot, "not-a-directory");
        File.WriteAllText(blockingFile, "x");
        try
        {
            var logPath = Path.Combine(blockingFile, "desktop-startup.log");
            var logger = new DesktopStartupLogger(logPath);

            var exception = Record.Exception(() => logger.Write("ERROR", "无法写入", new IOException("disk")));

            Assert.Null(exception);
        }
        finally
        {
            TryDeleteDirectory(tempRoot);
        }
    }

    // --- SettingsViewModel ---

    private static (SettingsViewModel Vm, FakeAutostartService Fake, string TempRoot) CreateViewModel(
        string? registeredCommand,
        string currentExePath)
    {
        var tempRoot = Path.Combine(Path.GetTempPath(), "scene-switch-silent-tests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(tempRoot);
        var options = new DesktopLaunchOptions
        {
            ConfigPath = Path.Combine(tempRoot, "scenes.json"),
            LogFilePath = Path.Combine(tempRoot, "logs", "transitions.jsonl"),
        };
        var services = new DesktopAppServices(options);
        var fake = new FakeAutostartService();
        fake.Seed(registeredCommand);
        typeof(DesktopAppServices)
            .GetField("<AutostartService>k__BackingField", BindingFlags.Instance | BindingFlags.NonPublic)!
            .SetValue(services, fake);
        var main = new MainViewModel(services);
        var vm = new SettingsViewModel(main, services, () => currentExePath);
        return (vm, fake, tempRoot);
    }

    [Fact]
    public void ViewModel_ToggleEnable_WhenNotMinimized_WritesMinimizedFlag()
    {
        var (vm, fake, tempRoot) = CreateViewModel(null, @"C:\Apps\SceneSwitch.exe");
        try
        {
            Assert.False(vm.IsBusy);
            vm.RefreshAutostartState();
            Assert.False(vm.AutostartEnabled);
            Assert.False(vm.AutostartNeedsRepair);

            vm.ToggleAutostartCommand.Execute(null);

            Assert.Equal(1, fake.EnableCalls);
            Assert.Equal(@"C:\Apps\SceneSwitch.exe", fake.LastExecutablePath);
            Assert.Equal("--minimized", fake.LastArguments);
            Assert.Equal("\"C:\\Apps\\SceneSwitch.exe\" --minimized", fake.GetCommand());
            Assert.True(vm.AutostartEnabled);
            Assert.False(vm.AutostartNeedsRepair);
            Assert.Contains("当前已启用静默自启", vm.AutostartStatusMessage);
        }
        finally
        {
            TryDeleteDirectory(tempRoot);
        }
    }

    [Fact]
    public void ViewModel_LegacyEntryWithoutMinimized_NeedsRepair()
    {
        var (vm, _, tempRoot) = CreateViewModel("\"C:\\Apps\\SceneSwitch.exe\"", @"C:\Apps\SceneSwitch.exe");
        try
        {
            vm.RefreshAutostartState();

            Assert.True(vm.AutostartEnabled);
            Assert.True(vm.AutostartNeedsRepair);
            Assert.True(vm.RepairAutostartCommand.CanExecute(null));
            Assert.Contains("缺少 --minimized 参数", vm.AutostartStatusMessage);
            Assert.Contains("修复为静默自启", vm.AutostartStatusMessage);
        }
        finally
        {
            TryDeleteDirectory(tempRoot);
        }
    }

    [Fact]
    public void ViewModel_PathMismatch_NeedsRepair()
    {
        var (vm, _, tempRoot) = CreateViewModel("\"C:\\Old\\SceneSwitch.exe\" --minimized", @"C:\Apps\SceneSwitch.exe");
        try
        {
            vm.RefreshAutostartState();

            Assert.True(vm.AutostartEnabled);
            Assert.True(vm.AutostartNeedsRepair);
            Assert.Contains("路径与当前程序不一致", vm.AutostartStatusMessage);
        }
        finally
        {
            TryDeleteDirectory(tempRoot);
        }
    }

    [Fact]
    public void ViewModel_Repair_WritesMinimizedFlagAndClearsRepair()
    {
        var (vm, fake, tempRoot) = CreateViewModel("\"C:\\Old\\SceneSwitch.exe\"", @"C:\Apps\SceneSwitch.exe");
        try
        {
            vm.RefreshAutostartState();
            Assert.True(vm.AutostartNeedsRepair);

            vm.RepairAutostartCommand.Execute(null);

            Assert.Equal(1, fake.EnableCalls);
            Assert.Equal(@"C:\Apps\SceneSwitch.exe", fake.LastExecutablePath);
            Assert.Equal("--minimized", fake.LastArguments);
            Assert.Equal("\"C:\\Apps\\SceneSwitch.exe\" --minimized", fake.GetCommand());
            Assert.False(vm.AutostartNeedsRepair);
            Assert.False(vm.RepairAutostartCommand.CanExecute(null));
            Assert.Contains("当前已启用静默自启", vm.AutostartStatusMessage);
        }
        finally
        {
            TryDeleteDirectory(tempRoot);
        }
    }

    private static void TryDeleteDirectory(string path)
    {
        try
        {
            if (Directory.Exists(path))
            {
                Directory.Delete(path, recursive: true);
            }
        }
        catch (IOException)
        {
        }
        catch (UnauthorizedAccessException)
        {
        }
    }
}