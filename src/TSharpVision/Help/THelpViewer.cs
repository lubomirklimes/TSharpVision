using System.Diagnostics.CodeAnalysis;
using TSharpVision.Constants;

#pragma warning disable TSVHELP001 // the viewer implements the experimental page colors

namespace TSharpVision;

/// <summary>
/// Scrollable topic viewer; Tab cycles links, Enter follows the selected link, Backspace goes back, Alt+I opens the
/// index, Alt+S searches the help text, and Escape closes modal help.
/// </summary>
/// <remarks>
/// In the index topic (<see cref="IndexContext"/>) typing selects the first link that starts with what was typed, and
/// Up, Down, Page Up and Page Down move the selected link along. Going back restores the link and the scroll position.
/// </remarks>
public class THelpViewer : TScroller
{
    /// <summary>Type identifier used to register and restore this object in a stream.</summary>
    public new static readonly string Name = "THelpViewer";

    private static readonly TPalette _palette =
        new TPalette("\x06\x07\x08", 3);

    /// <summary>Help context identifier reserved for the compiled help index topic.</summary>
    public const int IndexContext = 1;

    /// <summary>Referenced help store used to load topics; the viewer does not close its stream.</summary>
    public THelpFile hFile;
    /// <summary>Currently displayed topic, including a fallback topic when the requested context is unavailable.</summary>
    public THelpTopic topic;
    /// <summary>One-based selected link number; initialized to one even when the topic has no links.</summary>
    public int selected;

    // Back-navigation stack: each entry is the file and context that was shown.
    private int _currentRef;
    private readonly System.Collections.Generic.Stack<(THelpFile File, int Context, int Selected, int Top)> _backStack = new();
    private readonly char[] _lineBuf = new char[256];
    private HelpIndexNavigation? _index;
    private THelpColors? _colors;

    // Set when the viewer shows a help collection: topics may come from any of its files, and files removed from it
    // are no longer read. Without it the viewer searches hFile alone through a private collection.
    private readonly THelpCollection? _collection;
    private THelpCollection? _ownSearchCollection;
    private string _lastQuery = string.Empty;

    /// <summary>Creates a viewer in owner-relative character-cell bounds, references the scrollbars and help store, and loads the initial context.</summary>
    public THelpViewer(TRect bounds, TScrollBar? aHScrollBar,
        TScrollBar? aVScrollBar, THelpFile aHelpFile, ushort context)
        : base(bounds, aHScrollBar, aVScrollBar)
    {
        options |= Views.ofSelectable;
        growMode = (byte)(Views.gfGrowHiX | Views.gfGrowHiY);
        hFile = aHelpFile;
        _currentRef = context;
        topic = aHelpFile.GetTopic(context);
        topic.SetWidth(size.x);
        SetLimit(78, topic.NumLines());
        selected = 1;
    }

    /// <summary>
    /// Creates a viewer over a help collection and loads the context from the first registered file that defines it
    /// (the first file when none does). Links in a topic lead to topics of the same file.
    /// </summary>
    /// <exception cref="ArgumentException">The collection has no registered files.</exception>
    public THelpViewer(TRect bounds, TScrollBar? aHScrollBar,
        TScrollBar? aVScrollBar, THelpCollection help, ushort context)
        : base(bounds, aHScrollBar, aVScrollBar)
    {
        ArgumentNullException.ThrowIfNull(help);
        options |= Views.ofSelectable;
        growMode = (byte)(Views.gfGrowHiX | Views.gfGrowHiY);
        _collection = help;
        hFile = help.FindContext(context)
            ?? (help.Files.Count > 0 ? help.Files[0] : throw new ArgumentException("The help collection has no registered files.", nameof(help)));
        _currentRef = context;
        topic = hFile.GetTopic(context);
        topic.SetWidth(size.x);
        SetLimit(78, topic.NumLines());
        selected = 1;
    }

    /// <inheritdoc />
    public override void ChangeBounds(TRect bounds)
    {
        base.ChangeBounds(bounds);
        topic.SetWidth(size.x);
        SetLimit(limit.x, topic.NumLines());
    }

    /// <summary>
    /// Exact colors of this viewer's page, or null for the palette's (and a styled theme's). Setting it repaints.
    /// </summary>
    /// <remarks>Experimental: it can change until it is declared stable.</remarks>
    [Experimental(THelpColors.DiagnosticId)]
    public THelpColors? Colors
    {
        get => _colors;
        set
        {
            _colors = value;
            DrawView();
        }
    }

