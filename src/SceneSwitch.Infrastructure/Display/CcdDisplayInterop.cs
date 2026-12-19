using System.ComponentModel;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;

[assembly: InternalsVisibleTo("SceneSwitch.Tests")]

namespace SceneSwitch.Infrastructure.Display;

/// <summary>Raised when a Win32 CCD API call fails.</summary>
public sealed class DisplayConfigException : Exception
{
    public DisplayConfigException(string message)
        : base(message)
    {
    }

    public DisplayConfigException(string message, Exception innerException)
        : base(message, innerException)
    {
    }
}

/// <summary>
/// Raw Win32 CCD API imports and explicitly laid-out interop structs.
/// Every struct documents its exact x64 byte size and field offsets so layout drift is caught by tests.
/// </summary>
internal static class CcdNativeMethods
{
    // QueryDisplayConfig flags.
    public const uint QdcAllPaths = 0x1;
    public const uint QdcOnlyActivePaths = 0x2;

    // SetDisplayConfig flags.
    public const uint SdcUseSuppliedDisplayConfig = 0x20;
    public const uint SdcValidate = 0x40;
    public const uint SdcApply = 0x80;
    public const uint SdcSaveToDatabase = 0x200;
    public const uint SdcAllowChanges = 0x400;

    // Win32 error codes.
    public const int ErrorSuccess = 0;
    public const int ErrorInsufficientBuffer = 122;

    // DISPLAYCONFIG_DEVICE_INFO_TYPE values (including the internal DPI packets -3 / -4).
    public const int DeviceInfoGetSourceName = 1;
    public const int DeviceInfoGetTargetName = 2;
    public const int DeviceInfoGetTargetPreferredMode = 3;
    public const int DeviceInfoGetSourceDpiScale = -3;
    public const int DeviceInfoSetSourceDpiScale = -4;

    // DISPLAYCONFIG_PATH_INFO flags.
    public const uint PathActive = 0x1;
    // wingdi.h defines DISPLAYCONFIG_PATH_MODE_IDX_INVALID as 0xFFFFFFFF for the 32-bit modeInfoIdx fields.
    public const uint PathModeIdxInvalid = 0xFFFFFFFFu;

    // DISPLAYCONFIG_MODE_INFO_TYPE values.
    public const int ModeInfoTypeSource = 1;
    public const int ModeInfoTypeTarget = 2;

    // DISPLAYCONFIG_PIXELFORMAT_32BPP.
    public const uint PixelFormat32Bpp = 4;

    // DISPLAYCONFIG_ROTATION values.
    public const uint RotationIdentity = 1;
    public const uint Rotation90 = 2;
    public const uint Rotation180 = 3;
    public const uint Rotation270 = 4;

    /// <summary>LUID (8 bytes): LowPart @0 (4), HighPart @4 (4).</summary>
    [StructLayout(LayoutKind.Sequential)]
    public struct Luid
    {
        public uint LowPart;
        public int HighPart;
    }

    /// <summary>POINTL (8 bytes): X @0 (4), Y @4 (4).</summary>
    [StructLayout(LayoutKind.Sequential)]
    public struct PointL
    {
        public int X;
        public int Y;
    }

    /// <summary>RECT (16 bytes): Left @0, Top @4, Right @8, Bottom @12.</summary>
    [StructLayout(LayoutKind.Sequential)]
    public struct Rect
    {
        public int Left;
        public int Top;
        public int Right;
        public int Bottom;
    }

    /// <summary>D3DKMDT_2DREGION (8 bytes): cx @0 (4), cy @4 (4).</summary>
    [StructLayout(LayoutKind.Sequential)]
    public struct Size2D
    {
        public uint Cx;
        public uint Cy;
    }

    /// <summary>DISPLAYCONFIG_RATIONAL (8 bytes): Numerator @0 (4), Denominator @4 (4).</summary>
    [StructLayout(LayoutKind.Sequential)]
    public struct Rational
    {
        public uint Numerator;
        public uint Denominator;
    }

    /// <summary>
    /// DISPLAYCONFIG_PATH_SOURCE_INFO (20 bytes):
    /// adapterId @0 (8), id @8 (4), modeInfoIdx @12 (4), statusFlags @16 (4).
    /// </summary>
    [StructLayout(LayoutKind.Sequential)]
    public struct PathSourceInfo
    {
        public Luid AdapterId;
        public uint Id;
        public uint ModeInfoIdx;
        public uint StatusFlags;
    }

