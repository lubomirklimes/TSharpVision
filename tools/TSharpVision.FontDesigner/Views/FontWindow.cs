using TSharpVision.Constants;
using TSharpVision.FontDesigner.Editing;
using TSharpVision.FontDesigner.HelpSystem;
using TSharpVision.Tvf;
using Tv = TSharpVision.Constants.Views;

namespace TSharpVision.FontDesigner.Views;

/// <summary>One entry that names the selected glyph.</summary>
/// <param name="Map">The legacy map, or null for Unicode.</param>
/// <param name="Value">The scalar or the code.</param>
internal sealed record MappingRow(string? Map, int Value)
{
    public override string ToString() => Map != null ? $"{Map} {Value:X2}" : FontComparison.DescribeScalar(Value);
}

/// <summary>
/// The editor: glyph grid, enlarged pixels, the selected glyph's mappings and two previews, Unicode text and legacy
/// bytes. A modeless dialog, so every theme styles it, that lays itself out from its size.
/// </summary>
internal sealed class FontWindow : TDialog
{
    public const int MinWidth = 78, MinHeight = 22;

    public const string InitialText = "Příliš žluťoučký kůň úpěl ďábelské ódy @ 0123";
    public const string InitialCodes = "00 01 21 22 23 40 41 42 61 62 80 A1 A2 A3";
    public const string NoMappingsNotice = "No mappings present -> Assign Unicode mappings: Shift+F8";

    private readonly Func<bool> _confirmLoss;
    private readonly TLabel _gridLabel, _pixelLabel, _mappingLabel, _textLabel, _codesLabel;
    private readonly TScrollBar _gridBar, _mappingBar;
    private readonly TParamText _legend, _info, _pixelInfo, _mapInfo, _status;
    private readonly TButton _addUnicode, _addCode, _remove;
    private readonly List<MappingRow> _rows = [];
    private readonly bool _built;
    private bool _closed;
    private int _arrangedWidth;
    private bool _hasReport;
    private TView? _guidedFocus;

    public FontWindow(TRect bounds, FontSession session, Func<bool> confirmLoss) : base(bounds, "Font Designer")
    {
        Session = session;
        _confirmLoss = confirmLoss;
        flags = (byte)(Tv.wfMove | Tv.wfGrow | Tv.wfZoom); // there is always one font
        growMode = (byte)(Tv.gfGrowHiX | Tv.gfGrowHiY);
        helpCtx = HelpTopics.Workspace;

        var r = new TRect(1, 1, 12, 3); // every bound comes from Arrange
        CurrentMap = session.Current.LegacyMaps.Keys.FirstOrDefault();

        _gridBar = new TScrollBar(new TRect(1, 1, 2, 5));
        Grid = new GlyphGrid(r, _gridBar, session.Current, GlyphSelected) { helpCtx = HelpTopics.Grid };
        _gridLabel = new TLabel(r, "~G~lyphs", Grid);
        _legend = new TParamText(r, "", 0);
        Pixels = new PixelEditor(r, session) { helpCtx = HelpTopics.Pixels, Moved = ShowPixel };
        _pixelLabel = new TLabel(r, "~P~ixels", Pixels);
        _info = new TParamText(r, "", 0);
        _pixelInfo = new TParamText(r, "", 0);
        _mappingBar = new TScrollBar(new TRect(1, 1, 2, 5));
        Mappings = new RowList(r, _mappingBar, i => _rows[i].ToString()) { helpCtx = HelpTopics.Mappings };
        _mappingLabel = new TLabel(r, "~M~appings", Mappings);
        // No hotkeys: a plain letter in the grid would press them. The menu has the keys.
        _addUnicode = new TButton(r, "+Unicode", Cmd.AddUnicode, ButtonConstants.bfNormal);
        _addCode = new TButton(r, "+Code", Cmd.AddCode, ButtonConstants.bfNormal);
        _remove = new TButton(r, "Remove", Cmd.RemoveMapping, ButtonConstants.bfNormal);
        Text = new WatchedInput(r, 256, RefreshPreviews) { helpCtx = HelpTopics.Preview };
        Text.SetData(InitialText);
        _textLabel = new TLabel(r, "~U~nicode text", Text);
        TextPreview = new PreviewStrip(r);
        Codes = new WatchedInput(r, 1024, RefreshPreviews) { helpCtx = HelpTopics.Preview };
        Codes.SetData(InitialCodes);
        _codesLabel = new TLabel(r, "~B~ytes (hex)", Codes);
        _mapInfo = new TParamText(r, "", 0);
        CodesPreview = new PreviewStrip(r);
        _status = new TParamText(r, "", 0);

        // Insertion order is the Tab order.
        foreach (TView view in (TView[])
                 [
                     _gridLabel, _legend, _gridBar, Grid, _pixelLabel, _info, _pixelInfo, Pixels,
                     _mappingLabel, _mappingBar, Mappings, _addUnicode, _addCode, _remove,
                     _status, _textLabel, Text, TextPreview, _codesLabel, Codes, _mapInfo, CodesPreview,
                 ])
            Insert(view);

        _built = true;
        Arrange();
        Session.Changed += Refresh;
        Refresh();
        Grid.Select();
        _guidedFocus = current;
        ShowGuidance();
    }

