using System.Windows;
using System.ComponentModel;
using System.Windows.Media;
using SceneSwitch.Desktop.Interop;
using SceneSwitch.Desktop.Services;
using SceneSwitch.Desktop.ViewModels;

namespace SceneSwitch.Desktop;

/// <summary>
/// Main shell window: DWM dark/Mica backdrop, navigation rail, bootstrap banner, and page host.
/// Closing the window hides it to the tray unless <see cref="AllowExit"/> is set for a real exit.
/// </summary>
public partial class MainWindow : Window
{
    private readonly MainViewModel _viewModel;

    /// <summary>When true, Closing really closes the window; otherwise it hides to the tray.</summary>
    public bool AllowExit { get; set; }

    /// <summary>Raised after the window hid itself to the tray on a user close request.</summary>
    public event Action? HiddenToTray;

    public MainWindow(MainViewModel viewModel)
    {
        ArgumentNullException.ThrowIfNull(viewModel);
        _viewModel = viewModel;
        DataContext = viewModel;
        InitializeComponent();
        Icon = AppIconLoader.TryLoadImageSource();

        // Apply dark title bar + Mica and fall back to the opaque dark surface when unsupported.
        DwmBackdropHelper.Attach(this, OnMicaApplied);

        Loaded += OnLoaded;
    }

    /// <summary>Applies the Mica-dependent background: translucent overlay when active, opaque dark otherwise.</summary>
    internal void OnMicaApplied(bool micaApplied)
    {
        var resourceKey = micaApplied ? "MicaOverlayBrush" : "AppBackgroundBrush";
        if (TryFindResource(resourceKey) is Brush brush)
        {
            RootSurface.Background = brush;
        }
    }

    private async void OnLoaded(object sender, RoutedEventArgs e)
    {
        Loaded -= OnLoaded;
        try
        {
            await _viewModel.InitializeAsync();
        }
        catch (Exception ex)
        {
            MessageBox.Show(
                $"初始化界面时发生错误: {ex.Message}",
                "SceneSwitch",
                MessageBoxButton.OK,
                MessageBoxImage.Error);
        }
    }

    private void OnMinimizeClick(object sender, RoutedEventArgs e) => SystemCommands.MinimizeWindow(this);

    private void OnMaximizeClick(object sender, RoutedEventArgs e)
    {
        if (WindowState == WindowState.Maximized)
        {
            SystemCommands.RestoreWindow(this);
        }
        else
        {
            SystemCommands.MaximizeWindow(this);
        }
    }

    private void OnCloseClick(object sender, RoutedEventArgs e) => Close();

    /// <summary>Brings the window back from the tray, restoring it if minimized and activating it.</summary>
    public void ShowFromTray()
    {
        if (!IsVisible)
        {
            Show();
        }

        if (WindowState == WindowState.Minimized)
        {
            WindowState = WindowState.Normal;
        }

        Activate();
        Topmost = true;
        Topmost = false;
        Focus();
    }

    /// <inheritdoc />
    protected override void OnClosing(CancelEventArgs e)
    {
        if (!AllowExit)
        {
            // Closing the window only hides it; the tray keeps the app resident until Exit is chosen.
            e.Cancel = true;
            Hide();
            HiddenToTray?.Invoke();
            return;
        }

        base.OnClosing(e);
    }
}
