using System.Reflection;
using System.Text.RegularExpressions;
using SceneSwitch.Application.Hotkeys;
using SceneSwitch.Desktop.Interop;
using SceneSwitch.Desktop.Services;
using SceneSwitch.Domain.Models;
using SceneSwitch.Infrastructure.Audio;
using SceneSwitch.Infrastructure.Display;

namespace SceneSwitch.Tests;

public sealed class DesktopLogicTests
{
    [Fact]
    public void Parse_NoArgs_ReturnsDefaults()
    {
        var result = DesktopLaunchOptionsParser.Parse([]);

        Assert.True(result.Success);
        Assert.NotNull(result.Options);
        Assert.Null(result.Options!.ConfigPath);
        Assert.Null(result.Options.LogFilePath);
        Assert.False(result.Options.Minimized);
    }

    [Fact]
    public void Parse_AllSupportedOptions_AreCaptured()
    {
        var result = DesktopLaunchOptionsParser.Parse([
            "--config", @"C:\temp\scenes.json",
            "--log-file", @"C:\temp\logs\transitions.jsonl",
            "--minimized",
        ]);

        Assert.True(result.Success);
        Assert.NotNull(result.Options);
        Assert.Equal(@"C:\temp\scenes.json", result.Options!.ConfigPath);
        Assert.Equal(@"C:\temp\logs\transitions.jsonl", result.Options.LogFilePath);
        Assert.True(result.Options.Minimized);
    }

    [Theory]
    [InlineData("--config")]
    [InlineData("--log-file")]
    public void Parse_MissingOptionValue_ReturnsReadableError(string option)
    {
        var result = DesktopLaunchOptionsParser.Parse([option]);

        Assert.False(result.Success);
        Assert.Null(result.Options);
        Assert.NotNull(result.Error);
        Assert.Contains(option, result.Error!, StringComparison.Ordinal);
    }

    [Fact]
    public void Parse_OptionFollowedByAnotherOption_ReturnsMissingValueError()
    {
        var result = DesktopLaunchOptionsParser.Parse(["--config", "--minimized"]);

        Assert.False(result.Success);
        Assert.NotNull(result.Error);
        Assert.Contains("--config", result.Error!, StringComparison.Ordinal);
    }

    [Fact]
    public void Parse_UnknownOption_ReturnsReadableError()
    {
        var result = DesktopLaunchOptionsParser.Parse(["--bogus"]);

        Assert.False(result.Success);
        Assert.Null(result.Options);
        Assert.NotNull(result.Error);
        Assert.Contains("--bogus", result.Error!, StringComparison.Ordinal);
    }

    [Fact]
    public async Task CopyExampleAsync_CopiesTemplateAndCreatesParentDirectory()
    {
        var tempRoot = Path.Combine(Path.GetTempPath(), "scene-switch-desktop-tests", Guid.NewGuid().ToString("N"));
        try
        {
            var examplePath = Path.Combine(tempRoot, "source", "scenes.example.json");
            Directory.CreateDirectory(Path.GetDirectoryName(examplePath)!);
            await File.WriteAllTextAsync(examplePath, "{\"schema_version\":1}");
            var targetPath = Path.Combine(tempRoot, "nested", "config", "scenes.json");

            var result = await DesktopConfigBootstrap.CopyExampleAsync(examplePath, targetPath);

            Assert.True(result.Copied);
            Assert.Equal(Path.GetFullPath(targetPath), result.TargetPath);
            Assert.True(File.Exists(targetPath));
            Assert.Equal("{\"schema_version\":1}", await File.ReadAllTextAsync(targetPath));
        }
        finally
        {
            if (Directory.Exists(tempRoot))
            {
                Directory.Delete(tempRoot, recursive: true);
            }
        }
    }

    [Fact]
    public async Task CopyExampleAsync_RefusesToOverwriteExistingFile()
    {
        var tempRoot = Path.Combine(Path.GetTempPath(), "scene-switch-desktop-tests", Guid.NewGuid().ToString("N"));
        try
        {
            Directory.CreateDirectory(tempRoot);
            var examplePath = Path.Combine(tempRoot, "scenes.example.json");
            await File.WriteAllTextAsync(examplePath, "{ example }");
            var targetPath = Path.Combine(tempRoot, "scenes.json");
            await File.WriteAllTextAsync(targetPath, "{ existing }");

            var result = await DesktopConfigBootstrap.CopyExampleAsync(examplePath, targetPath);

            Assert.False(result.Copied);
            Assert.Contains("拒绝覆盖", result.Message, StringComparison.Ordinal);
            Assert.Equal("{ existing }", await File.ReadAllTextAsync(targetPath));
        }
        finally
        {
            if (Directory.Exists(tempRoot))
            {
                Directory.Delete(tempRoot, recursive: true);
            }
        }
    }

