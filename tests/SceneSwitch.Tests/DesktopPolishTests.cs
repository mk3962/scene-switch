using System.Text.RegularExpressions;
using SceneSwitch.Desktop.Services;
using SceneSwitch.Desktop.ViewModels;
using SceneSwitch.Domain.Contracts;
using SceneSwitch.Domain.Models;
using SceneSwitch.Infrastructure.Audio;
using SceneSwitch.Infrastructure.Display;
using SceneSwitch.Infrastructure.Script;

namespace SceneSwitch.Tests;

/// <summary>
/// Slice 2.8 polish tests: Simplified Chinese label coverage, minimal two-item audio editor with
/// offline-preserved endpoints, available-display candidate filtering, custom script editor
/// round-trips/validation, and the default runner action registry including the script action.
/// All tests are headless and never touch real hardware, registry writes, or scripts.
/// </summary>
public sealed class DesktopPolishTests
{
    [Fact]
    public void ChineseLabels_CoverEveryTransitionOutcome_WithoutEnglishResidue()
    {
        var values = Enum.GetValues<TransitionOutcome>();
        Assert.NotEmpty(values);
        foreach (var outcome in values)
        {
            var label = DesktopChineseLabels.FormatOutcome(outcome);
            Assert.False(string.IsNullOrWhiteSpace(label));
            Assert.NotEqual(outcome.ToString(), label);
            Assert.Matches("[\u4e00-\u9fff]", label);
            Assert.DoesNotContain(outcome.ToString(), label, StringComparison.Ordinal);
            Assert.Equal(label, DesktopChineseLabels.FormatOutcomeName(outcome.ToString()));
        }
    }

    [Fact]
    public void ChineseLabels_CoverEverySteamMode_WithoutEnglishResidue()
    {
        var values = Enum.GetValues<SteamBigPictureMode>();
        Assert.NotEmpty(values);
        foreach (var mode in values)
        {
            var label = DesktopChineseLabels.FormatSteamMode(mode);
            Assert.False(string.IsNullOrWhiteSpace(label));
            Assert.NotEqual(mode.ToString(), label);
            Assert.Matches("[\u4e00-\u9fff]", label);
            Assert.DoesNotContain(mode.ToString(), label, StringComparison.OrdinalIgnoreCase);
        }
    }

    [Fact]
    public void ChineseLabels_CoverActionPhasesAndKnownActionIds()
    {
        Assert.Equal("确认前", DesktopChineseLabels.FormatPhase(ActionPhase.PreConfirm));
        Assert.Equal("确认后", DesktopChineseLabels.FormatPhase(ActionPhase.PostConfirm));
        Assert.Equal("显示", DesktopChineseLabels.FormatActionId("display"));
        Assert.Equal("音频", DesktopChineseLabels.FormatActionId("audio"));
        Assert.Equal("Steam", DesktopChineseLabels.FormatActionId("steam"));
        Assert.Equal("自定义脚本", DesktopChineseLabels.FormatActionId("script"));
        Assert.Equal("安全确认", DesktopChineseLabels.FormatActionId("confirm"));
        Assert.Equal("unknown-action", DesktopChineseLabels.FormatActionId("unknown-action"));
    }

    [Fact]
    public void BuildAudioDeviceOptions_ListsActiveEndpoints_AndPreservesOfflineConfiguredDevice()
    {
        var speaker = new AudioEndpointInfo("{0.0.0.00000000}.{speaker}", "扬声器 (High Definition Audio Device)", "High Definition Audio Device");
        var criteria = new AudioMatchCriteria(
            "{0.0.0.00000000}.{mitv}",
            "Mi TV",
            "AMD High Definition Audio Device");

        var options = DesktopSelectionOptions.BuildAudioDeviceOptions([speaker], criteria);

        Assert.Equal(2, options.Count);
        Assert.False(options[0].IsOfflinePreserved);
        Assert.Equal("扬声器 (High Definition Audio Device)", options[0].DisplayText);
        Assert.Equal("{0.0.0.00000000}.{speaker}", options[0].Id);
        var preserved = options[1];
        Assert.True(preserved.IsOfflinePreserved);
        Assert.Contains(DesktopSelectionOptions.OfflinePreservedSuffix, preserved.DisplayText, StringComparison.Ordinal);
        Assert.Contains("当前离线 / 原配置", preserved.DisplayText, StringComparison.Ordinal);
        Assert.Equal(criteria.Id, preserved.Id);
        Assert.Equal(criteria.FriendlyNameCore, preserved.FriendlyNameCore);
        Assert.Equal(criteria.AdapterName, preserved.AdapterName);
        Assert.Same(preserved, DesktopSelectionOptions.SelectAudioOption(options, criteria));
    }

