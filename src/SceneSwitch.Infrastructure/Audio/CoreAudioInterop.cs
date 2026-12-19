using System.Runtime.InteropServices;

namespace SceneSwitch.Infrastructure.Audio;

/// <summary>Core Audio data-flow / endpoint role values used by IPolicyConfig.</summary>
public enum AudioRole
{
    Console = 0,
    Multimedia = 1,
    Communications = 2,
}

/// <summary>Current default render endpoint IDs for the three Core Audio roles.</summary>
public sealed record AudioDefaultEndpoints(
    string? ConsoleId,
    string? MultimediaId,
    string? CommunicationsId);

/// <summary>Anti-corruption boundary around Win32 Core Audio and IPolicyConfig COM APIs.</summary>
public interface IAudioBackend
{
    /// <summary>Lists currently active render (playback) endpoints.</summary>
    IReadOnlyList<AudioEndpointInfo> GetActiveRenderEndpoints();

    /// <summary>Reads the current default render endpoint for Console, Multimedia, and Communications.</summary>
    AudioDefaultEndpoints GetDefaultEndpoints();

    /// <summary>Sets the default render endpoint for one role via IPolicyConfig::SetDefaultEndpoint.</summary>
    void SetDefaultEndpoint(string endpointId, AudioRole role);

    /// <summary>Reads the master volume scalar for an endpoint as a rounded, clamped 0..100 percentage.</summary>
    /// <returns>The current percentage, or null when the endpoint is invalid or does not expose IAudioEndpointVolume.</returns>
    int? GetMasterVolumePercent(string endpointId);

    /// <summary>Sets the master volume scalar for an endpoint from a 0..100 percentage.</summary>
    void SetMasterVolumePercent(string endpointId, int volumePercent);
}

/// <summary>
/// Real Core Audio COM / IPolicyConfig implementation used by the CLI and Windows runtime.
/// All Windows-specific interop details are isolated behind <see cref="IAudioBackend"/>.
/// </summary>
public sealed class CoreAudioBackend : IAudioBackend
{
    private const int StgmRead = 0;
    private const uint DeviceStateActive = 1;
    private const uint ClsCtxAll = 23;
    private const int Succeeded = 0;
    private const int SucceededFalse = 1;
    private const uint CoInitMultithreaded = 0x0;
    private const int EInvalidArg = unchecked((int)0x80070057);
    private const int ENoInterface = unchecked((int)0x80004002);
    private const int ENotFound = unchecked((int)0x80070490);
    private const int AudClntEDeviceInvalidated = unchecked((int)0x88890004);

    private static readonly Guid ClsidMmDeviceEnumerator = new("BCDE0395-E52F-467C-8E3D-C4579291692E");
    private static readonly Guid IidIMMDeviceEnumerator = new("A95664D2-9614-4F35-A746-DE8DB63617E6");
    private static readonly Guid ClsidPolicyConfigClient = new("870af99c-171d-4f9e-af0d-e63df40c2bc9");
    private static readonly Guid IidIPolicyConfig = new("f8679f50-850a-41cf-9c72-430f290290c8");
    internal static readonly Guid IidIAudioEndpointVolume = new("5CDF2C82-841E-4546-9722-0CF74078229A");
    private static readonly PropertyKey PkeyDeviceFriendlyName = new(new Guid("a45c254e-df1c-4efd-8020-67d146a850e0"), 14);
    private static readonly PropertyKey PkeyDeviceInterfaceFriendlyName = new(new Guid("b3f8fa53-0004-438e-9003-51a46e139bfc"), 6);

    public IReadOnlyList<AudioEndpointInfo> GetActiveRenderEndpoints()
    {
        using var com = ComScope.Enter();
        var enumerator = CreateDeviceEnumerator();
        IMMDeviceCollection? collection = null;
        try
        {
            CheckHr(
                enumerator.EnumAudioEndpoints(EDataFlow.Render, DeviceStateActive, out collection),
                "IMMDeviceEnumerator.EnumAudioEndpoints");
            CheckHr(collection.GetCount(out var count), "IMMDeviceCollection.GetCount");

            var endpoints = new List<AudioEndpointInfo>((int)count);
            for (uint i = 0; i < count; i++)
            {
                IMMDevice? device = null;
                try
                {
                    CheckHr(collection.Item(i, out device), "IMMDeviceCollection.Item");
                    var id = GetDeviceId(device);
                    var adapterName = GetPropertyString(device, PkeyDeviceInterfaceFriendlyName);
                    var friendlyName = GetPropertyString(device, PkeyDeviceFriendlyName);
                    if (string.IsNullOrWhiteSpace(friendlyName) || friendlyName.StartsWith('@'))
                    {
                        friendlyName = adapterName ?? friendlyName ?? string.Empty;
                    }

                    endpoints.Add(new AudioEndpointInfo(id, friendlyName, adapterName));
                }
                finally
                {
                    ReleaseComObject(device);
                }
            }

            return endpoints;
        }
        finally
        {
            ReleaseComObject(collection);
            ReleaseComObject(enumerator);
        }
    }