    /// <summary>
    /// DISPLAYCONFIG_PATH_TARGET_INFO (48 bytes):
    /// adapterId @0 (8), id @8 (4), modeInfoIdx @12 (4), outputTechnology @16 (4),
    /// rotation @20 (4), scaling @24 (4), refreshRate @28 (8), scanLineOrdering @36 (4),
    /// targetAvailable @40 (4), statusFlags @44 (4).
    /// </summary>
    [StructLayout(LayoutKind.Sequential)]
    public struct PathTargetInfo
    {
        public Luid AdapterId;
        public uint Id;
        public uint ModeInfoIdx;
        public uint OutputTechnology;
        public uint Rotation;
        public uint Scaling;
        public Rational RefreshRate;
        public uint ScanLineOrdering;
        public int TargetAvailable;
        public uint StatusFlags;
    }

    /// <summary>
    /// DISPLAYCONFIG_PATH_INFO (72 bytes):
    /// sourceInfo @0 (20), targetInfo @20 (48), flags @68 (4).
    /// </summary>
    [StructLayout(LayoutKind.Sequential)]
    public struct PathInfo
    {
        public PathSourceInfo SourceInfo;
        public PathTargetInfo TargetInfo;
        public uint Flags;
    }

    /// <summary>
    /// DISPLAYCONFIG_VIDEO_SIGNAL_INFO (48 bytes):
    /// pixelRate @0 (8), hSyncFreq @8 (8), vSyncFreq @16 (8), activeSize @24 (8),
    /// totalSize @32 (8), videoStandard @40 (4), scanLineOrdering @44 (4).
    /// </summary>
    [StructLayout(LayoutKind.Sequential)]
    public struct VideoSignalInfo
    {
        public ulong PixelRate;
        public Rational HSyncFreq;
        public Rational VSyncFreq;
        public Size2D ActiveSize;
        public Size2D TotalSize;
        public uint VideoStandard;
        public uint ScanLineOrdering;
    }

    /// <summary>DISPLAYCONFIG_TARGET_MODE (48 bytes): signalInfo @0 (48).</summary>
    [StructLayout(LayoutKind.Sequential)]
    public struct TargetMode
    {
        public VideoSignalInfo SignalInfo;
    }

    /// <summary>
    /// DISPLAYCONFIG_SOURCE_MODE (20 bytes):
    /// width @0 (4), height @4 (4), pixelFormat @8 (4), position @12 (8).
    /// </summary>
    [StructLayout(LayoutKind.Sequential)]
    public struct SourceMode
    {
        public uint Width;
        public uint Height;
        public uint PixelFormat;
        public PointL Position;
    }

    /// <summary>
    /// DISPLAYCONFIG_DESKTOP_IMAGE_INFO (40 bytes):
    /// pathSourceSize @0 (8), desktopImageRegion @8 (16), desktopImageClip @24 (16).
    /// </summary>
    [StructLayout(LayoutKind.Sequential)]
    public struct DesktopImageInfo
    {
        public Size2D PathSourceSize;
        public Rect DesktopImageRegion;
        public Rect DesktopImageClip;
    }

    /// <summary>
    /// DISPLAYCONFIG_MODE_INFO (64 bytes):
    /// [FieldOffset(0)] infoType (4), [FieldOffset(4)] id (4), [FieldOffset(8)] adapterId (8),
    /// [FieldOffset(16)] union { sourceMode (20), targetMode (48), desktopImageInfo (40) }.
    /// </summary>
    [StructLayout(LayoutKind.Explicit, Size = 64)]
    public struct ModeInfo
    {
        [FieldOffset(0)]
        public int InfoType;

        [FieldOffset(4)]
        public uint Id;

        [FieldOffset(8)]
        public Luid AdapterId;

        [FieldOffset(16)]
        public SourceMode SourceMode;

        [FieldOffset(16)]
        public TargetMode TargetMode;

        [FieldOffset(16)]
        public DesktopImageInfo DesktopImageInfo;
    }

    /// <summary>
    /// DISPLAYCONFIG_DEVICE_INFO_HEADER (20 bytes):
    /// type @0 (4), size @4 (4), adapterId @8 (8), id @16 (4).
    /// </summary>
    [StructLayout(LayoutKind.Sequential)]
    public struct DeviceInfoHeader
    {
        public int Type;
        public uint Size;
        public Luid AdapterId;
        public uint Id;
    }

