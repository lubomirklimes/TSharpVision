using TSharpVision.Constants;
using TSharpVision.Drivers.SDL.Themes;
using TSharpVision.ThemeDesigner.Editing;
using TSharpVision.ThemeDesigner.HelpSystem;
using TSharpVision.ThemeDesigner.Views;
using Tv = TSharpVision.Constants.Views;

namespace TSharpVision.ThemeDesigner.Dialogs;

/// <summary>
/// The 16 cell colours together, and the indexed pairs the driver checks. It changes nothing: it closes, and the
/// editor then selects the chosen colour or opens the picker for it.
/// </summary>
internal sealed class PaletteDialog : CentredDialog
{
    public const int DialogWidth = 76;
    public const int DialogHeight = 22;

    private const int RightEnd = DialogWidth - 2;
    private const int PairsTop = 12;

    private readonly EditSession _session;
    private readonly ThemeProperty[] _entries;
    private readonly StyledThemeContrast[] _pairs;
    private int _visitedPair = -1;

    /// <param name="session">The session, which is only read.</param>
    /// <param name="selected">The index to start at.</param>
    /// <param name="height">The rows there are.</param>
    public PaletteDialog(EditSession session, int selected, int height)
        : base(new TRect(0, 0, DialogWidth, Math.Clamp(height, PairsTop + 6, DialogHeight)), "Cell palette")
    {
        helpCtx = HelpTopics.PaletteTable;
        _session = session;
        _entries = [.. ThemeProperties.Rows.Where(row => row.IsCell)];
        _pairs = [.. (session.Document.GetContrast() ?? []).Where(pair => CellPairs.Find(pair.ForegroundKey, pair.BackgroundKey) != null)];

        Grid = new PaletteGrid(new TRect(2, 1, RightEnd, 1 + PaletteGrid.Count / PaletteGrid.Columns * PaletteGrid.RowHeight),
            Entry, _ => PairList?.DrawView(), index => Finish(index, edit: true));
        Insert(Grid);
        Insert(new TStaticText(new TRect(2, 9, RightEnd, 11),
            "One index colors many classic attributes; RGB cells never change. "
            + "Memos use 30 and 2F if both read at 4.5, else Field and Selection."));

        int buttons = size.y - 3;
        var bar = new TScrollBar(new TRect(RightEnd - 1, PairsTop, RightEnd, buttons));
        Insert(bar);
        PairList = new RowList(new TRect(6, PairsTop, RightEnd - 1, buttons), bar, PairText, _ => { }, FollowPair)
        {
            helpCtx = HelpTopics.CellAttributes,
        };
        Samples = new SampleStrip(new TRect(2, PairsTop, 6, buttons), PairList, PairColours);
        Insert(new TLabel(new TRect(1, PairsTop - 1, RightEnd, PairsTop), "Pai~r~s in use (> has the marked color; Enter marks its colors)", PairList));
        Insert(Samples);
        Insert(PairList);

        Insert(new TButton(new TRect(2, buttons, 18, buttons + 2), "~E~dit color", Cmd.PaletteEdit, ButtonConstants.bfDefault));
        Insert(new TButton(new TRect(19, buttons, 37, buttons + 2), "~S~how in list", Cmd.PaletteShow, ButtonConstants.bfNormal));
        Insert(new TButton(new TRect(RightEnd - 13, buttons, RightEnd, buttons + 2), "~C~lose", Tv.cmCancel, ButtonConstants.bfNormal));

        Grid.FocusEntry(selected);
        PairList.Show(Math.Max(1, _pairs.Length), 0);
        Grid.Select();
    }

    public PaletteGrid Grid { get; }

    public RowList PairList { get; }

    public SampleStrip Samples { get; }

    /// <summary>The colour that was chosen, or null.</summary>
    public ThemeProperty? Chosen { get; private set; }

    /// <summary>True when the picker is to open for <see cref="Chosen"/>.</summary>
    public bool Edit { get; private set; }

    public override void HandleEvent(ref TEvent @event)
    {
        if (@event.What == Events.evCommand && @event.message.command is Cmd.PaletteEdit or Cmd.PaletteShow)
        {
            Finish(Grid.Focused, @event.message.command == Cmd.PaletteEdit);
            ClearEvent(ref @event);
            return;
        }
        base.HandleEvent(ref @event);
    }

    private void Finish(int index, bool edit)
    {
        Chosen = _entries[index];
        Edit = edit;
        EndModal(Tv.cmOK);
    }

    // The first Enter marks the ink, the next on the same pair its background.
    private void FollowPair(int index)
    {
        if (index >= _pairs.Length) return;
        bool paper = _visitedPair == index && ThemeProperties.CellIndex(_pairs[index].ForegroundKey) == Grid.Focused;
        _visitedPair = index;
        Grid.FocusEntry(ThemeProperties.CellIndex(paper ? _pairs[index].BackgroundKey : _pairs[index].ForegroundKey));
    }

    private PaletteEntry Entry(int index)
    {
        ThemeProperty row = _entries[index];
        string marks = $"{(_session.IsOwn(row) ? "•" : "")}{(_session.HasError(row) ? "!" : _session.IsEdited(row) ? "*" : "")}";
        return new PaletteEntry(row.Key[(row.Key.IndexOf('.') + 1)..], _session.Document.GetColor(row.Key), marks);
    }

    private string PairText(int index)
    {
        if (_pairs.Length == 0) return "Contrast is unavailable until the theme's errors are fixed.";
        StyledThemeContrast pair = _pairs[index];
        CellPair cells = CellPairs.Find(pair.ForegroundKey, pair.BackgroundKey)!.As(pair);
        string key = _entries[Grid.Focused].Key;
        char mark = pair.ForegroundKey == key || pair.BackgroundKey == key ? '>' : ' ';
        string ratio = $"{ContrastReport.Number(pair.Ratio)}/{ContrastReport.Number(pair.Minimum)}";
        return $"{mark}{cells.Attribute:X2} {ContrastReport.Verdict(pair),-4} {ratio,-9} {cells.RoleName,-8} {cells.DrawnBy}";
    }

    private (TColorRGB Ink, TColorRGB Paper)? PairColours(int index) =>
        index < _pairs.Length
            ? Colours.Pair(_session.Document.GetColor(_pairs[index].ForegroundKey), _session.Document.GetColor(_pairs[index].BackgroundKey))
            : null;
}
