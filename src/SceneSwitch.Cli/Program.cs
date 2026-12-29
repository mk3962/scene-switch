using System.Diagnostics;
using SceneSwitch.Application;
using SceneSwitch.Application.Scenes;
using SceneSwitch.Cli;
using SceneSwitch.Cli.Mock;
using SceneSwitch.Domain.Contracts;
using SceneSwitch.Domain.Models;
using SceneSwitch.Infrastructure.Audio;
using SceneSwitch.Infrastructure.Composition;
using SceneSwitch.Infrastructure.Config;
using SceneSwitch.Infrastructure.Display;
using SceneSwitch.Infrastructure.Logging;

if (args.Length == 0 || args[0] is "--help" or "-h" or "help")
{
    PrintUsage();
    return 0;
}

var command = args[0].ToLowerInvariant();

try
{
    switch (command)
    {
        case "list":
            return await RunListAsync(args[1..]);

        case "apply":
            return await RunApplyAsync(args[1..]);

        case "audio-list":
            return RunAudioList();

        case "display-list":
            return await RunDisplayListAsync(args[1..]);

        case "capture":
            return await RunCaptureAsync(args[1..]);

        case "delete":
            return await RunDeleteAsync(args[1..]);

        default:
            Console.Error.WriteLine($"Unknown command: '{args[0]}'.");
            PrintUsage();
            return 2;
    }
}
catch (SceneConfigException ex)
{
    Console.Error.WriteLine($"Configuration error: {ex.Message}");
    return 2;
}
catch (FileNotFoundException ex)
{
    Console.Error.WriteLine($"Configuration file not found: {ex.Message}");
    return 2;
}
catch (ArgumentException ex)
{
    Console.Error.WriteLine($"Invalid arguments: {ex.Message}");
    PrintUsage();
    return 2;
}
catch (DisplayConfigException ex)
{
    Console.Error.WriteLine($"Display configuration error: {ex.Message}");
    return 1;
}

static async Task<int> RunListAsync(string[] args)
{
    var useMock = false;
    string? configPath = null;
    for (var i = 0; i < args.Length; i++)
    {
        switch (args[i])
        {
            case "--mock":
                useMock = true;
                break;
            case "--config":
                configPath = ReadOptionValue(args, ref i, "--config");
                break;
            default:
                Console.Error.WriteLine($"Unknown option: '{args[i]}'.");
                return 2;
        }
    }

    SceneConfigFile config;
    string source;
    if (useMock && configPath is null)
    {
        config = MockData.CreateSampleConfig();
        source = "[MOCK MODE - Slice 4.1] Built-in scenes (matching docs/examples/scenes.example.json)";
    }
    else
    {
        var path = SceneConfigPaths.Resolve(configPath);
        var repository = new JsonSceneRepository();
        config = await repository.LoadAsync(path, CancellationToken.None);
        source = useMock
            ? $"[MOCK MODE - custom config] {Path.GetFullPath(path)}"
            : $"Config: {Path.GetFullPath(path)}";
    }

    Console.WriteLine(source);
    Console.WriteLine($"  schema_version: {config.SchemaVersion}");
    if (config.Scenes.Count == 0)
    {
        Console.WriteLine("  (no scenes configured)");
    }

    foreach (var scene in config.Scenes.Values)
    {
        var confirmText = scene.RequireConfirm
            ? $"confirm={scene.ConfirmTimeoutSecs ?? config.Defaults.ConfirmTimeoutSecs}s"
            : "confirm=off";
        Console.WriteLine($"  - {scene.Id,-18} {scene.DisplayName} ({confirmText}, displays={scene.Displays.Count}, steam={scene.Steam.BigPicture})");
    }

    return 0;
}

