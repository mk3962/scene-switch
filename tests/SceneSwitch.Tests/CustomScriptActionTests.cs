using SceneSwitch.Domain.Contracts;
using SceneSwitch.Domain.Models;
using SceneSwitch.Infrastructure.Script;

namespace SceneSwitch.Tests;

public sealed class CustomScriptActionTests
{
    private sealed class FakeScriptRunner : IScriptRunner
    {
        public ScriptRunResult Result { get; set; } = new(true, 0, false, null);
        public Exception? ExceptionToThrow { get; set; }
        public int Calls { get; private set; }
        public ScriptInvocation? LastInvocation { get; private set; }
        public TimeSpan? LastTimeout { get; private set; }

        public Task<ScriptRunResult> RunAsync(ScriptInvocation invocation, TimeSpan timeout, CancellationToken ct)
        {
            Calls++;
            LastInvocation = invocation;
            LastTimeout = timeout;
            if (ExceptionToThrow is not null)
            {
                throw ExceptionToThrow;
            }

            return Task.FromResult(Result);
        }
    }

    private static SceneDefinition CreateScene(ScriptPolicy? script) =>
        new(
            Id: "livingroom-game",
            DisplayName: "客厅游戏",
            RequireConfirm: true,
            ConfirmTimeoutSecs: 15,
            Displays: [],
            Audio: new AudioTarget(new AudioMatchCriteria(null, "Speaker", null), true, null),
            Steam: new SteamPolicy(SteamBigPictureMode.Open),
            Script: script);

    private static TransitionContext CreateContext(SceneDefinition scene, bool dryRun = false) =>
        new(scene, new TransitionDefaults(15, 8, ["Virtual Display Driver"]), dryRun, TransitionId: "abc123def456");