    [Fact]
    public async Task CopyExampleAsync_MissingExample_ReportsNotFound()
    {
        var tempRoot = Path.Combine(Path.GetTempPath(), "scene-switch-desktop-tests", Guid.NewGuid().ToString("N"));
        try
        {
            Directory.CreateDirectory(tempRoot);
            var targetPath = Path.Combine(tempRoot, "scenes.json");

            var result = await DesktopConfigBootstrap.CopyExampleAsync(Path.Combine(tempRoot, "missing.json"), targetPath);

            Assert.False(result.Copied);
            Assert.False(File.Exists(targetPath));
        }
        finally
        {
            if (Directory.Exists(tempRoot))
            {
                Directory.Delete(tempRoot, recursive: true);
            }
        }
    }

    [Fact]
    public void DwmBackdropHelper_ConstantsMatchWin11Contract()
    {
        Assert.Equal(20, DwmBackdropHelper.DWMWA_USE_IMMERSIVE_DARK_MODE);
        Assert.Equal(38, DwmBackdropHelper.DWMWA_SYSTEMBACKDROP_TYPE);
        Assert.Equal(2, DwmBackdropHelper.DWMSBT_MAINWINDOW);
    }

    [Theory]
    [InlineData("null", true, null)]
    [InlineData("", true, null)]
    [InlineData("   ", true, null)]
    [InlineData("NULL", true, null)]
    [InlineData("0", true, 0)]
    [InlineData("100", true, 100)]
    [InlineData("50", true, 50)]
    public void TryParseVolumePercent_ValidInputs_ReturnExpectedValue(string text, bool expectedOk, int? expectedValue)
    {
        var ok = SceneConfigValidation.TryParseVolumePercent(text, out var value, out var error);

        Assert.Equal(expectedOk, ok);
        Assert.Equal(expectedValue, value);
        Assert.Null(error);
    }