    /// <summary>
    /// DISPLAYCONFIG_SOURCE_DEVICE_NAME (84 bytes):
    /// header @0 (20), viewGdiDeviceName @20 (32 wchar = 64).
    /// </summary>
    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    public struct SourceDeviceName
    {
        public DeviceInfoHeader Header;

        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)]
        public string ViewGdiDeviceName;
    }

    /// <summary>
    /// DISPLAYCONFIG_TARGET_DEVICE_NAME (420 bytes):
    /// header @0 (20), flags @20 (4), outputTechnology @24 (4), edidManufactureId @28 (2),
    /// edidProductCodeId @30 (2), connectorInstance @32 (4), monitorFriendlyDeviceName @36 (64 wchar = 128),
    /// monitorDevicePath @164 (128 wchar = 256).
    /// </summary>
    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    public struct TargetDeviceName
    {
        public DeviceInfoHeader Header;
        public uint Flags;
        public uint OutputTechnology;
        public ushort EdidManufactureId;
        public ushort EdidProductCodeId;
        public uint ConnectorInstance;

        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 64)]
        public string MonitorFriendlyDeviceName;

        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)]
        public string MonitorDevicePath;
    }

    /// <summary>
    /// DISPLAYCONFIG_TARGET_PREFERRED_MODE (80 bytes including alignment padding):
    /// header @0 (20), width @20 (4), height @24 (4), padding @28 (4), targetVideoSignalInfo @32 (48).
    /// </summary>
    [StructLayout(LayoutKind.Sequential)]
    public struct TargetPreferredMode
    {
        public DeviceInfoHeader Header;
        public uint Width;
        public uint Height;
        public VideoSignalInfo TargetVideoSignalInfo;
    }

    /// <summary>
    /// Internal packet DISPLAYCONFIG_SOURCE_DPI_SCALE_GET (type = -3, 32 bytes):
    /// header @0 (20), minScaleRel @20 (4), curScaleRel @24 (4), maxScaleRel @28 (4).
    /// </summary>
    [StructLayout(LayoutKind.Sequential, Size = 32)]
    public struct SourceDpiScaleGet
    {
        public DeviceInfoHeader Header;
        public int MinScaleRel;
        public int CurScaleRel;
        public int MaxScaleRel;
    }

    /// <summary>
    /// Internal packet DISPLAYCONFIG_SOURCE_DPI_SCALE_SET (type = -4, 24 bytes):
    /// header @0 (20), scaleRel @20 (4). <c>scaleRel = targetIdx - recommendedIdx</c>.
    /// </summary>
    [StructLayout(LayoutKind.Sequential, Size = 24)]
    public struct SourceDpiScaleSet
    {
        public DeviceInfoHeader Header;
        public int ScaleRel;
    }

    [DllImport("user32.dll")]
    public static extern int GetDisplayConfigBufferSizes(
        uint flags,
        out uint numPathArrayElements,
        out uint numModeInfoArrayElements);

    // NOTE: The currentTopologyId out parameter is optional (NULL is allowed) and is passed as
    // IntPtr.Zero because an out uint on this Windows build triggers ERROR_INVALID_PARAMETER (87).
    [DllImport("user32.dll")]
    public static extern int QueryDisplayConfig(
        uint flags,
        ref uint numPathArrayElements,
        [Out] PathInfo[] pathInfoArray,
        ref uint numModeInfoArrayElements,
        [Out] ModeInfo[] modeInfoArray,
        IntPtr currentTopologyId);

    [DllImport("user32.dll")]
    public static extern int SetDisplayConfig(
        uint numPathArrayElements,
        [In] PathInfo[]? pathArray,
        uint numModeInfoArrayElements,
        [In] ModeInfo[]? modeInfoArray,
        uint flags);

    [DllImport("user32.dll", EntryPoint = "DisplayConfigGetDeviceInfo")]
    public static extern int DisplayConfigGetDeviceInfo(ref SourceDeviceName deviceInfo);

    [DllImport("user32.dll", EntryPoint = "DisplayConfigGetDeviceInfo")]
    public static extern int DisplayConfigGetDeviceInfo(ref TargetDeviceName deviceInfo);

    [DllImport("user32.dll", EntryPoint = "DisplayConfigGetDeviceInfo")]
    public static extern int DisplayConfigGetDeviceInfo(ref TargetPreferredMode deviceInfo);

    [DllImport("user32.dll", EntryPoint = "DisplayConfigGetDeviceInfo")]
    public static extern int DisplayConfigGetDeviceInfo(ref SourceDpiScaleGet deviceInfo);

    [DllImport("user32.dll", EntryPoint = "DisplayConfigSetDeviceInfo")]
    public static extern int DisplayConfigSetDeviceInfo(ref SourceDpiScaleSet deviceInfo);
}