static async Task<int> RunApplyAsync(string[] args)
{
    if (args.Length == 0 || args[0].StartsWith("--", StringComparison.Ordinal))
    {
        Console.Error.WriteLine("Missing required <scene-id> argument.");
        PrintUsage();
        return 2;
    }

    var sceneId = args[0];
    var dryRun = false;
    var useMock = false;
    string? configPath = null;
    string? logFile = null;
    ConfirmDecision? confirmDecision = null;

    for (var i = 1; i < args.Length; i++)
    {
        switch (args[i])
        {
            case "--dry-run":
                dryRun = true;
                break;
            case "--mock":
                useMock = true;
                break;
            case "--config":
                configPath = ReadOptionValue(args, ref i, "--config");
                break;
            case "--log-file":
                logFile = ReadOptionValue(args, ref i, "--log-file");
                break;
            case "--confirm":
                confirmDecision = ConfirmDecision.Confirmed;
                break;
            case "--cancel":
                confirmDecision = ConfirmDecision.Cancelled;
                break;
            case "--timeout":
                confirmDecision = ConfirmDecision.TimedOut;
                break;
            default:
                Console.Error.WriteLine($"Unknown option: '{args[i]}'.");
                PrintUsage();
                return 2;
        }
    }

    SceneConfigFile config;
    ActionRegistry registry;
    IConfirmationPrompt prompt;
    string modeLabel;
    string? effectiveConfigPath;

    if (useMock)
    {
        if (configPath is null)
        {
            config = MockData.CreateSampleConfig();
            modeLabel = "MOCK MODE - Slice 4.4";
            effectiveConfigPath = null;
        }
        else
        {
            var repository = new JsonSceneRepository();
            config = await repository.LoadAsync(configPath, CancellationToken.None);
            modeLabel = "MOCK ACTIONS - custom config";
            effectiveConfigPath = Path.GetFullPath(configPath);
        }

        registry = new ActionRegistry(MockSwitchAction.CreateDefaultMockActions());
        prompt = new StaticConfirmationPrompt(confirmDecision ?? ConfirmDecision.Confirmed);
    }
    else
    {
        var path = SceneConfigPaths.Resolve(configPath);
        var repository = new JsonSceneRepository();
        config = await repository.LoadAsync(path, CancellationToken.None);
        effectiveConfigPath = Path.GetFullPath(path);
        registry = new ActionRegistry(RealActionRegistryFactory.Create(config.Defaults.IgnoreDisplayDrivers));
        prompt = confirmDecision is { } decision
            ? new StaticConfirmationPrompt(decision)
            : new ConsoleConfirmationPrompt();
        modeLabel = "REAL MODE - Slice 4.3";
    }

    if (!config.Scenes.TryGetValue(sceneId, out var target))
    {
        Console.Error.WriteLine($"Unknown scene '{sceneId}'. Run 'list' to see available scenes.");
        return 2;
    }

    var stopwatch = Stopwatch.StartNew();
    var orchestrator = new TransitionOrchestrator(registry, prompt);
    var report = await orchestrator.ApplyAsync(target, config.Defaults, dryRun);
    stopwatch.Stop();
    CliReportFormatter.PrintReport(report, dryRun, modeLabel);

    // Log only when explicitly requested or during a real (non-dry-run) apply, so dry-run smoke
    // tests never leave stray JSONL files on disk.
    var shouldLog = logFile is not null || (!dryRun && !useMock);
    if (shouldLog)
    {
        var logger = new JsonlTransitionLogger(logFile);
        var logContext = new JsonlLogContext(
            Mode: useMock ? "mock" : dryRun ? "dry-run" : "real",
            ConfigPath: effectiveConfigPath,
            DurationMs: stopwatch.ElapsedMilliseconds);
        var logResult = await logger.AppendAsync(report, logContext, CancellationToken.None);
        if (logResult.Succeeded)
        {
            Console.WriteLine($"Log     : {logResult.Path}");
        }
        else
        {
            Console.Error.WriteLine($"Warning: failed to write JSONL transition log ({logResult.Error}).");
        }
    }

    return CliReportFormatter.ToExitCode(report.Outcome);
}

static int RunAudioList()
{
    var backend = new CoreAudioBackend();
    var endpoints = backend.GetActiveRenderEndpoints();
    var defaults = backend.GetDefaultEndpoints();

    Console.WriteLine($"Active render endpoints: {endpoints.Count}");
    foreach (var endpoint in endpoints)
    {
        var roles = new List<string>();
        if (string.Equals(endpoint.Id, defaults.ConsoleId, StringComparison.OrdinalIgnoreCase))
        {
            roles.Add("Console");
        }

        if (string.Equals(endpoint.Id, defaults.MultimediaId, StringComparison.OrdinalIgnoreCase))
        {
            roles.Add("Multimedia");
        }

        if (string.Equals(endpoint.Id, defaults.CommunicationsId, StringComparison.OrdinalIgnoreCase))
        {
            roles.Add("Comm");
        }

        var suffix = roles.Count > 0 ? $" [DEFAULT: {string.Join(", ", roles)}]" : string.Empty;
        Console.WriteLine($"  - {endpoint.DisplayName}{suffix}");
        Console.WriteLine($"      id      : {endpoint.Id}");
        Console.WriteLine($"      core    : {endpoint.CoreName}");
        Console.WriteLine($"      adapter : {endpoint.EffectiveAdapterName ?? "(unknown)"}");
    }

    Console.WriteLine($"Defaults: Console={defaults.ConsoleId ?? "(none)"}, Multimedia={defaults.MultimediaId ?? "(none)"}, Comm={defaults.CommunicationsId ?? "(none)"}");
    return 0;
}

