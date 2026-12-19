using System.ComponentModel;
using System.Diagnostics;
using SceneSwitch.Domain.Contracts;
using SceneSwitch.Domain.Models;

namespace SceneSwitch.Infrastructure.Script;

/// <summary>Resolved process launch description for a custom script invocation.</summary>
public sealed record ScriptInvocation(
    string FileName,
    string Arguments,
    string WorkingDirectory,
    IReadOnlyDictionary<string, string> EnvironmentVariables);

/// <summary>Outcome reported by an <see cref="IScriptRunner"/> for one script launch.</summary>
public sealed record ScriptRunResult(bool Started, int? ExitCode, bool TimedOut, string? Error);

/// <summary>Anti-corruption boundary for launching an external script process.</summary>
public interface IScriptRunner
{
    Task<ScriptRunResult> RunAsync(ScriptInvocation invocation, TimeSpan timeout, CancellationToken ct);
}

/// <summary>
/// Post-confirm custom script action. Runs an optional user script after the scene is
/// confirmed and never blocks or rolls back the transition when the script fails.
/// </summary>
public sealed class CustomScriptAction : ISwitchAction
{
    private readonly IScriptRunner _runner;
    private readonly Func<string, bool> _fileExists;

    public CustomScriptAction(IScriptRunner runner, Func<string, bool>? fileExists = null)
    {
        ArgumentNullException.ThrowIfNull(runner);
        _runner = runner;
        _fileExists = fileExists ?? File.Exists;
    }

    public string Id => "script";

    public ActionPhase Phase => ActionPhase.PostConfirm;

    public int Order => 20;

    /// <summary>
    /// Builds the process launch description for a script policy. This is a pure function;
    /// tests can pin the PowerShell executable instead of probing the host machine.
    /// </summary>
    public static ScriptInvocation BuildInvocation(ScriptPolicy policy, TransitionContext ctx, string? powerShellExecutable = null)
    {
        ArgumentNullException.ThrowIfNull(policy);
        ArgumentNullException.ThrowIfNull(ctx);

        var scriptPath = policy.Path ?? string.Empty;
        var args = (policy.Args ?? string.Empty).Trim();
        var extension = Path.GetExtension(scriptPath).ToLowerInvariant();
        var directory = Path.GetDirectoryName(scriptPath);
        var workingDirectory = !string.IsNullOrWhiteSpace(directory) && Directory.Exists(directory)
            ? directory
            : string.Empty;

        string fileName;
        string arguments;
        switch (extension)
        {
            case ".ps1":
                {
                    fileName = powerShellExecutable ?? ResolvePowerShellExecutable();
                    var hasArgs = !string.IsNullOrWhiteSpace(args);
                    arguments = $"-NoProfile -ExecutionPolicy Bypass -File \"{scriptPath}\"" + (hasArgs ? $" {args}" : string.Empty);
                    break;
                }

            case ".bat":
            case ".cmd":
                {
                    fileName = "cmd.exe";
                    var hasArgs = !string.IsNullOrWhiteSpace(args);
                    var inner = $"\"{scriptPath}\"" + (hasArgs ? $" {args}" : string.Empty);
                    arguments = $"/d /c \"{inner}\"";
                    break;
                }

            default:
                {
                    fileName = scriptPath;
                    arguments = args;
                    break;
                }
        }

        var environment = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["SCENE_SWITCH_SCENE_ID"] = ctx.Scene.Id,
            ["SCENE_SWITCH_SCENE_NAME"] = ctx.Scene.DisplayName,
            ["SCENE_SWITCH_TRANSITION_ID"] = ctx.TransitionId,
        };

