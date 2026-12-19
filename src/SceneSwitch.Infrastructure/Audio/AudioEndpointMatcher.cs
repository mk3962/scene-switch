using System.Text.RegularExpressions;
using SceneSwitch.Domain.Models;

namespace SceneSwitch.Infrastructure.Audio;

/// <summary>Classification of an audio endpoint match attempt.</summary>
public enum AudioMatchStatus
{
    Matched,
    NotFound,
    Ambiguous,
}

/// <summary>Outcome of matching a scene's audio criteria against active render endpoints.</summary>
public sealed record AudioMatchResult(
    AudioMatchStatus Status,
    AudioEndpointInfo? Endpoint,
    IReadOnlyList<AudioEndpointInfo> Candidates,
    string Message)
{
    public bool IsMatched => Status == AudioMatchStatus.Matched;

    public bool IsNotFound => Status == AudioMatchStatus.NotFound;

    public bool IsAmbiguous => Status == AudioMatchStatus.Ambiguous;

    public static AudioMatchResult Matched(AudioEndpointInfo endpoint, string message) =>
        new(AudioMatchStatus.Matched, endpoint, [endpoint], message);

    public static AudioMatchResult NotFound(string message) =>
        new(AudioMatchStatus.NotFound, null, [], message);

    public static AudioMatchResult Ambiguous(IReadOnlyList<AudioEndpointInfo> candidates, string message) =>
        new(AudioMatchStatus.Ambiguous, null, candidates, message);
}

/// <summary>
/// Multi-layer audio endpoint matcher (decision 3A): exact ID first, then adapter name
/// plus friendly name core with leading numeric prefixes stripped. Never guesses on ambiguity.
/// </summary>
public static class AudioEndpointMatcher
{
    private static readonly Regex LeadingNumberPrefix = new(@"^\d+\s*-\s*", RegexOptions.Compiled | RegexOptions.CultureInvariant);

    /// <summary>Matches <paramref name="criteria"/> against the supplied active endpoints.</summary>
    public static AudioMatchResult Match(AudioMatchCriteria criteria, IReadOnlyList<AudioEndpointInfo> endpoints)
    {
        ArgumentNullException.ThrowIfNull(criteria);
        ArgumentNullException.ThrowIfNull(endpoints);

        if (!string.IsNullOrWhiteSpace(criteria.Id))
        {
            var desiredId = criteria.Id.Trim();
            var idMatches = endpoints
                .Where(e => string.Equals(e.Id?.Trim(), desiredId, StringComparison.OrdinalIgnoreCase))
                .ToList();

            if (idMatches.Count == 1)
            {
                return AudioMatchResult.Matched(idMatches[0], $"Matched '{idMatches[0].DisplayName}' by endpoint id.");
            }

            if (idMatches.Count > 1)
            {
                return AudioMatchResult.Ambiguous(
                    idMatches,
                    $"Ambiguous audio endpoint match by id '{desiredId}': {FormatCandidates(idMatches)}");
            }
        }

        var desiredCore = ExtractCoreName(criteria.FriendlyNameCore);
        if (string.IsNullOrEmpty(desiredCore))
        {
            return AudioMatchResult.NotFound($"No audio endpoint matched criteria ({DescribeCriteria(criteria)}).");
        }

        var desiredAdapter = criteria.AdapterName?.Trim();
        var fallbackMatches = endpoints
            .Where(e =>
                string.Equals(e.CoreName, desiredCore, StringComparison.OrdinalIgnoreCase) &&
                (string.IsNullOrEmpty(desiredAdapter) ||
                 string.Equals(e.EffectiveAdapterName, desiredAdapter, StringComparison.OrdinalIgnoreCase)))
            .ToList();

        if (fallbackMatches.Count == 1)
        {
            return AudioMatchResult.Matched(
                fallbackMatches[0],
                $"Matched '{fallbackMatches[0].DisplayName}' by friendly name core + adapter.");
        }

        if (fallbackMatches.Count > 1)
        {
            return AudioMatchResult.Ambiguous(
                fallbackMatches,
                $"Ambiguous audio endpoint match for core '{desiredCore}' ({desiredAdapter ?? "any adapter"}): {FormatCandidates(fallbackMatches)}");
        }

        return AudioMatchResult.NotFound($"No audio endpoint matched criteria ({DescribeCriteria(criteria)}).");
    }

    /// <summary>Strips a leading numeric prefix such as <c>1 - </c> and any combined adapter suffix.</summary>
    public static string ExtractCoreName(string? friendlyName)
    {
        if (string.IsNullOrWhiteSpace(friendlyName))
        {
            return string.Empty;
        }

        var name = friendlyName.Trim();
        var openParen = name.LastIndexOf(" (", StringComparison.Ordinal);
        if (openParen > 0 && name.EndsWith(')'))
        {
            name = name[..openParen].Trim();
        }

        return LeadingNumberPrefix.Replace(name, string.Empty).Trim();
    }

    /// <summary>Extracts the adapter part from a combined <c>"Name (Adapter)"</c> friendly name.</summary>
    public static string? TryExtractAdapterFromCombinedName(string? friendlyName)
    {
        if (string.IsNullOrWhiteSpace(friendlyName))
        {
            return null;
        }

        var name = friendlyName.Trim();
        if (!name.EndsWith(')'))
        {
            return null;
        }

        var openParen = name.LastIndexOf(" (", StringComparison.Ordinal);
        if (openParen <= 0)
        {
            return null;
        }

        var adapter = name[(openParen + 2)..^1].Trim();
        return adapter.Length > 0 ? adapter : null;
    }

    private static string FormatCandidates(IReadOnlyList<AudioEndpointInfo> candidates) =>
        string.Join(", ", candidates.Select(c => $"{c.DisplayName} [{c.Id}]"));

    private static string DescribeCriteria(AudioMatchCriteria criteria) =>
        $"id='{criteria.Id ?? "(none)"}', friendly_name_core='{criteria.FriendlyNameCore ?? "(none)"}', adapter_name='{criteria.AdapterName ?? "(none)"}'.";
}
