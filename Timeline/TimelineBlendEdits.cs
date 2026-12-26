namespace MASS4.Timeline;

/// <summary>Provides clip blend weight edits.</summary>
public static partial class TimelineEdits
{
    /// <summary>Sets the contribution weight of selected clips and respects locked tracks.</summary>
    public static TimelineDocument SetWeight(TimelineDocument document, IEnumerable<Guid> ids, double weight)
    {
        if (!double.IsFinite(weight) || weight < 0)
        {
            throw new ArgumentOutOfRangeException(nameof(weight));
        }

        return Change(document, ids, clip => [clip with { Weight = weight }]);
    }
}
