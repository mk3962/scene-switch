namespace SceneSwitch.Infrastructure.Audio;

/// <summary>Read-only description of an active audio render endpoint.</summary>
/// <param name="Id">Stable endpoint ID, e.g. <c>{0.0.0.00000000}.{guid}</c>.</param>
/// <param name="FriendlyName">Device friendly name, optionally combined as <c>"Name (Adapter)"</c>.</param>
/// <param name="AdapterName">Audio adapter friendly name when available.</param>
public sealed record AudioEndpointInfo(string Id, string FriendlyName, string? AdapterName = null)
{
    /// <summary>Friendly name core with any leading numeric prefix and adapter suffix removed.</summary>
    public string CoreName => AudioEndpointMatcher.ExtractCoreName(FriendlyName);

    /// <summary>Adapter name supplied by the backend, or parsed from a combined friendly name.</summary>
    public string? EffectiveAdapterName =>
        !string.IsNullOrWhiteSpace(AdapterName)
            ? AdapterName.Trim()
            : AudioEndpointMatcher.TryExtractAdapterFromCombinedName(FriendlyName);

    /// <summary>Human readable name for diagnostics, avoiding duplicated adapter suffixes.</summary>
    public string DisplayName
    {
        get
        {
            var name = FriendlyName?.Trim() ?? string.Empty;
            var adapter = AdapterName?.Trim();
            if (string.IsNullOrEmpty(adapter) || name.Contains(adapter, StringComparison.OrdinalIgnoreCase))
            {
                return name;
            }

            return string.IsNullOrEmpty(name) ? adapter : $"{name} ({adapter})";
        }
    }
}