    public FontSession Session { get; }

    public GlyphGrid Grid { get; }

    public PixelEditor Pixels { get; }

    public RowList Mappings { get; }

    public WatchedInput Text { get; }

    public WatchedInput Codes { get; }

    public PreviewStrip TextPreview { get; }

    public PreviewStrip CodesPreview { get; }

    /// <summary>The legacy map of the byte preview, of +Code and of the view by code.</summary>
    public string? CurrentMap { get; private set; }

    public int? GlyphId => Grid.GlyphId;

    public IReadOnlyList<MappingRow> Rows => _rows;

    public MappingRow? SelectedMapping =>
        Mappings.focused >= 0 && Mappings.focused < _rows.Count ? _rows[Mappings.focused] : null;

    public string StatusText { get; private set; } = "";

    private bool ShowsByCode { get; set; }

    private TvfLegacyMap? Map => CurrentMap is { } name ? Session.Current.LegacyMaps.GetValueOrDefault(name) : null;

    /// <summary>A report of what was done. It stays until the selection, the focus or the font changes.</summary>
    public void SetStatus(string text)
    {
        _hasReport = true;
        StatusText = text;
        _status.SetText(text);
    }

    public override void HandleEvent(ref TEvent @event)
    {
        base.HandleEvent(ref @event);
        if (_built && !_closed && !ReferenceEquals(current, _guidedFocus))
        {
            _guidedFocus = current;
            _hasReport = false;
            ShowGuidance();
        }
    }

    private void GlyphSelected()
    {
        _hasReport = false;
        SelectionChanged();
        ShowGuidance();
    }

    /// <summary>The next useful step here. One line: the task is in Help > Getting Started.</summary>
    private string Guidance()
    {
        if (ReferenceEquals(current, Pixels)) return "Arrows move, Space paints, Del erases. Tab goes on to Mappings.";
        if (ReferenceEquals(current, Mappings)) return "+Unicode names a character, +Code a byte. Remove deletes the mapping.";
        if (ReferenceEquals(current, Text)) return "Type to test. A crossed box has no Unicode mapping in this font.";
        if (ReferenceEquals(current, Codes)) return "Type hexadecimal bytes. They use the current legacy map only.";
        if (GlyphId is not { } id) return "An empty slot. F4 lists glyphs by ID; Ctrl+L gives one this code.";
        TvfFont font = Session.Current;
        bool named = _rows.Any(row => row.Map == null);
        if (font.Glyphs[id].IsBlank)
            return named ? "Mapped but blank. Enter, then Space to paint its pixels."
                : "A blank glyph. Enter edits pixels; Space paints; Ctrl+U names it.";
        if (!named) return font.Unicode.Count == 0
            ? "No character yet. Ctrl+U maps this glyph; Shift+F8 applies a profile."
            : "No character yet. Ctrl+U maps this glyph; text needs Unicode.";
        if (Session.IsDirty) return Session.FilePath == null
            ? "Check mappings and preview, then File > Save As a .tvf."
            : "Check the preview, then F2 saves.";
        return "F7 loads a reference; Shift+F7 compares and merges.";
    }

    private void ShowGuidance()
    {
        if (_hasReport) return;
        StatusText = Guidance();
        _status.SetText(StatusText);
    }

