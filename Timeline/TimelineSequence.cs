using System.Collections.Immutable;
using System.Runtime.CompilerServices;

namespace MASS4.Timeline;

/// <summary>Resolves host-owned nested documents by payload key.</summary>
public interface ITimelineSequenceResolver
{
    /// <summary>Returns a nested document or null when the payload is not a sequence.</summary>
    TimelineDocument? Resolve(string payloadKey);
}

/// <summary>Samples nested sequences with explicit cycle and depth limits.</summary>
public static class TimelineSequence
{
    const int DepthLimit = 64;

    /// <summary>Returns samples in parent-first order with inherited weights.</summary>
    public static ImmutableArray<TimelineSample> Sample(TimelineDocument document, TimelineTime time,
        ITimelineSequenceResolver resolver, int maxDepth = 16)
    {
        var results = new List<TimelineSample>();
        Sample(document, time, resolver, results, maxDepth);
        return [.. results];
    }

    /// <summary>Replaces the contents of a reusable list with samples in parent-first order.</summary>
    public static void Sample(TimelineDocument document, TimelineTime time, ITimelineSequenceResolver resolver,
        List<TimelineSample> results, int maxDepth = 16)
    {
        ArgumentNullException.ThrowIfNull(document);
        ArgumentNullException.ThrowIfNull(resolver);
        ArgumentNullException.ThrowIfNull(results);
        if (maxDepth is < 0 or > DepthLimit)
        {
            throw new ArgumentOutOfRangeException(nameof(maxDepth));
        }

        results.Clear();
        var active = new ActiveDocuments();
        Visit(new Walk(active, resolver, results, maxDepth), document, time, 1, 0);
    }

    static void Visit(in Walk walk, TimelineDocument document, TimelineTime time, double weight, int depth)
    {
        walk.Active[depth] = document;
        foreach (var track in document.Tracks)
        {
            VisitTrack(walk, track, time, weight, depth);
        }
    }

    static void VisitTrack(in Walk walk, TimelineTrack track, TimelineTime time, double weight, int depth)
    {
        if (track.IsMuted)
        {
            return;
        }

        foreach (var clip in track.Clips)
        {
            if (!TimelineEvaluator.TrySample(track, clip, time, out var sample))
            {
                continue;
            }

            sample = sample with { Weight = sample.Weight * weight };
            walk.Results.Add(sample);
            if (clip.PayloadKey is not { } key || walk.Resolver.Resolve(key) is not { } nested)
            {
                continue;
            }

            if (depth >= walk.MaxDepth || IsActive(walk.Active[..(depth + 1)], nested))
            {
                throw new InvalidOperationException("Sequence cycle or depth limit exceeded.");
            }

            Visit(walk, nested, sample.SourceTime, sample.Weight, depth + 1);
        }
        foreach (var child in track.Children)
        {
            VisitTrack(walk, child, time, weight, depth);
        }
    }

    static bool IsActive(ReadOnlySpan<TimelineDocument> active, TimelineDocument document)
    {
        foreach (var item in active)
        {
            if (ReferenceEquals(item, document))
            {
                return true;
            }
        }
        return false;
    }

    readonly ref struct Walk(Span<TimelineDocument> active, ITimelineSequenceResolver resolver,
        List<TimelineSample> results, int maxDepth)
    {
        public Span<TimelineDocument> Active { get; } = active;
        public ITimelineSequenceResolver Resolver { get; } = resolver;
        public List<TimelineSample> Results { get; } = results;
        public int MaxDepth { get; } = maxDepth;
    }

    /// <summary>The documents on the current path, one for each depth.</summary>
    [InlineArray(DepthLimit + 1)]
    struct ActiveDocuments
    {
        TimelineDocument _first;
    }
}