    // For the semantic adapter: such a page is its cells, and a theme does not repaint them.
    internal bool HasOwnColors => _colors != null;

    /// <inheritdoc />
    public override TPalette GetPalette() => _palette;

    /// <inheritdoc />
    public override void Draw()
    {
        Span<TScreenChar> row = stackalloc TScreenChar[size.x > 0 ? size.x : 1];
        var b = new TDrawBuffer(row);
        char[] lineBuf = _lineBuf;
        THelpColors? colors = _colors;

        ushort normal = GetColor(1);
        ushort keyword = GetColor(2);
        ushort selKeyword = GetColor(3);
        int keyCount = 0;
        TPoint keyPoint = new TPoint(0, 0);
        byte keyLength = 0;
        int keyRef = 0;

        topic.SetWidth(size.x);
        if (topic.GetNumCrossRefs() > 0)
        {
            do
            {
                topic.GetCrossRef(keyCount, ref keyPoint, out keyLength, out keyRef);
                keyCount++;
            } while (keyCount < topic.GetNumCrossRefs() && keyPoint.y <= delta.y);
        }

        for (int i = 1; i <= size.y; i++)
        {
            b.moveChar(0, ' ', normal, size.x);
            topic.GetLine(i + delta.y, lineBuf);
            int len = CharLen(lineBuf);
            for (int k = 0; k < len; k++)
                if (lineBuf[k] == '\xFF' || lineBuf[k] == '\u00A0') lineBuf[k] = ' ';
            ReadOnlySpan<char> line = lineBuf.AsSpan(0, len);
            // delta.x scrolls by cells; the line never starts inside a cluster.
            int start = CellText.SkipColumns(line, delta.x, out int pad);
            if (start < len && pad < size.x)
                b.moveBuf(pad, line.Slice(start), normal, size.x - pad);
            if (colors != null) b.putRgbColors(0, colors.Text, colors.Background, size.x);

            while (i + delta.y == keyPoint.y)
            {
                CrossRefColumns(line, keyPoint.x, keyLength, out int from, out int to);
                if (from < delta.x) from = delta.x;
                ushort c = (keyCount == selected) ? selKeyword : keyword;
                for (int col = from; col < to; col++)
                    b.putAttribute(col - delta.x, c);
                int shown = Math.Min(to, delta.x + size.x) - from;
                if (colors != null && shown > 0)
                {
                    // After the attribute, which clears a cell's explicit colors.
                    bool current = keyCount == selected;
                    b.putRgbColors(from - delta.x, current ? colors.SelectedText : colors.Link,
                        current ? colors.SelectedBackground : colors.Background, shown);
                }
                if (keyCount < topic.GetNumCrossRefs())
                {
                    topic.GetCrossRef(keyCount, ref keyPoint, out keyLength, out keyRef);
                    keyCount++;
                }
                else
                {
                    keyPoint.y = 0;
                }
            }
            WriteLine(0, i - 1, size.x, 1, b);
        }
    }

    // For automation: the shown topic's heading and its links. A link number here counts from 0, unlike "selected".
    private const int MaxHeading = 100;

    /// <summary>The first line of the shown topic that is not blank, cut to a short length.</summary>
    internal string? TopicHeading
    {
        get
        {
            for (TParagraph? p = topic.paragraphs; p != null; p = p.next)
            {
                ReadOnlySpan<char> text = p.chars.AsSpan(0, Math.Min(p.size, p.chars.Length));
                while (text.Length > 0)
                {
                    int end = text.IndexOf('\n');
                    string line = Printable(end < 0 ? text : text[..end]).Trim();
                    if (line.Length > 0) return CellText.Truncate(line, MaxHeading);
                    if (end < 0) break;
                    text = text[(end + 1)..];
                }
            }
            return null;
        }
    }

    /// <summary>The link, or null when there is none at that place.</summary>
    internal TCrossRef? LinkAt(int number) =>
        topic.crossRefs is { } links && (uint)number < (uint)Math.Min(topic.GetNumCrossRefs(), links.Length) ? links[number] : null;