    [Fact]
    public void BuildAudioDeviceOptions_ActiveConfiguredDevice_IsSelectedWithoutOfflineEntry()
    {
        var speaker = new AudioEndpointInfo("{0.0.0.00000000}.{speaker}", "扬声器 (High Definition Audio Device)", "High Definition Audio Device");
        var criteria = new AudioMatchCriteria(speaker.Id, "扬声器", "High Definition Audio Device");

        var options = DesktopSelectionOptions.BuildAudioDeviceOptions([speaker], criteria);

        var option = Assert.Single(options);
        Assert.False(option.IsOfflinePreserved);
        Assert.Same(option, DesktopSelectionOptions.SelectAudioOption(options, criteria));
    }

    [Fact]
    public void ScenesViewModel_SelectingActiveAudioDevice_UpdatesThreeKeysAndKeepsCommunicationsRole()
    {
        var speaker = new AudioEndpointInfo("{0.0.0.00000000}.{speaker}", "扬声器 (High Definition Audio Device)", "High Definition Audio Device");
        var snapshot = CreateSnapshot([], [speaker]);
        var scene = new SceneDefinition(
            "livingroom-game",
            "客厅游戏",
            RequireConfirm: false,
            ConfirmTimeoutSecs: null,
            Displays: [],
            Audio: new AudioTarget(
                new AudioMatchCriteria("{0.0.0.00000000}.{mitv}", "Mi TV", "AMD High Definition Audio Device"),
                SetCommunicationsRole: false,
                VolumePercent: 40),
            Steam: new SteamPolicy(SteamBigPictureMode.Keep));
        using var harness = SceneHarness.Create(scene, snapshot);

        var vm = harness.Scenes;
        Assert.Equal(2, vm.AudioDeviceOptions.Count);
        Assert.True(vm.SelectedAudioDevice!.IsOfflinePreserved);
        Assert.False(vm.SetCommunicationsRole);

        var active = vm.AudioDeviceOptions.Single(o => !o.IsOfflinePreserved);
        vm.SelectedAudioDevice = active;

        Assert.True(vm.TryBuildEditedScene("livingroom-game", out var built, out var error));
        Assert.Null(error);
        Assert.NotNull(built);
        Assert.Equal(speaker.Id, built!.Audio.Match.Id);
        Assert.Equal("扬声器", built.Audio.Match.FriendlyNameCore);
        Assert.Equal("High Definition Audio Device", built.Audio.Match.AdapterName);
        Assert.False(built.Audio.SetCommunicationsRole);
        Assert.Equal(40, built.Audio.VolumePercent);
    }

    [Fact]
    public void ScenesViewModel_DefaultCommunicationsRoleIsTrue_ForNewOrClearedScene()
    {
        var snapshot = CreateSnapshot([], []);
        using var harness = SceneHarness.Create(null, snapshot);

        Assert.True(harness.Scenes.SetCommunicationsRole);
        Assert.True(harness.Scenes.HasNoScene);
    }

    [Fact]
    public void BuildAvailableDisplayOptions_ExcludesExistingAndVirtualDrivers()
    {
        var existing = CreateMonitor("CMT2705", "GM27-CQS", @"\\?\DISPLAY#CMT2705#existing", 2560, 1440, 170, 0, 0, true);
        var candidate = CreateMonitor("XMD00EA", "Mi TV", @"\\?\DISPLAY#XMD00EA#new", 4096, 2160, 60, 2560, 0, false);
        var virtualDriver = CreateMonitor("VDD0001", "Virtual Display Driver", @"\\?\DISPLAY#VDD0001#vdd", 1920, 1080, 60, 0, 0, false);
        var existingCriteria = new[]
        {
            new DisplayMatchCriteria("CMT2705", "GM27-CQS", @"\\?\DISPLAY#CMT2705#existing"),
        };

        var options = DesktopSelectionOptions.BuildAvailableDisplayOptions(
            [existing, candidate, virtualDriver],
            existingCriteria,
            ["Virtual Display Driver"]);

        var option = Assert.Single(options);
        Assert.Equal("XMD00EA", option.EdidKey);
        Assert.Equal("Mi TV", option.FriendlyName);
        Assert.Equal("Mi TV (XMD00EA) · 4096×2160@60Hz", option.DisplayText);
        Assert.Equal(4096, option.Width);
        Assert.Equal(2160, option.Height);
        Assert.Equal(60, option.RefreshHz);
        Assert.Equal(2560, option.PosX);
        Assert.Equal(0, option.PosY);
    }

