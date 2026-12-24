using System.Diagnostics;
using SceneSwitch.Application;
using SceneSwitch.Domain.Contracts;
using SceneSwitch.Domain.Models;
using SceneSwitch.Infrastructure.Composition;
using SceneSwitch.Infrastructure.Logging;

namespace SceneSwitch.Desktop.Services;

/// <summary>Result of one desktop-initiated transition (dry-run or real) including the log write status.</summary>
public sealed record DesktopRunResult(
    TransitionReport Report,
    long DurationMs,
    bool DryRun,
    string? LogError,
    string LogPath)
{
    /// <summary>True when the transition or dry-run completed without an error outcome.</summary>
    public bool Succeeded => Report.Outcome is TransitionOutcome.DryRunPlanned
        or TransitionOutcome.NoOpAlreadySatisfied
        or TransitionOutcome.Committed
        or TransitionOutcome.CommittedWithWarnings;
}

/// <summary>
/// Composition helper that builds the real transition actions and orchestrator for the desktop app
/// and appends each run to the JSONL history log. All hardware side effects live in the
/// Infrastructure actions; this class only wires them together.
/// </summary>
public sealed class DesktopTransitionRunner
{
    private readonly JsonlTransitionLogger _logger;
    private readonly IConfirmationPrompt _confirmationPrompt;
    private readonly string _configPath;
    private readonly Func<SceneConfigFile, IConfirmationPrompt, TransitionOrchestrator> _orchestratorFactory;
    private readonly object _orchestratorLock = new();
    private TransitionOrchestrator? _cachedOrchestrator;
    private string[]? _cachedIgnoreDrivers;

    public DesktopTransitionRunner(
        JsonlTransitionLogger logger,
        IConfirmationPrompt confirmationPrompt,
        string configPath,
        Func<SceneConfigFile, IConfirmationPrompt, TransitionOrchestrator>? orchestratorFactory = null)
    {
        ArgumentNullException.ThrowIfNull(logger);
        ArgumentNullException.ThrowIfNull(confirmationPrompt);
        ArgumentException.ThrowIfNullOrWhiteSpace(configPath);
        _logger = logger;
        _confirmationPrompt = confirmationPrompt;
        _configPath = configPath;
        _orchestratorFactory = orchestratorFactory ?? CreateOrchestrator;
    }

    /// <summary>Builds the default real-action registry, including the optional PostConfirm custom script action.</summary>
    public static ActionRegistry CreateActionRegistry(SceneConfigFile config)
    {
        ArgumentNullException.ThrowIfNull(config);

        return new ActionRegistry(RealActionRegistryFactory.Create(config.Defaults.IgnoreDisplayDrivers));
    }

    /// <summary>Builds a fresh real-action orchestrator for the supplied configuration defaults.</summary>
    public static TransitionOrchestrator CreateOrchestrator(SceneConfigFile config, IConfirmationPrompt prompt)
    {
        ArgumentNullException.ThrowIfNull(config);
        ArgumentNullException.ThrowIfNull(prompt);

        return new TransitionOrchestrator(CreateActionRegistry(config), prompt);
    }

    /// <summary>
    /// Executes <paramref name="scene"/> through the transition orchestrator and appends the report
    /// to the JSONL transition log. The <paramref name="orchestratorOverride"/> is used by tests to
    /// drive the runner with fake actions.
    /// </summary>
    public async Task<DesktopRunResult> RunAsync(
        SceneConfigFile config,
        SceneDefinition scene,
        bool dryRun,
        TransitionOrchestrator? orchestratorOverride = null,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(config);
        ArgumentNullException.ThrowIfNull(scene);

        var orchestrator = orchestratorOverride ?? GetOrCreateOrchestrator(config);
        var stopwatch = Stopwatch.StartNew();
        var report = await orchestrator.ApplyAsync(scene, config.Defaults, dryRun, ct).ConfigureAwait(false);
        stopwatch.Stop();

        var mode = dryRun ? "dry-run" : "real";
        var logContext = new JsonlLogContext(mode, _configPath, stopwatch.ElapsedMilliseconds);
        var logResult = await _logger.AppendAsync(report, logContext, ct).ConfigureAwait(false);

        return new DesktopRunResult(
            report,
            stopwatch.ElapsedMilliseconds,
            dryRun,
            logResult.Succeeded ? null : logResult.Error,
            logResult.Path ?? _logger.LogPath);
    }

    private TransitionOrchestrator GetOrCreateOrchestrator(SceneConfigFile config)
    {
        var currentDrivers = config.Defaults.IgnoreDisplayDrivers?.ToArray() ?? [];
        lock (_orchestratorLock)
        {
            if (_cachedOrchestrator is not null &&
                _cachedIgnoreDrivers is not null &&
                _cachedIgnoreDrivers.SequenceEqual(currentDrivers, StringComparer.OrdinalIgnoreCase))
            {
                return _cachedOrchestrator;
            }

            // Rebuild only when IgnoreDisplayDrivers changes so concurrent runs reuse the same
            // TransitionOrchestrator instance and hit its RejectedBusy re-entrancy guard.
            _cachedIgnoreDrivers = currentDrivers;
            _cachedOrchestrator = _orchestratorFactory(config, _confirmationPrompt);
            return _cachedOrchestrator;
        }
    }
}

/// <summary>Formats a <see cref="TransitionReport"/> into a compact banner title and detail text.</summary>
public static class DesktopReportFormatter
{
    /// <summary>Returns a readable Simplified Chinese outcome title with the scene id.</summary>
    public static string FormatTitle(TransitionReport report, bool dryRun)
    {
        ArgumentNullException.ThrowIfNull(report);
        var prefix = dryRun ? "预演" : "切换";
        return $"{prefix} · {report.SceneId} · {DesktopChineseLabels.FormatOutcome(report.Outcome)}";
    }

    /// <summary>Builds a multi-line detail summary with warnings, errors, and step decisions.</summary>
    public static string FormatDetail(TransitionReport report, long durationMs, bool isErrorBanner)
    {
        ArgumentNullException.ThrowIfNull(report);
        var lines = new List<string>
        {
            $"切换 {report.TransitionId} 已完成，耗时 {durationMs} ms，结果：{DesktopChineseLabels.FormatOutcome(report.Outcome)}。",
        };

        if (report.Warnings.Count > 0)
        {
            lines.Add("告警: " + string.Join(" | ", report.Warnings));
        }

        if (report.Errors.Count > 0)
        {
            lines.Add("错误: " + string.Join(" | ", report.Errors));
        }

        var stepSummary = report.Steps
            .Select(s => $"{DesktopChineseLabels.FormatActionId(s.ActionId)}:{DesktopChineseLabels.FormatDecision(s.Decision)}")
            .ToArray();
        if (stepSummary.Length > 0)
        {
            lines.Add("步骤: " + string.Join(", ", stepSummary));
        }

        if (isErrorBanner)
        {
            lines.Add("结果未成功；请在「切换历史」查看完整详情。");
        }

        return string.Join(Environment.NewLine, lines);
    }

    /// <summary>True when the outcome represents a failed, rolled-back, partial, or busy attempt.</summary>
    public static bool IsErrorOutcome(TransitionOutcome outcome) => outcome is
        TransitionOutcome.PreflightFailed or
        TransitionOutcome.RolledBackTimeout or
        TransitionOutcome.RolledBackCancelled or
        TransitionOutcome.RolledBackError or
        TransitionOutcome.RollbackPartialFailure or
        TransitionOutcome.RejectedBusy;
}