/// <summary>Maps CCD output technology codes to readable names.</summary>
public static class DisplayOutputTechnology
{
    public static string GetName(int outputTechnology) => outputTechnology switch
    {
        0 => "Other",
        1 => "VGA",
        2 => "SVIDEO",
        3 => "Composite",
        4 => "Component",
        5 => "HDMI",
        6 => "DVI",
        8 => "D_JPN",
        9 => "DisplayPortExternal",
        10 => "DisplayPortEmbedded",
        11 => "UDIExternal",
        12 => "UDIEmbedded",
        13 => "SDTVDongle",
        14 => "Miracast",
        15 => "Internal",
        16 => "ForceUint32",
        _ => $"Unknown({outputTechnology})",
    };
}

/// <summary>
/// Real Windows CCD API implementation of <see cref="IDisplayBackend"/>.
/// Encapsulates QueryDisplayConfig / SetDisplayConfig / DisplayConfigGetDeviceInfo /
/// DisplayConfigSetDeviceInfo (including the internal -3 / -4 DPI packets) behind the ACL.
/// </summary>
public sealed class CcdDisplayBackend : IDisplayBackend
{
    public IReadOnlyList<DisplayMonitorInfo> GetAvailableMonitors()
    {
        var (paths, modes) = QueryPaths(CcdNativeMethods.QdcAllPaths);

        // Prefer active paths first so a target with both active and inactive paths is reported as active.
        var ordered = paths
            .OrderByDescending(p => (p.Flags & CcdNativeMethods.PathActive) != 0)
            .ToArray();

        var seenTargets = new HashSet<(uint Low, int High, uint Id)>();
        var monitors = new List<DisplayMonitorInfo>();
        foreach (var path in ordered)
        {
            var isActive = (path.Flags & CcdNativeMethods.PathActive) != 0;
            if (!isActive && path.TargetInfo.TargetAvailable == 0)
            {
                continue;
            }

            var key = (path.TargetInfo.AdapterId.LowPart, path.TargetInfo.AdapterId.HighPart, path.TargetInfo.Id);
            if (!seenTargets.Add(key))
            {
                continue;
            }

            var monitor = ToMonitorInfo(path, modes, isActive);
            if (string.IsNullOrEmpty(monitor.MonitorDevicePath) && string.IsNullOrEmpty(monitor.FriendlyName))
            {
                continue;
            }

            monitors.Add(monitor);
        }

        return monitors;
    }

    public IReadOnlyList<DisplayMonitorInfo> GetActiveMonitors()
    {
        var (paths, modes) = QueryPaths(CcdNativeMethods.QdcOnlyActivePaths);
        return paths
            .Where(p => (p.Flags & CcdNativeMethods.PathActive) != 0)
            .Select(p => ToMonitorInfo(p, modes, isActive: true))
            .ToArray();
    }

