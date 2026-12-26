using System.Text.Json;

namespace MASS4.Timeline.Tests;

/// <summary>Checks the stored document format.</summary>
public sealed class JsonTests
{
    static TimelineTime T(long n, long d = 1) => new(n, d);

    /// <summary>Every stored field returns from a file, and computed values are not stored.</summary>
    [Fact]
    public void EveryFieldSurvivesARoundTrip()
    {
        var clip = new TimelineClip
        {
            Name = "clip",
            Start = T(1, 3),
            Duration = T(2),
            SourceOffset = T(3),
            PlaybackRate = 0.5,
            PlaybackRateNumerator = 24000,
            PlaybackRateDenominator = 1001,
            BindingKey = "binding",
            PayloadKey = "payload",
            GroupId = Guid.NewGuid(),
            FadeIn = T(1, 4),
            FadeOut = T(1, 5),
            BlendEnvelope = new TimelineBlendEnvelope(T(1), T(4), T(1, 2), T(1, 3)),
            Weight = 0.25
        };
        var child = new TimelineTrack { Name = "child", Clips = [clip], IsMuted = true, IsLocked = true };
        var document = new TimelineDocument
        {
            Tracks = [new TimelineTrack { Name = "parent", Children = [child] }],
            Markers = [new TimelineMarker { Name = "marker", Time = T(7, 2) }],
            Regions = [new TimelineRegion { Name = "loop", Range = new(T(1), T(2)), Kind = TimelineRegionKind.Loop }]
        };

        var json = TimelineJson.Serialize(document);
        var restored = TimelineJson.Deserialize(json);

        Assert.Equal(json, TimelineJson.Serialize(restored));
        Assert.Equal(clip, restored.Tracks[0].Children[0].Clips[0]);
        Assert.Equal(document.Markers[0], restored.Markers[0]);
        Assert.Equal(document.Regions[0], restored.Regions[0]);
        using var parsed = JsonDocument.Parse(json);
        var stored = parsed.RootElement.GetProperty("Document").GetProperty("Tracks")[0].GetProperty("Children")[0]
            .GetProperty("Clips")[0];
        Assert.False(stored.TryGetProperty("Range", out _));
    }

    /// <summary>A field that a file does not have keeps the value of a new record, and unknown fields are ignored.</summary>
    [Fact]
    public void MissingFieldsKeepTheirInitialValues()
    {
        var document = TimelineJson.Deserialize("""
            {"Version":1,"Document":{"Future":[1],"Tracks":[{"Future":1,"Clips":[{"Duration":[1,1],"Future":{}}]}],
            "Markers":[{"Future":null}],"Regions":[{"Future":true}]}}
            """);
        var clip = document.Tracks[0].Clips[0];
        Assert.Equal(1, clip.Weight);
        Assert.Equal(1, clip.PlaybackRate);
        Assert.Equal(1, clip.PlaybackRateDenominator);
        Assert.NotEqual(Guid.Empty, clip.Id);
        Assert.Equal(string.Empty, document.Tracks[0].Name);
        Assert.Empty(document.Tracks[0].Children);
    }

    /// <summary>Values of the wrong type fail as invalid JSON.</summary>
    [Theory]
    [InlineData("[]")]
    [InlineData("{\"Version\":1,\"Document\":null}")]
    [InlineData("{\"Version\":1,\"Document\":{\"Tracks\":null}}")]
    [InlineData("{\"Version\":1,\"Document\":{\"Tracks\":[null]}}")]
    [InlineData("{\"Version\":1,\"Document\":{\"Tracks\":[{\"Id\":\"x\"}]}}")]
    [InlineData("{\"Version\":1,\"Document\":{\"Regions\":[{\"Range\":{\"Start\":[1,1]}}]}}")]
    public void WrongTypesAreRejected(string json) =>
        Assert.Throws<JsonException>(() => TimelineJson.Deserialize(json));
}
