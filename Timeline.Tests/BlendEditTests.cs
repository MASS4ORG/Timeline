namespace MASS4.Timeline.Tests;

/// <summary>Tests transactional edits to a clip's contribution weight.</summary>
public sealed class BlendEditTests
{
    /// <summary>Changes the sample weight, keeps the fade envelope and restores it on undo.</summary>
    [Fact]
    public void WeightEditKeepsFadeEnvelopeAndSupportsUndo()
    {
        var clip = new TimelineClip { Duration = new(2, 1), FadeIn = new(1, 1) };
        var document = new TimelineDocument { Tracks = [new TimelineTrack { Clips = [clip] }] };
        var history = new TimelineHistory(document);
        var time = new TimelineTime(1, 2);
        history.Execute(value => TimelineEdits.SetWeight(value, [clip.Id], 0.5));
        Assert.Equal(0.25, Assert.Single(TimelineEvaluator.Sample(history.Document, time)).Weight, 8);
        Assert.Equal(clip.FadeIn, history.Document.Tracks[0].Clips[0].FadeIn);
        Assert.True(history.Undo());
        Assert.Same(document, history.Document);
    }

    /// <summary>Rejects invalid weights and locked clips without changing history.</summary>
    [Fact]
    public void RejectsInvalidWeightAndLockedClip()
    {
        var clip = new TimelineClip { Duration = new(1, 1) };
        var document = new TimelineDocument
        {
            Tracks = [new TimelineTrack { IsLocked = true, Children = [new TimelineTrack { Clips = [clip] }] }]
        };
        var history = new TimelineHistory(document);
        Assert.Throws<ArgumentOutOfRangeException>(() => history.Execute(value =>
            TimelineEdits.SetWeight(value, [clip.Id], double.NaN)));
        Assert.Throws<InvalidOperationException>(() => history.Execute(value =>
            TimelineEdits.SetWeight(value, [clip.Id], 0.5)));
        Assert.Same(document, history.Document);
        Assert.False(history.CanUndo);
    }
}