    [Theory]
    [InlineData("-1")]
    [InlineData("101")]
    [InlineData("50.5")]
    [InlineData("loud")]
    public void TryParseVolumePercent_OutOfRangeOrInvalid_ReturnsReadableError(string text)
    {
        var ok = SceneConfigValidation.TryParseVolumePercent(text, out var value, out var error);

        Assert.False(ok);
        Assert.Null(value);
        Assert.False(string.IsNullOrWhiteSpace(error));
        Assert.Contains("0..100", error!, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(-1, true)]
    [InlineData(0, false)]
    [InlineData(100, false)]
    [InlineData(101, true)]
    [InlineData(-5, true)]
    public void ValidateVolumePercentValue_EnforcesZeroToHundredBounds(int volume, bool expectError)
    {
        var error = SceneConfigValidation.ValidateVolumePercentValue(volume);

        Assert.Equal(expectError, error is not null);
    }

    [Fact]
    public void ValidateVolumePercentValue_NullMeansUnchangedAndIsValid()
    {
        Assert.Null(SceneConfigValidation.ValidateVolumePercentValue(null));
    }

    [Fact]
    public void ValidateHotkeys_DistinctValidBindings_AreAccepted()
    {
        var result = SceneConfigValidation.ValidateHotkeys("Ctrl+Alt+1", "Ctrl+Alt+2", "Ctrl+Alt+Enter");

        Assert.True(result.IsValid);
        Assert.Null(result.Error);
    }

    [Fact]
    public void ValidateHotkeys_DuplicateSwitchHotkeys_AreRejected()
    {
        var result = SceneConfigValidation.ValidateHotkeys("Ctrl+Alt+1", "ctrl + alt + 1", "Ctrl+Alt+Enter");

        Assert.False(result.IsValid);
        Assert.Contains("相同热键", result.Error!, StringComparison.Ordinal);
    }

    [Fact]
    public void ValidateHotkeys_InvalidSwitchHotkey_IsRejected()
    {
        var result = SceneConfigValidation.ValidateHotkeys("Ctrl+Alt+Foo", "Ctrl+Alt+2", "Ctrl+Alt+Enter");

        Assert.False(result.IsValid);
        Assert.Contains("switch_bedroom", result.Error!, StringComparison.Ordinal);
    }

    [Fact]
    public void ValidateHotkeys_ConfirmPendingCollision_IsRejected()
    {
        var result = SceneConfigValidation.ValidateHotkeys("Ctrl+Alt+1", "Ctrl+Alt+2", "Ctrl+Alt+1");

        Assert.False(result.IsValid);
        Assert.Contains("confirm_pending", result.Error!, StringComparison.Ordinal);
    }

    [Fact]
    public void ValidateHotkeys_InvalidConfirmPending_IsRejected()
    {
        var result = SceneConfigValidation.ValidateHotkeys("Ctrl+Alt+1", "Ctrl+Alt+2", "bogus");

        Assert.False(result.IsValid);
        Assert.Contains("confirm_pending", result.Error!, StringComparison.Ordinal);
    }

    [Fact]
    public void HotkeyParserSharedFromApplication_ValidatesExampleHotkeys()
    {
        var distinct = HotkeyParser.TryValidateDistinct("Ctrl+Alt+1", "Ctrl+Alt+2");

        Assert.True(distinct.IsValid);
    }

    [Fact]
    public void DesktopAssembly_DoesNotReferenceCliAssembly()
    {
        var desktopAssembly = typeof(DesktopLaunchOptions).Assembly;
        var referencedNames = desktopAssembly.GetReferencedAssemblies().Select(a => a.Name).ToArray();

        Assert.DoesNotContain(referencedNames, name => string.Equals(name, "SceneSwitch.Cli", StringComparison.OrdinalIgnoreCase));
        var loader = Assembly.Load(desktopAssembly.GetName());
        Assert.NotNull(loader);
    }

    [Fact]
    public void BuildSceneDraft_FromSnapshot_CapturesDisplaysAndAudioReadOnly()
    {
        var monitor = new DisplayMonitorInfo(
            @"\\?\DISPLAY#CMT2705#7&00000000&0&UID512#{e6f07b5f-ee97-4a90-b076-33f57bf4eaa7}",
            "CMT2705",
            "GM27-CQS",
            @"\\.\DISPLAY1",
            1,
            0,
            1,
            2,
            10,
            true,
            true,
            2560,
            1440,
            170,
            0,
            0,
            0,
            150,
            150,
            0,
            0,
            0,
            "Generic PnP Monitor");
        var endpoint = new AudioEndpointInfo("{0.0.0.00000000}.{abc}", "扬声器", "High Definition Audio Device");
        var snapshot = new DesktopHardwareSnapshot(
            [monitor],
            [monitor],
            [endpoint],
            new AudioDefaultEndpoints(endpoint.Id, endpoint.Id, endpoint.Id),
            "扬声器",
            42,
            true,
            false,
            [],
            DateTimeOffset.Now);

        var draft = DesktopSnapshotService.BuildSceneDraft("captured-scene", "采集场景", snapshot);

        Assert.Equal("captured-scene", draft.Id);
        Assert.Equal("采集场景", draft.DisplayName);
        Assert.Single(draft.Displays);
        Assert.True(draft.Displays[0].Primary);
        Assert.Equal(2560, draft.Displays[0].Width);
        Assert.Equal(170, draft.Displays[0].RefreshHz);
        Assert.Equal("CMT2705", draft.Displays[0].Match.EdidKey);
        Assert.Equal(endpoint.Id, draft.Audio.Match.Id);
        Assert.Null(draft.Audio.VolumePercent);
        Assert.Equal(SteamBigPictureMode.Keep, draft.Steam.BigPicture);
    }

    [Fact]
    public void FormatTitleAndDetail_IncludesOutcomeAndWarnings()
    {
        var report = new TransitionReport(
            "abc123456789",
            "bedroom-office",
            SceneSwitch.Domain.Contracts.TransitionOutcome.CommittedWithWarnings,
            [new ActionExecutionRecord("audio", SceneSwitch.Domain.Contracts.ActionPhase.PreConfirm, 20, "degraded", "timeout")],
            ["audio: degraded"],
            []);

        var title = DesktopReportFormatter.FormatTitle(report, dryRun: false);
        var detail = DesktopReportFormatter.FormatDetail(report, 120, DesktopReportFormatter.IsErrorOutcome(report.Outcome));

        Assert.Contains("bedroom-office", title, StringComparison.Ordinal);
        Assert.Contains("已完成（含告警）", title, StringComparison.Ordinal);
        Assert.DoesNotContain("CommittedWithWarnings", title, StringComparison.Ordinal);
        Assert.Contains("audio: degraded", detail, StringComparison.Ordinal);
        Assert.False(DesktopReportFormatter.IsErrorOutcome(report.Outcome));
        Assert.True(DesktopReportFormatter.IsErrorOutcome(SceneSwitch.Domain.Contracts.TransitionOutcome.RolledBackTimeout));
    }

    [Fact]
    public void DesktopXaml_RunTextBindings_AllSpecifyModeOneWay()
    {
        var desktopDir = Path.Combine(FindRepositoryRoot(), "src", "SceneSwitch.Desktop");
        var xamlFiles = Directory.GetFiles(desktopDir, "*.xaml", SearchOption.AllDirectories);
        Assert.NotEmpty(xamlFiles);

        var runTagRegex = new Regex("<Run\\b[^>]*>", RegexOptions.Compiled);
        var bindingRegex = new Regex("\\{Binding\\s+([^}\"]*)\\}", RegexOptions.Compiled);
        var checkedBindings = 0;

        foreach (var file in xamlFiles)
        {
            var text = File.ReadAllText(file);
            foreach (Match tag in runTagRegex.Matches(text))
            {
                foreach (Match binding in bindingRegex.Matches(tag.Value))
                {
                    checkedBindings++;
                    Assert.True(
                        Regex.IsMatch(binding.Groups[1].Value, @"\bMode\s*=\s*OneWay\b"),
                        $"{Path.GetFileName(file)}: Run binding '{tag.Value}' must specify Mode=OneWay because Run.Text binds two-way by default.");
                }
            }
        }

        Assert.True(checkedBindings >= 6, $"Expected at least 6 Run Text bindings to verify, found {checkedBindings}.");
    }

    [Fact]
    public void DesktopXaml_TwoWayDefaultBindings_TargetWritablePropertiesOrOneWay()
    {
        var desktopDir = Path.Combine(FindRepositoryRoot(), "src", "SceneSwitch.Desktop");
        var xamlFiles = Directory.GetFiles(desktopDir, "*.xaml", SearchOption.AllDirectories);
        var writableProperties = typeof(DesktopLaunchOptions).Assembly
            .GetTypes()
            .SelectMany(type => type.GetProperties(BindingFlags.Public | BindingFlags.Instance))
            .Where(property => property.GetMethod is { IsPublic: true } && property.SetMethod is { IsPublic: true })
            .Select(property => property.Name)
            .ToHashSet(StringComparer.Ordinal);
        var elementRegex = new Regex(
            "<(?<element>TextBox|CheckBox|Slider|ComboBox|ToggleButton|PasswordBox|DataGrid|ListBox|DataGridTextColumn|DataGridCheckBoxColumn|DataGridComboBoxColumn)\\b(?<attrs>[^>]*)>",
            RegexOptions.Compiled);
        var bindingAttributeRegex = new Regex(
            "(?<attr>Text|IsChecked|Value|SelectedItem|SelectedValue|SelectedIndex|Binding)\\s*=\\s*\"\\{Binding\\s+(?<expr>[^}]*)\\}\"",
            RegexOptions.Compiled);
        var checkedBindings = 0;

        foreach (var file in xamlFiles)
        {
            var text = File.ReadAllText(file);
            foreach (Match element in elementRegex.Matches(text))
            {
                var elementName = element.Groups["element"].Value;
                foreach (Match attribute in bindingAttributeRegex.Matches(element.Groups["attrs"].Value))
                {
                    var expression = attribute.Groups["expr"].Value;
                    if (expression.Contains("RelativeSource", StringComparison.Ordinal) ||
                        expression.Contains("TemplatedParent", StringComparison.Ordinal) ||
                        expression.Contains("Source=", StringComparison.Ordinal))
                    {
                        continue;
                    }

                    var propertyName = expression.Split(',')[0].Trim();
                    if (propertyName.StartsWith("Path=", StringComparison.Ordinal))
                    {
                        propertyName = propertyName["Path=".Length..].Trim();
                    }

                    if (propertyName.Length == 0)
                    {
                        continue;
                    }

                    checkedBindings++;
                    var isOneWay = Regex.IsMatch(expression, @"\bMode\s*=\s*(OneWay|OneTime)\b");
                    if (isOneWay)
                    {
                        continue;
                    }

                    Assert.True(
                        writableProperties.Contains(propertyName),
                        $"{Path.GetFileName(file)}: {elementName}.{attribute.Groups["attr"].Value} binds '{propertyName}' with a two-way default but no public setter exists; add Mode=OneWay.");
                }
            }
        }

        Assert.True(checkedBindings > 0, "Expected to audit at least one two-way-default binding in Desktop XAML.");
    }

    [Fact]
    public void MainWindow_ConstructedWithoutShowing_DoesNotThrowOnReadOnlyRunBinding()
    {
        Exception? captured = null;
        var thread = new Thread(() =>
        {
            try
            {
                var options = DesktopLaunchOptionsParser.Parse([]);
                Assert.True(options.Success);
                var services = new DesktopAppServices(options.Options!);
                var viewModel = new SceneSwitch.Desktop.ViewModels.MainViewModel(services);
                var window = new SceneSwitch.Desktop.MainWindow(viewModel);
                Assert.NotNull(window);
            }
            catch (Exception ex)
            {
                captured = ex;
            }
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        Assert.True(thread.Join(TimeSpan.FromSeconds(10)), "STA thread did not complete within 10 seconds.");

        Assert.Null(captured);
    }

    private static string FindRepositoryRoot()
    {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        while (directory is not null)
        {
            if (File.Exists(Path.Combine(directory.FullName, "scene-switch.sln")))
            {
                return directory.FullName;
            }

            directory = directory.Parent;
        }

        throw new InvalidOperationException("Could not locate scene-switch.sln above the test output directory.");
    }
}
