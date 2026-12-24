using System.Xml.Linq;
using SceneSwitch.Cli.Mock;
using SceneSwitch.Desktop.Interop;
using SceneSwitch.Desktop.Tray;
using SceneSwitch.Desktop.Windows;
using SceneSwitch.Domain.Contracts;
using SceneSwitch.Domain.Models;
using SceneSwitch.Tests.Fakes;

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
    public void PendingConfirmSession_InitialSeconds_RoundsUpAndClampsAtZero(int timeoutSeconds, int expected)
    {
        var session = new PendingConfirmSession(TimeSpan.FromSeconds(timeoutSeconds), new FakeTimeProvider());

        Assert.Equal(expected, session.InitialSeconds);
        Assert.Equal(expected, session.SecondsRemaining);
    }

    [Fact]
    public void PendingConfirmSession_InitialSeconds_RoundsFractionalSecondsUp()
    {
        var session = new PendingConfirmSession(TimeSpan.FromMilliseconds(1500), new FakeTimeProvider());

        Assert.Equal(2, session.InitialSeconds);
    }

    [Fact]
    public void PendingConfirmSession_CountdownAndTimeout_FollowInjectedTimeProvider()
    {
        var clock = new FakeTimeProvider();
        var session = new PendingConfirmSession(TimeSpan.FromSeconds(5), clock);

        // Before Start(), remaining time stays at full timeout even if the clock advances.
        clock.Advance(TimeSpan.FromSeconds(10));
        Assert.Equal(TimeSpan.FromSeconds(5), session.Remaining);
        Assert.False(session.IsTimedOut);
        Assert.False(session.TryTimeout());

        session.Start();
        clock.Advance(TimeSpan.FromMilliseconds(3600));
        // Repeated Start() calls must be idempotent and not reset the countdown origin.
        session.Start();
        Assert.Equal(TimeSpan.FromMilliseconds(1400), session.Remaining);
        Assert.Equal(2, session.SecondsRemaining);
        Assert.False(session.IsTimedOut);
        Assert.False(session.TryTimeout());

        clock.Advance(TimeSpan.FromMilliseconds(1400));
        Assert.Equal(TimeSpan.Zero, session.Remaining);
        Assert.Equal(0, session.SecondsRemaining);
        Assert.True(session.IsTimedOut);
        Assert.True(session.TryTimeout());
        Assert.True(session.IsResolved);
        Assert.Equal(ConfirmDecision.TimedOut, session.Decision);
        Assert.False(session.TryTimeout());
        Assert.False(session.Confirm());
        Assert.False(session.Cancel());
        Assert.Equal(ConfirmDecision.TimedOut, session.Decision);
    }

    [Fact]
    public void PendingConfirmSession_ConfirmCancelAndTryComplete_AreSingleShotIdempotent()
    {
        var confirmSession = new PendingConfirmSession(TimeSpan.FromSeconds(10), new FakeTimeProvider());
        Assert.True(confirmSession.Confirm());
        Assert.False(confirmSession.Confirm());
        Assert.False(confirmSession.Cancel());
        Assert.False(confirmSession.TryComplete(ConfirmDecision.TimedOut));
        Assert.True(confirmSession.IsResolved);
        Assert.Equal(ConfirmDecision.Confirmed, confirmSession.Decision);

        var cancelSession = new PendingConfirmSession(TimeSpan.FromSeconds(10), new FakeTimeProvider());
        Assert.True(cancelSession.Cancel());
        Assert.False(cancelSession.Confirm());
        Assert.False(cancelSession.TryComplete(ConfirmDecision.Confirmed));
        Assert.True(cancelSession.IsResolved);
        Assert.Equal(ConfirmDecision.Cancelled, cancelSession.Decision);

        var customSession = new PendingConfirmSession(TimeSpan.FromSeconds(10), new FakeTimeProvider());
        Assert.True(customSession.TryComplete(ConfirmDecision.TimedOut));
        Assert.False(customSession.TryComplete(ConfirmDecision.Confirmed));
        Assert.Equal(ConfirmDecision.TimedOut, customSession.Decision);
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
        Assert.True(thread.Join(TimeSpan.FromSeconds(10)), "Helper thread did not complete within 10 seconds.");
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