    public AudioDefaultEndpoints GetDefaultEndpoints()
    {
        using var com = ComScope.Enter();
        var enumerator = CreateDeviceEnumerator();
        try
        {
            return new AudioDefaultEndpoints(
                GetDefaultEndpointId(enumerator, AudioRole.Console),
                GetDefaultEndpointId(enumerator, AudioRole.Multimedia),
                GetDefaultEndpointId(enumerator, AudioRole.Communications));
        }
        finally
        {
            ReleaseComObject(enumerator);
        }
    }

    public void SetDefaultEndpoint(string endpointId, AudioRole role)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(endpointId);
        using var com = ComScope.Enter();
        var policy = CreateComObject<IPolicyConfig>(ClsidPolicyConfigClient, IidIPolicyConfig, "IPolicyConfig");
        try
        {
            var hr = policy.SetDefaultEndpoint(endpointId, role);
            if (hr != Succeeded)
            {
                throw new InvalidOperationException(
                    $"IPolicyConfig::SetDefaultEndpoint failed for role {role} and endpoint '{endpointId}' (HRESULT 0x{hr:X8}).",
                    new COMException("SetDefaultEndpoint failed", hr));
            }
        }
        finally
        {
            ReleaseComObject(policy);
        }
    }

    public int? GetMasterVolumePercent(string endpointId)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(endpointId);
        using var com = ComScope.Enter();
        var enumerator = CreateDeviceEnumerator();
        IMMDevice? device = null;
        IAudioEndpointVolume? endpointVolume = null;
        try
        {
            var hr = enumerator.GetDevice(endpointId, out device);
            if (hr != Succeeded)
            {
                if (hr == ENotFound || hr == EInvalidArg)
                {
                    return null;
                }

                throw new InvalidOperationException(
                    $"IMMDeviceEnumerator.GetDevice failed for endpoint '{endpointId}' (HRESULT 0x{hr:X8}).",
                    new COMException("GetDevice failed", hr));
            }

            if (device is null)
            {
                return null;
            }

            var iid = IidIAudioEndpointVolume;
            hr = device.Activate(ref iid, ClsCtxAll, IntPtr.Zero, out var obj);
            if (hr != Succeeded)
            {
                if (hr == ENoInterface || hr == ENotFound || hr == AudClntEDeviceInvalidated)
                {
                    return null;
                }

                throw new InvalidOperationException(
                    $"IMMDevice.Activate(IAudioEndpointVolume) failed for endpoint '{endpointId}' (HRESULT 0x{hr:X8}).",
                    new COMException("Activate failed", hr));
            }

            endpointVolume = obj as IAudioEndpointVolume;
            if (endpointVolume is null)
            {
                ReleaseComObject(obj);
                return null;
            }

            hr = endpointVolume.GetMasterVolumeLevelScalar(out var scalar);
            if (hr != Succeeded)
            {
                if (hr == AudClntEDeviceInvalidated)
                {
                    return null;
                }

                throw new InvalidOperationException(
                    $"IAudioEndpointVolume.GetMasterVolumeLevelScalar failed for endpoint '{endpointId}' (HRESULT 0x{hr:X8}).",
                    new COMException("GetMasterVolumeLevelScalar failed", hr));
            }

            if (float.IsNaN(scalar))
            {
                return null;
            }

            var clamped = Math.Clamp(scalar, 0f, 1f);
            var percent = (int)Math.Round(clamped * 100f, MidpointRounding.AwayFromZero);
            return Math.Clamp(percent, 0, 100);
        }
        finally
        {
            ReleaseComObject(endpointVolume);
            ReleaseComObject(device);
            ReleaseComObject(enumerator);
        }
    }

    public void SetMasterVolumePercent(string endpointId, int volumePercent)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(endpointId);
        if (volumePercent is < 0 or > 100)
        {
            throw new ArgumentOutOfRangeException(
                nameof(volumePercent),
                volumePercent,
                "Volume percent must be between 0 and 100.");
        }

        using var com = ComScope.Enter();
        var enumerator = CreateDeviceEnumerator();
        IMMDevice? device = null;
        IAudioEndpointVolume? endpointVolume = null;
        try
        {
            var hr = enumerator.GetDevice(endpointId, out device);
            if (hr != Succeeded || device is null)
            {
                throw new InvalidOperationException(
                    $"IMMDeviceEnumerator.GetDevice failed for endpoint '{endpointId}' (HRESULT 0x{hr:X8}).",
                    new COMException("GetDevice failed", hr));
            }

            var iid = IidIAudioEndpointVolume;
            hr = device.Activate(ref iid, ClsCtxAll, IntPtr.Zero, out var obj);
            if (hr != Succeeded || obj is null)
            {
                throw new InvalidOperationException(
                    $"IMMDevice.Activate(IAudioEndpointVolume) failed for endpoint '{endpointId}' (HRESULT 0x{hr:X8}).",
                    new COMException("Activate failed", hr));
            }

            endpointVolume = obj as IAudioEndpointVolume;
            if (endpointVolume is null)
            {
                ReleaseComObject(obj);
                throw new InvalidOperationException(
                    $"Activated object for endpoint '{endpointId}' does not implement IAudioEndpointVolume.");
            }

            hr = endpointVolume.SetMasterVolumeLevelScalar(volumePercent / 100.0f, IntPtr.Zero);
            if (hr != Succeeded)
            {
                throw new InvalidOperationException(
                    $"IAudioEndpointVolume.SetMasterVolumeLevelScalar failed for endpoint '{endpointId}' (HRESULT 0x{hr:X8}).",
                    new COMException("SetMasterVolumeLevelScalar failed", hr));
            }
        }
        finally
        {
            ReleaseComObject(endpointVolume);
            ReleaseComObject(device);
            ReleaseComObject(enumerator);
        }
    }

    private static IMMDeviceEnumerator CreateDeviceEnumerator() =>
        CreateComObject<IMMDeviceEnumerator>(ClsidMmDeviceEnumerator, IidIMMDeviceEnumerator, "IMMDeviceEnumerator");

    private static T CreateComObject<T>(Guid clsid, Guid iid, string name)
    {
        var hr = CoCreateInstance(ref clsid, IntPtr.Zero, ClsCtxAll, ref iid, out var obj);
        if (hr != Succeeded)
        {
            throw new InvalidOperationException(
                $"Failed to create COM object {name} (HRESULT 0x{hr:X8}).",
                new COMException($"CoCreateInstance failed for {name}", hr));
        }

        return (T)obj;
    }

    private static string? GetDefaultEndpointId(IMMDeviceEnumerator enumerator, AudioRole role)
    {
        IMMDevice? device = null;
        try
        {
            var roleValue = role switch
            {
                AudioRole.Console => ERole.Console,
                AudioRole.Multimedia => ERole.Multimedia,
                AudioRole.Communications => ERole.Communications,
                _ => ERole.Console,
            };

            var hr = enumerator.GetDefaultAudioEndpoint(EDataFlow.Render, roleValue, out device);
            if (hr != Succeeded || device is null)
            {
                return null;
            }

            return GetDeviceId(device);
        }
        finally
        {
            ReleaseComObject(device);
        }
    }

    private static string GetDeviceId(IMMDevice device)
    {
        var hr = device.GetId(out var id);
        if (hr != Succeeded || string.IsNullOrWhiteSpace(id))
        {
            throw new InvalidOperationException($"IMMDevice.GetId failed (HRESULT 0x{hr:X8}).");
        }

        return id;
    }

    private static string? GetPropertyString(IMMDevice device, PropertyKey key)
    {
        IPropertyStore? store = null;
        try
        {
            CheckHr(device.OpenPropertyStore(StgmRead, out store), "IMMDevice.OpenPropertyStore");
            if (store is null)
            {
                throw new InvalidOperationException("IMMDevice.OpenPropertyStore returned a null store.");
            }

            var hr = store.GetValue(ref key, out var value);
            if (hr != Succeeded)
            {
                return null;
            }

            try
            {
                if (value.vt == (ushort)VarType.LpWStr)
                {
                    return Marshal.PtrToStringUni(value.pointer);
                }

                return null;
            }
            finally
            {
                PropVariantClear(ref value);
            }
        }
        finally
        {
            ReleaseComObject(store);
        }
    }

    private static void CheckHr(int hr, string operation)
    {
        if (hr != Succeeded)
        {
            throw new InvalidOperationException($"{operation} failed (HRESULT 0x{hr:X8}).");
        }
    }

    private static void ReleaseComObject(object? value)
    {
        if (value is not null && Marshal.IsComObject(value))
        {
            Marshal.FinalReleaseComObject(value);
        }
    }

    [DllImport("ole32.dll")]
    private static extern int CoInitializeEx(IntPtr pvReserved, uint dwCoInit);

    [DllImport("ole32.dll")]
    private static extern void CoUninitialize();

    [DllImport("ole32.dll")]
    private static extern int CoCreateInstance(
        ref Guid rclsid,
        IntPtr pUnkOuter,
        uint dwClsContext,
        ref Guid riid,
        [MarshalAs(UnmanagedType.IUnknown)] out object ppv);

    [DllImport("ole32.dll")]
    private static extern int PropVariantClear(ref PropVariant pvar);

    private readonly struct ComScope : IDisposable
    {
        private readonly bool _shouldUninitialize;

        private ComScope(bool shouldUninitialize)
        {
            _shouldUninitialize = shouldUninitialize;
        }

        public static ComScope Enter()
        {
            var hr = CoInitializeEx(IntPtr.Zero, CoInitMultithreaded);
            return new ComScope(hr == Succeeded || hr == SucceededFalse);
        }

        public void Dispose()
        {
            if (_shouldUninitialize)
            {
                CoUninitialize();
            }
        }
    }

    internal enum EDataFlow
    {
        Render = 0,
        Capture = 1,
        All = 2,
    }

    internal enum ERole
    {
        Console = 0,
        Multimedia = 1,
        Communications = 2,
    }

    private enum VarType : ushort
    {
        LpWStr = 31,
    }

    [StructLayout(LayoutKind.Sequential)]
    internal struct PropertyKey
    {
        public PropertyKey(Guid fmtid, uint pid)
        {
            this.fmtid = fmtid;
            this.pid = pid;
        }

        public Guid fmtid;
        public uint pid;
    }

    [StructLayout(LayoutKind.Sequential)]
    internal struct PropVariant
    {
        public ushort vt;
        public ushort wReserved1;
        public ushort wReserved2;
        public ushort wReserved3;
        public IntPtr pointer;
        public IntPtr pointer2;
    }

    [ComImport]
    [Guid("A95664D2-9614-4F35-A746-DE8DB63617E6")]
    [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    internal interface IMMDeviceEnumerator
    {
        [PreserveSig]
        int EnumAudioEndpoints(EDataFlow dataFlow, uint dwStateMask, out IMMDeviceCollection ppDevices);

        [PreserveSig]
        int GetDefaultAudioEndpoint(EDataFlow dataFlow, ERole role, out IMMDevice? ppDevice);

        [PreserveSig]
        int GetDevice([MarshalAs(UnmanagedType.LPWStr)] string pwstrId, out IMMDevice ppDevice);

        [PreserveSig]
        int RegisterEndpointNotificationCallback(IntPtr pClient);

        [PreserveSig]
        int UnregisterEndpointNotificationCallback(IntPtr pClient);
    }

    [ComImport]
    [Guid("0BD7A1BE-7A1A-44DB-8397-CC5392387B5E")]
    [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    internal interface IMMDeviceCollection
    {
        [PreserveSig]
        int GetCount(out uint pcDevices);

        [PreserveSig]
        int Item(uint nDevice, out IMMDevice ppDevice);
    }

    [ComImport]
    [Guid("D666063F-1587-4E43-81F1-B948E807363F")]
    [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    internal interface IMMDevice
    {
        [PreserveSig]
        int Activate(
            ref Guid iid,
            uint dwClsCtx,
            IntPtr pActivationParams,
            [MarshalAs(UnmanagedType.IUnknown)] out object ppInterface);

        [PreserveSig]
        int OpenPropertyStore(uint stgmAccess, out IPropertyStore? ppProperties);

        [PreserveSig]
        int GetId([MarshalAs(UnmanagedType.LPWStr)] out string ppstrId);

        [PreserveSig]
        int GetState(out uint pdwState);
    }

    [ComImport]
    [Guid("886D8EEB-8CF2-4446-8D02-CDBA1DBDCF99")]
    [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    internal interface IPropertyStore
    {
        [PreserveSig]
        int GetCount(out uint cProps);

        [PreserveSig]
        int GetAt(uint iProp, out PropertyKey pkey);

        [PreserveSig]
        int GetValue(ref PropertyKey key, out PropVariant pv);

        [PreserveSig]
        int SetValue(ref PropertyKey key, ref PropVariant pv);

        [PreserveSig]
        int Commit();
    }

    [ComImport]
    [Guid("f8679f50-850a-41cf-9c72-430f290290c8")]
    [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    internal interface IPolicyConfig
    {
        // Slot 3
        [PreserveSig]
        int GetMixFormat([MarshalAs(UnmanagedType.LPWStr)] string pszDeviceName, out IntPtr ppFormat);

        // Slot 4
        [PreserveSig]
        int GetDeviceFormat([MarshalAs(UnmanagedType.LPWStr)] string pszDeviceName, int bDefault, out IntPtr ppFormat);

        // Slot 5
        [PreserveSig]
        int ResetDeviceFormat([MarshalAs(UnmanagedType.LPWStr)] string pszDeviceName);

        // Slot 6
        [PreserveSig]
        int SetDeviceFormat([MarshalAs(UnmanagedType.LPWStr)] string pszDeviceName, IntPtr pEndpointFormat, IntPtr pMixFormat);

        // Slot 7
        [PreserveSig]
        int GetProcessingPeriod([MarshalAs(UnmanagedType.LPWStr)] string pszDeviceName, int bDefault, out long pmftDefaultPeriod, out long pmftMinimumPeriod);

        // Slot 8
        [PreserveSig]
        int SetProcessingPeriod([MarshalAs(UnmanagedType.LPWStr)] string pszDeviceName, ref long pmftPeriod);

        // Slot 9
        [PreserveSig]
        int GetShareMode([MarshalAs(UnmanagedType.LPWStr)] string pszDeviceName, out IntPtr pMode);

        // Slot 10
        [PreserveSig]
        int SetShareMode([MarshalAs(UnmanagedType.LPWStr)] string pszDeviceName, IntPtr pMode);

        // Slot 11
        [PreserveSig]
        int GetPropertyValue([MarshalAs(UnmanagedType.LPWStr)] string pszDeviceName, int bFxStore, ref PropertyKey key, out PropVariant pv);

        // Slot 12
        [PreserveSig]
        int SetPropertyValue([MarshalAs(UnmanagedType.LPWStr)] string pszDeviceName, int bFxStore, ref PropertyKey key, ref PropVariant pv);

        // Slot 13
        [PreserveSig]
        int SetDefaultEndpoint([MarshalAs(UnmanagedType.LPWStr)] string wszDeviceId, AudioRole role);

        // Slot 14
        [PreserveSig]
        int SetEndpointVisibility([MarshalAs(UnmanagedType.LPWStr)] string pszDeviceName, int bVisible);
    }

    // Vtable slots must match Windows SDK endpointvolume.h exactly (IUnknown occupies slots 0-2).
    [ComImport]
    [Guid("5CDF2C82-841E-4546-9722-0CF74078229A")]
    [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    internal interface IAudioEndpointVolume
    {
        // Slot 3
        [PreserveSig]
        int RegisterControlChangeNotify(IntPtr pNotify);

        // Slot 4
        [PreserveSig]
        int UnregisterControlChangeNotify(IntPtr pNotify);

        // Slot 5
        [PreserveSig]
        int GetChannelCount(out uint pnChannelCount);

        // Slot 6
        [PreserveSig]
        int SetMasterVolumeLevel(float fLevelDB, IntPtr pguidEventContext);

        // Slot 7
        [PreserveSig]
        int SetMasterVolumeLevelScalar(float fLevel, IntPtr pguidEventContext);

        // Slot 8
        [PreserveSig]
        int GetMasterVolumeLevel(out float pfLevelDB);

        // Slot 9
        [PreserveSig]
        int GetMasterVolumeLevelScalar(out float pfLevel);
    }
}
