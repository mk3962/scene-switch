using System.Collections;
using System.Resources;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace SceneSwitch.Desktop.Interop;

/// <summary>
/// Loads the embedded multi-size application icon (<c>Assets/app.ico</c>) for WPF windows and the
/// WinForms tray icon. Every failure is swallowed and falls back to the stock application icon so a
/// missing or malformed resource can never crash startup or unit tests without a WPF Application.
/// </summary>
public static class AppIconLoader
{
    /// <summary>WPF pack URI of the icon resource embedded in the desktop assembly.</summary>
    public const string PackUri = "pack://application:,,,/SceneSwitch.Desktop;component/Assets/app.ico";

    /// <summary>Manifest name of the generated WPF resource bundle holding the icon.</summary>
    private const string ResourceBundleName = "SceneSwitch.Desktop.g.resources";

    /// <summary>Resource key inside the WPF resource bundle.</summary>
    private const string ResourceKey = "assets/app.ico";

    /// <summary>
    /// Loads the icon as a frozen WPF <see cref="ImageSource"/> suitable for <see cref="Window.Icon"/>.
    /// Returns the largest decoded frame, or null (never throws) when the resource cannot be decoded.
    /// </summary>
    public static ImageSource? TryLoadImageSource()
    {
        try
        {
            using var stream = OpenIconStream();
            if (stream is null)
            {
                return null;
            }

            var decoder = new IconBitmapDecoder(
                stream,
                BitmapCreateOptions.PreservePixelFormat,
                BitmapCacheOption.OnLoad);
            ImageSource? largest = null;
            var largestSize = 0;
            foreach (var frame in decoder.Frames)
            {
                var size = Math.Max(frame.PixelWidth, frame.PixelHeight);
                if (size > largestSize)
                {
                    largestSize = size;
                    largest = frame;
                }
            }

            largest?.Freeze();
            return largest;
        }
        catch (Exception)
        {
            return null;
        }
    }

    /// <summary>
    /// Loads a private <see cref="System.Drawing.Icon"/> copy for the tray icon, falling back to the
    /// shared <see cref="System.Drawing.SystemIcons.Application"/>. Prefer the overload reporting
    /// ownership so the caller only disposes icons it created.
    /// </summary>
    public static System.Drawing.Icon TryLoadDrawingIcon() => TryLoadDrawingIcon(out _);

    /// <summary>
    /// Loads a private <see cref="System.Drawing.Icon"/> copy and reports through
    /// <paramref name="ownsIcon"/> whether the caller owns the handle. When false the returned icon is
    /// the shared <see cref="System.Drawing.SystemIcons.Application"/> and must not be disposed.
    /// </summary>
    public static System.Drawing.Icon TryLoadDrawingIcon(out bool ownsIcon)
    {
        ownsIcon = false;
        try
        {
            using var stream = OpenIconStream();
            if (stream is null)
            {
                return System.Drawing.SystemIcons.Application;
            }

            // Clone so the returned icon owns an independent HICON after the source stream is closed.
            using var decoded = new System.Drawing.Icon(stream);
            var copy = (System.Drawing.Icon)decoded.Clone();
            ownsIcon = true;
            return copy;
        }
        catch (Exception)
        {
            return System.Drawing.SystemIcons.Application;
        }
    }

    private static Stream? OpenIconStream()
    {
        // Primary path: read the compiled WPF resource bundle directly so loading works without a
        // running WPF Application instance (unit tests, headless diagnostics).
        try
        {
            var assembly = typeof(AppIconLoader).Assembly;
            using var bundle = assembly.GetManifestResourceStream(ResourceBundleName);
            if (bundle is not null)
            {
                using var reader = new ResourceReader(bundle);
                foreach (DictionaryEntry entry in reader)
                {
                    if (entry.Key is string key &&
                        string.Equals(key, ResourceKey, StringComparison.OrdinalIgnoreCase) &&
                        entry.Value is Stream payload)
                    {
                        var buffer = new MemoryStream();
                        payload.CopyTo(buffer);
                        buffer.Position = 0;
                        payload.Dispose();
                        return buffer;
                    }
                }
            }
        }
        catch (Exception)
        {
            // Fall through to the pack URI path below.
        }

        try
        {
            var uri = new Uri(PackUri, UriKind.Absolute);
            var info = System.Windows.Application.GetResourceStream(uri);
            return info?.Stream;
        }
        catch (Exception)
        {
            return null;
        }
    }
}