    public void ApplyTopology(IReadOnlyList<DisplayApplySpec> targets)
    {
        ArgumentNullException.ThrowIfNull(targets);
        if (targets.Count == 0)
        {
            throw new ArgumentException("At least one display target is required.", nameof(targets));
        }

        // Query all paths to recover real path templates (adapter LUIDs, target ids, output technology)
        // and the currently active modes that can be reused for target mode selection.
        var (allPaths, allModes) = QueryPaths(CcdNativeMethods.QdcAllPaths);
        var (activePaths, activeModes) = QueryPaths(CcdNativeMethods.QdcOnlyActivePaths);

        var newPaths = new List<CcdNativeMethods.PathInfo>(targets.Count);
        var newModes = new List<CcdNativeMethods.ModeInfo>();
        var usedSourceIds = new HashSet<uint>();
        uint nextSourceId = 0;

        foreach (var spec in targets)
        {
            var template = FindTemplatePath(spec.Monitor, activePaths, allPaths);
            if (template is null)
            {
                throw new DisplayConfigException(
                    $"No CCD path template found for monitor '{spec.Monitor.FriendlyName}' ({spec.Monitor.MonitorDevicePath}).");
            }

            var path = template.Value;

            // Preserve target adapter LUID, target id, output technology and scan-line ordering from the template.
            path.Flags = CcdNativeMethods.PathActive;
            path.TargetInfo.Rotation = RotationFromDegrees(spec.RotationDeg);
            path.TargetInfo.TargetAvailable = 1;

            // Source adapter LUID usually matches the target adapter LUID; fall back when the template source is empty.
            var sourceAdapter = path.SourceInfo.AdapterId;
            if (sourceAdapter.LowPart == 0 && sourceAdapter.HighPart == 0)
            {
                sourceAdapter = path.TargetInfo.AdapterId;
            }

            // Allocate a unique source id per adapter for this new topology.
            while (usedSourceIds.Contains(nextSourceId))
            {
                nextSourceId++;
            }

            var sourceId = nextSourceId;
            usedSourceIds.Add(sourceId);
            path.SourceInfo.AdapterId = sourceAdapter;
            path.SourceInfo.Id = sourceId;
            path.SourceInfo.StatusFlags = 0;

            // Build a fresh source mode carrying resolution and desktop position.
            var sourceModeIndex = newModes.Count;
            newModes.Add(new CcdNativeMethods.ModeInfo
            {
                InfoType = CcdNativeMethods.ModeInfoTypeSource,
                Id = sourceId,
                AdapterId = sourceAdapter,
                SourceMode = new CcdNativeMethods.SourceMode
                {
                    Width = (uint)spec.Width,
                    Height = (uint)spec.Height,
                    PixelFormat = CcdNativeMethods.PixelFormat32Bpp,
                    Position = new CcdNativeMethods.PointL { X = spec.PosX, Y = spec.PosY },
                },
            });
            path.SourceInfo.ModeInfoIdx = (uint)sourceModeIndex;

            // Reuse a queried target mode matching resolution + refresh when available; otherwise mark the
            // index invalid so SDC_ALLOW_CHANGES lets the OS select a compatible mode for an inactive target.
            var targetModeIndex = FindTargetModeIndex(path, spec, activeModes, allModes, newModes);
            path.TargetInfo.ModeInfoIdx = targetModeIndex;

            newPaths.Add(path);
        }

        // Flag choice:
        // - SDC_APPLY | SDC_USE_SUPPLIED_DISPLAY_CONFIG | SDC_ALLOW_CHANGES apply the supplied topology and let
        //   the OS adjust path ordering or pick a compatible target mode when an exact mode index is unavailable.
        // - SDC_VALIDATE (0x40) is an optional read-only precheck that can be run before SDC_APPLY; it is not
        //   invoked automatically here to keep a single atomic SetDisplayConfig call.
        // - SDC_SAVE_TO_DATABASE (0x200) is intentionally omitted so this apply is session-scoped and does not
        //   overwrite the user's persisted display database until real-device validation is complete.
        var flags = CcdNativeMethods.SdcApply
            | CcdNativeMethods.SdcUseSuppliedDisplayConfig
            | CcdNativeMethods.SdcAllowChanges;

        var error = CcdNativeMethods.SetDisplayConfig(
            (uint)newPaths.Count,
            newPaths.ToArray(),
            (uint)newModes.Count,
            newModes.ToArray(),
            flags);
        if (error != CcdNativeMethods.ErrorSuccess)
        {
            throw new DisplayConfigException($"SetDisplayConfig failed: {FormatError(error)}");
        }
    }

    public void SetDpiPercent(DisplayMonitorInfo monitor, int dpiPercent)
    {
        ArgumentNullException.ThrowIfNull(monitor);

        var adapterId = new CcdNativeMethods.Luid { LowPart = monitor.AdapterIdLow, HighPart = monitor.AdapterIdHigh };
        var getPacket = new CcdNativeMethods.SourceDpiScaleGet
        {
            Header = new CcdNativeMethods.DeviceInfoHeader
            {
                Type = CcdNativeMethods.DeviceInfoGetSourceDpiScale,
                Size = (uint)Marshal.SizeOf<CcdNativeMethods.SourceDpiScaleGet>(),
                AdapterId = adapterId,
                Id = monitor.SourceId,
            },
        };
        var error = CcdNativeMethods.DisplayConfigGetDeviceInfo(ref getPacket);
        if (error != CcdNativeMethods.ErrorSuccess)
        {
            throw new DisplayConfigException(
                $"DisplayConfigGetDeviceInfo(DPI_GET) failed for '{monitor.FriendlyName}': {FormatError(error)}");
        }

        var scaleRel = DisplayDpiScaling.ScaleRelFromPercent(getPacket.MinScaleRel, getPacket.MaxScaleRel, dpiPercent);
        var setPacket = new CcdNativeMethods.SourceDpiScaleSet
        {
            Header = new CcdNativeMethods.DeviceInfoHeader
            {
                Type = CcdNativeMethods.DeviceInfoSetSourceDpiScale,
                Size = (uint)Marshal.SizeOf<CcdNativeMethods.SourceDpiScaleSet>(),
                AdapterId = adapterId,
                Id = monitor.SourceId,
            },
            ScaleRel = scaleRel,
        };
        error = CcdNativeMethods.DisplayConfigSetDeviceInfo(ref setPacket);
        if (error != CcdNativeMethods.ErrorSuccess)
        {
            throw new DisplayConfigException(
                $"DisplayConfigSetDeviceInfo(DPI_SET) failed for '{monitor.FriendlyName}': {FormatError(error)}");
        }
    }

