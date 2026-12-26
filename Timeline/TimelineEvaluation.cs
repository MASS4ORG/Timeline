using System.Collections.Immutable;
using System.Numerics;

namespace MASS4.Timeline;

/// <summary>A clip active at a timeline position.</summary>
public readonly record struct TimelineSample(TimelineTrack Track, TimelineClip Clip, TimelineTime SourceTime,
    double Weight);

/// <summary>Evaluates timeline positions without dispatching events.</summary>
public static class TimelineEvaluator
{
    /// <summary>Returns active clips in document order for a seek or preview.</summary>
    public static ImmutableArray<TimelineSample> Sample(TimelineDocument document, TimelineTime time)
    {
        var results = new List<TimelineSample>();
        Sample(document, time, results);
        return [.. results];
    }

    /// <summary>Replaces the contents of a reusable list with the active clips in document order.</summary>
    public static void Sample(TimelineDocument document, TimelineTime time, List<TimelineSample> results)
    {
        ArgumentNullException.ThrowIfNull(document);
        ArgumentNullException.ThrowIfNull(results);
        results.Clear();
        foreach (var track in document.Tracks)
        {
            SampleTrack(track, time, results);
        }
    }

    static void SampleTrack(TimelineTrack track, TimelineTime time, List<TimelineSample> results)
    {
        if (track.IsMuted)
        {
            return;
        }

        foreach (var clip in track.Clips)
        {
            if (TrySample(track, clip, time, out var sample))
            {
                results.Add(sample);
            }
        }
        foreach (var child in track.Children)
        {
            SampleTrack(child, time, results);
        }
    }

    internal static bool TrySample(TimelineTrack track, TimelineClip clip, TimelineTime time,
        out TimelineSample sample)
    {
        sample = default;
        if (!clip.Range.Contains(time))
        {
            return false;
        }

        var elapsed = time - clip.Start;
        var envelope = clip.BlendEnvelope;
        var fadeElapsed = elapsed;
        var fadeDuration = clip.Duration;
        var fadeIn = clip.FadeIn;
        var fadeOut = clip.FadeOut;
        if (envelope is not null)
        {
            fadeElapsed += envelope.Offset;
            fadeDuration = envelope.Duration;
            fadeIn = envelope.FadeIn;
            fadeOut = envelope.FadeOut;
        }
        var weight = clip.Weight;
        if (fadeIn > TimelineTime.Zero)
        {
            weight *= Math.Clamp(fadeElapsed.TotalSeconds / fadeIn.TotalSeconds, 0, 1);
        }

        if (fadeOut > TimelineTime.Zero)
        {
            weight *= Math.Clamp((fadeDuration - fadeElapsed).TotalSeconds / fadeOut.TotalSeconds, 0, 1);
        }

        sample = new TimelineSample(track, clip, clip.MapSourceTime(time), weight);
        return true;
    }

    /// <summary>Returns markers crossed in traversal order, excluding the origin and including the
    /// destination.</summary>
    public static ImmutableArray<TimelineMarker> TraverseMarkers(TimelineDocument document, TimelineTime from,
        TimelineTime to)
    {
        var results = new List<TimelineMarker>();
        TraverseMarkers(document, from, to, results);
        return [.. results];
    }

    /// <summary>Replaces the contents of a reusable list with the markers crossed in traversal order.</summary>
    public static void TraverseMarkers(TimelineDocument document, TimelineTime from, TimelineTime to,
        List<TimelineMarker> results)
    {
        ArgumentNullException.ThrowIfNull(document);
        ArgumentNullException.ThrowIfNull(results);
        results.Clear();
        var forward = to > from;
        foreach (var marker in document.Markers)
        {
            var time = marker.Time;
            if (forward ? time <= from || time > to : time >= from || time < to)
            {
                continue;
            }

            // Markers at one time keep their document order in both directions.
            var index = results.Count;
            while (index > 0 && (forward ? results[index - 1].Time > time : results[index - 1].Time < time))
            {
                index--;
            }

            results.Insert(index, marker);
        }
    }
}

/// <summary>An explicitly supplied host clock.</summary>
public interface ITimelineClock
{
    /// <summary>Gets the current timeline position.</summary>
    TimelineTime Position { get; }
}

/// <summary>An explicit destination for a sampled value.</summary>
public interface ITimelineBinding<in T>
{
    /// <summary>Applies a value to its host-owned target.</summary>
    void Apply(T value);

    /// <summary>Applies a value with its total clip weight, from above 0 to 1. Mix it with the target's own value
    /// to fade from and to that value; the default replaces the target's value.</summary>
    void Apply(T value, double weight) => Apply(value);
}

/// <summary>A scene-independent local transform value.</summary>
public readonly record struct TimelineTransform(Vector3 Position, Quaternion Rotation, Vector3 Scale);

