using SceneSwitch.Domain.Models;

namespace SceneSwitch.Infrastructure.Steam;

/// <summary>Description of a visible top-level window used by Steam Big Picture detection.</summary>
/// <param name="Handle">Native window handle (HWND).</param>
/// <param name="Title">Window title text.</param>
/// <param name="ClassName">Win32 window class name.</param>
/// <param name="ProcessId">Owning process ID.</param>
/// <param name="ProcessName">Owning process name (e.g. steam, steamwebhelper).</param>
/// <param name="IsVisible">Whether the window is visible.</param>
public sealed record SteamWindowInfo(
    IntPtr Handle,
    string Title,
    string ClassName,
    int ProcessId,
    string ProcessName,
    bool IsVisible = true)
{
    public string DisplayText =>
        string.IsNullOrWhiteSpace(Title)
            ? $"<untitled> [class={ClassName}, pid={ProcessId}, process={ProcessName}]"
            : $"{Title} [class={ClassName}, pid={ProcessId}, process={ProcessName}]";
}

/// <summary>Outcome classification for a Steam Big Picture policy evaluation.</summary>
public enum SteamPolicyStatus
{
    Skipped,
    Succeeded,
    Degraded,
}

/// <summary>Decision produced by <see cref="SteamBigPicturePolicy"/> for a single mode and observation.</summary>
public sealed record SteamPolicyDecision(
    SteamPolicyStatus Status,
    string Message,
    IReadOnlyList<SteamWindowInfo> WindowsToClose,
    IReadOnlyList<SteamWindowInfo> CandidateWindows,
    bool ShouldOpenBigPicture,
    bool IsBigPictureActive)
{
    public string OutcomeName => Status switch
    {
        SteamPolicyStatus.Skipped => "skipped",
        SteamPolicyStatus.Succeeded => "succeeded",
        SteamPolicyStatus.Degraded => "degraded",
        _ => "unknown",
    };
}

/// <summary>Anti-corruption boundary around Win32 process, window enumeration, and Steam URI launch APIs.</summary>
public interface ISteamBackend
{
    /// <summary>Returns true when a real <c>steam</c> or <c>steamwebhelper</c> process is running.</summary>
    bool IsSteamProcessRunning();

    /// <summary>Enumerates visible top-level windows with their owning process metadata.</summary>
    IReadOnlyList<SteamWindowInfo> GetVisibleTopLevelWindows();

    /// <summary>Sends WM_CLOSE to a top-level window without terminating its process.</summary>
    void SendClose(IntPtr windowHandle);

    /// <summary>Launches <c>steam://open/bigpicture</c> through the shell.</summary>
    void OpenBigPicture();
}

/// <summary>
/// Pure Steam Big Picture decision logic. Relies on real processes and top-level windows
/// rather than the registry RunningAppID, and never kills game processes.
/// </summary>
public static class SteamBigPicturePolicy
{
    public const string BigPictureUri = "steam://open/bigpicture";
    private const string MainClientWindowClass = "CefBrowserWindow";

    /// <summary>Evaluates the desired mode against the observed Steam process/window state.</summary>
    public static SteamPolicyDecision Evaluate(
        SteamBigPictureMode mode,
        bool steamProcessRunning,
        IReadOnlyList<SteamWindowInfo> windows)
    {
        ArgumentNullException.ThrowIfNull(windows);

        var bigPictureWindows = windows.Where(IsBigPictureWindow).ToList();
        var candidateWindows = windows
            .Where(w => IsSteamRelatedWindow(w) && !IsBigPictureWindow(w) && !IsKnownMainClientWindow(w))
            .ToList();

        return mode switch
        {
            SteamBigPictureMode.Keep => new SteamPolicyDecision(
                SteamPolicyStatus.Skipped,
                "big_picture policy is none; nothing to do.",
                [],
                [],
                ShouldOpenBigPicture: false,
                IsBigPictureActive: bigPictureWindows.Count > 0),

            SteamBigPictureMode.Open => EvaluateOpen(steamProcessRunning, bigPictureWindows, candidateWindows),

            SteamBigPictureMode.ExitWithoutKillingGames => EvaluateExit(steamProcessRunning, bigPictureWindows, candidateWindows),

            _ => new SteamPolicyDecision(
                SteamPolicyStatus.Degraded,
                $"Unsupported Steam Big Picture mode '{mode}'.",
                [],
                candidateWindows,
                ShouldOpenBigPicture: false,
                IsBigPictureActive: bigPictureWindows.Count > 0),
        };
    }