    private static (CcdNativeMethods.PathInfo[] Paths, CcdNativeMethods.ModeInfo[] Modes) QueryPaths(uint flags)
    {
        uint pathCount = 0;
        uint modeCount = 0;
        var error = CcdNativeMethods.GetDisplayConfigBufferSizes(flags, out pathCount, out modeCount);
        if (error != CcdNativeMethods.ErrorSuccess)
        {
            throw new DisplayConfigException($"GetDisplayConfigBufferSizes failed: {FormatError(error)}");
        }

        // Retry a few times because the topology can change between size query and data query.
        for (var attempt = 0; attempt < 5; attempt++)
        {
            var paths = new CcdNativeMethods.PathInfo[pathCount];
            var modes = new CcdNativeMethods.ModeInfo[modeCount];
            var p = pathCount;
            var m = modeCount;
            error = CcdNativeMethods.QueryDisplayConfig(flags, ref p, paths, ref m, modes, IntPtr.Zero);
            if (error == CcdNativeMethods.ErrorSuccess)
            {
                return (paths[..(int)p], modes[..(int)m]);
            }

            if (error != CcdNativeMethods.ErrorInsufficientBuffer)
            {
                throw new DisplayConfigException(
                    $"QueryDisplayConfig failed: {FormatError(error)} (flags=0x{flags:X}, paths={pathCount}, modes={modeCount}).");
            }

            error = CcdNativeMethods.GetDisplayConfigBufferSizes(flags, out pathCount, out modeCount);
            if (error != CcdNativeMethods.ErrorSuccess)
            {
                throw new DisplayConfigException($"GetDisplayConfigBufferSizes failed: {FormatError(error)}");
            }
        }

        throw new DisplayConfigException("QueryDisplayConfig failed after repeated buffer size retries.");
    }

    private static DisplayMonitorInfo ToMonitorInfo(
        CcdNativeMethods.PathInfo path,
        CcdNativeMethods.ModeInfo[] modes,
        bool isActive)
    {
        var devicePath = GetTargetDevicePath(path);
        var friendlyName = GetTargetFriendlyName(path);
        var gdiName = isActive ? GetSourceGdiName(path) : string.Empty;

        var width = 0;
        var height = 0;
        var posX = 0;
        var posY = 0;
        var refreshHz = 0;

        if (TryGetMode(modes, path.SourceInfo.ModeInfoIdx, CcdNativeMethods.ModeInfoTypeSource, out var sourceMode))
        {
            width = (int)sourceMode.SourceMode.Width;
            height = (int)sourceMode.SourceMode.Height;
            posX = sourceMode.SourceMode.Position.X;
            posY = sourceMode.SourceMode.Position.Y;
        }

        if (TryGetMode(modes, path.TargetInfo.ModeInfoIdx, CcdNativeMethods.ModeInfoTypeTarget, out var targetMode))
        {
            if (width == 0 || height == 0)
            {
                width = (int)targetMode.TargetMode.SignalInfo.ActiveSize.Cx;
                height = (int)targetMode.TargetMode.SignalInfo.ActiveSize.Cy;
            }

            var signalRefresh = RoundRefresh(targetMode.TargetMode.SignalInfo.VSyncFreq);
            if (signalRefresh > 0)
            {
                refreshHz = signalRefresh;
            }
        }

        var pathRefresh = RoundRefresh(path.TargetInfo.RefreshRate);
        if (pathRefresh > 0)
        {
            refreshHz = pathRefresh;
        }

        var dpiPercent = 100;
        var recommendedDpiPercent = 100;
        var minDpiRel = 0;
        var curDpiRel = 0;
        var maxDpiRel = 0;
        if (isActive && TryGetDpiScale(path, out var minRel, out var curRel, out var maxRel))
        {
            minDpiRel = minRel;
            curDpiRel = curRel;
            maxDpiRel = maxRel;
            dpiPercent = DisplayDpiScaling.PercentFromRelative(minRel, curRel);
            recommendedDpiPercent = DisplayDpiScaling.RecommendedPercentFromRelative(minRel);
        }

        var rotationDeg = DegreesFromRotation(path.TargetInfo.Rotation);
        var outputTechnology = (int)path.TargetInfo.OutputTechnology;

        return new DisplayMonitorInfo(
            MonitorDevicePath: devicePath,
            EdidKey: DisplayMatcher.ParseEdidKey(devicePath),
            FriendlyName: friendlyName,
            GdiDeviceName: gdiName,
            AdapterIdLow: path.SourceInfo.AdapterId.LowPart,
            AdapterIdHigh: path.SourceInfo.AdapterId.HighPart,
            SourceId: path.SourceInfo.Id,
            TargetId: path.TargetInfo.Id,
            OutputTechnology: outputTechnology,
            TargetAvailable: path.TargetInfo.TargetAvailable != 0,
            IsActive: isActive,
            Width: width,
            Height: height,
            RefreshHz: refreshHz,
            PosX: posX,
            PosY: posY,
            RotationDeg: rotationDeg,
            DpiPercent: dpiPercent,
            RecommendedDpiPercent: recommendedDpiPercent,
            MinDpiRel: minDpiRel,
            CurDpiRel: curDpiRel,
            MaxDpiRel: maxDpiRel,
            DriverHint: $"tech={DisplayOutputTechnology.GetName(outputTechnology)}");
    }