    private static string ExistingDirectory =>
        Path.GetTempPath().TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);

    private static string ExistingScriptPath(string fileName) =>
        Path.Combine(ExistingDirectory, fileName);

    [Fact]
    public void Metadata_ExposesPostConfirmScriptAction()
    {
        var action = new CustomScriptAction(new FakeScriptRunner());

        Assert.Equal("script", action.Id);
        Assert.Equal(ActionPhase.PostConfirm, action.Phase);
        Assert.Equal(20, action.Order);
    }

    [Fact]
    public async Task Preflight_AlwaysReturnsOkEvenWhenScriptFileIsMissing()
    {
        var runner = new FakeScriptRunner();
        var action = new CustomScriptAction(runner, _ => false);
        var scene = CreateScene(new ScriptPolicy(@"C:\missing\custom.ps1"));

        var preflight = await action.PreflightAsync(scene, CancellationToken.None);

        Assert.True(preflight.IsOk);
        Assert.Null(preflight.Reason);
        Assert.Equal(0, runner.Calls);
    }

    [Fact]
    public async Task Capture_ReturnsEmptySnapshotForScriptAction()
    {
        var action = new CustomScriptAction(new FakeScriptRunner());

        var snapshot = await action.CaptureAsync(CancellationToken.None);

        Assert.Equal("script", snapshot.ActionId);
        Assert.Empty(snapshot.State);
    }

    [Fact]
    public async Task Diff_WithoutScript_ReturnsNoChange()
    {
        var action = new CustomScriptAction(new FakeScriptRunner());
        var scene = CreateScene(null);

        var diff = await action.DiffAsync(ActionSnapshot.Empty("script"), scene, CancellationToken.None);

        Assert.False(diff.HasChanges);
        Assert.Equal("no_script", diff.Summary);
        Assert.Empty(diff.PlannedChanges);
    }

    [Fact]
    public async Task Diff_WithWhitespacePath_ReturnsNoChange()
    {
        var action = new CustomScriptAction(new FakeScriptRunner());
        var scene = CreateScene(new ScriptPolicy("   "));

        var diff = await action.DiffAsync(ActionSnapshot.Empty("script"), scene, CancellationToken.None);

        Assert.False(diff.HasChanges);
        Assert.Equal("no_script", diff.Summary);
    }

    [Fact]
    public async Task Diff_WithScript_PlansScriptExecution()
    {
        var action = new CustomScriptAction(new FakeScriptRunner());
        var scriptPath = ExistingScriptPath("switch-back.ps1");
        var scene = CreateScene(new ScriptPolicy(scriptPath));

        var diff = await action.DiffAsync(ActionSnapshot.Empty("script"), scene, CancellationToken.None);

        Assert.True(diff.HasChanges);
        Assert.Equal("run script 'switch-back.ps1'", diff.Summary);
        Assert.Equal([scriptPath], diff.PlannedChanges);
    }

    [Fact]
    public async Task Apply_WithoutScript_ReturnsSucceededAndDoesNotRun()
    {
        var runner = new FakeScriptRunner();
        var action = new CustomScriptAction(runner);
        var scene = CreateScene(null);

        var result = await action.ApplyAsync(scene, CreateContext(scene), CancellationToken.None);

        Assert.Equal(ActionApplyStatus.Succeeded, result.Status);
        Assert.Equal("no_script", result.Message);
        Assert.Equal(0, runner.Calls);
    }

    [Fact]
    public async Task Apply_WhenScriptFileMissing_ReturnsDegradedWithoutRunning()
    {
        var runner = new FakeScriptRunner();
        var action = new CustomScriptAction(runner, _ => false);
        var scriptPath = ExistingScriptPath("missing.ps1");
        var scene = CreateScene(new ScriptPolicy(scriptPath));

        var result = await action.ApplyAsync(scene, CreateContext(scene), CancellationToken.None);

        Assert.Equal(ActionApplyStatus.Degraded, result.Status);
        Assert.Contains("script not found", result.Message, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("missing.ps1", result.Message, StringComparison.Ordinal);
        Assert.Equal(0, runner.Calls);
    }

    [Fact]
    public async Task Apply_WhenDryRun_SkipsExecutionAndReturnsSucceeded()
    {
        var runner = new FakeScriptRunner();
        var action = new CustomScriptAction(runner, _ => true);
        var scriptPath = ExistingScriptPath("dry-run.ps1");
        var scene = CreateScene(new ScriptPolicy(scriptPath));

        var result = await action.ApplyAsync(scene, CreateContext(scene, dryRun: true), CancellationToken.None);

        Assert.Equal(ActionApplyStatus.Succeeded, result.Status);
        Assert.Equal(0, runner.Calls);
    }

    [Fact]
    public async Task Apply_WhenExitCodeZero_ReturnsSucceededWithInvocationAndTimeout()
    {
        var runner = new FakeScriptRunner { Result = new ScriptRunResult(true, 0, false, null) };
        var action = new CustomScriptAction(runner, _ => true);
        var scriptPath = ExistingScriptPath("ok.ps1");
        var scene = CreateScene(new ScriptPolicy(scriptPath, "-Mode Game", 45));
        var ctx = CreateContext(scene);

        var result = await action.ApplyAsync(scene, ctx, CancellationToken.None);

        Assert.Equal(ActionApplyStatus.Succeeded, result.Status);
        Assert.Contains("ok.ps1", result.Message, StringComparison.Ordinal);
        Assert.Equal(1, runner.Calls);
        Assert.Equal(TimeSpan.FromSeconds(45), runner.LastTimeout);
        Assert.NotNull(runner.LastInvocation);
        Assert.Equal(ExistingDirectory, runner.LastInvocation!.WorkingDirectory);
        Assert.Equal("livingroom-game", runner.LastInvocation.EnvironmentVariables["SCENE_SWITCH_SCENE_ID"]);
        Assert.Equal("客厅游戏", runner.LastInvocation.EnvironmentVariables["SCENE_SWITCH_SCENE_NAME"]);
        Assert.Equal("abc123def456", runner.LastInvocation.EnvironmentVariables["SCENE_SWITCH_TRANSITION_ID"]);
    }

    [Fact]
    public async Task Apply_WhenRunnerUsesDefaultTimeout_PassesThirtySeconds()
    {
        var runner = new FakeScriptRunner();
        var action = new CustomScriptAction(runner, _ => true);
        var scene = CreateScene(new ScriptPolicy(ExistingScriptPath("default.ps1")));

        var result = await action.ApplyAsync(scene, CreateContext(scene), CancellationToken.None);

        Assert.Equal(ActionApplyStatus.Succeeded, result.Status);
        Assert.Equal(TimeSpan.FromSeconds(ScriptPolicy.DefaultTimeoutSecs), runner.LastTimeout);
    }

    [Theory]
    [InlineData(1)]
    [InlineData(42)]
    public async Task Apply_WhenExitCodeNonZero_ReturnsDegradedWithoutThrowing(int exitCode)
    {
        var runner = new FakeScriptRunner { Result = new ScriptRunResult(true, exitCode, false, null) };
        var action = new CustomScriptAction(runner, _ => true);
        var scene = CreateScene(new ScriptPolicy(ExistingScriptPath("failing.cmd")));

        var result = await action.ApplyAsync(scene, CreateContext(scene), CancellationToken.None);

        Assert.Equal(ActionApplyStatus.Degraded, result.Status);
        Assert.Contains(exitCode.ToString(System.Globalization.CultureInfo.InvariantCulture), result.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Apply_WhenScriptTimedOut_ReturnsDegradedWithoutThrowing()
    {
        var runner = new FakeScriptRunner { Result = new ScriptRunResult(true, null, true, "terminated") };
        var action = new CustomScriptAction(runner, _ => true);
        var scene = CreateScene(new ScriptPolicy(ExistingScriptPath("hang.ps1"), TimeoutSecs: 5));

        var result = await action.ApplyAsync(scene, CreateContext(scene), CancellationToken.None);

        Assert.Equal(ActionApplyStatus.Degraded, result.Status);
        Assert.Contains("timed out", result.Message, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("5s", result.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Apply_WhenProcessCannotStart_ReturnsDegradedWithError()
    {
        var runner = new FakeScriptRunner { Result = new ScriptRunResult(false, null, false, "The system cannot find the file specified.") };
        var action = new CustomScriptAction(runner, _ => true);
        var scene = CreateScene(new ScriptPolicy(ExistingScriptPath("missing.exe")));

        var result = await action.ApplyAsync(scene, CreateContext(scene), CancellationToken.None);

        Assert.Equal(ActionApplyStatus.Degraded, result.Status);
        Assert.Contains("failed to start", result.Message, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("cannot find the file", result.Message, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task Apply_WhenRunnerThrows_ReturnsDegraded()
    {
        var runner = new FakeScriptRunner { ExceptionToThrow = new InvalidOperationException("boom") };
        var action = new CustomScriptAction(runner, _ => true);
        var scene = CreateScene(new ScriptPolicy(ExistingScriptPath("boom.exe")));

        var result = await action.ApplyAsync(scene, CreateContext(scene), CancellationToken.None);

        Assert.Equal(ActionApplyStatus.Degraded, result.Status);
        Assert.Contains("boom", result.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Rollback_ReturnsSucceededNoOpMessage()
    {
        var action = new CustomScriptAction(new FakeScriptRunner());

        var result = await action.RollbackAsync(ActionSnapshot.Empty("script"), CancellationToken.None);

        Assert.True(result.Success);
        Assert.Equal("PostConfirm script action does not require rollback.", result.Message);
    }

    [Fact]
    public void BuildInvocation_Ps1WithPwsh_PrefersPwshExecutable()
    {
        var policy = new ScriptPolicy(@"C:\scripts\switch.ps1", "-Profile gaming");

        var invocation = CustomScriptAction.BuildInvocation(policy, CreateContext(CreateScene(policy)), "pwsh.exe");

        Assert.Equal("pwsh.exe", invocation.FileName);
        Assert.Equal("-NoProfile -ExecutionPolicy Bypass -File \"C:\\scripts\\switch.ps1\" -Profile gaming", invocation.Arguments);
    }

    [Fact]
    public void BuildInvocation_Ps1WithoutArgs_OmitsTrailingSpace()
    {
        var policy = new ScriptPolicy(@"C:\scripts\empty.ps1");

        var invocation = CustomScriptAction.BuildInvocation(policy, CreateContext(CreateScene(policy)), "powershell.exe");

        Assert.Equal("powershell.exe", invocation.FileName);
        Assert.Equal("-NoProfile -ExecutionPolicy Bypass -File \"C:\\scripts\\empty.ps1\"", invocation.Arguments);
    }

    [Fact]
    public void BuildInvocation_Ps1WithoutOverride_ResolvesPowerShellExecutable()
    {
        var policy = new ScriptPolicy(@"C:\scripts\detect.ps1");

        var invocation = CustomScriptAction.BuildInvocation(policy, CreateContext(CreateScene(policy)));

        Assert.True(
            string.Equals(invocation.FileName, "pwsh.exe", StringComparison.OrdinalIgnoreCase) ||
            string.Equals(invocation.FileName, "powershell.exe", StringComparison.OrdinalIgnoreCase));
    }

    [Theory]
    [InlineData(".bat")]
    [InlineData(".cmd")]
    [InlineData(".BAT")]
    public void BuildInvocation_BatchFile_UsesCmdExeWithQuotedCommand(string extension)
    {
        var policy = new ScriptPolicy(@"C:\scripts\switch" + extension, "--flag value");

        var invocation = CustomScriptAction.BuildInvocation(policy, CreateContext(CreateScene(policy)));

        Assert.Equal("cmd.exe", invocation.FileName);
        Assert.Equal($"/d /c \"\"C:\\scripts\\switch{extension}\" --flag value\"", invocation.Arguments);
    }

    [Fact]
    public void BuildInvocation_BatchFileWithoutArgs_StillQuotesCommand()
    {
        var policy = new ScriptPolicy(@"C:\scripts\quiet.cmd");

        var invocation = CustomScriptAction.BuildInvocation(policy, CreateContext(CreateScene(policy)));

        Assert.Equal("cmd.exe", invocation.FileName);
        Assert.Equal("/d /c \"\"C:\\scripts\\quiet.cmd\"\"", invocation.Arguments);
    }

    [Fact]
    public void BuildInvocation_Exe_InvokedDirectlyWithArgs()
    {
        var policy = new ScriptPolicy(@"C:\tools\notify.exe", "--scene livingroom");

        var invocation = CustomScriptAction.BuildInvocation(policy, CreateContext(CreateScene(policy)));

        Assert.Equal(@"C:\tools\notify.exe", invocation.FileName);
        Assert.Equal("--scene livingroom", invocation.Arguments);
    }

    [Fact]
    public void BuildInvocation_UnknownExtensionOrNoArgs_UsesEmptyArguments()
    {
        var policy = new ScriptPolicy(@"C:\tools\hook.xyz");

        var invocation = CustomScriptAction.BuildInvocation(policy, CreateContext(CreateScene(policy)));

        Assert.Equal(@"C:\tools\hook.xyz", invocation.FileName);
        Assert.Equal(string.Empty, invocation.Arguments);
    }

    [Fact]
    public void BuildInvocation_ExistingScriptDirectory_SetsWorkingDirectory()
    {
        var scriptPath = ExistingScriptPath("workdir.ps1");
        var policy = new ScriptPolicy(scriptPath);

        var invocation = CustomScriptAction.BuildInvocation(policy, CreateContext(CreateScene(policy)), "pwsh.exe");

        Assert.Equal(ExistingDirectory, invocation.WorkingDirectory);
    }

    [Fact]
    public void BuildInvocation_MissingScriptDirectory_LeavesWorkingDirectoryEmpty()
    {
        var scriptPath = Path.Combine(ExistingDirectory, "scene-switch-missing-" + Guid.NewGuid().ToString("N"), "gone.ps1");
        var policy = new ScriptPolicy(scriptPath);

        var invocation = CustomScriptAction.BuildInvocation(policy, CreateContext(CreateScene(policy)), "pwsh.exe");

        Assert.Equal(string.Empty, invocation.WorkingDirectory);
    }

    [Fact]
    public void BuildInvocation_ScriptWithoutDirectory_LeavesWorkingDirectoryEmpty()
    {
        var policy = new ScriptPolicy("local.ps1");

        var invocation = CustomScriptAction.BuildInvocation(policy, CreateContext(CreateScene(policy)), "pwsh.exe");

        Assert.Equal(string.Empty, invocation.WorkingDirectory);
    }

    [Fact]
    public void BuildInvocation_AlwaysInjectsSceneSwitchEnvironmentVariables()
    {
        var policy = new ScriptPolicy(@"C:\scripts\env.ps1");
        var scene = CreateScene(policy);
        var ctx = CreateContext(scene);

        var invocation = CustomScriptAction.BuildInvocation(policy, ctx, "pwsh.exe");

        Assert.Equal(3, invocation.EnvironmentVariables.Count);
        Assert.Equal("livingroom-game", invocation.EnvironmentVariables["SCENE_SWITCH_SCENE_ID"]);
        Assert.Equal("客厅游戏", invocation.EnvironmentVariables["SCENE_SWITCH_SCENE_NAME"]);
        Assert.Equal("abc123def456", invocation.EnvironmentVariables["SCENE_SWITCH_TRANSITION_ID"]);
    }
}