static async Task<int> RunDisplayListAsync(string[] args)
{
    string? configPath = null;
    for (var i = 0; i < args.Length; i++)
    {
        switch (args[i])
        {
            case "--config":
                configPath = ReadOptionValue(args, ref i, "--config");
                break;
            default:
                Console.Error.WriteLine($"Unknown option: '{args[i]}'.");
                return 2;
        }
    }

    TransitionDefaults defaults;
    var path = SceneConfigPaths.Resolve(configPath);
    if (File.Exists(path))
    {
        var repository = new JsonSceneRepository();
        var config = await repository.LoadAsync(path, CancellationToken.None);
        defaults = config.Defaults;
    }
    else
    {
        defaults = new TransitionDefaults(
            ConfirmTimeoutSecs: 15,
            AudioWaitTimeoutSecs: 8,
            IgnoreDisplayDrivers: ["Virtual Display Driver"]);
    }

    CliInspectionCommands.PrintDisplayList(defaults);
    return 0;
}

static async Task<int> RunCaptureAsync(string[] args)
{
    if (args.Length == 0 || args[0].StartsWith("--", StringComparison.Ordinal))
    {
        Console.Error.WriteLine("Missing required <scene-id> argument.");
        PrintUsage();
        return 2;
    }

    var sceneId = args[0];
    string? outputPath = null;
    string? displayName = null;
    for (var i = 1; i < args.Length; i++)
    {
        switch (args[i])
        {
            case "--output":
                outputPath = ReadOptionValue(args, ref i, "--output");
                break;
            case "--display-name":
                displayName = ReadOptionValue(args, ref i, "--display-name");
                break;
            default:
                Console.Error.WriteLine($"Unknown option: '{args[i]}'.");
                return 2;
        }
    }

    var path = SceneConfigPaths.Resolve(outputPath);
    var repository = new JsonSceneRepository();
    SceneConfigFile config;
    if (File.Exists(path))
    {
        config = await repository.LoadAsync(path, CancellationToken.None);
    }
    else
    {
        config = CreateEmptyConfig();
    }

    var backend = new CoreAudioBackend();
    var defaults = backend.GetDefaultEndpoints();
    if (string.IsNullOrWhiteSpace(defaults.ConsoleId))
    {
        Console.Error.WriteLine("No default render endpoint found; cannot capture audio.");
        return 1;
    }

    var endpoints = backend.GetActiveRenderEndpoints();
    var endpoint = endpoints.FirstOrDefault(e => string.Equals(e.Id, defaults.ConsoleId, StringComparison.OrdinalIgnoreCase));
    var audio = new AudioTarget(
        new AudioMatchCriteria(
            defaults.ConsoleId,
            endpoint?.CoreName,
            endpoint?.EffectiveAdapterName),
        SetCommunicationsRole: true,
        VolumePercent: null);

    // Capture real active displays, excluding ignored virtual display drivers.
    var displayBackend = new CcdDisplayBackend();
    var activeMonitors = DisplayMatcher.FilterIgnored(
        displayBackend.GetActiveMonitors(),
        config.Defaults.IgnoreDisplayDrivers);
    var displays = activeMonitors
        .OrderByDescending(m => m.IsPrimary)
        .Select(m => new DisplayTarget(
            new DisplayMatchCriteria(
                m.EffectiveEdidKey,
                m.FriendlyName,
                m.MonitorDevicePath),
            Primary: m.IsPrimary,
            Width: m.Width,
            Height: m.Height,
            RefreshHz: m.RefreshHz,
            PosX: m.PosX,
            PosY: m.PosY,
            RotationDeg: m.RotationDeg,
            DpiPercent: m.DpiPercent))
        .ToArray();

    var scenes = new Dictionary<string, SceneDefinition>(config.Scenes, StringComparer.OrdinalIgnoreCase);
    if (scenes.TryGetValue(sceneId, out var existing))
    {
        scenes[sceneId] = existing with
        {
            DisplayName = displayName ?? existing.DisplayName,
            Audio = audio,
            Displays = displays,
        };
    }
    else
    {
        scenes[sceneId] = new SceneDefinition(
            Id: sceneId,
            DisplayName: displayName ?? sceneId,
            RequireConfirm: true,
            ConfirmTimeoutSecs: null,
            Displays: displays,
            Audio: audio,
            Steam: new SteamPolicy(SteamBigPictureMode.Keep));
    }

    var updated = config with { Scenes = scenes };
    await repository.SaveAsync(path, updated, CancellationToken.None);

    Console.WriteLine($"Captured display + audio snapshot into scene '{sceneId}' ({updated.Scenes[sceneId].DisplayName}):");
    Console.WriteLine($"  endpoint id      : {audio.Match.Id}");
    Console.WriteLine($"  friendly core    : {audio.Match.FriendlyNameCore ?? "(none)"}");
    Console.WriteLine($"  adapter          : {audio.Match.AdapterName ?? "(none)"}");
    Console.WriteLine($"  set comm role    : {audio.SetCommunicationsRole}");
    Console.WriteLine($"  displays         : {displays.Length}");
    foreach (var display in displays)
    {
        var marker = display.Primary ? " (primary)" : string.Empty;
        Console.WriteLine($"    - {display.Match.FriendlyName} ({display.Match.EdidKey}){marker} {display.Width}x{display.Height}@{display.RefreshHz}Hz pos=({display.PosX},{display.PosY}) rot={display.RotationDeg} dpi={display.DpiPercent}%");
    }

    Console.WriteLine($"  written to       : {Path.GetFullPath(path)}");
    return 0;
}