    internal string LinkText(int number)
    {
        if (LinkAt(number) is not { offset: >= 0 } link) return string.Empty;
        Span<char> text = stackalloc char[byte.MaxValue];
        int length = 0, start = 0;
        for (TParagraph? p = topic.paragraphs; p != null && length < link.length; start += p.size, p = p.next)
        {
            int from = link.offset + length - start;
            if (from < 0 || from >= Math.Min(p.size, p.chars.Length)) continue;
            int count = Math.Min(link.length - length, Math.Min(p.size, p.chars.Length) - from);
            p.chars.AsSpan(from, count).CopyTo(text[length..]);
            length += count;
        }
        return Printable(text[..length]).Trim();
    }

    // Hard spaces and line ends as they are shown.
    private static string Printable(ReadOnlySpan<char> text) =>
        text.ToString().Replace('\u00FF', ' ').Replace('\u00A0', ' ').Replace('\r', ' ').Replace('\n', ' ');

    /// <summary>Makes a link the current one and brings it into sight, as Tab does.</summary>
    internal void SelectLink(int number)
    {
        selected = number + 1;
        _index?.Reset();
        TPoint at = default;
        MakeSelectVisible(number, ref at, out _, out _);
        DrawView();
    }

    /// <summary>One cross-reference run as <see cref="Draw"/> colours it (see <see cref="VisitDrawnLinks"/>).</summary>
    internal delegate void DrawnLinkVisitor(int y, int x, int width, int number, bool selected);

    /// <summary>
    /// The keyword runs <see cref="Draw"/> recolours, found by the same walk over the topic's
    /// cross-references — view-local row, first cell and cell count (clipped to the view), the one-based link number and
    /// whether it is drawn in the selected-keyword colour. Reads only; draws nothing.
    /// </summary>
    internal void VisitDrawnLinks(DrawnLinkVisitor visit)
    {
        if (topic.GetNumCrossRefs() <= 0 || size.x <= 0) return;
        char[] lineBuf = _lineBuf;
        int keyCount = 0;
        TPoint keyPoint = new TPoint(0, 0);
        byte keyLength;
        topic.SetWidth(size.x);
        do
        {
            topic.GetCrossRef(keyCount, ref keyPoint, out keyLength, out _);
            keyCount++;
        } while (keyCount < topic.GetNumCrossRefs() && keyPoint.y <= delta.y);

        for (int i = 1; i <= size.y; i++)
        {
            if (i + delta.y != keyPoint.y) continue;
            topic.GetLine(i + delta.y, lineBuf);
            int len = CharLen(lineBuf);
            for (int k = 0; k < len; k++)
                if (lineBuf[k] == '\xFF' || lineBuf[k] == '\u00A0') lineBuf[k] = ' ';
            ReadOnlySpan<char> line = lineBuf.AsSpan(0, len);
            while (i + delta.y == keyPoint.y)
            {
                CrossRefColumns(line, keyPoint.x, keyLength, out int from, out int to);
                if (from < delta.x) from = delta.x;
                int x = from - delta.x, width = Math.Min(to, delta.x + size.x) - from;
                if (width > 0) visit(i - 1, x, width, keyCount, keyCount == selected);
                if (keyCount < topic.GetNumCrossRefs())
                {
                    topic.GetCrossRef(keyCount, ref keyPoint, out keyLength, out _);
                    keyCount++;
                }
                else
                {
                    keyPoint.y = 0;
                }
            }
        }
    }

    /// <summary>Scrolls a zero-based topic reference into view and returns its text position, length, and destination context.</summary>
    public void MakeSelectVisible(int sel, ref TPoint keyPoint,
        out byte keyLength, out int keyRef)
    {
        topic.GetCrossRef(sel, ref keyPoint, out keyLength, out keyRef);
        CrossRefColumns(keyPoint, keyLength, out int column, out _);
        TPoint d = delta;
        if (column < d.x) d.x = column;
        if (column > d.x + size.x) d.x = column - size.x;
        if (keyPoint.y <= d.y) d.y = keyPoint.y - 1;
        if (keyPoint.y > d.y + size.y) d.y = keyPoint.y - size.y;
        if (d.x != delta.x || d.y != delta.y) ScrollTo(d.x, d.y);
    }

    /// <summary>Loads a context of the current file after saving the current context on the back-navigation stack.</summary>
    public void NavigateTo(int keyRef)
    {
        _backStack.Push((hFile, _currentRef, selected, delta.y));
        _currentRef = keyRef;
        SwitchToTopic(keyRef);
    }