    [Fact]
    public void ScenesViewModel_AddDisplayFromCandidates_FillsAllPhysicalFieldsAndRefreshesCandidates()
    {
        var existing = CreateMonitor("CMT2705", "GM27-CQS", @"\\?\DISPLAY#CMT2705#existing", 2560, 1440, 170, 0, 0, true);
        var candidate = CreateMonitor("XMD00EA", "Mi TV", @"\\?\DISPLAY#XMD00EA#new", 4096, 2160, 60, 2560, 0, false);
        var snapshot = CreateSnapshot([existing, candidate], []);
        var scene = new SceneDefinition(
            "bedroom-office",
            "卧室办公",
            RequireConfirm: false,
            ConfirmTimeoutSecs: null,
            Displays:
            [
                new DisplayTarget(
                    new DisplayMatchCriteria("CMT2705", "GM27-CQS", @"\\?\DISPLAY#CMT2705#existing"),
                    true, 2560, 1440, 170, 0, 0, 0, 150),
            ],
            Audio: new AudioTarget(new AudioMatchCriteria("{id}", "扬声器", "High Definition Audio Device"), true, null),
            Steam: new SteamPolicy(SteamBigPictureMode.Keep));
        using var harness = SceneHarness.Create(scene, snapshot);
        var vm = harness.Scenes;

        var option = Assert.Single(vm.AvailableDisplayOptions);
        Assert.Equal("XMD00EA", option.EdidKey);
        Assert.True(vm.AddDisplayCommand.CanExecute(null));
        vm.SelectedDisplayCandidate = option;
        vm.AddDisplayCommand.Execute(null);

        Assert.Equal(2, vm.Displays.Count);
        var added = vm.Displays[1];
        Assert.Equal("XMD00EA", added.EdidKey);
        Assert.Equal("Mi TV", added.FriendlyName);
        Assert.Equal(@"\\?\DISPLAY#XMD00EA#new", added.MonitorPath);
        Assert.Equal("4096", added.WidthText);
        Assert.Equal("2160", added.HeightText);
        Assert.Equal("60", added.RefreshHzText);
        Assert.Equal("2560", added.PosXText);
        Assert.Equal("0", added.PosYText);
        Assert.Equal("0", added.RotationDegText);
        Assert.Equal("100", added.DpiPercentText);
        Assert.False(added.Primary);

        // After adding the only candidate, the list is empty and the friendly hint is shown.
        Assert.Empty(vm.AvailableDisplayOptions);
        Assert.Equal("没有可添加的新在线显示器", vm.DisplayCandidateHint);
        Assert.True(vm.ShowNoAvailableDisplayHint);
        Assert.False(vm.AddDisplayCommand.CanExecute(null));
    }

    [Fact]
    public void ScenesViewModel_SelectedDisplayDetail_ShowsEdidAndDevicePath()
    {
        var scene = new SceneDefinition(
            "bedroom-office",
            "卧室办公",
            RequireConfirm: false,
            ConfirmTimeoutSecs: null,
            Displays:
            [
                new DisplayTarget(
                    new DisplayMatchCriteria("CMT2705", "GM27-CQS", @"\\?\DISPLAY#CMT2705#existing"),
                    true, 2560, 1440, 170, 0, 0, 0, 150),
            ],
            Audio: new AudioTarget(new AudioMatchCriteria("{id}", "扬声器", "High Definition Audio Device"), true, null),
            Steam: new SteamPolicy(SteamBigPictureMode.Keep));
        using var harness = SceneHarness.Create(scene, CreateSnapshot([], []));
        var vm = harness.Scenes;

        vm.SelectedDisplay = vm.Displays[0];

        Assert.True(vm.HasSelectedDisplayDetail);
        Assert.Contains("CMT2705", vm.SelectedDisplayDetail, StringComparison.Ordinal);
        Assert.Contains(@"\\?\DISPLAY#CMT2705#existing", vm.SelectedDisplayDetail, StringComparison.Ordinal);
    }

    [Fact]
    public void ScenesViewModel_ScriptPathEmpty_ProducesNullScript()
    {
        var scene = CreateBaseScene("bedroom-office");
        using var harness = SceneHarness.Create(scene, CreateSnapshot([], []));
        var vm = harness.Scenes;

        Assert.Equal(string.Empty, vm.ScriptPath);
        Assert.Equal("30", vm.ScriptTimeoutText);
        Assert.True(vm.TryBuildEditedScene("bedroom-office", out var built, out var error));
        Assert.Null(error);
        Assert.Null(built!.Script);
    }

