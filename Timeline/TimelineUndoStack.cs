namespace MASS4.Timeline;

/// <summary>Stores reversible actions in a shared chronological history.</summary>
public sealed class TimelineUndoStack
{
    readonly Stack<(Action Undo, Action Redo)> undo = new();
    readonly Stack<(Action Undo, Action Redo)> redo = new();
    List<(Action Undo, Action Redo)>? group;

    /// <summary>Gets whether an action can be undone.</summary>
    public bool CanUndo => undo.Count > 0;
    /// <summary>Gets whether an action can be redone.</summary>
    public bool CanRedo => redo.Count > 0;

    /// <summary>Records an already applied action and clears the redo history.</summary>
    public void Record(Action undoAction, Action redoAction)
    {
        ArgumentNullException.ThrowIfNull(undoAction);
        ArgumentNullException.ThrowIfNull(redoAction);
        if (group is not null)
        {
            group.Add((undoAction, redoAction));
            return;
        }

        undo.Push((undoAction, redoAction));
        redo.Clear();
    }

    /// <summary>Records every action applied by the callback as one entry; a nested group joins the outer one.</summary>
    /// <remarks>If the callback throws, the actions it recorded are reversed and no entry is added.</remarks>
    public void Group(Action edits)
    {
        ArgumentNullException.ThrowIfNull(edits);
        if (group is not null)
        {
            edits();
            return;
        }

        var entries = group = [];
        try
        {
            edits();
        }
        catch
        {
            group = null;
            UndoAll(entries);
            throw;
        }

        group = null;
        if (entries.Count > 0)
        {
            Record(() => UndoAll(entries), () => entries.ForEach(static entry => entry.Redo()));
        }
    }

    static void UndoAll(List<(Action Undo, Action Redo)> entries)
    {
        for (var i = entries.Count - 1; i >= 0; i--)
        {
            entries[i].Undo();
        }
    }

    /// <summary>Reverses the latest action; returns false when there is none or a group is recording.</summary>
    public bool Undo()
    {
        if (group is not null || !undo.TryPeek(out var entry))
        {
            return false;
        }

        entry.Undo();
        undo.Pop();
        redo.Push(entry);
        return true;
    }

    /// <summary>Reapplies the latest undone action; returns false when there is none or a group is recording.</summary>
    public bool Redo()
    {
        if (group is not null || !redo.TryPeek(out var entry))
        {
            return false;
        }

        entry.Redo();
        redo.Pop();
        undo.Push(entry);
        return true;
    }
}

/// <summary>Samples a typed value at a timeline position.</summary>
public interface ITimelineCurve<out T>
{
    /// <summary>Evaluates the curve at the given time.</summary>
    T Evaluate(TimelineTime time);
}