    /// <summary>
    /// Shows a context of the given help file, saving the current topic on the back-navigation stack. A viewer over a
    /// help collection only opens files still registered in it.
    /// </summary>
    /// <returns>Whether the topic was opened.</returns>
    public bool NavigateTo(THelpFile file, int context)
    {
        ArgumentNullException.ThrowIfNull(file);
        if (!CanRead(file)) return false;
        _backStack.Push((hFile, _currentRef, selected, delta.y));
        hFile = file;
        _currentRef = context;
        SwitchToTopic(context);
        return true;
    }

    /// <summary>
    /// Returns to the most recent saved topic, with the link and line it was left at, skipping topics of files removed
    /// from the help collection; does nothing when navigation history is empty.
    /// </summary>
    public void GoBack()
    {
        while (_backStack.Count > 0)
        {
            var (file, prev, link, top) = _backStack.Pop();
            if (!CanRead(file)) continue;
            hFile = file;
            _currentRef = prev;
            SwitchToTopic(prev);
            if (link >= 1 && link <= topic.GetNumCrossRefs()) selected = link;
            ScrollTo(0, top);
            DrawView();
            return;
        }
    }

    private bool CanRead(THelpFile file)
        => _collection == null || _collection.Contains(file);

    /// <summary>Navigates to context 1, preserving the current context for back navigation.</summary>
    public void GoToIndex() => NavigateTo(IndexContext);

    /// <summary>Loads and redraws a topic, resets scrolling and link selection, and leaves navigation history unchanged.</summary>
    public void SwitchToTopic(int keyRef)
    {
        // A file removed from the collection has had its stream closed; show the "no help" topic instead.
        topic = _collection == null || _collection.Contains(hFile) ? hFile.GetTopic(keyRef) : hFile.InvalidTopic();
        topic.SetWidth(size.x);
        ScrollTo(0, 0);
        SetLimit(limit.x, topic.NumLines());
        selected = 1;
        _index?.Reset();
        DrawView();
    }

    /// <inheritdoc />
    public override void HandleEvent(ref TEvent ev)
    {
        TPoint keyPoint = default;
        byte keyLength;
        int keyRef;
        int keyCount;

        base.HandleEvent(ref ev);
        switch (ev.What)
        {
            case Events.evKeyDown:
                if (_currentRef == IndexContext && (_index ??= new HelpIndexNavigation(this)).Handle(ev))
                {
                    ClearEvent(ref ev);
                    break;
                }
                switch (ev.keyDown.keyCode)
                {
                    case Keys.kbTab:
                        selected++;
                        if (selected > topic.GetNumCrossRefs()) selected = 1;
                        if (topic.GetNumCrossRefs() != 0)
                            MakeSelectVisible(selected - 1, ref keyPoint,
                                out keyLength, out keyRef);
                        break;
                    case Keys.kbShiftTab:
                        selected--;
                        if (selected == 0) selected = topic.GetNumCrossRefs();
                        if (topic.GetNumCrossRefs() != 0)
                            MakeSelectVisible(selected - 1, ref keyPoint,
                                out keyLength, out keyRef);
                        break;
                    case Keys.kbEnter:
                        if (selected <= topic.GetNumCrossRefs())
                        {
                            topic.GetCrossRef(selected - 1, ref keyPoint,
                                out keyLength, out keyRef);
                            NavigateTo(keyRef);
                        }
                        break;
                    case Keys.kbBack:
                        GoBack();
                        break;
                    case Keys.kbAltI:
                        GoToIndex();
                        break;
                    case Keys.kbAltS:
                        ClearEvent(ref ev);
                        Search();
                        return;
                    case Keys.kbEsc:
                        ev.What = Events.evCommand;
                        ev.message.command = Views.cmClose;
                        PutEvent(ref ev);
                        break;
                    default:
                        return;
                }
                DrawView();
                ClearEvent(ref ev);
                break;

            case Events.evMouseDown:
                {
                    TPoint mouse = MakeLocal(ev.mouse.where);
                    mouse.x += delta.x;
                    mouse.y += delta.y;
                    keyCount = 0;
                    do
                    {
                        keyCount++;
                        if (keyCount > topic.GetNumCrossRefs()) return;
                        topic.GetCrossRef(keyCount - 1, ref keyPoint,
                            out keyLength, out keyRef);
                    } while (!(keyPoint.y == mouse.y + 1
                            && HitsCrossRef(keyPoint, keyLength, mouse.x)));
                    selected = keyCount;
                    NavigateTo(keyRef);
                    ClearEvent(ref ev);
                }
                break;

            case Events.evCommand:
                switch (ev.message.command)
                {
                    case Views.cmHelpBack:
                        GoBack();
                        DrawView();
                        ClearEvent(ref ev);
                        break;
                    case Views.cmHelpIndex:
                        GoToIndex();
                        DrawView();
                        ClearEvent(ref ev);
                        break;
                    case Views.cmHelpSearch:
                        ClearEvent(ref ev);
                        Search();
                        break;
                    case Views.cmClose:
                    case Views.cmCancel: // also how the program ends its modal loops when it quits
                        if (owner != null && (owner.state & Views.sfModal) != 0)
                        {
                            EndModal(Views.cmClose);
                            ClearEvent(ref ev);
                        }
                        break;
                }
                break;
        }
    }

