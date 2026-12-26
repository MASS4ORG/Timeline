namespace MASS4.Timeline.Tests;

public sealed class GroupAndHistoryTests
{
    static TimelineTime T(long value) => new(value, 1);

    [Fact]
    public void CopiesPreserveGroupMembershipWithoutLinkingToOriginals()
    {
        var group = Guid.NewGuid();
        var a = new TimelineClip { GroupId = group };
        var b = new TimelineClip { GroupId = group };
        var track = new TimelineTrack { Clips = [a, b] };
        var document = new TimelineDocument { Tracks = [track] };
        var duplicate = TimelineEdits.Duplicate(document, [a.Id, b.Id], T(1));
        var copies = duplicate.Tracks[0].Clips.Where(c => c.Id != a.Id && c.Id != b.Id).ToArray();
        Assert.NotEqual(group, copies[0].GroupId);
        Assert.Equal(copies[0].GroupId, copies[1].GroupId);
        var clipboard = TimelineClipboard.Copy(document, [a.Id, b.Id]);
        var pasted = clipboard.Paste(document, T(2)).Tracks[0].Clips.Skip(2).ToArray();
        Assert.NotEqual(group, pasted[0].GroupId);
        Assert.Equal(pasted[0].GroupId, pasted[1].GroupId);
        var targeted = clipboard.Paste(document, track.Id, T(2)).Tracks[0].Clips.Skip(2).ToArray();
        Assert.NotEqual(pasted[0].GroupId, targeted[0].GroupId);
        Assert.Equal(targeted[0].GroupId, targeted[1].GroupId);
    }

    [Fact]
    public void GroupMovesAtomicallyAndSurvivesJson()
    {
        var a = new TimelineClip { Start = T(1), Duration = T(2) };
        var b = new TimelineClip { Start = T(4), Duration = T(1) };
        var track = new TimelineTrack { Clips = [a, b] };
        var group = Guid.NewGuid();
        var document = TimelineEdits.Group(new TimelineDocument { Tracks = [track] }, [a.Id, b.Id], group);
        var history = new TimelineHistory(TimelineJson.Deserialize(TimelineJson.Serialize(document)));
        history.Execute(d => TimelineEdits.MoveGroup(d, group, T(3)));
        Assert.Equal(T(4), history.Document.Tracks[0].Clips[0].Start);
        Assert.Equal(T(7), history.Document.Tracks[0].Clips[1].Start);
        Assert.True(history.Undo());
        Assert.Equal(T(1), history.Document.Tracks[0].Clips[0].Start);
        Assert.True(history.Redo());
        var ungrouped = TimelineEdits.Ungroup(history.Document, [a.Id]);
        Assert.Null(ungrouped.Tracks[0].Clips[0].GroupId);
    }

    [Fact]
    public void ReparentRejectsCyclesAndLockedDestinations()
    {
        var child = new TimelineTrack();
        var a = new TimelineTrack { Children = [child] };
        var b = new TimelineTrack();
        var document = new TimelineDocument { Tracks = [a, b] };
        var moved = TimelineEdits.ReparentTrack(document, child.Id, b.Id, 0);
        Assert.Empty(moved.Tracks[0].Children);
        Assert.Equal(child.Id, moved.Tracks[1].Children[0].Id);
        Assert.Throws<ArgumentException>(() => TimelineEdits.ReparentTrack(document, a.Id, child.Id, 0));
        var locked = document with { Tracks = [a, b with { IsLocked = true }] };
        Assert.Throws<InvalidOperationException>(() => TimelineEdits.ReparentTrack(locked, child.Id, b.Id, 0));
    }

    [Fact]
    public void SharedHistoryAndNoOverlapPolicyRejectWithoutChangingState()
    {
        var a = new TimelineClip { Start = T(0), Duration = T(2) };
        var b = new TimelineClip { Start = T(2), Duration = T(2) };
        var stack = new TimelineUndoStack();
        var history = new TimelineHistory(new TimelineDocument { Tracks = [new TimelineTrack { Clips = [a, b] }] },
            new TimelineNoOverlapPolicy(), stack);
        Assert.Throws<InvalidOperationException>(() => history.Execute(d => TimelineEdits.Move(d, [b.Id], T(-1))));
        Assert.False(stack.CanUndo);
        history.Execute(d => TimelineEdits.Move(d, [b.Id], T(1)));
        var scalar = 1;
        scalar = 2;
        stack.Record(() => scalar = 1, () => scalar = 2);
        Assert.True(history.Undo());
        Assert.Equal(1, scalar);
        Assert.True(stack.Undo());
        Assert.Equal(T(2), history.Document.Tracks[0].Clips[1].Start);
        Assert.True(stack.Redo());
        Assert.True(stack.Redo());
        Assert.Equal(2, scalar);
    }

    [Fact]
    public void GroupedActionsUndoAndRedoAsOneEntry()
    {
        var stack = new TimelineUndoStack();
        var log = new List<string>();
        void Record(string name) => stack.Record(() => log.Add("-" + name), () => log.Add("+" + name));
        stack.Group(() =>
        {
            Record("a");
            stack.Group(() => Record("b"));
            Assert.False(stack.Undo());
        });
        stack.Group(static () => { });
        Assert.True(stack.Undo());
        Assert.False(stack.CanUndo);
        Assert.True(stack.Redo());
        Assert.Equal(["-b", "-a", "+a", "+b"], log);
    }

    [Fact]
    public void FailedGroupReversesItsActionsAndRecordsNothing()
    {
        var stack = new TimelineUndoStack();
        var value = 1;
        Assert.Throws<InvalidOperationException>(() => stack.Group(() =>
        {
            value = 2;
            stack.Record(() => value = 1, () => value = 2);
            throw new InvalidOperationException();
        }));
        Assert.Equal(1, value);
        Assert.False(stack.CanUndo);
    }
}
