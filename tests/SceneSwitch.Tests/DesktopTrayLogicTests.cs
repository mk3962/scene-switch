using System.Xml.Linq;
using SceneSwitch.Cli.Mock;
using SceneSwitch.Desktop.Interop;
using SceneSwitch.Desktop.Tray;
using SceneSwitch.Desktop.Windows;
using SceneSwitch.Domain.Contracts;
using SceneSwitch.Domain.Models;

namespace SceneSwitch.Tests;

/// <summary>
/// Pure-logic tests for the Slice 2.5 desktop tray layer: single-instance mutex, Win32 hotkey
/// constants, dynamic tray menu descriptors, countdown state helpers, and dependency boundaries.
/// No blocking dialog, tray process, hardware, or registry side effects are exercised.
/// </summary>
public sealed class DesktopTrayLogicTests
{
    [Fact]
    public void SingleInstanceGuard_DefaultMutexNameMatchesCliTray()
    {
        Assert.Equal(@"Local\SceneSwitch.Tray", SingleInstanceGuard.DefaultMutexName);
    }

    [Fact]
    public void SingleInstanceGuard_CompetingInstances_AcquireOnlyOnceAndReacquireAfterRelease()
    {
        var mutexName = @"Local\SceneSwitch.Tests." + Guid.NewGuid().ToString("N");

        using (var first = new SingleInstanceGuard(mutexName))
        {
            Assert.Equal(mutexName, first.MutexName);
            Assert.True(first.IsAcquired);

            var competingAcquired = RunOnOtherThread(() =>
            {
                using var second = new SingleInstanceGuard(mutexName);
                return second.IsAcquired;
            });
            Assert.False(competingAcquired);
        }

        var reacquired = RunOnOtherThread(() =>
        {
            using var third = new SingleInstanceGuard(mutexName);
            return third.IsAcquired;
        });
        Assert.True(reacquired);
    }

    [Fact]
    public void SingleInstanceGuard_DisposeIsIdempotentAndDropsOwnership()
    {
        var mutexName = @"Local\SceneSwitch.Tests." + Guid.NewGuid().ToString("N");
        var guard = new SingleInstanceGuard(mutexName);
        Assert.True(guard.IsAcquired);

        guard.Dispose();
        guard.Dispose();

        Assert.False(guard.IsAcquired);
    }

    [Fact]
    public void GlobalHotkeyHost_Win32ConstantsMatchContract()
    {
        Assert.Equal(0x0312, GlobalHotkeyHost.WmHotkey);
        Assert.Equal(new IntPtr(-3), GlobalHotkeyHost.HwndMessage);
    }

    [Fact]
    public void BuildMenuDescriptors_NullConfig_FallsBackToUtilityEntriesOnly()
    {
        var descriptors = DesktopTrayHost.BuildMenuDescriptors(null);

        Assert.Equal(
            [TrayMenuKinds.OpenMainWindow, TrayMenuKinds.OpenLogDirectory, TrayMenuKinds.Exit],
            descriptors.Select(d => d.Kind).ToArray());
        Assert.DoesNotContain(descriptors, d => d.Kind == TrayMenuKinds.Scene);
        Assert.DoesNotContain(descriptors, d => d.Kind == TrayMenuKinds.Separator);
        Assert.Equal("打开主窗口", descriptors[0].Text);
        Assert.Equal("查看日志目录", descriptors[1].Text);
        Assert.Equal("退出", descriptors[2].Text);
    }

    [Fact]
    public void BuildMenuDescriptors_StandardConfig_AnnotatesSwitchHotkeysAndIncludesUtilities()
    {
        var config = MockData.CreateSampleConfig();

        var descriptors = DesktopTrayHost.BuildMenuDescriptors(config);

        Assert.Equal(
            [
                TrayMenuKinds.Scene,
                TrayMenuKinds.Scene,
                TrayMenuKinds.Separator,
                TrayMenuKinds.OpenMainWindow,
                TrayMenuKinds.OpenLogDirectory,
                TrayMenuKinds.Exit,
            ],
            descriptors.Select(d => d.Kind).ToArray());
        Assert.Equal("bedroom-office", descriptors[0].SceneId);
        Assert.Equal("livingroom-game", descriptors[1].SceneId);
        Assert.Contains("卧室办公", descriptors[0].Text, StringComparison.Ordinal);
        Assert.Contains("Ctrl+Alt+1", descriptors[0].Text, StringComparison.Ordinal);
        Assert.Contains("客厅游戏", descriptors[1].Text, StringComparison.Ordinal);
        Assert.Contains("Ctrl+Alt+2", descriptors[1].Text, StringComparison.Ordinal);
    }

    [Fact]
    public void BuildMenuDescriptors_CustomScene_IsAppendedWithoutHotkeyAnnotation()
    {
        var config = MockData.CreateSampleConfig();
        var scenes = new Dictionary<string, SceneDefinition>(config.Scenes, StringComparer.OrdinalIgnoreCase)
        {
            ["custom-scene"] = config.Scenes["bedroom-office"] with { Id = "custom-scene", DisplayName = "自定义场景" },
        };
        var withCustom = config with { Scenes = scenes };

        var descriptors = DesktopTrayHost.BuildMenuDescriptors(withCustom);

        var sceneDescriptors = descriptors.Where(d => d.Kind == TrayMenuKinds.Scene).ToArray();
        Assert.Equal(3, sceneDescriptors.Length);
        var custom = Assert.Single(sceneDescriptors, d => d.SceneId == "custom-scene");
        Assert.Equal("切换到自定义场景", custom.Text);
        Assert.DoesNotContain("(", custom.Text, StringComparison.Ordinal);
    }