/// <summary>Provides deterministic weighted blending of timeline values.</summary>
public static class TimelineBlend
{
    /// <summary>Blends scalar values using nonnegative weights.</summary>
    public static double Scalar(ReadOnlySpan<(double Value, double Weight)> values)
    {
        var maximum = MaximumWeight(values);
        double average = 0, total = 0;
        foreach (var (value, weight) in values)
        {
            if (weight <= 0) { continue; }
            if (!double.IsFinite(value)) { throw new ArgumentException("Values must be finite."); }
            var normalized = weight / maximum;
            if (normalized <= 0) { continue; }
            var fraction = normalized / (total + normalized);
            average = average * (1 - fraction) + value * fraction;
            total += normalized;
        }
        return average;
    }
    /// <summary>Blends vectors using nonnegative weights.</summary>
    public static Vector3 Vector(ReadOnlySpan<(Vector3 Value, double Weight)> values)
    {
        var maximum = MaximumWeight(values);
        double x = 0, y = 0, z = 0, total = 0;
        foreach (var (value, weight) in values)
        {
            if (weight <= 0) { continue; }
            if (!float.IsFinite(value.X) || !float.IsFinite(value.Y) || !float.IsFinite(value.Z))
            {
                throw new ArgumentException("Vectors must be finite.");
            }
            var normalized = weight / maximum;
            if (normalized <= 0) { continue; }
            var fraction = normalized / (total + normalized);
            x = x * (1 - fraction) + value.X * fraction;
            y = y * (1 - fraction) + value.Y * fraction;
            z = z * (1 - fraction) + value.Z * fraction;
            total += normalized;
        }
        return new Vector3((float)x, (float)y, (float)z);
    }
    /// <summary>Blends rotations in a common quaternion hemisphere.</summary>
    public static Quaternion Rotation(ReadOnlySpan<(Quaternion Value, double Weight)> values)
    {
        var maximum = MaximumWeight(values);
        var sum = Vector4.Zero; Quaternion reference = default; var found = false;
        foreach (var (value, weight) in values)
        {
            if (weight <= 0)
            {
                continue;
            }

            var q = NormalizeRotation(value);
            if (!found) { reference = q; found = true; }
            sum += WeightedRotation(q, reference, weight / maximum);
        }
        return !found || sum.LengthSquared() < 1e-12f
            ? throw new ArgumentException("A positive total weight is required.")
            : Quaternion.Normalize(new Quaternion(sum.X, sum.Y, sum.Z, sum.W));
    }
    static Quaternion NormalizeRotation(Quaternion value)
    {
        if (!float.IsFinite(value.X) || !float.IsFinite(value.Y) ||
            !float.IsFinite(value.Z) || !float.IsFinite(value.W) ||
            !float.IsFinite(value.LengthSquared()) || value.LengthSquared() < 1e-12f)
        {
            throw new ArgumentException("A rotation must be finite and have a usable nonzero length.");
        }
        return Quaternion.Normalize(value);
    }
    static Vector4 WeightedRotation(Quaternion value, Quaternion reference, double weight)
    {
        var sign = Quaternion.Dot(reference, value) < 0 ? -1f : 1f;
        return new Vector4(value.X, value.Y, value.Z, value.W) * ((float)weight * sign);
    }
    /// <summary>Blends position, rotation, and scale independently.</summary>
    public static TimelineTransform Transform(ReadOnlySpan<(TimelineTransform Value, double Weight)> values)
    {
        const int stackLimit = 16;
        var vectors = values.Length <= stackLimit
            ? stackalloc (Vector3 Value, double Weight)[values.Length]
            : new (Vector3 Value, double Weight)[values.Length];
        var rotations = values.Length <= stackLimit
            ? stackalloc (Quaternion Value, double Weight)[values.Length]
            : new (Quaternion Value, double Weight)[values.Length];
        for (var i = 0; i < values.Length; i++)
        {
            vectors[i] = (values[i].Value.Position, values[i].Weight);
            rotations[i] = (values[i].Value.Rotation, values[i].Weight);
        }
        var position = Vector(vectors);
        for (var i = 0; i < values.Length; i++)
        {
            vectors[i] = (values[i].Value.Scale, values[i].Weight);
        }
        return new TimelineTransform(position, Rotation(rotations), Vector(vectors));
    }
    /// <summary>Selects the highest-weight value, breaking ties by input order.</summary>
    public static T Discrete<T>(ReadOnlySpan<(T Value, double Weight)> values)
    {
        var maximum = MaximumWeight(values);
        foreach (var (value, weight) in values)
        {
            if (weight >= maximum) { return value; }
        }
        throw new ArgumentException("A positive weight is required.");
    }
    static double MaximumWeight<T>(ReadOnlySpan<(T Value, double Weight)> values)
    {
        var maximum = 0d;
        foreach (var (_, weight) in values)
        {
            if (!double.IsFinite(weight) || weight < 0)
            {
                throw new ArgumentOutOfRangeException(nameof(values), "Weights must be finite and nonnegative.");
            }
            maximum = Math.Max(maximum, weight);
        }
        return maximum > 0 ? maximum : throw new ArgumentException("A positive total weight is required.");
    }
}
