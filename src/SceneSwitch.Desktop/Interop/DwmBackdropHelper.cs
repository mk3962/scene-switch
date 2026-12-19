using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;

namespace SceneSwitch.Desktop.Interop;

/// <summary>
/// Thin, failure-tolerant wrapper around <c>DwmSetWindowAttribute</c> for the dark title bar and
/// Windows 11 Mica backdrop. All DWM interop stays isolated inside this presentation-layer helper;
/// unsupported systems silently fall back to the plain dark background defined by the theme.
/// </summary>
public static class DwmBackdropHelper
{
    /// <summary>DWMWA_USE_IMMERSIVE_DARK_MODE (Windows 10 1809+ / Windows 11).</summary>
    internal const int DWMWA_USE_IMMERSIVE_DARK_MODE = 20;

    /// <summary>DWMWA_SYSTEMBACKDROP_TYPE (Windows 11 22H2+).</summary>
    internal const int DWMWA_SYSTEMBACKDROP_TYPE = 38;

    /// <summary>DWMSBT_MAINWINDOW selects the Mica backdrop.</summary>
    internal const int DWMSBT_MAINWINDOW = 2;

    private const int DarkModeEnabled = 1;
    private const int Succeeded = 0;

    [DllImport("dwmapi.dll", PreserveSig = true)]
    private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attribute, ref int attributeValue, int attributeSize);

    /// <summary>
    /// Attaches the DWM appearance callback to <paramref name="window"/>. When the window handle is
    /// not created yet the helper waits for <see cref="Window.SourceInitialized"/>; otherwise it
    /// applies immediately. <paramref name="onMicaApplied"/> receives whether Mica took effect.
    /// </summary>
    /// <returns>True when Mica is active right now; false when deferred, unsupported, or failed.</returns>
    public static bool Attach(Window window, Action<bool>? onMicaApplied = null)
    {
        ArgumentNullException.ThrowIfNull(window);

        var handle = GetHandle(window);
        if (handle != IntPtr.Zero)
        {
            var applied = Apply(handle);
            onMicaApplied?.Invoke(applied);
            return applied;
        }

        void OnSourceInitialized(object? sender, EventArgs e)
        {
            window.SourceInitialized -= OnSourceInitialized;
            var applied = Apply(GetHandle(window));
            onMicaApplied?.Invoke(applied);
        }

        window.SourceInitialized += OnSourceInitialized;
        return false;
    }

    /// <summary>
    /// Applies the dark title bar and Mica backdrop to an existing window handle.
    /// Returns false (never throws) when the handle is zero or the system does not support Mica.
    /// </summary>
    public static bool Apply(Window window)
    {
        ArgumentNullException.ThrowIfNull(window);
        return Apply(GetHandle(window));
    }

    /// <summary>Attempts the dark title bar only; returns true when DWM accepted the attribute.</summary>
    public static bool TryEnableDarkTitleBar(Window window)
    {
        ArgumentNullException.ThrowIfNull(window);
        try
        {
            var handle = GetHandle(window);
            if (handle == IntPtr.Zero)
            {
                return false;
            }

            var dark = DarkModeEnabled;
            return DwmSetWindowAttribute(handle, DWMWA_USE_IMMERSIVE_DARK_MODE, ref dark, sizeof(int)) == Succeeded;
        }
        catch (Exception)
        {
            return false;
        }
    }

    /// <summary>Attempts the Mica backdrop only; returns false when unsupported or the call fails.</summary>
    public static bool TryEnableMica(Window window)
    {
        ArgumentNullException.ThrowIfNull(window);
        try
        {
            var handle = GetHandle(window);
            if (handle == IntPtr.Zero)
            {
                return false;
            }

            var backdrop = DWMSBT_MAINWINDOW;
            return DwmSetWindowAttribute(handle, DWMWA_SYSTEMBACKDROP_TYPE, ref backdrop, sizeof(int)) == Succeeded;
        }
        catch (Exception)
        {
            return false;
        }
    }

    private static bool Apply(IntPtr handle)
    {
        if (handle == IntPtr.Zero)
        {
            return false;
        }

        try
        {
            var dark = DarkModeEnabled;
            _ = DwmSetWindowAttribute(handle, DWMWA_USE_IMMERSIVE_DARK_MODE, ref dark, sizeof(int));

            var backdrop = DWMSBT_MAINWINDOW;
            return DwmSetWindowAttribute(handle, DWMWA_SYSTEMBACKDROP_TYPE, ref backdrop, sizeof(int)) == Succeeded;
        }
        catch (Exception)
        {
            return false;
        }
    }

    private static IntPtr GetHandle(Window window)
    {
        try
        {
            return new WindowInteropHelper(window).Handle;
        }
        catch (Exception)
        {
            return IntPtr.Zero;
        }
    }
}
