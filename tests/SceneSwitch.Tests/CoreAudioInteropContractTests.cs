using System.Reflection;
using System.Runtime.InteropServices;
using SceneSwitch.Infrastructure.Audio;

namespace SceneSwitch.Tests;

/// <summary>
/// Guards the COM vtable contracts of the Core Audio interop interfaces. A single reordered or
/// missing slot would silently dispatch the wrong native call, so these are pinned to the SDK headers.
/// </summary>
public sealed class CoreAudioInteropContractTests
{
    private const BindingFlags NestedTypeFlags = BindingFlags.Public | BindingFlags.NonPublic;
    private const BindingFlags InterfaceMemberFlags = BindingFlags.Public | BindingFlags.Instance | BindingFlags.DeclaredOnly;

    [Fact]
    public void IAudioEndpointVolume_HasWindowsSdkIidAndIUnknownInterfaceType()
    {
        var interfaceType = GetNestedInterface("IAudioEndpointVolume");
        var guid = interfaceType.GetCustomAttribute<GuidAttribute>();
        var interfaceTypeAttribute = interfaceType.GetCustomAttribute<InterfaceTypeAttribute>();

        Assert.NotNull(guid);
        Assert.Equal("5CDF2C82-841E-4546-9722-0CF74078229A", guid.Value.ToUpperInvariant());
        Assert.NotNull(interfaceTypeAttribute);
        Assert.Equal(ComInterfaceType.InterfaceIsIUnknown, interfaceTypeAttribute.Value);
    }

    [Fact]
    public void IAudioEndpointVolume_ExposesIidFieldMatchingTheWindowsSdkIid()
    {
        var field = typeof(CoreAudioBackend).GetField("IidIAudioEndpointVolume", BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic);

        Assert.NotNull(field);
        Assert.Equal(Guid.Parse("5CDF2C82-841E-4546-9722-0CF74078229A"), Assert.IsType<Guid>(field.GetValue(null)));
    }

    [Fact]
    public void IAudioEndpointVolume_SlotOrderMatchesWindowsSdkEndpointVolumeHeader()
    {
        var interfaceType = GetNestedInterface("IAudioEndpointVolume");
        var methods = interfaceType.GetMethods(InterfaceMemberFlags);

        // Slots 0-2 belong to IUnknown; declared methods start at slot 3 in endpointvolume.h order.
        Assert.Equal(
            [
                ("RegisterControlChangeNotify", 3),
                ("UnregisterControlChangeNotify", 4),
                ("GetChannelCount", 5),
                ("SetMasterVolumeLevel", 6),
                ("SetMasterVolumeLevelScalar", 7),
                ("GetMasterVolumeLevel", 8),
                ("GetMasterVolumeLevelScalar", 9),
            ],
            methods.Select((method, index) => (method.Name, index + 3)).ToArray());
        Assert.All(methods, method => Assert.NotNull(method.GetCustomAttribute<PreserveSigAttribute>()));
    }

    [Fact]
    public void IAudioEndpointVolume_MasterVolumeScalarSignaturesMatchSdk()
    {
        var interfaceType = GetNestedInterface("IAudioEndpointVolume");
        var methods = interfaceType.GetMethods(InterfaceMemberFlags).ToDictionary(m => m.Name, StringComparer.Ordinal);

        var scalarSetter = methods["SetMasterVolumeLevelScalar"];
        Assert.Equal(typeof(int), scalarSetter.ReturnType);
        Assert.Equal([typeof(float), typeof(IntPtr)], scalarSetter.GetParameters().Select(p => p.ParameterType).ToArray());
        Assert.Empty(scalarSetter.GetParameters()[1].GetCustomAttributes(typeof(MarshalAsAttribute), inherit: false));

        var scalarGetter = methods["GetMasterVolumeLevelScalar"];
        Assert.Equal(typeof(int), scalarGetter.ReturnType);
        var getterParameter = Assert.Single(scalarGetter.GetParameters());
        Assert.Equal(typeof(float).MakeByRefType(), getterParameter.ParameterType);
        Assert.True(getterParameter.IsOut);
    }

    [Fact]
    public void IPolicyConfig_Slot13AndSlot14_AreSetDefaultEndpointAndSetEndpointVisibility()
    {
        var interfaceType = GetNestedInterface("IPolicyConfig");
        var methods = interfaceType.GetMethods(InterfaceMemberFlags);

        // IPolicyConfig starts at slot 3; SetDefaultEndpoint is slot 13 (index 10) and
        // SetEndpointVisibility is slot 14 (index 11) per the Windows SDK policyconfig.h order.
        Assert.Equal(12, methods.Length);
        Assert.Equal("SetDefaultEndpoint", methods[10].Name);
        Assert.Equal("SetEndpointVisibility", methods[11].Name);
        Assert.Equal([typeof(string), typeof(AudioRole)], methods[10].GetParameters().Select(p => p.ParameterType).ToArray());
        Assert.Equal([typeof(string), typeof(int)], methods[11].GetParameters().Select(p => p.ParameterType).ToArray());
        Assert.All(methods, method => Assert.NotNull(method.GetCustomAttribute<PreserveSigAttribute>()));
    }

    private static Type GetNestedInterface(string name) =>
        typeof(CoreAudioBackend).GetNestedType(name, NestedTypeFlags)
        ?? throw new InvalidOperationException($"Nested interop interface '{name}' was not found on CoreAudioBackend.");
}
