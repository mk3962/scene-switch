using SceneSwitch.Domain.Models;

namespace SceneSwitch.Cli.Mock;

/// <summary>Built-in sample configuration mirroring docs/examples/scenes.example.json for Slice 4.1 Mock mode.</summary>
public static class MockData
{
    public static SceneConfigFile CreateSampleConfig()
    {
        var defaults = new TransitionDefaults(
            ConfirmTimeoutSecs: 15,
            AudioWaitTimeoutSecs: 8,
            IgnoreDisplayDrivers: ["Virtual Display Driver"]);

        var hotkeys = new HotkeyBindings(
            SwitchBedroom: "Ctrl+Alt+1",
            SwitchLivingroom: "Ctrl+Alt+2",
            ConfirmPending: "Ctrl+Alt+Enter");

        var bedroom = new SceneDefinition(
            Id: "bedroom-office",
            DisplayName: "卧室办公",
            RequireConfirm: false,
            ConfirmTimeoutSecs: null,
            Displays:
            [
                new DisplayTarget(
                    new DisplayMatchCriteria(
                        "CMT2705",
                        "GM27-CQS",
                        @"\\?\DISPLAY#CMT2705#7&00000000&0&UID512#{e6f07b5f-ee97-4a90-b076-33f57bf4eaa7}"),
                    Primary: true,
                    Width: 2560,
                    Height: 1440,
                    RefreshHz: 170,
                    PosX: 0,
                    PosY: 0,
                    RotationDeg: 0,
                    DpiPercent: 150),
                new DisplayTarget(
                    new DisplayMatchCriteria(
                        "IPSFFFF",
                        "HDMI",
                        @"\\?\DISPLAY#IPSFFFF#7&00000000&0&UID520#{e6f07b5f-ee97-4a90-b076-33f57bf4eaa7}"),
                    Primary: false,
                    Width: 1920,
                    Height: 1080,
                    RefreshHz: 75,
                    PosX: 2560,
                    PosY: 0,
                    RotationDeg: 270,
                    DpiPercent: 125),
            ],
            Audio: new AudioTarget(
                new AudioMatchCriteria(
                    "{0.0.0.00000000}.{11111111-1111-4111-8111-111111111111}",
                    "扬声器",
                    "High Definition Audio Device"),
                SetCommunicationsRole: true,
                VolumePercent: null),
            Steam: new SteamPolicy(SteamBigPictureMode.ExitWithoutKillingGames));

        var livingroom = new SceneDefinition(
            Id: "livingroom-game",
            DisplayName: "客厅游戏",
            RequireConfirm: true,
            ConfirmTimeoutSecs: 15,
            Displays:
            [
                new DisplayTarget(
                    new DisplayMatchCriteria(
                        "XMD00EA",
                        "Mi TV",
                        @"\\?\DISPLAY#XMD00EA#7&00000000&0&UID521#{e6f07b5f-ee97-4a90-b076-33f57bf4eaa7}"),
                    Primary: true,
                    Width: 4096,
                    Height: 2160,
                    RefreshHz: 60,
                    PosX: 0,
                    PosY: 0,
                    RotationDeg: 0,
                    DpiPercent: 300),
            ],
            Audio: new AudioTarget(
                new AudioMatchCriteria(
                    "{0.0.0.00000000}.{22222222-2222-4222-8222-222222222222}",
                    "Mi TV",
                    "AMD High Definition Audio Device"),
                SetCommunicationsRole: true,
                VolumePercent: null),
            Steam: new SteamPolicy(SteamBigPictureMode.Open));

        var scenes = new Dictionary<string, SceneDefinition>(StringComparer.OrdinalIgnoreCase)
        {
            [bedroom.Id] = bedroom,
            [livingroom.Id] = livingroom,
        };

        return new SceneConfigFile(SchemaVersion: 1, defaults, hotkeys, scenes);
    }
}