    [Fact]
    public void ScenesViewModel_ScriptRoundTrip_LoadsAndBuildsScriptPolicy()
    {
        var scene = CreateBaseScene("bedroom-office") with
        {
            Script = new ScriptPolicy(@"C:\scripts\enter.ps1", "-Profile gaming", 45),
        };
        using var harness = SceneHarness.Create(scene, CreateSnapshot([], []));
        var vm = harness.Scenes;

        Assert.Equal(@"C:\scripts\enter.ps1", vm.ScriptPath);
        Assert.Equal("-Profile gaming", vm.ScriptArgs);
        Assert.Equal("45", vm.ScriptTimeoutText);
        Assert.True(vm.TryBuildEditedScene("bedroom-office", out var built, out var error));
        Assert.Null(error);
        Assert.Equal(new ScriptPolicy(@"C:\scripts\enter.ps1", "-Profile gaming", 45), built!.Script);

        vm.ClearScriptCommand.Execute(null);
        Assert.Equal(string.Empty, vm.ScriptPath);
        Assert.Equal(string.Empty, vm.ScriptArgs);
        Assert.Equal("30", vm.ScriptTimeoutText);
        Assert.True(vm.TryBuildEditedScene("bedroom-office", out var cleared, out _));
        Assert.Null(cleared!.Script);
    }