    /// <summary>Heuristic detection of a Steam Big Picture top-level window (verified on real hardware 2026-12-19).</summary>
    public static bool IsBigPictureWindow(SteamWindowInfo window)
    {
        ArgumentNullException.ThrowIfNull(window);
        if (!window.IsVisible)
        {
            return false;
        }

        if (!IsSteamProcess(window.ProcessName))
        {
            return false;
        }

        var title = window.Title ?? string.Empty;
        var className = window.ClassName ?? string.Empty;

        if (title.Contains("big picture", StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        if (className.Contains("bigpicture", StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        // SDL_app is the classic Big Picture window class; process ownership is already verified above.
        // Real-hardware observation (2026-12-19): the Chinese Big Picture window
        // "Steam 大屏幕模式" reports class=SDL_app and process=steamwebhelper, so the SDL_app
        // check below also covers localized titles that do not contain the English "big picture" text.
        return string.Equals(className, "SDL_app", StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>Windows owned by Steam or carrying Steam/Big Picture identifiers.</summary>
    public static bool IsSteamRelatedWindow(SteamWindowInfo window)
    {
        ArgumentNullException.ThrowIfNull(window);
        if (!window.IsVisible)
        {
            return false;
        }

        // Only windows owned by a Steam process are ever considered; non-Steam windows are never touched.
        return IsSteamProcess(window.ProcessName);
    }

    /// <summary>Recognizes the normal desktop Steam client window so it is never treated as Big Picture.</summary>
    public static bool IsKnownMainClientWindow(SteamWindowInfo window)
    {
        ArgumentNullException.ThrowIfNull(window);
        if (!IsSteamProcess(window.ProcessName))
        {
            return false;
        }

        var className = window.ClassName ?? string.Empty;
        var title = window.Title ?? string.Empty;
        return string.Equals(className, MainClientWindowClass, StringComparison.OrdinalIgnoreCase) ||
               (string.Equals(title, "Steam", StringComparison.OrdinalIgnoreCase) &&
                !string.Equals(className, "SDL_app", StringComparison.OrdinalIgnoreCase));
    }

    public static bool IsSteamProcess(string? processName)
    {
        if (string.IsNullOrWhiteSpace(processName))
        {
            return false;
        }

        return string.Equals(processName, "steam", StringComparison.OrdinalIgnoreCase) ||
               string.Equals(processName, "steamwebhelper", StringComparison.OrdinalIgnoreCase);
    }

    private static SteamPolicyDecision EvaluateOpen(
        bool steamProcessRunning,
        IReadOnlyList<SteamWindowInfo> bigPictureWindows,
        IReadOnlyList<SteamWindowInfo> candidateWindows)
    {
        if (bigPictureWindows.Count > 0)
        {
            return new SteamPolicyDecision(
                SteamPolicyStatus.Skipped,
                $"Big Picture already open ({string.Join("; ", bigPictureWindows.Select(w => w.DisplayText))}); skipped.",
                [],
                candidateWindows,
                ShouldOpenBigPicture: false,
                IsBigPictureActive: true);
        }

        var message = steamProcessRunning
            ? $"Launching {BigPictureUri} (Steam process is running)."
            : $"Launching {BigPictureUri} (Steam will be started by the shell).";

        return new SteamPolicyDecision(
            SteamPolicyStatus.Succeeded,
            message,
            [],
            candidateWindows,
            ShouldOpenBigPicture: true,
            IsBigPictureActive: false);
    }

    private static SteamPolicyDecision EvaluateExit(
        bool steamProcessRunning,
        IReadOnlyList<SteamWindowInfo> bigPictureWindows,
        IReadOnlyList<SteamWindowInfo> candidateWindows)
    {
        if (!steamProcessRunning && bigPictureWindows.Count == 0)
        {
            return new SteamPolicyDecision(
                SteamPolicyStatus.Skipped,
                "Steam process is not running; Big Picture exit already satisfied.",
                [],
                candidateWindows,
                ShouldOpenBigPicture: false,
                IsBigPictureActive: false);
        }

        if (bigPictureWindows.Count > 0)
        {
            if (bigPictureWindows.Count > 1)
            {
                return new SteamPolicyDecision(
                    SteamPolicyStatus.Degraded,
                    $"Multiple suspected Big Picture windows found; refusing to guess. Candidates: {string.Join("; ", bigPictureWindows.Select(w => w.DisplayText))}",
                    [],
                    bigPictureWindows.Concat(candidateWindows).ToList(),
                    ShouldOpenBigPicture: false,
                    IsBigPictureActive: true);
            }

            return new SteamPolicyDecision(
                SteamPolicyStatus.Succeeded,
                $"Sending WM_CLOSE to Big Picture window(s): {string.Join("; ", bigPictureWindows.Select(w => w.DisplayText))} (no game process is killed).",
                bigPictureWindows,
                candidateWindows,
                ShouldOpenBigPicture: false,
                IsBigPictureActive: true);
        }

        if (candidateWindows.Count > 0)
        {
            return new SteamPolicyDecision(
                SteamPolicyStatus.Degraded,
                $"Steam process is running but no Big Picture window matched uniquely; observed candidates: {string.Join("; ", candidateWindows.Select(w => w.DisplayText))}",
                [],
                candidateWindows,
                ShouldOpenBigPicture: false,
                IsBigPictureActive: false);
        }

        return new SteamPolicyDecision(
            SteamPolicyStatus.Skipped,
            "No Big Picture window detected; exit already satisfied.",
            [],
            candidateWindows,
            ShouldOpenBigPicture: false,
            IsBigPictureActive: false);
    }
}