    /// <summary>
    /// Searches the text of the help this viewer shows: every file of its collection, or its own file. Asks for the
    /// words (offering the previous query), lists the matching topics with the file each comes from, and opens the
    /// chosen one; Backspace then returns to the topic shown before. The index topic, which names nearly everything,
    /// is listed last.
    /// </summary>
    /// <remarks>Runs modal dialogs in the group that owns the help window. See <see cref="THelpCollection.Search"/>.</remarks>
    public void Search()
    {
        TGroup? host = SearchHost();
        if (host == null) return;
        var (code, value) = MsgBox.InputBox(host,
            TSharpVisionIntl.Get("Help_Search_Title", "Search Help"),
            TSharpVisionIntl.Get("Help_Search_Words", "~W~ords"), _lastQuery, 60);
        if (code == Views.cmCancel || code == 0) return;
        string query = value.Trim();
        if (query.Length == 0) return;
        _lastQuery = query;

        THelpSearchResult[] results = SearchCollection().Search(query).OrderBy(r => r.Context == IndexContext).ToArray();
        if (results.Length == 0)
        {
            MsgBox.MessageBox(host,
                string.Format(TSharpVisionIntl.Get("Help_Search_NoResults", "No help topics contain '{0}'."), query),
                MsgBox.mfInformation | MsgBox.mfOKButton);
            return;
        }

        var dialog = new THelpSearchResultsDialog(host, results);
        try
        {
            if (host.ExecView(dialog) != Views.cmOK || dialog.Selected is not { } chosen) return;
            if (!NavigateTo(chosen.File, chosen.Context))
                MsgBox.MessageBox(host,
                    TSharpVisionIntl.Get("Help_Search_Unavailable", "That help file is no longer available."),
                    MsgBox.mfError | MsgBox.mfOKButton);
            owner?.Select();
            DrawView();
        }
        finally { dialog.ShutDown(); }
    }

    // The group the help window lives in (normally the desktop), so search dialogs open beside it.
    private TGroup? SearchHost()
    {
        TGroup? window = owner;
        return window?.owner ?? window;
    }

    private THelpCollection SearchCollection()
    {
        if (_collection != null) return _collection;
        if (_ownSearchCollection == null || !_ownSearchCollection.Contains(hFile))
        {
            _ownSearchCollection = new THelpCollection();
            _ownSearchCollection.Add(hFile, TSharpVisionIntl.Get("Help_WindowTitle", "Help"));
        }
        return _ownSearchCollection;
    }

    // Cross references keep UTF-16 offsets within their wrapped line (the topic's model); drawing, hit testing and
    // scrolling use the cells [from, to) those offsets occupy. Under the legacy profile they are the same numbers.
    private static void CrossRefColumns(ReadOnlySpan<char> line, int x, int length, out int from, out int to)
    {
        from = CellText.ColumnAt(line, x);
        to = CellText.ColumnAt(line, x + length);
    }

    private void CrossRefColumns(TPoint keyPoint, int length, out int from, out int to)
    {
        if (CellText.Legacy)
        {
            from = keyPoint.x;
            to = keyPoint.x + length;
            return;
        }
        char[] lineBuf = _lineBuf;
        topic.GetLine(keyPoint.y, lineBuf);
        CrossRefColumns(lineBuf.AsSpan(0, CharLen(lineBuf)), keyPoint.x, length, out from, out to);
    }

    private bool HitsCrossRef(TPoint keyPoint, int length, int column)
    {
        CrossRefColumns(keyPoint, length, out int from, out int to);
        return column >= from && column < to;
    }

    private static int CharLen(char[] b)
    {
        for (int i = 0; i < b.Length; i++)
            if (b[i] == '\0') return i;
        return b.Length;
    }
}