static async Task<int> RunDeleteAsync(string[] args)
{
    if (args.Length == 0 || args[0].StartsWith("--", StringComparison.Ordinal))
    {
        Console.Error.WriteLine("Missing required <scene-id> argument.");
        PrintUsage();
        return 2;
    }

    var sceneId = args[0];
    string? configPath = null;
    for (var i = 1; i < args.Length; i++)
    {
        switch (args[i])
        {
            case "--config":
                configPath = ReadOptionValue(args, ref i, "--config");
                break;
            default:
                Console.Error.WriteLine($"Unknown option: '{args[i]}'.");
                PrintUsage();
                return 2;
        }
    }

    var path = SceneConfigPaths.Resolve(configPath);
    var repository = new JsonSceneRepository();
    var config = await repository.LoadAsync(path, CancellationToken.None);

    var targetName = config.Scenes.TryGetValue(sceneId.Trim(), out var existing)
        ? existing.DisplayName
        : sceneId.Trim();
    var removeResult = SceneConfigEditor.RemoveScene(config, sceneId);
    if (!removeResult.IsValid || removeResult.Value is null)
    {
        Console.Error.WriteLine($"Scene '{sceneId.Trim()}' not found in '{Path.GetFullPath(path)}'. Run 'list' to see available scenes.");
        return 2;
    }

    var updated = removeResult.Value;
    await repository.SaveAsync(path, updated, CancellationToken.None);

    Console.WriteLine($"Deleted scene '{sceneId.Trim()}' ({targetName}).");
    Console.WriteLine($"  remaining scenes : {updated.Scenes.Count}");
    Console.WriteLine($"  written to       : {Path.GetFullPath(path)}");
    return 0;
}

static SceneConfigFile CreateEmptyConfig() =>
    new(
        SchemaVersion: 1,
        Defaults: new TransitionDefaults(
            ConfirmTimeoutSecs: 15,
            AudioWaitTimeoutSecs: 8,
            IgnoreDisplayDrivers: ["Virtual Display Driver"]),
        Hotkeys: new HotkeyBindings(
            SwitchBedroom: "Ctrl+Alt+1",
            SwitchLivingroom: "Ctrl+Alt+2",
            ConfirmPending: "Ctrl+Alt+Enter"),
        Scenes: new Dictionary<string, SceneDefinition>(StringComparer.OrdinalIgnoreCase));

static string ReadOptionValue(string[] args, ref int index, string option)
{
    if (index + 1 >= args.Length)
    {
        throw new ArgumentException($"Option '{option}' requires a value.");
    }

    index++;
    return args[index];
}

static void PrintUsage()
{
    Console.WriteLine("scene-switch CLI (V2)");
    Console.WriteLine();
    Console.WriteLine("Usage:");
    Console.WriteLine("  list [--config <path>] [--mock]");
    Console.WriteLine("  apply <scene-id> [--config <path>] [--dry-run] [--mock] [--log-file <path>] [--confirm|--cancel|--timeout]");
    Console.WriteLine("  audio-list");
    Console.WriteLine("  display-list [--config <path>]");
    Console.WriteLine("  capture <scene-id> [--output <path>] [--display-name <name>]");
    Console.WriteLine("  delete <scene-id> [--config <path>]");
    Console.WriteLine("  --help");
    Console.WriteLine();
    Console.WriteLine("Config paths:");
    Console.WriteLine("  Default config : %LOCALAPPDATA%\\scene-switch\\scenes.json (used by list, apply, capture, delete)");
    Console.WriteLine("  Default log    : %LOCALAPPDATA%\\scene-switch\\logs\\transitions.jsonl");
    Console.WriteLine("  --config <path> overrides the default config path for the command.");
    Console.WriteLine($"  Resolved on this machine: {SceneConfigPaths.DefaultConfigPath}");
}