    [Fact]
    public void BuildMenuDescriptors_ConfigWithOnlyCustomScene_StillAddsSeparatorAndUtilities()
    {
        var config = MockData.CreateSampleConfig();
        var custom = config.Scenes["bedroom-office"] with { Id = "only-scene", DisplayName = "唯一场景" };
        var scenes = new Dictionary<string, SceneDefinition>(StringComparer.OrdinalIgnoreCase)
        {
            ["only-scene"] = custom,
        };
        var onlyCustom = config with { Scenes = scenes };

        var descriptors = DesktopTrayHost.BuildMenuDescriptors(onlyCustom);

        Assert.Equal(
            [TrayMenuKinds.Scene, TrayMenuKinds.Separator, TrayMenuKinds.OpenMainWindow, TrayMenuKinds.OpenLogDirectory, TrayMenuKinds.Exit],
            descriptors.Select(d => d.Kind).ToArray());
        Assert.Equal("only-scene", descriptors[0].SceneId);
    }

    [Theory]
    [InlineData(0, 0)]
    [InlineData(-5, 0)]
    [InlineData(1, 1)]
    [InlineData(15, 15)]
    public void PendingConfirmCountdown_InitialSeconds_RoundsUpAndClampsAtZero(int timeoutSeconds, int expected)
    {
        var seconds = PendingConfirmCountdown.InitialSeconds(TimeSpan.FromSeconds(timeoutSeconds));

        Assert.Equal(expected, seconds);
    }

    [Fact]
    public void PendingConfirmCountdown_InitialSeconds_RoundsFractionalSecondsUp()
    {
        Assert.Equal(2, PendingConfirmCountdown.InitialSeconds(TimeSpan.FromMilliseconds(1500)));
    }

    [Theory]
    [InlineData(0, 0)]
    [InlineData(-1, 0)]
    [InlineData(1, 1)]
    [InlineData(1400, 2)]
    public void PendingConfirmCountdown_SecondsRemaining_ClampsAtZeroAndRoundsUp(int remainingMs, int expected)
    {
        var seconds = PendingConfirmCountdown.SecondsRemaining(TimeSpan.FromMilliseconds(remainingMs));

        Assert.Equal(expected, seconds);
    }

    [Fact]
    public void PendingConfirmCountdown_EvaluateTimeout_ReturnsTimedOutOnlyAtOrBelowZero()
    {
        Assert.Null(PendingConfirmCountdown.EvaluateTimeout(TimeSpan.FromMilliseconds(1)));
        Assert.Equal(ConfirmDecision.TimedOut, PendingConfirmCountdown.EvaluateTimeout(TimeSpan.Zero));
        Assert.Equal(ConfirmDecision.TimedOut, PendingConfirmCountdown.EvaluateTimeout(TimeSpan.FromMilliseconds(-250)));
    }

    [Fact]
    public void PendingConfirmCountdown_DecisionHelpers_MapButtonsAndClose()
    {
        Assert.Equal(ConfirmDecision.Confirmed, PendingConfirmCountdown.DecisionForKeep());
        Assert.Equal(ConfirmDecision.Cancelled, PendingConfirmCountdown.DecisionForRollback());
        Assert.Equal(ConfirmDecision.Cancelled, PendingConfirmCountdown.DecisionForWindowClose());
    }

    [Fact]
    public void DesktopAssembly_StillDoesNotReferenceCliAssembly()
    {
        var desktopAssembly = typeof(SingleInstanceGuard).Assembly;
        var referencedNames = desktopAssembly.GetReferencedAssemblies().Select(a => a.Name).ToArray();

        Assert.DoesNotContain(referencedNames, name => string.Equals(name, "SceneSwitch.Cli", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public void DesktopProject_HasZeroPackageReferences()
    {
        var projectPath = FindDesktopProjectPath();
        var document = XDocument.Load(projectPath);

        var packageReferences = document.Descendants().Where(e => e.Name.LocalName == "PackageReference").ToArray();
        Assert.Empty(packageReferences);
    }

    private static bool RunOnOtherThread(Func<bool> action)
    {
        var result = false;
        Exception? failure = null;
        var thread = new Thread(() =>
        {
            try
            {
                result = action();
            }
            catch (Exception ex)
            {
                failure = ex;
            }
        });
        thread.Start();
        thread.Join();
        if (failure is not null)
        {
            throw new InvalidOperationException("Threaded guard probe failed.", failure);
        }

        return result;
    }

    private static string FindDesktopProjectPath()
    {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        while (directory is not null)
        {
            var candidate = Path.Combine(directory.FullName, "src", "SceneSwitch.Desktop", "SceneSwitch.Desktop.csproj");
            if (File.Exists(candidate))
            {
                return candidate;
            }

            directory = directory.Parent;
        }

        throw new FileNotFoundException("Could not locate src/SceneSwitch.Desktop/SceneSwitch.Desktop.csproj above the test output directory.");
    }
}
