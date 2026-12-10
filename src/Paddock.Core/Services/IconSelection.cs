namespace Paddock.Core.Services;

/// <summary>Where an arrow key (or Home/End) moves the selection in an icon grid.</summary>
public enum SelectionMove
{
    Left,
    Right,
    Up,
    Down,
    First,
    Last,
}

/// <summary>
/// Which icons in a paddock are selected, following the rules of the desktop
/// and Explorer: a click selects one, Ctrl+click adds or removes one,
/// Shift+click selects the run from where the selection started, and the
/// arrow keys walk the grid. Items are identified by a case-insensitive key
/// (their path); the caller passes the current display order with each call,
/// so the selection never holds a stale copy of it.
/// </summary>
public sealed class IconSelection
{
    private readonly HashSet<string> _selected = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>Where a Shift-selection starts from.</summary>
    public string? Anchor { get; private set; }

    /// <summary>The item the keyboard is on: the last one clicked or moved to.</summary>
    public string? Focus { get; private set; }

    public int Count => _selected.Count;

    public bool IsSelected(string key) => _selected.Contains(key);

    /// <summary>The selected items in display order.</summary>
    public IReadOnlyList<string> InOrder(IReadOnlyList<string> order)
        => order.Where(_selected.Contains).ToList();

    /// <summary>A click on an item. Returns true when the selection changed.</summary>
    public bool Click(IReadOnlyList<string> order, string key, bool ctrl = false, bool shift = false)
    {
        var before = Snapshot();

        if (shift && Anchor is { } anchor && IndexOf(order, anchor) >= 0)
        {
            SelectRange(order, anchor, key, keepOthers: ctrl);
        }
        else if (ctrl)
        {
            if (!_selected.Remove(key))
                _selected.Add(key);

            Anchor = key;
        }
        else
        {
            _selected.Clear();
            _selected.Add(key);
            Anchor = key;
        }

        Focus = key;
        return !before.SetEquals(_selected);
    }

    /// <summary>Selects exactly one item, as a plain click does.</summary>
    public bool SelectOnly(string key) => Click([], key);

    /// <summary>Selects everything. Returns true when the selection changed.</summary>
    public bool SelectAll(IReadOnlyList<string> order)
    {
        var before = _selected.Count;
        _selected.UnionWith(order);

        if (order.Count > 0)
        {
            Anchor ??= order[0];
            Focus ??= order[^1];
        }

        return _selected.Count != before;
    }

    /// <summary>Clears the selection. Returns true when there was one.</summary>
    public bool Clear()
    {
        var had = _selected.Count > 0;
        _selected.Clear();
        Anchor = null;
        Focus = null;
        return had;
    }

    /// <summary>
    /// Forgets items that are no longer in the paddock. Returns true when the
    /// selection changed.
    /// </summary>
    public bool Retain(IReadOnlyList<string> order)
    {
        var present = new HashSet<string>(order, StringComparer.OrdinalIgnoreCase);
        var removed = _selected.RemoveWhere(key => !present.Contains(key)) > 0;

        if (Anchor is not null && !present.Contains(Anchor))
            Anchor = null;

        if (Focus is not null && !present.Contains(Focus))
            Focus = null;

        return removed;
    }

    /// <summary>
    /// Moves the selection with the keyboard through a grid that is
    /// <paramref name="columns"/> wide. With <paramref name="extend"/> (Shift)
    /// the run from the anchor to the new item is selected. Returns the item
    /// now focused, or null when the paddock is empty.
    /// </summary>
    public string? Move(IReadOnlyList<string> order, int columns, SelectionMove move, bool extend = false)
    {
        if (order.Count == 0)
            return null;

        columns = Math.Max(1, columns);
        var current = Focus is null ? -1 : IndexOf(order, Focus);
        int target;

        if (current < 0)
        {
            // Nothing focused yet: any key starts at the first item (or the last, for End).
            target = move == SelectionMove.Last ? order.Count - 1 : 0;
        }
        else
        {
            target = move switch
            {
                SelectionMove.Left => current - 1,
                SelectionMove.Right => current + 1,
                SelectionMove.Up => current - columns,
                SelectionMove.Down => current + columns,
                SelectionMove.First => 0,
                _ => order.Count - 1,
            };

            // Down from the row above a short last row lands on its last item.
            if (move == SelectionMove.Down && target >= order.Count && current / columns < (order.Count - 1) / columns)
                target = order.Count - 1;

            // Otherwise an arrow that would leave the grid stays put.
            if (target < 0 || target >= order.Count)
                target = current;
        }

        var key = order[target];

        if (extend && Anchor is { } anchor && IndexOf(order, anchor) >= 0)
        {
            SelectRange(order, anchor, key, keepOthers: false);
        }
        else
        {
            _selected.Clear();
            _selected.Add(key);
            Anchor = key;
        }

        Focus = key;
        return key;
    }

    private void SelectRange(IReadOnlyList<string> order, string from, string to, bool keepOthers)
    {
        var start = IndexOf(order, from);
        var end = IndexOf(order, to);

        if (!keepOthers)
            _selected.Clear();

        if (start < 0 || end < 0)
        {
            _selected.Add(to);
            return;
        }

        if (start > end)
            (start, end) = (end, start);

        for (var i = start; i <= end; i++)
            _selected.Add(order[i]);
    }

    private HashSet<string> Snapshot() => new(_selected, StringComparer.OrdinalIgnoreCase);

    private static int IndexOf(IReadOnlyList<string> order, string key)
    {
        for (var i = 0; i < order.Count; i++)
        {
            if (string.Equals(order[i], key, StringComparison.OrdinalIgnoreCase))
                return i;
        }

        return -1;
    }
}
