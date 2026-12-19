using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Windows.Interop;
using SceneSwitch.Application.Hotkeys;

namespace SceneSwitch.Desktop.Interop;

/// <summary>Outcome of registering one hotkey with Win32 <c>RegisterHotKey</c>.</summary>
public sealed record HotkeyRegistrationResult(bool Success, int Id, int ErrorCode, string? Error)
{
    /// <summary>Builds a successful registration result carrying the assigned hotkey id.</summary>
    public static HotkeyRegistrationResult Ok(int id) => new(true, id, 0, null);

    /// <summary>Builds a failed registration result carrying the Win32 error code and readable reason.</summary>
    public static HotkeyRegistrationResult Failed(int errorCode, string error) => new(false, 0, errorCode, error);
}

/// <summary>
/// Owns a hidden message-only <see cref="HwndSource"/> that receives <c>WM_HOTKEY</c> messages
/// and exposes failure-tolerant Win32 <c>RegisterHotKey</c>/<c>UnregisterHotKey</c> registration.
/// Registration conflicts are returned as readable results and never crash the application.
/// </summary>
public sealed class GlobalHotkeyHost : IDisposable
{
    /// <summary>Win32 <c>WM_HOTKEY</c> message identifier.</summary>
    internal const int WmHotkey = 0x0312;

    /// <summary>Win32 <c>HWND_MESSAGE</c> pseudo-handle for message-only windows.</summary>
    internal static readonly IntPtr HwndMessage = new(-3);

    private const uint ModNoRepeat = 0x4000;
    private const int ErrorHotkeyAlreadyRegistered = 1409;
    private const int ErrorInvalidHotkey = 1401;

    private readonly Dictionary<string, int> _idsByName = new(StringComparer.Ordinal);
    private readonly Dictionary<int, (string Name, HotkeyBinding Binding)> _registrationsById = new();
    private readonly HwndSourceHook _hook;
    private HwndSource? _source;
    private IntPtr _handle;
    private int _nextId = 1;
    private bool _disposed;

    /// <summary>Raised on the owning dispatcher thread with the pressed hotkey id.</summary>
    public event Action<int>? HotkeyPressed;

    /// <summary>Creates the hidden message-only window used to receive <c>WM_HOTKEY</c> notifications.</summary>
    public GlobalHotkeyHost(string windowTitle = "SceneSwitchHotkeyHost")
    {
        var title = string.IsNullOrWhiteSpace(windowTitle) ? "SceneSwitchHotkeyHost" : windowTitle;
        var parameters = new HwndSourceParameters(title)
        {
            ParentWindow = HwndMessage,
            WindowStyle = 0,
            ExtendedWindowStyle = 0,
            PositionX = 0,
            PositionY = 0,
            Width = 0,
            Height = 0,
        };

        _source = new HwndSource(parameters);
        _handle = _source.Handle;
        _hook = WndProc;
        _source.AddHook(_hook);
    }

    /// <summary>True when the hidden message-only window handle exists.</summary>
    public bool HasHandle => _handle != IntPtr.Zero && !_disposed;

    /// <summary>Hotkey names that are currently registered successfully.</summary>
    public IReadOnlyCollection<string> RegisteredNames => _idsByName.Keys.ToArray();

    /// <summary>Returns the registered hotkey name for <paramref name="id"/>, or null when unknown.</summary>
    public string? GetName(int id) => _registrationsById.TryGetValue(id, out var registration) ? registration.Name : null;

    /// <summary>
    /// Attempts to register <paramref name="binding"/> under <paramref name="name"/>.
    /// A conflicting or invalid hotkey returns a failed result with a readable reason and never throws.
    /// </summary>
    public HotkeyRegistrationResult TryRegister(string name, HotkeyBinding binding)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        ArgumentNullException.ThrowIfNull(binding);

        if (_disposed)
        {
            return HotkeyRegistrationResult.Failed(0, "热键宿主已释放。");
        }

        if (_handle == IntPtr.Zero)
        {
            return HotkeyRegistrationResult.Failed(0, "热键宿主窗口句柄尚未创建。");
        }

        if (_idsByName.ContainsKey(name))
        {
            return HotkeyRegistrationResult.Failed(0, $"热键名称 '{name}' 已注册。");
        }

        var modifiers = binding.Modifiers;
        if ((modifiers & ModNoRepeat) == 0)
        {
            modifiers |= ModNoRepeat;
        }

        var id = _nextId++;
        if (!RegisterHotKey(_handle, id, modifiers, binding.VirtualKey))
        {
            var errorCode = Marshal.GetLastWin32Error();
            return HotkeyRegistrationResult.Failed(errorCode, DescribeRegistrationError(name, binding, errorCode));
        }

        _idsByName[name] = id;
        _registrationsById[id] = (name, binding);
        return HotkeyRegistrationResult.Ok(id);
    }

    /// <summary>Unregisters one hotkey by id; returns true when it was registered and removed.</summary>
    public bool Unregister(int id)
    {
        if (!_registrationsById.Remove(id, out var registration))
        {
            return false;
        }

        _idsByName.Remove(registration.Name);
        if (_handle != IntPtr.Zero)
        {
            try
            {
                UnregisterHotKey(_handle, id);
            }
            catch (Exception)
            {
                // Unregistering is best-effort during shutdown and conflict recovery.
            }
        }

        return true;
    }

    /// <summary>Unregisters every hotkey owned by this host without destroying the window.</summary>
    public void UnregisterAll()
    {
        foreach (var id in _registrationsById.Keys.ToArray())
        {
            if (_handle != IntPtr.Zero)
            {
                try
                {
                    UnregisterHotKey(_handle, id);
                }
                catch (Exception)
                {
                    // Keep unregistering the remaining hotkeys.
                }
            }
        }

        _registrationsById.Clear();
        _idsByName.Clear();
    }

    /// <inheritdoc />
    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        UnregisterAll();

        var source = _source;
        _source = null;
        _handle = IntPtr.Zero;
        if (source is not null)
        {
            try
            {
                source.RemoveHook(_hook);
                source.Dispose();
            }
            catch (Exception)
            {
                // The window may already be gone during shutdown.
            }
        }

        GC.SuppressFinalize(this);
    }

    private IntPtr WndProc(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        if (msg == WmHotkey)
        {
            var id = unchecked((int)wParam.ToInt64());
            handled = true;
            HotkeyPressed?.Invoke(id);
        }

        return IntPtr.Zero;
    }

    private static string DescribeRegistrationError(string name, HotkeyBinding binding, int errorCode)
    {
        var reason = errorCode switch
        {
            ErrorHotkeyAlreadyRegistered => "该热键已被其他应用注册",
            ErrorInvalidHotkey => "热键组合无效",
            _ => new Win32Exception(errorCode).Message,
        };
        return $"注册热键 '{name}'（{binding.Normalized}）失败: {reason}（Win32 错误码 {errorCode}）。";
    }

    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool RegisterHotKey(IntPtr hWnd, int id, uint fsModifiers, uint vk);

    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool UnregisterHotKey(IntPtr hWnd, int id);
}