    private static bool TryGetMode(
        CcdNativeMethods.ModeInfo[] modes,
        uint modeInfoIdx,
        int expectedType,
        out CcdNativeMethods.ModeInfo mode)
    {
        mode = default;
        if (modeInfoIdx == CcdNativeMethods.PathModeIdxInvalid || modeInfoIdx >= modes.Length)
        {
            return false;
        }

        var candidate = modes[modeInfoIdx];
        if (candidate.InfoType != expectedType)
        {
            return false;
        }

        mode = candidate;
        return true;
    }

    private static bool TryGetDpiScale(
        CcdNativeMethods.PathInfo path,
        out int minScaleRel,
        out int curScaleRel,
        out int maxScaleRel)
    {
        var packet = new CcdNativeMethods.SourceDpiScaleGet
        {
            Header = new CcdNativeMethods.DeviceInfoHeader
            {
                Type = CcdNativeMethods.DeviceInfoGetSourceDpiScale,
                Size = (uint)Marshal.SizeOf<CcdNativeMethods.SourceDpiScaleGet>(),
                AdapterId = path.SourceInfo.AdapterId,
                Id = path.SourceInfo.Id,
            },
        };
        var error = CcdNativeMethods.DisplayConfigGetDeviceInfo(ref packet);
        if (error != CcdNativeMethods.ErrorSuccess)
        {
            minScaleRel = 0;
            curScaleRel = 0;
            maxScaleRel = 0;
            return false;
        }

        minScaleRel = packet.MinScaleRel;
        curScaleRel = packet.CurScaleRel;
        maxScaleRel = packet.MaxScaleRel;
        return true;
    }

    private static string GetTargetDevicePath(CcdNativeMethods.PathInfo path)
    {
        var packet = CreateTargetNamePacket(path);
        var error = CcdNativeMethods.DisplayConfigGetDeviceInfo(ref packet);
        return error == CcdNativeMethods.ErrorSuccess ? packet.MonitorDevicePath?.Trim() ?? string.Empty : string.Empty;
    }

    private static string GetTargetFriendlyName(CcdNativeMethods.PathInfo path)
    {
        var packet = CreateTargetNamePacket(path);
        var error = CcdNativeMethods.DisplayConfigGetDeviceInfo(ref packet);
        return error == CcdNativeMethods.ErrorSuccess ? packet.MonitorFriendlyDeviceName?.Trim() ?? string.Empty : string.Empty;
    }

    private static CcdNativeMethods.TargetDeviceName CreateTargetNamePacket(CcdNativeMethods.PathInfo path) =>
        new()
        {
            Header = new CcdNativeMethods.DeviceInfoHeader
            {
                Type = CcdNativeMethods.DeviceInfoGetTargetName,
                Size = (uint)Marshal.SizeOf<CcdNativeMethods.TargetDeviceName>(),
                AdapterId = path.TargetInfo.AdapterId,
                Id = path.TargetInfo.Id,
            },
            MonitorFriendlyDeviceName = string.Empty,
            MonitorDevicePath = string.Empty,
        };

