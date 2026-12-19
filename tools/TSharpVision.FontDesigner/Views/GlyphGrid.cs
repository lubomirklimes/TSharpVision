using TSharpVision.Constants;
using TSharpVision.Tvf;
using Tv = TSharpVision.Constants.Views;

namespace TSharpVision.FontDesigner.Views;

/// <summary>
/// The glyphs of a font as bitmaps with their numbers: either every glyph by its ID, or the 256 slots of one legacy
/// map, empty and inverse slots included.
/// </summary>
internal sealed class GlyphGrid : BitmapView
{
    public const int TileRows = 3;
    private const int NarrowTile = 4, WideTile = 7;

    private readonly TScrollBar _bar;
    private readonly Action _selected;
    private TvfFont? _font; // null: nothing to show yet
    private TvfLegacyMap? _map;
    private int[] _ids = [];
    private HashSet<int> _withUnicode = [];
    private int _top;

    public GlyphGrid(TRect bounds, TScrollBar bar, TvfFont? font, Action selected) : base(bounds)
    {
        _bar = bar;
        _selected = selected;
        eventMask |= Events.evBroadcast | Events.evMouseWheel;
        options |= Tv.ofFirstClick;
        Show(font, null);
    }

    /// <summary>The selected position: a row of IDs, or a code of the map.</summary>
    public int Index { get; private set; }

    public bool ByCode => _map != null;

    public int Count => _map != null ? 256 : _ids.Length;

    /// <summary>The selected glyph's ID, or null on an empty slot.</summary>
    public int? GlyphId => Slot(Index).Id;

    /// <summary>The selected slot shows its glyph inverse.</summary>
    public bool IsInverse => Slot(Index).Inverse;

    /// <summary>Ctrl+C and Ctrl+V while the grid has the focus.</summary>
    public Action<bool>? Clipboard { get; set; }

    /// <summary>False in a dialog: Enter is then the dialog's default button.</summary>
    public bool EnterMoves { get; init; } = true;

    private int TileWidth => _map == null && _ids.Length > 0 && _ids[^1] > 0xFFF ? WideTile : NarrowTile;

    private int Columns => Math.Max(1, size.x / TileWidth);

    private int VisibleRows => Math.Max(1, size.y / TileRows);

    /// <summary>Shows a font, or an empty grid for null.</summary>
    public void Show(TvfFont? font, TvfLegacyMap? map)
    {
        // Kept by what it is: a glyph ID in one view, a code in the other.
        int? keep = _map == null && map == null && Index < _ids.Length ? _ids[Index] : null;
        if (!ReferenceEquals(_font, font))
        {
            _ids = [.. font?.Glyphs.Keys ?? []];
            _withUnicode = [.. font?.Unicode.Values ?? []];
            _font = font;
        }
        bool changedView = (_map == null) != (map == null);
        _map = map;
        if (keep is { } id && Array.BinarySearch(_ids, id) is var at and >= 0) Index = at;
        Index = Math.Clamp(Index, 0, Math.Max(0, Count - 1));
        if (changedView) _top = 0;
        KeepInSight();
        Invalidate();
    }

    public void SelectGlyph(int id)
    {
        int at = -1;
        if (_map == null) at = Array.BinarySearch(_ids, id);
        else
        {
            foreach ((int code, int target) in _map.Entries)
            {
                if (target != id) continue;
                at = code;
                break;
            }
        }
        if (at >= 0) Select(at);
    }

    public void Select(int index)
    {
        index = Math.Clamp(index, 0, Math.Max(0, Count - 1));
        if (index == Index) return;
        Index = index;
        KeepInSight();
        Invalidate();
        _selected();
    }

    /// <summary>The middle of a position's tile in local cells, or null when it is out of sight.</summary>
    public TPoint? CellOf(int index)
    {
        int row = index / Columns - _top;
        if (index < 0 || index >= Count || row < 0 || row >= VisibleRows) return null;
        return new TPoint(index % Columns * TileWidth + 1, row * TileRows + 1);
    }

    private (int? Id, bool Inverse) Slot(int index)
    {
        if (_map == null) return ((uint)index < (uint)_ids.Length ? _ids[index] : null, false);
        return _map.TryResolve(index, out int id, out bool inverse) ? (id, inverse) : (null, inverse);
    }

    private void KeepInSight()
    {
        int row = Index / Columns, rows = (Count + Columns - 1) / Columns;
        _top = Math.Clamp(_top, row - VisibleRows + 1, row);
        _top = Math.Clamp(_top, 0, Math.Max(0, rows - VisibleRows));
        _bar.SetParams(_top, 0, Math.Max(0, rows - VisibleRows), Math.Max(1, VisibleRows - 1), 1);
    }

    private void ScrollTo(int top)
    {
        int rows = (Count + Columns - 1) / Columns;
        top = Math.Clamp(top, 0, Math.Max(0, rows - VisibleRows));
        if (top == _top) return;
        _top = top;
        _bar.SetValue(top);
        Invalidate();
    }

    public override void ChangeBounds(TRect bounds)
    {
        base.ChangeBounds(bounds);
        if (_bar == null) return; // the base constructor calls this
        KeepInSight();
        Invalidate();
    }

