namespace TSharpVision.Semantics;

/// <summary>
/// What an adapter fills in for the node being built. One instance per builder, reset after every node; it holds the
/// view only while its adapter runs.
/// </summary>
internal sealed class SemanticNodeWriter
{
    private readonly struct PendingPart(
        SemanticRole role, CellRect local, CellTreatment treatment, SemanticState state, int index,
        string? text, int hotkeyOffset, int hotkeyLength, string? detail, ushort command, int value)
    {
        public readonly SemanticRole Role = role;
        public readonly CellRect Local = local;
        public readonly CellTreatment Treatment = treatment;
        public readonly SemanticState State = state;
        public readonly int Index = index;
        public readonly string? Text = text;
        public readonly int HotkeyOffset = hotkeyOffset;
        public readonly int HotkeyLength = hotkeyLength;
        public readonly string? Detail = detail;
        public readonly ushort Command = command;
        public readonly int Value = value;
    }

    private readonly List<PendingPart> _pending = new();
    private readonly CellRegion _scratch = new();
    private SemanticSnapshotBuilder? _builder;
    private TPoint _abs;

    private SemanticContentDraft _content;

    public TView View { get; private set; } = null!;
    /// <summary>The view and all its owners are enabled.</summary>
    public bool Enabled { get; private set; }
    public SemanticRole Role { get; set; }
    public SemanticState ExtraState { get; set; }
    public CellTreatment Treatment { get; set; }
    /// <summary>True once an adapter reported content for the node.</summary>
    public bool HasContent { get; private set; }
    /// <summary>The content the adapter reported (valid while <see cref="HasContent"/>).</summary>
    internal ref readonly SemanticContentDraft Content => ref _content;

    /// <summary>Reports the node's content. Strings are referenced, not copied; nothing is allocated here.</summary>
    public void SetContent(in SemanticContentDraft content)
    {
        _content = content;
        HasContent = true;
    }

    internal void Begin(SemanticSnapshotBuilder builder, TView view, TPoint abs, CellRegion visible, bool enabled)
    {
        _builder = builder;
        View = view;
        _abs = abs;
        Enabled = enabled;
        Restart();
    }

    /// <summary>Drops what was described so far of the same view.</summary>
    internal void Restart()
    {
        Role = SemanticRole.Unknown;
        ExtraState = SemanticState.None;
        Treatment = CellTreatment.Keep;
        _content = default;
        HasContent = false;
        _pending.Clear();
    }

    internal void Reset()
    {
        _builder = null;
        View = null!;
        _content = default; // drop string references between captures
        HasContent = false;
        _pending.Clear();
    }

    /// <summary>The view turned out to draw something its description does not cover: Unknown + Keep, marked as fallback.</summary>
    public void FallBack()
    {
        Role = SemanticRole.Unknown;
        Treatment = CellTreatment.Keep;
        ExtraState |= SemanticState.Fallback;
    }

    /// <summary>
    /// Turns the description of a bar, whose text the scene draws from the model, into one over the view's own characters:
    /// its items stay as places without text. <paramref name="colors"/> are the attributes of its normal, shortcut and
    /// disabled text and of a shortcut in the selected item (bytes 0 to 3).
    /// </summary>
    internal void KeepBarGlyphs(int colors)
    {
        Treatment = CellTreatment.GlyphOnly;
        int kept = 0;
        foreach (PendingPart p in _pending.ToArray())
            if (p.Role is SemanticRole.MenuItem or SemanticRole.StatusItem)
                _pending[kept++] = new PendingPart(p.Role, p.Local, CellTreatment.GlyphOnly, p.State, p.Index, null, -1, 0, null, p.Command, p.Value);
        _pending.RemoveRange(kept, _pending.Count - kept);
        SetContent(new SemanticContentDraft { Number = colors });
    }

    /// <summary>The id another view of the tree has (or gets) in this capture's table, e.g. a label's link.</summary>
    public SemanticId IdOf(TView view) => _builder!.IdOf(view);

    /// <summary><see cref="SemanticText.StripHotkey"/> through the builder's per-source-string cache.</summary>
    public (string? Text, int HotkeyOffset, int HotkeyLength) StripHotkey(string? marked) =>
        _builder != null ? _builder.Text.Strip(marked) : SemanticText.StripHotkey(marked);

    /// <summary>Content for a hotkey-marked title and a command (buttons, group boxes).</summary>
    public void SetMarkedContent(string? marked, ushort command = 0)
    {
        if (marked is null && command == 0) return;
        (string? text, int offset, int length) = StripHotkey(marked);
        SetContent(new SemanticContentDraft { Text = text, HotkeyOffset = offset, HotkeyLength = length, Command = command });
    }

