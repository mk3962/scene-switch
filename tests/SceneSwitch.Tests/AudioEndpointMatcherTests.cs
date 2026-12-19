using SceneSwitch.Domain.Models;
using SceneSwitch.Infrastructure.Audio;

namespace SceneSwitch.Tests;

public sealed class AudioEndpointMatcherTests
{
    private static readonly AudioEndpointInfo[] SampleEndpoints =
    [
        new("{0.0.0.00000000}.{22222222-2222-4222-8222-222222222222}", "4 - Mi TV (AMD High Definition Audio Device)", "AMD High Definition Audio Device"),
        new("{0.0.0.00000000}.{69a9a35e-925d-41fe-811e-1aaa1438473a}", "1 - GM27-CQS (AMD High Definition Audio Device)", "AMD High Definition Audio Device"),
        new("{0.0.0.00000000}.{11111111-1111-4111-8111-111111111111}", "扬声器 (High Definition Audio Device)", "High Definition Audio Device"),
        new("{0.0.0.00000000}.{edec7823-899f-40b6-9f15-b62e1ac00aa6}", "2 - HDMI (AMD High Definition Audio Device)", "AMD High Definition Audio Device"),
    ];

    [Fact]
    public void Match_ExactIdIgnoringCase_WinsOverFallbackName()
    {
        var criteria = new AudioMatchCriteria(
            Id: "{0.0.0.00000000}.{11111111-1111-4111-8111-111111111111}",
            FriendlyNameCore: "Mi TV",
            AdapterName: "AMD High Definition Audio Device");

        var result = AudioEndpointMatcher.Match(criteria, SampleEndpoints);

        Assert.True(result.IsMatched);
        Assert.Equal("{0.0.0.00000000}.{11111111-1111-4111-8111-111111111111}", result.Endpoint!.Id);
    }

    [Fact]
    public void Match_WithNumericPrefixDrift_StripsPrefixAndMatchesUniqueEndpoint()
    {
        var criteria = new AudioMatchCriteria(
            Id: "{0.0.0.00000000}.{00000000-0000-0000-0000-000000000000}",
            FriendlyNameCore: "2 - GM27-CQS",
            AdapterName: "AMD High Definition Audio Device");

        var result = AudioEndpointMatcher.Match(criteria, SampleEndpoints);

        Assert.True(result.IsMatched);
        Assert.Equal("1 - GM27-CQS (AMD High Definition Audio Device)", result.Endpoint!.FriendlyName);
    }

    [Fact]
    public void Match_FourPrefixMiTvAgainstPlainCore_MatchesByCoreAndAdapter()
    {
        var criteria = new AudioMatchCriteria(
            Id: "{0.0.0.00000000}.{stale-id}",
            FriendlyNameCore: "Mi TV",
            AdapterName: "AMD High Definition Audio Device");

        var result = AudioEndpointMatcher.Match(criteria, SampleEndpoints);

        Assert.True(result.IsMatched);
        Assert.Equal("{0.0.0.00000000}.{22222222-2222-4222-8222-222222222222}", result.Endpoint!.Id);
        Assert.Equal("Mi TV", result.Endpoint.CoreName);
    }

    [Fact]
    public void Match_ParsesCoreAndAdapterFromCombinedFriendlyName()
    {
        var endpoint = new AudioEndpointInfo("{id}", "4 - Mi TV (AMD High Definition Audio Device)");

        var result = AudioEndpointMatcher.Match(
            new AudioMatchCriteria(null, "Mi TV", "AMD High Definition Audio Device"),
            [endpoint]);

        Assert.True(result.IsMatched);
        Assert.Equal("Mi TV", endpoint.CoreName);
        Assert.Equal("AMD High Definition Audio Device", endpoint.EffectiveAdapterName);
    }

    [Fact]
    public void Match_NoCandidate_ReturnsNotFound()
    {
        var result = AudioEndpointMatcher.Match(
            new AudioMatchCriteria("{missing}", "Nonexistent Speaker", "AMD High Definition Audio Device"),
            SampleEndpoints);

        Assert.True(result.IsNotFound);
        Assert.Null(result.Endpoint);
    }

    [Fact]
    public void Match_MultipleCandidates_ReturnsAmbiguousWithoutGuessing()
    {
        var endpoints = new[]
        {
            new AudioEndpointInfo("{id-1}", "1 - GM27-CQS (AMD High Definition Audio Device)", "AMD High Definition Audio Device"),
            new AudioEndpointInfo("{id-2}", "2 - GM27-CQS (AMD High Definition Audio Device)", "AMD High Definition Audio Device"),
        };

        var result = AudioEndpointMatcher.Match(
            new AudioMatchCriteria(null, "GM27-CQS", "AMD High Definition Audio Device"),
            endpoints);

        Assert.True(result.IsAmbiguous);
        Assert.Null(result.Endpoint);
        Assert.Equal(2, result.Candidates.Count);
        Assert.Contains("Ambiguous", result.Message, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void ExtractCoreName_HandlesPrefixesAndAdapterSuffixes()
    {
        Assert.Equal("GM27-CQS", AudioEndpointMatcher.ExtractCoreName("1 - GM27-CQS"));
        Assert.Equal("Mi TV", AudioEndpointMatcher.ExtractCoreName("4 - Mi TV"));
        Assert.Equal("Mi TV", AudioEndpointMatcher.ExtractCoreName("4 - Mi TV (AMD High Definition Audio Device)"));
        Assert.Equal("扬声器", AudioEndpointMatcher.ExtractCoreName("扬声器 (High Definition Audio Device)"));
        Assert.Equal("HDMI", AudioEndpointMatcher.ExtractCoreName("2 - HDMI"));
    }
}