    private static string GetSourceGdiName(CcdNativeMethods.PathInfo path)
    {
        var packet = new CcdNativeMethods.SourceDeviceName
        {
            Header = new CcdNativeMethods.DeviceInfoHeader
            {
                Type = CcdNativeMethods.DeviceInfoGetSourceName,
                Size = (uint)Marshal.SizeOf<CcdNativeMethods.SourceDeviceName>(),
                AdapterId = path.SourceInfo.AdapterId,
                Id = path.SourceInfo.Id,
            },
            ViewGdiDeviceName = string.Empty,
        };
        var error = CcdNativeMethods.DisplayConfigGetDeviceInfo(ref packet);
        return error == CcdNativeMethods.ErrorSuccess ? packet.ViewGdiDeviceName?.Trim() ?? string.Empty : string.Empty;
    }

    private static CcdNativeMethods.PathInfo? FindTemplatePath(
        DisplayMonitorInfo monitor,
        CcdNativeMethods.PathInfo[] activePaths,
        CcdNativeMethods.PathInfo[] allPaths)
    {
        foreach (var candidate in activePaths.Concat(allPaths))
        {
            if (string.Equals(GetTargetDevicePath(candidate), monitor.MonitorDevicePath, StringComparison.OrdinalIgnoreCase))
            {
                return candidate;
            }
        }

        // Fallback when the device path could not be read: match target id + output technology.
        foreach (var candidate in activePaths.Concat(allPaths))
        {
            if (candidate.TargetInfo.Id == monitor.TargetId &&
                candidate.TargetInfo.OutputTechnology == (uint)monitor.OutputTechnology)
            {
                return candidate;
            }
        }

        return null;
    }

    private static uint FindTargetModeIndex(
        CcdNativeMethods.PathInfo path,
        DisplayApplySpec spec,
        CcdNativeMethods.ModeInfo[] activeModes,
        CcdNativeMethods.ModeInfo[] allModes,
        List<CcdNativeMethods.ModeInfo> newModes)
    {
        var candidates = activeModes.Concat(allModes)
            .Where(m => m.InfoType == CcdNativeMethods.ModeInfoTypeTarget &&
                        m.AdapterId.LowPart == path.TargetInfo.AdapterId.LowPart &&
                        m.AdapterId.HighPart == path.TargetInfo.AdapterId.HighPart &&
                        m.Id == path.TargetInfo.Id)
            .ToArray();

        var exact = candidates.FirstOrDefault(m =>
            m.TargetMode.SignalInfo.ActiveSize.Cx == (uint)spec.Width &&
            m.TargetMode.SignalInfo.ActiveSize.Cy == (uint)spec.Height &&
            Math.Abs(RoundRefresh(m.TargetMode.SignalInfo.VSyncFreq) - spec.RefreshHz) <= 1);
        if (exact.InfoType == CcdNativeMethods.ModeInfoTypeTarget)
        {
            var index = newModes.Count;
            newModes.Add(exact);
            return (uint)index;
        }

        var sizeOnly = candidates.FirstOrDefault(m =>
            m.TargetMode.SignalInfo.ActiveSize.Cx == (uint)spec.Width &&
            m.TargetMode.SignalInfo.ActiveSize.Cy == (uint)spec.Height);
        if (sizeOnly.InfoType == CcdNativeMethods.ModeInfoTypeTarget)
        {
            var index = newModes.Count;
            newModes.Add(sizeOnly);
            return (uint)index;
        }

        return CcdNativeMethods.PathModeIdxInvalid;
    }

    private static int RoundRefresh(CcdNativeMethods.Rational rate)
    {
        if (rate.Denominator == 0)
        {
            return 0;
        }

        return (int)Math.Round(rate.Numerator / (double)rate.Denominator, MidpointRounding.AwayFromZero);
    }

    private static uint RotationFromDegrees(int rotationDeg)
    {
        var normalized = ((rotationDeg % 360) + 360) % 360;
        return normalized switch
        {
            0 => CcdNativeMethods.RotationIdentity,
            90 => CcdNativeMethods.Rotation90,
            180 => CcdNativeMethods.Rotation180,
            270 => CcdNativeMethods.Rotation270,
            _ => throw new ArgumentOutOfRangeException(
                nameof(rotationDeg),
                rotationDeg,
                "Rotation must be 0, 90, 180, or 270 degrees."),
        };
    }

    private static int DegreesFromRotation(uint rotation) => rotation switch
    {
        CcdNativeMethods.RotationIdentity => 0,
        CcdNativeMethods.Rotation90 => 90,
        CcdNativeMethods.Rotation180 => 180,
        CcdNativeMethods.Rotation270 => 270,
        _ => 0,
    };

    private static string FormatError(int error) => $"Win32 error {error}: {new Win32Exception(error).Message}";
}