        return new ScriptInvocation(fileName, arguments, workingDirectory, environment);
    }

    public Task<PreflightResult> PreflightAsync(SceneDefinition target, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(target);
        ct.ThrowIfCancellationRequested();

        // A temporarily missing script must never block the display/audio transition.
        return Task.FromResult(PreflightResult.Ok());
    }

    public Task<ActionSnapshot> CaptureAsync(CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        return Task.FromResult(ActionSnapshot.Empty(Id));
    }

    public Task<ActionDiff> DiffAsync(ActionSnapshot current, SceneDefinition target, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(current);
        ArgumentNullException.ThrowIfNull(target);
        ct.ThrowIfCancellationRequested();

        if (target.Script is null || string.IsNullOrWhiteSpace(target.Script.Path))
        {
            return Task.FromResult(ActionDiff.NoChange(Id, "no_script"));
        }

        var path = target.Script.Path;
        return Task.FromResult(ActionDiff.Changed(Id, $"run script '{Path.GetFileName(path)}'", [path]));
    }

    public async Task<ActionApplyResult> ApplyAsync(SceneDefinition target, TransitionContext ctx, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(target);
        ArgumentNullException.ThrowIfNull(ctx);
        ct.ThrowIfCancellationRequested();

        if (target.Script is null || string.IsNullOrWhiteSpace(target.Script.Path))
        {
            return ActionApplyResult.Succeeded("no_script");
        }

        var policy = target.Script;
        var path = policy.Path;
        if (ctx.DryRun)
        {
            return ActionApplyResult.Succeeded("dry_run: script execution skipped");
        }

        if (!_fileExists(path))
        {
            return ActionApplyResult.Degraded($"script not found: '{path}'");
        }

        var timeoutSecs = policy.TimeoutSecs > 0 ? policy.TimeoutSecs : ScriptPolicy.DefaultTimeoutSecs;
        var invocation = BuildInvocation(policy, ctx);
        ScriptRunResult result;
        try
        {
            result = await _runner.RunAsync(invocation, TimeSpan.FromSeconds(timeoutSecs), ct).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            return ActionApplyResult.Degraded($"script failed to run: {ex.Message}");
        }

        var scriptName = Path.GetFileName(path);
        if (!result.Started)
        {
            var detail = string.IsNullOrWhiteSpace(result.Error) ? "unknown error" : result.Error;
            return ActionApplyResult.Degraded($"script '{scriptName}' failed to start: {detail}");
        }

        if (result.TimedOut)
        {
            return ActionApplyResult.Degraded($"script '{scriptName}' timed out after {timeoutSecs}s");
        }

        if (result.ExitCode == 0)
        {
            return ActionApplyResult.Succeeded($"script '{scriptName}' exited with code 0");
        }

        if (result.ExitCode is { } exitCode)
        {
            var suffix = string.IsNullOrWhiteSpace(result.Error) ? string.Empty : $": {result.Error}";
            return ActionApplyResult.Degraded($"script '{scriptName}' exited with code {exitCode}{suffix}");
        }

        return ActionApplyResult.Degraded($"script '{scriptName}' exited without an exit code");
    }

    public Task<ActionRollbackResult> RollbackAsync(ActionSnapshot previous, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(previous);
        return Task.FromResult(ActionRollbackResult.Succeeded("PostConfirm script action does not require rollback."));
    }

    private static string ResolvePowerShellExecutable()
    {
        var pathVariable = Environment.GetEnvironmentVariable("PATH") ?? string.Empty;
        foreach (var directory in pathVariable.Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries))
        {
            try
            {
                var trimmed = directory.Trim().Trim('"');
                if (trimmed.Length > 0 && File.Exists(Path.Combine(trimmed, "pwsh.exe")))
                {
                    return "pwsh.exe";
                }
            }
            catch (ArgumentException)
            {
            }
        }

        return "powershell.exe";
    }
}

/// <summary>
/// Launches scripts as child processes without a console window, drains output streams
/// concurrently to avoid pipe deadlocks, and kills the whole process tree on timeout.
/// </summary>
public sealed class ProcessScriptRunner : IScriptRunner
{
    public async Task<ScriptRunResult> RunAsync(ScriptInvocation invocation, TimeSpan timeout, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(invocation);
        ct.ThrowIfCancellationRequested();

        if (timeout <= TimeSpan.Zero)
        {
            timeout = TimeSpan.FromSeconds(ScriptPolicy.DefaultTimeoutSecs);
        }

        var startInfo = new ProcessStartInfo
        {
            FileName = invocation.FileName,
            Arguments = invocation.Arguments,
            WorkingDirectory = string.IsNullOrWhiteSpace(invocation.WorkingDirectory)
                ? Environment.CurrentDirectory
                : invocation.WorkingDirectory,
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            RedirectStandardInput = false,
        };
        foreach (var (key, value) in invocation.EnvironmentVariables)
        {
            startInfo.Environment[key] = value;
        }

        Process? process = null;
        try
        {
            process = Process.Start(startInfo);
            if (process is null)
            {
                return new ScriptRunResult(false, null, false, "Process.Start returned null.");
            }

            // Drain both pipes concurrently so full buffers cannot deadlock the child process.
            var stdoutTask = process.StandardOutput.ReadToEndAsync();
            var stderrTask = process.StandardError.ReadToEndAsync();

            using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
            timeoutCts.CancelAfter(timeout);
            try
            {
                await process.WaitForExitAsync(timeoutCts.Token).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                KillProcessTree(process);
                await ObserveStreamsAsync(stdoutTask, stderrTask).ConfigureAwait(false);
                if (ct.IsCancellationRequested)
                {
                    throw;
                }

                return new ScriptRunResult(true, null, true, $"Script timed out after {timeout.TotalSeconds:0.###}s and was terminated.");
            }

            await ObserveStreamsAsync(stdoutTask, stderrTask).ConfigureAwait(false);
            var stderr = stderrTask.IsCompletedSuccessfully ? stderrTask.Result.Trim() : string.Empty;
            var error = stderr.Length == 0 ? null : stderr;
            return new ScriptRunResult(true, process.ExitCode, false, error);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            throw;
        }
        catch (Win32Exception ex)
        {
            return new ScriptRunResult(false, null, false, ex.Message);
        }
        catch (InvalidOperationException ex)
        {
            return new ScriptRunResult(false, null, false, ex.Message);
        }
        finally
        {
            process?.Dispose();
        }
    }

    private static void KillProcessTree(Process process)
    {
        try
        {
            if (!process.HasExited)
            {
                process.Kill(entireProcessTree: true);
                process.WaitForExit(5000);
            }
        }
        catch (InvalidOperationException)
        {
        }
        catch (Win32Exception)
        {
        }
        catch (NotSupportedException)
        {
        }
    }

    private static async Task ObserveStreamsAsync(Task<string> stdoutTask, Task<string> stderrTask)
    {
        var drain = Task.WhenAll(stdoutTask, stderrTask);
        await Task.WhenAny(drain, Task.Delay(TimeSpan.FromSeconds(2))).ConfigureAwait(false);
    }
}
