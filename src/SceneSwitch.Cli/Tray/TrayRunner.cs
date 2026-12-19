using SceneSwitch.Application.Hotkeys;
using SceneSwitch.Domain.Models;
using SceneSwitch.Infrastructure.Config;
using SceneSwitch.Infrastructure.Logging;

namespace SceneSwitch.Cli.Tray;

/// <summary>
/// Entry point for the <c>tray</c> CLI subcommand. Enforces a single tray instance,
/// loads and validates the scene configuration, and runs the WinForms message loop on a dedicated STA thread.
/// </summary>
public static class TrayRunner
{
    private const string MutexName = @"Local\SceneSwitch.Tray";
    private const string BedroomSceneId = "bedroom-office";
    private const string LivingroomSceneId = "livingroom-game";

    /// <summary>Runs the tray application until the user selects Exit. Returns a process exit code.</summary>
    public static int Run(string configPath, string? logFilePath)
    {
        using var mutex = new Mutex(initiallyOwned: false, MutexName, out _);
        var acquired = false;
        try
        {
            try
            {
                acquired = mutex.WaitOne(0);
            }
            catch (AbandonedMutexException)
            {
                acquired = true;
            }

            if (!acquired)
            {
                Console.Error.WriteLine("scene-switch tray is already running (single instance 'Local\\SceneSwitch.Tray').");
                Console.Error.WriteLine("Use the existing tray icon's Exit menu before starting a second instance.");
                return 1;
            }

            var fullConfigPath = Path.GetFullPath(configPath);
            var repository = new JsonSceneRepository();
            SceneConfigFile config;
            try
            {
                config = repository.LoadAsync(fullConfigPath, CancellationToken.None).GetAwaiter().GetResult();
            }
            catch (Exception ex) when (ex is SceneConfigException or FileNotFoundException or DirectoryNotFoundException or IOException)
            {
                Console.Error.WriteLine($"Configuration error: {ex.Message}");
                return 2;
            }

            var validationError = ValidateForTray(config);
            if (validationError is not null)
            {
                Console.Error.WriteLine($"Tray configuration error: {validationError}");
                return 2;
            }

            var confirmParse = HotkeyParser.Parse(config.Hotkeys.ConfirmPending);
            var logger = new JsonlTransitionLogger(logFilePath);

            Console.WriteLine($"tray: config={fullConfigPath}");
            Console.WriteLine($"tray: log={logger.LogPath}");
            Console.WriteLine($"tray: {HotkeyParser.GetHotkeyStatus("switch_bedroom", config.Hotkeys.SwitchBedroom)}");
            Console.WriteLine($"tray: {HotkeyParser.GetHotkeyStatus("switch_livingroom", config.Hotkeys.SwitchLivingroom)}");
            Console.WriteLine($"tray: {HotkeyParser.GetHotkeyStatus("confirm_pending", config.Hotkeys.ConfirmPending)}");
            if (!confirmParse.Success)
            {
                Console.Error.WriteLine($"Warning: confirm_pending hotkey is invalid ({confirmParse.Error}); the dialog buttons remain clickable.");
            }

            Exception? threadException = null;
            var thread = new Thread(() =>
            {
                try
                {
                    try
                    {
                        System.Windows.Forms.Application.SetHighDpiMode(HighDpiMode.PerMonitorV2);
                    }
                    catch (InvalidOperationException)
                    {
                    }

                    System.Windows.Forms.Application.SetCompatibleTextRenderingDefault(false);
                    using var context = new TrayApplicationContext(config, fullConfigPath, logFilePath);
                    System.Windows.Forms.Application.Run(context);
                }
                catch (Exception ex)
                {
                    threadException = ex;
                }
            });
            thread.SetApartmentState(ApartmentState.STA);
            thread.Name = "SceneSwitch.Tray";
            thread.Start();
            thread.Join();

            if (threadException is not null)
            {
                Console.Error.WriteLine($"Tray terminated with an error: {threadException.Message}");
                return 1;
            }

            return 0;
        }
        finally
        {
            if (acquired)
            {
                try
                {
                    mutex.ReleaseMutex();
                }
                catch (ApplicationException)
                {
                }
            }
        }
    }

    /// <summary>
    /// Validates that the configuration has the required scenes for the tray menu and distinct valid switch hotkeys.
    /// Returns null when valid, otherwise a readable error message.
    /// </summary>
    public static string? ValidateForTray(SceneConfigFile config)
    {
        ArgumentNullException.ThrowIfNull(config);

        if (!config.Scenes.ContainsKey(BedroomSceneId))
        {
            return $"Missing required scene '{BedroomSceneId}'.";
        }

        if (!config.Scenes.ContainsKey(LivingroomSceneId))
        {
            return $"Missing required scene '{LivingroomSceneId}'.";
        }

        var validation = HotkeyParser.TryValidateDistinct(
            config.Hotkeys.SwitchBedroom,
            config.Hotkeys.SwitchLivingroom,
            out _,
            out _);
        if (!validation.IsValid)
        {
            return validation.Error;
        }

        return null;
    }
}
