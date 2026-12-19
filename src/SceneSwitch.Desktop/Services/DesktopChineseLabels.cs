using SceneSwitch.Domain.Contracts;
using SceneSwitch.Domain.Models;

namespace SceneSwitch.Desktop.Services;

/// <summary>
/// Central Simplified Chinese label mapping for desktop user-facing text. Machine tokens
/// (JSON keys, JSONL enum names, action ids, and scene ids) are never mutated here; only
/// their display strings are localized.
/// </summary>
public static class DesktopChineseLabels
{
    /// <summary>Maps a transition outcome to its Simplified Chinese display label.</summary>
    public static string FormatOutcome(TransitionOutcome outcome) => outcome switch
    {
        TransitionOutcome.Committed => "已完成",
        TransitionOutcome.CommittedWithWarnings => "已完成（含告警）",
        TransitionOutcome.NoOpAlreadySatisfied => "已处于目标状态",
        TransitionOutcome.DryRunPlanned => "预演计划",
        TransitionOutcome.PreflightFailed => "前置检查未通过",
        TransitionOutcome.RolledBackTimeout => "超时已回滚",
        TransitionOutcome.RolledBackCancelled => "已取消并回滚",
        TransitionOutcome.RolledBackError => "执行失败已回滚",
        TransitionOutcome.RollbackPartialFailure => "部分回滚失败",
        TransitionOutcome.RejectedBusy => "切换忙（已拒绝）",
        _ => outcome.ToString(),
    };

    /// <summary>Maps a raw JSONL outcome token to Chinese; unknown tokens fall back to the raw text.</summary>
    public static string FormatOutcomeName(string? rawOutcome)
    {
        if (string.IsNullOrWhiteSpace(rawOutcome))
        {
            return string.Empty;
        }

        return Enum.TryParse<TransitionOutcome>(rawOutcome.Trim(), ignoreCase: true, out var parsed)
            ? FormatOutcome(parsed)
            : rawOutcome.Trim();
    }

    /// <summary>Maps a Steam Big Picture mode to its Simplified Chinese display label.</summary>
    public static string FormatSteamMode(SteamBigPictureMode mode) => mode switch
    {
        SteamBigPictureMode.Open => "打开 Steam 大屏幕",
        SteamBigPictureMode.ExitWithoutKillingGames => "退出大屏幕（不杀游戏）",
        SteamBigPictureMode.Keep => "保持现状",
        _ => "保持现状",
    };

    /// <summary>Maps an action phase to Chinese.</summary>
    public static string FormatPhase(ActionPhase phase) => phase switch
    {
        ActionPhase.PreConfirm => "确认前",
        ActionPhase.PostConfirm => "确认后",
        _ => phase.ToString(),
    };

    /// <summary>Maps a raw JSONL phase token to Chinese; unknown tokens fall back to the raw text.</summary>
    public static string FormatPhaseName(string? rawPhase)
    {
        if (string.IsNullOrWhiteSpace(rawPhase))
        {
            return string.Empty;
        }

        return Enum.TryParse<ActionPhase>(rawPhase.Trim(), ignoreCase: true, out var parsed)
            ? FormatPhase(parsed)
            : rawPhase.Trim();
    }

    /// <summary>Maps a known action id to Chinese while preserving unknown ids unchanged.</summary>
    public static string FormatActionId(string? actionId)
    {
        var trimmed = actionId?.Trim() ?? string.Empty;
        return trimmed.ToLowerInvariant() switch
        {
            "display" => "显示",
            "audio" => "音频",
            "steam" => "Steam",
            "script" => "自定义脚本",
            "confirm" => "安全确认",
            _ => trimmed,
        };
    }

    /// <summary>Maps a step decision token from the transition log to Chinese.</summary>
    public static string FormatDecision(string? decision)
    {
        var trimmed = decision?.Trim() ?? string.Empty;
        return trimmed.ToLowerInvariant() switch
        {
            "preflight_ok" => "前置检查通过",
            "preflight_failed" => "前置检查未通过",
            "captured" => "已采集快照",
            "planned" => "计划变更",
            "skipped: already_satisfied" => "跳过（已满足）",
            "applied" => "已应用",
            "degraded" => "已降级（继续）",
            "failed" => "执行失败",
            "confirm_skipped" => "跳过确认",
            "confirmed" => "已确认",
            "timed_out" => "确认超时",
            "cancelled" => "已取消",
            "rolled_back" => "已回滚",
            "rollback_failed" => "回滚失败",
            _ => trimmed,
        };
    }

    /// <summary>Maps a JSONL execution mode token to Chinese.</summary>
    public static string FormatMode(string? mode) => (mode?.Trim().ToLowerInvariant()) switch
    {
        "real" => "实际切换",
        "dry-run" => "预演",
        "mock" => "模拟",
        "" => string.Empty,
        _ => mode?.Trim() ?? string.Empty,
    };
}