    [Theory]
    [InlineData("0")]
    [InlineData("3601")]
    [InlineData("abc")]
    [InlineData("-5")]
    public void ScenesViewModel_InvalidScriptTimeout_IsRejected(string timeoutText)
    {
        var scene = CreateBaseScene("bedroom-office");
        using var harness = SceneHarness.Create(scene, CreateSnapshot([], []));
        var vm = harness.Scenes;
        vm.ScriptPath = @"C:\scripts\enter.ps1";
        vm.ScriptTimeoutText = timeoutText;

        Assert.False(vm.TryBuildEditedScene("bedroom-office", out var built, out var error));
        Assert.Null(built);
        Assert.False(string.IsNullOrWhiteSpace(error));
        Assert.Contains("超时", error!, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("1")]
    [InlineData("30")]
    [InlineData("3600")]
    public void ScenesViewModel_ValidScriptTimeout_BuildsPolicy(string timeoutText)
    {
        var scene = CreateBaseScene("bedroom-office");
        using var harness = SceneHarness.Create(scene, CreateSnapshot([], []));
        var vm = harness.Scenes;
        vm.ScriptPath = @"C:\scripts\enter.cmd";
        vm.ScriptArgs = "--flag";
        vm.ScriptTimeoutText = timeoutText;

        Assert.True(vm.TryBuildEditedScene("bedroom-office", out var built, out var error));
        Assert.Null(error);
        Assert.Equal(new ScriptPolicy(@"C:\scripts\enter.cmd", "--flag", int.Parse(timeoutText)), built!.Script);
    }

    [Fact]
    public void DesktopTransitionRunner_DefaultActionRegistry_IncludesPostConfirmScriptAction()
    {
        var config = DesktopConfigFactory.CreateEmptyConfig();

        var registry = DesktopTransitionRunner.CreateActionRegistry(config);
        var ordered = registry.GetAllOrdered();

        Assert.Contains(ordered, a => a.Id == "display");
        Assert.Contains(ordered, a => a.Id == "audio");
        Assert.Contains(ordered, a => a.Id == "steam");
        var script = Assert.Single(ordered, a => a.Id == "script");
        Assert.IsType<CustomScriptAction>(script);
        Assert.Equal(ActionPhase.PostConfirm, script.Phase);
        Assert.Equal(20, script.Order);
        var postConfirm = registry.GetActions(ActionPhase.PostConfirm);
        Assert.Equal(["steam", "script"], postConfirm.Select(a => a.Id).ToArray());
        Assert.True(postConfirm.Single(a => a.Id == "steam").Order < postConfirm.Single(a => a.Id == "script").Order);
    }

    [Fact]
    public void ScenesXaml_RemovesLegacyAudioFieldsAndNarrowDisplayColumns()
    {
        var xaml = File.ReadAllText(Path.Combine(FindRepositoryRoot(), "src", "SceneSwitch.Desktop", "Views", "ScenesView.xaml"));

        Assert.DoesNotContain("match.id", xaml, StringComparison.Ordinal);
        Assert.DoesNotContain("match.friendly_name_core", xaml, StringComparison.Ordinal);
        Assert.DoesNotContain("match.adapter_name", xaml, StringComparison.Ordinal);
        Assert.DoesNotContain("set_communications_role", xaml, StringComparison.Ordinal);
        Assert.DoesNotContain("Header=\"edid_key\"", xaml, StringComparison.Ordinal);
        Assert.DoesNotContain("Header=\"monitor_path\"", xaml, StringComparison.Ordinal);
        Assert.DoesNotContain("Binding=\"{Binding EdidKey,", xaml, StringComparison.Ordinal);
        Assert.DoesNotContain("Binding=\"{Binding MonitorPath,", xaml, StringComparison.Ordinal);
        Assert.Contains("{Binding VolumeNoticeText, Mode=OneWay}", xaml, StringComparison.Ordinal);
        Assert.Contains("{Binding DisplayCandidateHint}", xaml, StringComparison.Ordinal);
        Assert.Contains("{Binding SelectedDisplayDetail, Mode=OneWay}", xaml, StringComparison.Ordinal);
        Assert.Contains("{Binding ScriptNoticeText, Mode=OneWay}", xaml, StringComparison.Ordinal);
        using var harness = SceneHarness.Create(CreateBaseScene("bedroom-office"), CreateSnapshot([], []));
        Assert.Equal("提醒：音量仅在切换场景时触发一次，不会锁定系统音量。", harness.Scenes.VolumeNoticeText);
        Assert.Equal("没有可添加的新在线显示器", harness.Scenes.DisplayCandidateHint);
        Assert.Contains("仅在画面与音频确认生效后执行", harness.Scenes.ScriptNoticeText, StringComparison.Ordinal);
        Assert.Contains("SCENE_SWITCH_TRANSITION_ID", harness.Scenes.ScriptNoticeText, StringComparison.Ordinal);
    }

    private static SceneDefinition CreateBaseScene(string id) => new(
        id,
        "卧室办公",
        RequireConfirm: false,
        ConfirmTimeoutSecs: null,
        Displays: [],
        Audio: new AudioTarget(new AudioMatchCriteria("{0.0.0.00000000}.{speaker}", "扬声器", "High Definition Audio Device"), true, null),
        Steam: new SteamPolicy(SteamBigPictureMode.Keep));

    private static DesktopHardwareSnapshot CreateSnapshot(
        IReadOnlyList<DisplayMonitorInfo> monitors,
        IReadOnlyList<AudioEndpointInfo> endpoints) => new(
        monitors,
        monitors,
        endpoints,
        new AudioDefaultEndpoints(null, null, null),
        null,
        null,
        false,
        false,
        [],
        DateTimeOffset.Now);

    private static DisplayMonitorInfo CreateMonitor(
        string edidKey,
        string friendlyName,
        string monitorPath,
        int width,
        int height,
        int refreshHz,
        int posX,
        int posY,
        bool primary) => new(
        monitorPath,
        edidKey,
        friendlyName,
        @"\\.\DISPLAY1",
        1,
        0,
        1,
        2,
        10,
        true,
        true,
        width,
        height,
        refreshHz,
        posX,
        posY,
        0,
        100,
        100,
        0,
        0,
        0,
        "Generic PnP Monitor");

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

    /// <summary>Creates an isolated headless desktop view-model harness rooted in a temp folder.</summary>
    private sealed class SceneHarness : IDisposable
    {
        private readonly string _tempRoot;

        private SceneHarness(string tempRoot, MainViewModel main, DesktopAppServices services)
        {
            _tempRoot = tempRoot;
            Main = main;
            Services = services;
        }

        public MainViewModel Main { get; }

        public DesktopAppServices Services { get; }

        public ScenesViewModel Scenes => Main.Scenes;

        public static SceneHarness Create(SceneDefinition? scene, DesktopHardwareSnapshot snapshot)
        {
            var tempRoot = Path.Combine(Path.GetTempPath(), "scene-switch-polish-tests", Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(tempRoot);
            var options = new DesktopLaunchOptions
            {
                ConfigPath = Path.Combine(tempRoot, "scenes.json"),
                LogFilePath = Path.Combine(tempRoot, "logs", "transitions.jsonl"),
            };
            var services = new DesktopAppServices(options);
            var main = new MainViewModel(services);
            main.Overview.SetSnapshot(snapshot);
            var config = DesktopConfigFactory.CreateEmptyConfig();
            if (scene is not null)
            {
                config = config with
                {
                    Scenes = new Dictionary<string, SceneDefinition>(StringComparer.OrdinalIgnoreCase)
                    {
                        [scene.Id] = scene,
                    },
                };
            }

            main.ApplyConfigFromEditor(config);
            return new SceneHarness(tempRoot, main, services);
        }

        public void Dispose()
        {
            try
            {
                if (Directory.Exists(_tempRoot))
                {
                    Directory.Delete(_tempRoot, recursive: true);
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
}
