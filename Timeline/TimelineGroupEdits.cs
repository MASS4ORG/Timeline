using System.Collections.Immutable;

namespace MASS4.Timeline;

/// <summary>Provides group and track hierarchy edits.</summary>
public static partial class TimelineEdits
{
    internal static TimelineClip CopyClip(TimelineClip clip, TimelineTime delta, Dictionary<Guid, Guid> groups)
    {
        Guid? group = null;
        if (clip.GroupId is { } id)
        {
            if (!groups.TryGetValue(id, out var replacement))
            {
                replacement = Guid.NewGuid();
                groups.Add(id, replacement);
            }
            group = replacement;
        }
        return clip with { Id = Guid.NewGuid(), Start = clip.Start + delta, GroupId = group };
    }
    /// <summary>Assigns selected clips to a nonempty group identity.</summary>
    public static TimelineDocument Group(TimelineDocument document, IEnumerable<Guid> ids, Guid groupId)
    {
        if (groupId == Guid.Empty)
        {
            throw new ArgumentException("Group identity must be nonempty.", nameof(groupId));
        }

        return Change(document, ids, clip => [clip with { GroupId = groupId }]);
    }

    /// <summary>Removes group membership from selected clips.</summary>
    public static TimelineDocument Ungroup(TimelineDocument document, IEnumerable<Guid> ids) =>
        Change(document, ids, static clip => [clip with { GroupId = null }]);

    /// <summary>Moves all clips in a group by the same delta.</summary>
    public static TimelineDocument MoveGroup(TimelineDocument document, Guid groupId, TimelineTime delta)
    {
        var ids = new List<Guid>();
        CollectGroup(document.Tracks, groupId, ids);
        return ids.Count == 0 ? throw new ArgumentException("Group does not exist.", nameof(groupId)) :
            Move(document, ids, delta);
    }

    static void CollectGroup(ImmutableArray<TimelineTrack> tracks, Guid groupId, List<Guid> ids)
    {
        foreach (var track in tracks)
        {
            ids.AddRange(track.Clips.Where(clip => clip.GroupId == groupId).Select(clip => clip.Id));
            CollectGroup(track.Children, groupId, ids);
        }
    }

    /// <summary>Moves a track under another track or to the root at the requested index.</summary>
    public static TimelineDocument ReparentTrack(TimelineDocument document, Guid trackId, Guid? parentId, int index)
    {
        var found = Find(document.Tracks, trackId, false);
        if (found.Track is null)
        {
            throw new ArgumentException("Track does not exist.", nameof(trackId));
        }

        if (found.Locked)
        {
            throw new InvalidOperationException("The source track is locked.");
        }

        if (parentId is { } parent)
        {
            if (Find([found.Track], parent, false).Track is not null)
            {
                throw new ArgumentException("A track cannot contain itself.", nameof(parentId));
            }

            var destination = Find(document.Tracks, parent, false);
            if (destination.Track is null)
            {
                throw new ArgumentException("Parent does not exist.", nameof(parentId));
            }

            if (destination.Locked)
            {
                throw new InvalidOperationException("The destination track is locked.");
            }
        }
        var tracks = Remove(document.Tracks, trackId);
        if (parentId is null)
        {
            if (index < 0 || index > tracks.Length)
            {
                throw new ArgumentOutOfRangeException(nameof(index));
            }

            tracks = tracks.Insert(index, found.Track);
        }
        else
        {
            tracks = Insert(tracks, parentId.Value, found.Track, index);
        }

        var result = document with { Tracks = tracks };
        TimelineValidation.Validate(result);
        return result;
    }

    static (TimelineTrack? Track, bool Locked) Find(ImmutableArray<TimelineTrack> tracks, Guid id, bool locked)
    {
        foreach (var track in tracks)
        {
            var isLocked = locked || track.IsLocked;
            if (track.Id == id)
            {
                return (track, isLocked);
            }

            var result = Find(track.Children, id, isLocked);
            if (result.Track is not null)
            {
                return result;
            }
        }
        return (null, false);
    }

    static ImmutableArray<TimelineTrack> Remove(ImmutableArray<TimelineTrack> tracks, Guid id) =>
        [.. tracks.Where(track => track.Id != id).Select(track => track with { Children = Remove(track.Children, id) })];

    static ImmutableArray<TimelineTrack> Insert(ImmutableArray<TimelineTrack> tracks, Guid parent,
        TimelineTrack item, int index) => [.. tracks.Select(track => track.Id == parent
            ? track with
            {
                Children = index < 0 || index > track.Children.Length
                ? throw new ArgumentOutOfRangeException(nameof(index)) : track.Children.Insert(index, item)
            }
            : track with { Children = Insert(track.Children, parent, item, index) })];
}

/// <summary>Rejects overlaps between clips on the same track.</summary>
public sealed class TimelineNoOverlapPolicy : ITimelineEditPolicy
{
    /// <summary>Throws when the candidate contains overlapping nonempty clip ranges.</summary>
    public void Validate(TimelineDocument before, TimelineDocument after) => Check(after.Tracks);

    static void Check(ImmutableArray<TimelineTrack> tracks)
    {
        foreach (var track in tracks)
        {
            var clips = track.Clips.Where(static c => c.Duration > TimelineTime.Zero).OrderBy(static c => c.Start)
                .ToArray();
            for (var i = 1; i < clips.Length; i++)
            {
                if (clips[i - 1].Range.End > clips[i].Start)
                {
                    throw new InvalidOperationException("Clips overlap on a track.");
                }
            }

            Check(track.Children);
        }
    }
}
