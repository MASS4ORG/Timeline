using System.Collections.Immutable;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace MASS4.Timeline;

/// <summary>Serializes versioned documents, including optional clip blend envelopes; payloads are stored separately.</summary>
public static class TimelineJson
{
    internal const int MaxDepth = 128;

    /// <summary>Writes a validated document in the current format.</summary>
    public static string Serialize(TimelineDocument document)
    {
        TimelineValidation.Validate(document);
        return JsonSerializer.Serialize(new TimelineEnvelope(1, document), TimelineJsonContext.Default.TimelineEnvelope);
    }
    /// <summary>Reads and validates a document within the supplied character limit.</summary>
    public static TimelineDocument Deserialize(string json, int maxCharacters = 10_000_000)
    {
        ArgumentNullException.ThrowIfNull(json);
        if (maxCharacters <= 0 || json.Length > maxCharacters)
        {
            throw new ArgumentException("Document exceeds the import limit.");
        }

        using var parsed = JsonDocument.Parse(json, new JsonDocumentOptions { MaxDepth = MaxDepth });
        var document = ReadEnvelope(parsed.RootElement);
        TimelineValidation.Validate(document);
        return document;
    }

    // The generated reader sets fields that a file does not have to default values instead of the values of a new
    // record (.NET 10), so the records are read here. Unknown fields are ignored.
    static TimelineDocument ReadEnvelope(JsonElement root)
    {
        try
        {
            if (!root.TryGetProperty("Version", out var version) || version.GetInt32() != 1 ||
                !root.TryGetProperty("Document", out var document) || document.ValueKind == JsonValueKind.Null)
            {
                throw new JsonException("Unsupported document version.");
            }
            return ReadDocument(document);
        }
        catch (Exception error) when (error is InvalidOperationException or FormatException)
        {
            throw new JsonException("The document contains a value of the wrong type.", error);
        }
    }

    static TimelineDocument ReadDocument(JsonElement json)
    {
        var result = new TimelineDocument();
        foreach (var field in json.EnumerateObject())
        {
            var value = field.Value;
            result = field.Name switch
            {
                nameof(result.Tracks) => result with { Tracks = ReadArray(value, ReadTrack) },
                nameof(result.Markers) => result with { Markers = ReadArray(value, ReadMarker) },
                nameof(result.Regions) => result with { Regions = ReadArray(value, ReadRegion) },
                _ => result
            };
        }
        return result;
    }

    static TimelineTrack ReadTrack(JsonElement json)
    {
        var result = new TimelineTrack();
        foreach (var field in json.EnumerateObject())
        {
            var value = field.Value;
            result = field.Name switch
            {
                nameof(result.Id) => result with { Id = value.GetGuid() },
                nameof(result.Name) => result with { Name = value.GetString()! },
                nameof(result.Clips) => result with { Clips = ReadArray(value, ReadClip) },
                nameof(result.Children) => result with { Children = ReadArray(value, ReadTrack) },
                nameof(result.IsMuted) => result with { IsMuted = value.GetBoolean() },
                nameof(result.IsLocked) => result with { IsLocked = value.GetBoolean() },
                _ => result
            };
        }
        return result;
    }

    static TimelineClip ReadClip(JsonElement json)
    {
        var result = new TimelineClip();
        foreach (var field in json.EnumerateObject())
        {
            result = ReadClipTiming(ReadClipContent(result, field.Name, field.Value), field.Name, field.Value);
        }
        return result;
    }

    static TimelineClip ReadClipContent(TimelineClip clip, string name, JsonElement value) => name switch
    {
        nameof(clip.Id) => clip with { Id = value.GetGuid() },
        nameof(clip.Name) => clip with { Name = value.GetString()! },
        nameof(clip.BindingKey) => clip with { BindingKey = value.GetString() },
        nameof(clip.PayloadKey) => clip with { PayloadKey = value.GetString() },
        nameof(clip.GroupId) => clip with { GroupId = IsNull(value) ? null : value.GetGuid() },
        nameof(clip.Weight) => clip with { Weight = value.GetDouble() },
        nameof(clip.FadeIn) => clip with { FadeIn = ReadTime(value) },
        nameof(clip.FadeOut) => clip with { FadeOut = ReadTime(value) },
        nameof(clip.BlendEnvelope) => clip with
        {
            BlendEnvelope = value.Deserialize(TimelineJsonContext.Default.TimelineBlendEnvelope)
        },
        _ => clip
    };