    public void UseMap(string? name)
    {
        CurrentMap = name;
        Refresh();
    }

    public bool ToggleView()
    {
        if (!ShowsByCode && Map == null) return false;
        int? id = GlyphId;
        ShowsByCode = !ShowsByCode;
        Refresh();
        if (id is { } shown) Grid.SelectGlyph(shown);
        return true;
    }

    public void SelectGlyph(int id)
    {
        Grid.SelectGlyph(id);
        if (GlyphId != id && ShowsByCode) // a glyph without a code is only in the view by ID
        {
            ShowsByCode = false;
            Refresh();
            Grid.SelectGlyph(id);
        }
    }

    /// <summary>Focuses a mapping of the selected glyph, as after it was added.</summary>
    public void SelectMapping(MappingRow row)
    {
        int at = _rows.IndexOf(row);
        if (at >= 0) Mappings.Show(_rows.Count, at);
    }

    public void Refresh()
    {
        if (!_built || _closed) return;
        TvfFont font = Session.Current;
        if (CurrentMap == null || !font.LegacyMaps.ContainsKey(CurrentMap)) CurrentMap = font.LegacyMaps.Keys.FirstOrDefault();
        if (Map == null) ShowsByCode = false;
        if (font.Width != _arrangedWidth)
        {
            Arrange(); // the pixels' room follows the glyphs' width
            Redraw();
        }
        Grid.Show(font, ShowsByCode ? Map : null);
        _legend.SetText(Legend(ShowsByCode ? $"codes of {CurrentMap}: " : "by ID: ",
            ShowsByCode ? "- empty, ~ inverse" : ". blank, amber = no Unicode", _legend.size.x));
        _mapInfo.SetText(Map is { } map
            ? map.InversePolicy == TvfInversePolicy.HighBitInverse ? $"{map.Name}, 80-FF inverse" : map.Name
            : "no legacy map");
        SelectionChanged();
        RefreshPreviews();
        _hasReport = false;
        ShowGuidance();
        frame?.DrawView(); // the unsaved mark
    }

    private void SelectionChanged()
    {
        if (!_built) return;
        TvfFont font = Session.Current;
        MappingRow? kept = SelectedMapping;
        _rows.Clear();
        int? id = GlyphId;
        if (id is { } glyph)
        {
            foreach ((int scalar, int target) in font.Unicode)
                if (target == glyph) _rows.Add(new MappingRow(null, scalar));
            foreach (TvfLegacyMap map in font.LegacyMaps.Values)
                foreach ((int code, int target) in map.Entries)
                    if (target == glyph) _rows.Add(new MappingRow(map.Name, code));
            string about = font.Glyphs[glyph].IsBlank ? ", blank" : "";
            if (Grid.IsInverse) about += ", shown inverse";
            _info.SetText($"ID {glyph} (0x{glyph:X2}){about}");
        }
        else
        {
            _info.SetText($"Code {Grid.Index:X2}: empty slot");
        }
        Mappings.Show(_rows.Count, kept != null ? Math.Max(0, _rows.IndexOf(kept)) : 0);
        Pixels.Show(id);
        ShowPixel();
    }

    private void ShowPixel() =>
        _pixelInfo.SetText($"{Session.Current.Width}x{Session.Current.Height}, baseline {Session.Current.Baseline}; x {Pixels.X}, y {Pixels.Y}");

    private void RefreshPreviews()
    {
        if (!_built) return;
        TvfFont font = Session.Current;
        // A row of boxes does not say what is wrong. Only a drawn font without any mapping gets the notice.
        bool unassigned = font.Unicode.Count == 0 && font.Glyphs.Values.Any(glyph => !glyph.IsBlank);
        TextPreview.Show(font, PreviewGlyph.OfText(font, Text.Data), unassigned ? NoMappingsNotice : "");
        if (Map is not { } map)
        {
            CodesPreview.Show(font, [], "Map > New map creates a map for bytes.");
            return;
        }
        try { CodesPreview.Show(font, PreviewGlyph.OfCodes(font, map, FontEdits.ParseCodes(Codes.Data))); }
        catch (FontEditException ex) { CodesPreview.Show(font, [], ex.Message); }
    }

