using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;

namespace SceneSwitch.Infrastructure.Steam;

/// <summary>
/// Real Windows Steam backend using process enumeration, top-level window discovery,
/// WM_CLOSE, and ShellExecute on steam://open/bigpicture. Never terminates game processes.
/// </summary>
public sealed class SteamWin32Backend : ISteamBackend
{
    private const uint WmClose = 0x0010;
    private static readonly IntPtr HwndTopLevel = IntPtr.Zero;
    private static readonly IntPtr HwndMessage = new(-3);

    private readonly Dictionary<int, string> _processNamesByPid = new();

    public bool IsSteamProcessRunning()
    {
        _processNamesByPid.Clear();
        foreach (var process in Process.GetProcesses())
        {
            using (process)
            {
                var name = TryGetProcessName(process);
                if (string.IsNullOrEmpty(name))
                {
                    continue;
                }

                if (!_processNamesByPid.ContainsKey(process.Id))
                {
                    _processNamesByPid[process.Id] = name;
                }
            }
        }

        return _processNamesByPid.Values.Any(SteamBigPicturePolicy.IsSteamProcess);
    }

    public IReadOnlyList<SteamWindowInfo> GetVisibleTopLevelWindows()
    {
        var windows = new List<SteamWindowInfo>();
        EnumWindows(
            (handle, _) =>
            {
                if (!IsWindowVisible(handle))
                {
                    return true;
                }

                GetWindowThreadProcessId(handle, out var processId);
                var processName = _processNamesByPid.TryGetValue((int)processId, out var name)
                    ? name
                    : TryGetProcessNameById((int)processId);
                if (!SteamBigPicturePolicy.IsSteamProcess(processName) && !SteamBigPicturePolicy.IsSteamRelatedWindow(new SteamWindowInfo(handle, GetWindowTitle(handle), GetWindowClass(handle), (int)processId, processName ?? string.Empty)))
                {
                    return true;
                }

                var title = GetWindowTitle(handle);
                var className = GetWindowClass(handle);
                if (!SteamBigPicturePolicy.IsSteamRelatedWindow(new SteamWindowInfo(handle, title, className, (int)processId, processName ?? string.Empty)))
                {
                    return true;
                }

                windows.Add(new SteamWindowInfo(handle, title, className, (int)processId, processName ?? string.Empty));
                return true;
            },
            IntPtr.Zero);

        return windows;
    }

    public void SendClose(IntPtr windowHandle)
    {
        if (windowHandle == IntPtr.Zero)
        {
            throw new ArgumentException("Window handle cannot be zero.", nameof(windowHandle));
        }

        PostMessage(windowHandle, WmClose, IntPtr.Zero, IntPtr.Zero);
    }

    public void OpenBigPicture()
    {
        var startInfo = new ProcessStartInfo(SteamBigPicturePolicy.BigPictureUri)
        {
            UseShellExecute = true,
        };
        Process.Start(startInfo);
    }

    private static string? TryGetProcessName(Process process)
    {
        try
        {
            return process.ProcessName;
        }
        catch (InvalidOperationException)
        {
            return null;
        }
        catch (System.ComponentModel.Win32Exception)
        {
            return null;
        }
    }

    private static string? TryGetProcessNameById(int processId)
    {
        try
        {
            using var process = Process.GetProcessById(processId);
            return process.ProcessName;
        }
        catch (ArgumentException)
        {
            return null;
        }
        catch (InvalidOperationException)
        {
            return null;
        }
        catch (System.ComponentModel.Win32Exception)
        {
            return null;
        }
    }

    private static string GetWindowTitle(IntPtr handle)
    {
        var length = GetWindowTextLength(handle);
        if (length <= 0)
        {
            return string.Empty;
        }

        var builder = new StringBuilder(length + 1);
        _ = GetWindowText(handle, builder, builder.Capacity);
        return builder.ToString();
    }

    private static string GetWindowClass(IntPtr handle)
    {
        var builder = new StringBuilder(256);
        _ = GetClassName(handle, builder, builder.Capacity);
        return builder.ToString();
    }

    private delegate bool EnumWindowsProc(IntPtr handle, IntPtr lParam);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool EnumWindows(EnumWindowsProc callback, IntPtr lParam);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool IsWindowVisible(IntPtr handle);

    [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern int GetWindowText(IntPtr handle, StringBuilder text, int maxCount);

    [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern int GetWindowTextLength(IntPtr handle);

    [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern int GetClassName(IntPtr handle, StringBuilder className, int maxCount);

    [DllImport("user32.dll")]
    private static extern uint GetWindowThreadProcessId(IntPtr handle, out uint processId);

    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool PostMessage(IntPtr handle, uint message, IntPtr wParam, IntPtr lParam);
}