    static TimelineClip ReadClipTiming(TimelineClip clip, string name, JsonElement value) => name switch
    {
        nameof(clip.Start) => clip with { Start = ReadTime(value) },
        nameof(clip.Duration) => clip with { Duration = ReadTime(value) },
        nameof(clip.SourceOffset) => clip with { SourceOffset = ReadTime(value) },
        nameof(clip.PlaybackRate) => clip with { PlaybackRate = value.GetDouble() },
        nameof(clip.PlaybackRateNumerator) => clip with
        {
            PlaybackRateNumerator = IsNull(value) ? null : value.GetInt64()
        },
        nameof(clip.PlaybackRateDenominator) => clip with { PlaybackRateDenominator = value.GetInt64() },
        _ => clip
    };

    static TimelineMarker ReadMarker(JsonElement json)
    {
        var result = new TimelineMarker();
        foreach (var field in json.EnumerateObject())
        {
            var value = field.Value;
            result = field.Name switch
            {
                nameof(result.Id) => result with { Id = value.GetGuid() },
                nameof(result.Name) => result with { Name = value.GetString()! },
                nameof(result.Time) => result with { Time = ReadTime(value) },
                _ => result
            };
        }
        return result;
    }

    static TimelineRegion ReadRegion(JsonElement json)
    {
        var result = new TimelineRegion();
        foreach (var field in json.EnumerateObject())
        {
            var value = field.Value;
            result = field.Name switch
            {
                nameof(result.Id) => result with { Id = value.GetGuid() },
                nameof(result.Name) => result with { Name = value.GetString()! },
                nameof(result.Range) => result with { Range = TimelineRegionRangeConverter.Read(value) },
                nameof(result.Kind) => result with { Kind = (TimelineRegionKind)value.GetInt32() },
                _ => result
            };
        }
        return result;
    }

    static ImmutableArray<T> ReadArray<T>(JsonElement json, Func<JsonElement, T> read)
    {
        var result = ImmutableArray.CreateBuilder<T>(json.GetArrayLength());
        foreach (var item in json.EnumerateArray())
        {
            result.Add(read(item));
        }
        return result.MoveToImmutable();
    }

    static TimelineTime ReadTime(JsonElement json) => json.Deserialize(TimelineJsonContext.Default.TimelineTime);

    static bool IsNull(JsonElement json) => json.ValueKind == JsonValueKind.Null;
}

sealed record TimelineEnvelope(int Version, TimelineDocument Document);

[JsonSourceGenerationOptions(MaxDepth = TimelineJson.MaxDepth, Converters = [typeof(TimelineTimeConverter)])]
[JsonSerializable(typeof(TimelineEnvelope))]
sealed partial class TimelineJsonContext : JsonSerializerContext;

sealed class TimelineTimeConverter : JsonConverter<TimelineTime>
{
    /// <summary>Converts the timeline time value.</summary>
    public override TimelineTime Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
    {
        if (reader.TokenType != JsonTokenType.StartArray || !reader.Read() || reader.TokenType !=
            JsonTokenType.Number)
        {
            throw new JsonException();
        }

        var numerator = reader.GetInt64();
        if (!reader.Read() || reader.TokenType != JsonTokenType.Number)
        {
            throw new JsonException();
        }

        var denominator = reader.GetInt64();
        return !reader.Read() || reader.TokenType != JsonTokenType.EndArray || denominator <= 0
            ? throw new JsonException()
            : new TimelineTime(numerator, denominator);
    }
    /// <summary>Converts the timeline time value.</summary>
    public override void Write(Utf8JsonWriter writer, TimelineTime value, JsonSerializerOptions options)
    {
        writer.WriteStartArray();
        writer.WriteNumberValue(value.Numerator);
        writer.WriteNumberValue(value.Denominator);
        writer.WriteEndArray();
    }
}