    public override string? GetTitle(short maxSize)
    {
        if (!_built) return title;
        string name = Session.FilePath is { } path ? Path.GetFileName(path) : "not saved";
        string family = Session.Current.Metadata.Family;
        if (family.Length > 32) family = family[..31] + "…";
        return $"Font Designer - {family} ({name}){(Session.IsDirty ? " *" : "")}";
    }

    /// <summary>Quit and close validate the window: that is where unsaved work is offered Save, Discard or Cancel.</summary>
    public override bool Valid(ushort command)
    {
        if (!base.Valid(command)) return false;
        return command is not (Tv.cmClose or Tv.cmQuit) || _confirmLoss();
    }

    public override void ShutDown()
    {
        if (!_closed)
        {
            _closed = true;
            Session.Changed -= Refresh;
        }
        base.ShutDown();
    }

    public override void SizeLimits(ref TPoint min, ref TPoint max)
    {
        base.SizeLimits(ref min, ref max);
        min = new TPoint(Math.Min(MinWidth, max.x), Math.Min(MinHeight, max.y));
    }

    public override void ChangeBounds(TRect bounds)
    {
        base.ChangeBounds(bounds);
        if (!_built) return;
        Arrange();
        bool report = _hasReport; // a resize is no reason to lose a report
        string text = StatusText;
        Refresh();
        if (report) SetStatus(text);
        Redraw();
    }

    private void Arrange()
    {
        int w = size.x, h = size.y;
        _arrangedWidth = Session.Current.Width;
        bool tall = h >= 32;
        int strip = tall ? 3 : 2;
        int status = h - 2 * strip - 4;    // then text, its strip, bytes, their strip and the frame
        int tiles = Math.Clamp((w - 52) / 4, 6, 16);
        int gridRight = 2 + tiles * 4;

        Put(_gridLabel, 1, 1, 10, 2);
        Put(_legend, 11, 1, gridRight + 1, 2);
        Put(Grid, 2, 2, gridRight, status);
        Put(_gridBar, gridRight, 2, gridRight + 1, status);

        int left = gridRight + 3, right = w - 2, buttons = status - 2;
        int pixelWidth = Math.Min(Session.Current.Width * 2, Math.Max(16, right - left - 26));
        int list = left + pixelWidth + 2;
        Put(_pixelLabel, left - 1, 1, left + 7, 2);
        Put(_info, left + 8, 1, right, 2);
        Put(_pixelInfo, left, 2, right, 3);
        Put(Pixels, left, 3, left + pixelWidth, buttons);
        Put(_mappingLabel, list - 1, 3, right, 4);
        Put(Mappings, list, 4, right - 1, buttons);
        Put(_mappingBar, right - 1, 4, right, buttons);
        Put(_addUnicode, left, buttons, left + 12, buttons + 2);
        Put(_addCode, left + 13, buttons, left + 22, buttons + 2);
        Put(_remove, left + 23, buttons, Math.Min(right, left + 35), buttons + 2);

        Put(_status, 2, status, right, status + 1);
        int row = status + 1, inputLeft = 17;
        Put(_textLabel, 1, row, inputLeft, row + 1);
        Put(Text, inputLeft, row, right, row + 1);
        Put(TextPreview, 2, row + 1, right, row + 1 + strip);
        row += 1 + strip;
        Put(_codesLabel, 1, row, inputLeft, row + 1);
        Put(Codes, inputLeft, row, Math.Max(inputLeft + 10, right - 30), row + 1);
        Put(_mapInfo, Math.Max(inputLeft + 11, right - 29), row, right, row + 1);
        Put(CodesPreview, 2, row + 1, right, row + 1 + strip);
    }

    // At 80 columns the legend has about 20 cells: the prefix goes first, then ". blank, ", so the colors stay explained.
    internal static string Legend(string prefix, string key, int width)
    {
        if (prefix.Length + key.Length <= width) return prefix + key;
        if (key.Length <= width) return key;
        const string Blank = ". blank, ";
        return key.StartsWith(Blank, StringComparison.Ordinal) ? key[Blank.Length..] : key;
    }

    private static void Put(TView view, int ax, int ay, int bx, int by) =>
        view.ChangeBounds(new TRect(ax, ay, Math.Max(ax, bx), Math.Max(ay, by)));
}
