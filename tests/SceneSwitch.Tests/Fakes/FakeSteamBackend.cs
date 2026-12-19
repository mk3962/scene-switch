using SceneSwitch.Infrastructure.Steam;

namespace SceneSwitch.Tests.Fakes;

/// <summary>In-memory fake ISteamBackend recording launches and WM_CLOSE deliveries.</summary>
public sealed class FakeSteamBackend : ISteamBackend
{
    public bool SteamProcessRunning { get; set; }

    public List<SteamWindowInfo> Windows { get; } = [];

    public List<IntPtr> ClosedWindows { get; } = [];

    public int OpenBigPictureCalls { get; private set; }

    public List<string> EventLog { get; } = [];

    public bool IsSteamProcessRunning() => SteamProcessRunning;

    public IReadOnlyList<SteamWindowInfo> GetVisibleTopLevelWindows() => Windows.ToArray();

    public void SendClose(IntPtr windowHandle)
    {
        ClosedWindows.Add(windowHandle);
        EventLog.Add($"close:{windowHandle}");
    }

    public void OpenBigPicture()
    {
        OpenBigPictureCalls++;
        EventLog.Add("open-bigpicture");
    }
}