    /// <summary>
    /// Adds a part in view-local cells. <paramref name="markedText"/> may contain <c>~hotkey~</c> markup;
    /// <paramref name="plainText"/> is taken as is (list items, titles).
    /// </summary>
    public void AddPart(SemanticRole role, int x, int y, int width, int height, CellTreatment treatment,
        SemanticState state = SemanticState.None, int index = -1, string? markedText = null, string? detail = null,
        ushort command = 0, int value = 0, string? plainText = null)
    {
        if (width <= 0 || height <= 0) return;
        (string? text, int offset, int length) = plainText != null ? (plainText, -1, 0) : StripHotkey(markedText);
        _pending.Add(new PendingPart(role, new CellRect(x, y, width, height), treatment, state, index,
            text, offset, length, detail, command, value));
    }

    // Converts the pending parts to absolute parts clipped to the node's visible region; parts left with no visible
    // cell are dropped, so a snapshot never has a part outside a visible area.
    internal void FlushParts(List<SemanticPart> parts, List<CellRect> rects, CellRegion visible)
    {
        var bounds = new CellRect(_abs.x, _abs.y, View.size.x, View.size.y);
        foreach (PendingPart p in _pending)
        {
            CellRect abs = new CellRect(_abs.x + p.Local.X, _abs.y + p.Local.Y, p.Local.Width, p.Local.Height).Intersect(bounds);
            if (abs.IsEmpty) continue;
            _scratch.SetIntersection(visible, abs);
            if (_scratch.IsEmpty) continue;
            int start = rects.Count;
            _scratch.AppendRects(rects);
            parts.Add(new SemanticPart
            {
                Role = p.Role,
                State = p.State,
                Treatment = p.Treatment,
                Bounds = abs,
                Index = p.Index,
                Text = p.Text,
                HotkeyOffset = p.HotkeyOffset,
                HotkeyLength = p.HotkeyLength,
                Detail = p.Detail,
                Command = p.Command,
                Value = p.Value,
                VisibleStart = start,
                VisibleCount = rects.Count - start,
            });
        }
        _scratch.Clear();
        _pending.Clear();
    }
}

/// <summary>Model-text helpers.</summary>
internal static class SemanticText
{
    /// <summary>
    /// Removes Turbo Vision <c>~</c> markers. The hotkey run is the text between the first marker and the next one
    /// (or the end), as <c>moveCStr</c> highlights it; offsets are UTF-16 positions in the stripped text.
    /// </summary>
    public static (string? Text, int HotkeyOffset, int HotkeyLength) StripHotkey(string? marked)
    {
        if (marked is null) return (null, -1, 0);
        int first = marked.IndexOf('~');
        if (first < 0) return (marked, -1, 0);
        var sb = new System.Text.StringBuilder(marked.Length);
        int offset = -1, length = 0, toggles = 0;
        foreach (char c in marked)
        {
            if (c == '~')
            {
                toggles++;
                if (toggles == 1) offset = sb.Length;
                else if (toggles == 2) length = sb.Length - offset;
                continue;
            }
            sb.Append(c);
        }
        if (toggles == 1) length = sb.Length - offset;
        if (length == 0) offset = -1;
        return (sb.ToString(), offset, length);
    }
}

/// <summary>
/// Per-builder cache of <see cref="SemanticText.StripHotkey"/> results, keyed by the marked source string's value.
/// </summary>
/// <remarks>
/// A changed label, menu entry or translation is a different key, so a stale result cannot be returned. The cache is
/// bounded by what is on screen: it keeps only the strings looked up in the current and the previous capture (two
/// generations, swapped at the end of each capture), so a string that left the screen is dropped after one capture.
/// It holds strings only, never a view. Strings without a marker are returned as is and not stored. Masked input
/// values never pass through it (adapters report no value or text for them).
/// </remarks>
internal sealed class SemanticTextCache
{
    private Dictionary<string, (string Text, int Offset, int Length)> _current = new(StringComparer.Ordinal);
    private Dictionary<string, (string Text, int Offset, int Length)> _previous = new(StringComparer.Ordinal);

    internal int Count => _current.Count + _previous.Count;

    // Tests: every string the cache holds (sources and results).
    internal IEnumerable<string> HeldStrings()
    {
        foreach (var d in new[] { _current, _previous })
            foreach (var (key, value) in d)
            {
                yield return key;
                yield return value.Text;
            }
    }

    public (string? Text, int HotkeyOffset, int HotkeyLength) Strip(string? marked)
    {
        if (marked is null) return (null, -1, 0);
        if (marked.IndexOf('~') < 0) return (marked, -1, 0);
        if (_current.TryGetValue(marked, out var hit)) return hit;
        if (_previous.Remove(marked, out hit))
        {
            _current[marked] = hit;
            return hit;
        }
        (string? text, int offset, int length) = SemanticText.StripHotkey(marked);
        var entry = (text!, offset, length);
        _current[marked] = entry;
        return entry;
    }

    /// <summary>End of a capture: what was not used in it survives one more capture, then goes.</summary>
    public void EndCapture()
    {
        (_previous, _current) = (_current, _previous);
        _current.Clear();
    }
}
