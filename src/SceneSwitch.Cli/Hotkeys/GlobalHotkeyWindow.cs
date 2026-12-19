using System.ComponentModel;
using System.Runtime.InteropServices;
using SceneSwitch.Application.Hotkeys;

namespace SceneSwitch.Cli.Hotkeys;

/// <summary>Outcome of registering one hotkey with Win32 <c>RegisterHotKey</c>.</summary>
public sealed record HotkeyRegistrationResult(bool Success, int ErrorCode, string? Error)
{
    public static HotkeyRegistrationResult Ok() => new(true, 0, null);

    public static HotkeyRegistrationResult Failed(int errorCode, string error) => new(false, errorCode, error);
}

/// <summary>
/// Hidden message-only window that owns Win32 global hotkey registrations and raises
/// <see cref="HotkeyPressed"/> when a registered combination is pressed anywhere on the desktop.
/// Registration conflicts are reported through <see cref="TryRegister"/> instead of throwing.
/// </summary>
public sealed class GlobalHotkeyWindow : NativeWindow, IDisposable
{
    private const int WmHotkey = 0x0312;
    private const uint ModNoRepeat = 0x4000;
    private const int ErrorHotkeyAlreadyRegistered = 1409;
    private const int ErrorInvalidHotkey = 1401;

    private static readonly IntPtr HwndMessage = new(-3);

    private readonly Dictionary<string, int> _registeredIdsByName = new(StringComparer.Ordinal);
    private readonly Dictionary<int, (string Name, HotkeyBinding Binding)> _registeredById = new();
    private int _nextId = 1;
    private bool _disposed;

    /// <summary>Raised on the window thread when a registered hotkey is pressed; the argument is the caller's hotkey name.</summary>
    public event Action<string>? HotkeyPressed;

    /// <summary>Creates the hidden message-only window used to receive <c>WM_HOTKEY</c> notifications.</summary>
    public GlobalHotkeyWindow()
    {
        var createParams = new CreateParams
        {
            Caption = "SceneSwitchHotkeyWindow",
            Parent = HwndMessage,
            Style = 0,
            ExStyle = 0,
            X = 0,
            Y = 0,
            Width = 0,
            Height = 0,
        };
        CreateHandle(createParams);
    }

    /// <summary>True when the underlying message-only window handle exists.</summary>
    public bool HasWindowHandle => Handle != IntPtr.Zero;

    /// <summary>Hotkey names that are currently registered successfully.</summary>
    public IReadOnlyCollection<string> RegisteredNames => _registeredIdsByName.Keys.ToArray();

    /// <summary>
    /// Attempts to register <paramref name="binding"/> under <paramref name="name"/>.
    /// A conflicting hotkey returns a failed result with a readable reason and never throws.
    /// </summary>
    public HotkeyRegistrationResult TryRegister(string name, HotkeyBinding binding)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        ArgumentNullException.ThrowIfNull(binding);

        if (_disposed)
        {
            return HotkeyRegistrationResult.Failed(0, "The hotkey window has already been disposed.");
        }

        if (!HasWindowHandle)
        {
            return HotkeyRegistrationResult.Failed(0, "The hotkey window handle has not been created.");
        }

        if (_registeredIdsByName.ContainsKey(name))
        {
            return HotkeyRegistrationResult.Failed(0, $"Hotkey name '{name}' is already registered.");
        }

        var modifiers = binding.Modifiers;
        if ((modifiers & ModNoRepeat) == 0)
        {
            modifiers |= ModNoRepeat;
        }

        var id = _nextId++;
        var ok = RegisterHotKey(Handle, id, modifiers, binding.VirtualKey);
        if (!ok)
        {
            var errorCode = Marshal.GetLastWin32Error();
            return HotkeyRegistrationResult.Failed(errorCode, DescribeRegistrationError(name, binding, errorCode));
        }

        _registeredIdsByName[name] = id;
        _registeredById[id] = (name, binding);
        return HotkeyRegistrationResult.Ok();
    }

    /// <summary>Unregisters a previously registered hotkey by name; returns true when it was removed.</summary>
    public bool Unregister(string name)
    {
        if (!_registeredIdsByName.Remove(name, out var id))
        {
            return false;
        }

        _registeredById.Remove(id);

        if (HasWindowHandle)
        {
            UnregisterHotKey(Handle, id);
        }

        return true;
    }

    /// <summary>Unregisters every hotkey owned by this window without destroying the window.</summary>
    public void UnregisterAll()
    {
        foreach (var id in _registeredById.Keys.ToArray())
        {
            if (HasWindowHandle)
            {
                UnregisterHotKey(Handle, id);
            }
        }

        _registeredById.Clear();
        _registeredIdsByName.Clear();
    }

    /// <summary>Releases all registrations and destroys the hidden window handle.</summary>
    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        UnregisterAll();
        if (HasWindowHandle)
        {
            DestroyHandle();
        }

        GC.SuppressFinalize(this);
    }

    /// <inheritdoc />
    protected override void WndProc(ref Message m)
    {
        if (m.Msg == WmHotkey)
        {
            var id = unchecked((int)m.WParam.ToInt64());
            if (_registeredById.TryGetValue(id, out var registration))
            {
                HotkeyPressed?.Invoke(registration.Name);
            }

            return;
        }

        base.WndProc(ref m);
    }

    private static string DescribeRegistrationError(string name, HotkeyBinding binding, int errorCode)
    {
        var reason = errorCode switch
        {
            ErrorHotkeyAlreadyRegistered => "the hotkey is already registered by another application",
            ErrorInvalidHotkey => "the hotkey combination is not valid",
            _ => new Win32Exception(errorCode).Message,
        };
        return $"Failed to register hotkey '{name}' ({binding.Normalized}): {reason} (Win32 error {errorCode}).";
    }

    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool RegisterHotKey(IntPtr hWnd, int id, uint fsModifiers, uint vk);

    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool UnregisterHotKey(IntPtr hWnd, int id);
}