    public override void SetState(ushort aState, bool enable)
    {
        base.SetState(aState, enable);
        if ((aState & Tv.sfFocused) != 0) DrawView();
    }

    protected override void DrawCells()
    {
        if (size.x <= 0 || _bar == null) return;
        Span<TScreenChar> cells = stackalloc TScreenChar[size.x];
        bool focused = (state & Tv.sfFocused) != 0;
        int tile = TileWidth;
        for (int y = 0; y < size.y; y++)
        {
            var buffer = new TDrawBuffer(cells);
            buffer.moveChar(0, ' ', Palette.PaperAttr, size.x, null, Palette.Paper);
            for (int column = 0; column < Columns && y / TileRows < VisibleRows; column++)
            {
                int index = (_top + y / TileRows) * Columns + column;
                if (index >= Count) break;
                int x = column * tile;
                if (x >= size.x) break;
                TColorRGB paper = index != Index ? Palette.Paper : focused ? Palette.Selected : Palette.SelectedUnfocused;
                ushort attr = index == Index ? Palette.SelectedAttr : Palette.PaperAttr;
                if (index == Index) buffer.moveChar(x, ' ', attr, tile - 1, null, paper);
                if (y % TileRows != 0) continue;

                (int? id, bool inverse) = Slot(index);
                string number = _map != null ? $"{index:X2}" : $"{id:X2}";
                char mark = id is not { } glyph ? '-' : inverse ? '~' : _font!.Glyphs[glyph].IsBlank ? '.' : ' ';
                TColorRGB ink = id is { } named && _withUnicode.Contains(named) ? Palette.Label : Palette.LabelUnmapped;
                buffer.moveStr(x, number + mark, attr, ink, paper);
            }
            WriteLine(0, y, size.x, 1, buffer);
        }
    }

    protected override void Paint(PixelSheet sheet, int cellWidth, int cellHeight)
    {
        if (_font == null) return;
        int tile = TileWidth;
        int boxWidth = (tile - 1) * cellWidth - 2, boxHeight = (TileRows - 1) * cellHeight - 2;
        if (boxWidth < 1 || boxHeight < 1) return;
        (int width, int height) = PixelSheet.Fitted(_font.Width, _font.Height, boxWidth, boxHeight);
        for (int row = 0; row < VisibleRows; row++)
        {
            for (int column = 0; column < Columns; column++)
            {
                int index = (_top + row) * Columns + column;
                if (index >= Count) return;
                int x = column * tile * cellWidth + 1 + (boxWidth - width) / 2;
                int y = (row * TileRows + 1) * cellHeight + 1 + (boxHeight - height) / 2;
                (int? id, bool inverse) = Slot(index);
                if (id is not { } glyph) sheet.Missing(x, y, width, height, Palette.Missing);
                else sheet.Glyph(inverse ? _font.Glyphs[glyph].Inverted() : _font.Glyphs[glyph], x, y, width, height, Palette.Ink);
            }
        }
    }

    public override void HandleEvent(ref TEvent @event)
    {
        base.HandleEvent(ref @event);
        switch (@event.What)
        {
            case Events.evMouseDown:
            {
                Focus();
                TPoint at = MakeLocal(@event.mouse.where);
                int column = at.x / TileWidth, row = at.y / TileRows;
                int index = (_top + row) * Columns + column;
                if (column < Columns && row < VisibleRows && index < Count) Select(index);
                ClearEvent(ref @event);
                break;
            }
            case Events.evMouseWheel:
                if ((@event.mouse.eventFlags & Events.meWheelUp) != 0) ScrollTo(_top - 1);
                else if ((@event.mouse.eventFlags & Events.meWheelDown) != 0) ScrollTo(_top + 1);
                else return;
                ClearEvent(ref @event);
                break;
            case Events.evBroadcast:
                if (@event.message.command == Tv.cmScrollBarChanged && ReferenceEquals(@event.message.infoPtr, _bar))
                    ScrollTo(_bar.value);
                break;
            case Events.evKeyDown when (state & Tv.sfSelected) != 0:
            {
                int page = Columns * VisibleRows;
                switch (@event.keyDown.keyCode)
                {
                    case Keys.kbLeft: Select(Index - 1); break;
                    case Keys.kbRight: Select(Index + 1); break;
                    case Keys.kbUp:
                        if (Index >= Columns) Select(Index - Columns);
                        break;
                    case Keys.kbDown:
                        if (Index + Columns < Count) Select(Index + Columns);
                        break;
                    case Keys.kbPgUp: Select(Index - page); break;
                    case Keys.kbPgDn: Select(Index + page); break;
                    case Keys.kbHome: Select(0); break;
                    case Keys.kbEnd: Select(Count - 1); break;
                    case Keys.kbEnter when EnterMoves: owner?.SelectNext(false); break;
                    case Keys.kbCtrlC when Clipboard != null: Clipboard(false); break;
                    case Keys.kbCtrlV when Clipboard != null: Clipboard(true); break;
                    default: return;
                }
                ClearEvent(ref @event);
                break;
            }
        }
    }
}
