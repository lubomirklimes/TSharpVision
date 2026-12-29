using TSharpVision.Constants;
using TSharpVision.FontDesigner.Editing;
using TSharpVision.Tvf;
using Tv = TSharpVision.Constants.Views;

namespace TSharpVision.FontDesigner.Views;

/// <summary>
/// The selected glyph enlarged: two cells a pixel in two shades, so that the pixel grid shows and nothing is
/// smoothed. The left button paints what the first pixel was not, the right button erases; a drag is one undo step.
/// </summary>
internal sealed class PixelEditor : TView
{
    private readonly FontSession _session;
    private int _left, _top;

    public PixelEditor(TRect bounds, FontSession session) : base(bounds)
    {
        _session = session;
        options |= (ushort)(Tv.ofSelectable | Tv.ofFirstClick);
    }

    public int? GlyphId { get; private set; }

    public int X { get; private set; }

    public int Y { get; private set; }

    /// <summary>The cursor moved or a pixel changed.</summary>
    public Action? Moved { get; set; }

    /// <summary>Ctrl+C and Ctrl+V while the editor has the focus.</summary>
    public Action<bool>? Clipboard { get; set; }

    private int PixelsAcross => Math.Max(1, size.x / 2);

    public void Show(int? id)
    {
        GlyphId = id;
        X = Math.Clamp(X, 0, _session.Current.Width - 1);
        Y = Math.Clamp(Y, 0, _session.Current.Height - 1);
        KeepInSight();
        DrawView();
    }

    /// <summary>A pixel's left cell in local cells, or null when it is out of sight.</summary>
    public TPoint? CellOf(int x, int y)
    {
        if (x < _left || x >= _left + PixelsAcross || y < _top || y >= _top + size.y) return null;
        return new TPoint((x - _left) * 2, y - _top);
    }

    private void KeepInSight()
    {
        int down = Math.Max(1, size.y);
        _left = Math.Clamp(Math.Clamp(_left, X - PixelsAcross + 1, X), 0, Math.Max(0, _session.Current.Width - PixelsAcross));
        _top = Math.Clamp(Math.Clamp(_top, Y - down + 1, Y), 0, Math.Max(0, _session.Current.Height - down));
    }

    public override void ChangeBounds(TRect bounds)
    {
        base.ChangeBounds(bounds);
        if (_session != null) KeepInSight();
    }

    public override void SetState(ushort aState, bool enable)
    {
        base.SetState(aState, enable);
        if ((aState & Tv.sfFocused) != 0) DrawView();
    }

    public override void Draw()
    {
        if (size.x <= 0) return;
        Span<TScreenChar> cells = stackalloc TScreenChar[size.x];
        TvfFont font = _session.Current;
        TvfGlyph? glyph = GlyphId is { } id ? font.Glyphs.GetValueOrDefault(id) : null;
        bool focused = (state & Tv.sfFocused) != 0;
        for (int row = 0; row < size.y; row++)
        {
            var buffer = new TDrawBuffer(cells);
            buffer.moveChar(0, ' ', Palette.PaperAttr, size.x, null, Palette.Paper);
            int y = _top + row;
            if (glyph == null && row == 0) buffer.moveStr(0, "Empty slot", Palette.PaperAttr, Palette.LabelUnmapped, Palette.Paper);
            for (int column = 0; glyph != null && y < font.Height && column < PixelsAcross; column++)
            {
                int x = _left + column;
                if (x >= font.Width) break;
                bool ink = glyph[x, y], alternate = ((x + y) & 1) != 0;
                TColorRGB paper = ink
                    ? alternate ? Palette.PixelOnAlternate : Palette.PixelOn
                    : alternate ? Palette.PixelOffAlternate : Palette.PixelOff;
                ushort attr = ink ? Palette.InkAttr : Palette.PaperAttr;
                bool cursor = x == X && y == Y;
                // The row of dots is the first below the baseline.
                string mark = cursor ? "[]" : !ink && y == font.Baseline ? ".." : "  ";
                TColorRGB markInk = cursor ? focused ? Palette.Cursor : Palette.SelectedUnfocused : Palette.BaselineMark;
                buffer.moveStr(column * 2, mark, attr, markInk, paper);
            }
            WriteLine(0, row, size.x, 1, buffer);
        }
    }

    public override void HandleEvent(ref TEvent @event)
    {
        base.HandleEvent(ref @event);
        if (@event.What == Events.evMouseDown)
        {
            Focus();
            Paint(ref @event);
            ClearEvent(ref @event);
            return;
        }
        if (@event.What != Events.evKeyDown || (state & Tv.sfSelected) == 0) return;
        switch (@event.keyDown.keyCode)
        {
            case Keys.kbLeft: MoveCursor(X - 1, Y); break;
            case Keys.kbRight: MoveCursor(X + 1, Y); break;
            case Keys.kbUp: MoveCursor(X, Y - 1); break;
            case Keys.kbDown: MoveCursor(X, Y + 1); break;
            case Keys.kbHome: MoveCursor(0, Y); break;
            case Keys.kbEnd: MoveCursor(_session.Current.Width - 1, Y); break;
            case Keys.kbPgUp: MoveCursor(X, 0); break;
            case Keys.kbPgDn: MoveCursor(X, _session.Current.Height - 1); break;
            case Keys.kbIns: Set(true); break;
            case Keys.kbDel: Set(false); break;
            case Keys.kbCtrlC when Clipboard != null: Clipboard(false); break;
            case Keys.kbCtrlV when Clipboard != null: Clipboard(true); break;
            default:
                if (@event.keyDown.charScan.charCode != ' ' && @event.keyDown.text != " ") return;
                if (GlyphId is { } id) Set(!_session.Current.Glyphs[id][X, Y]);
                break;
        }
        ClearEvent(ref @event);
    }

    private void MoveCursor(int x, int y)
    {
        X = Math.Clamp(x, 0, _session.Current.Width - 1);
        Y = Math.Clamp(y, 0, _session.Current.Height - 1);
        KeepInSight();
        DrawView();
        Moved?.Invoke();
    }

    private void Set(bool ink)
    {
        if (GlyphId is not { } id) return;
        _session.Apply(FontEdits.SetPixel(_session.Current, id, X, Y, ink));
        DrawView();
        Moved?.Invoke();
    }

    private void Paint(ref TEvent @event)
    {
        if (GlyphId is not { } id) return;
        if (PixelAt(@event.mouse.where) is not { } first) return;
        bool ink = (@event.mouse.buttons & Events.mbRightButton) == 0 && !_session.Current.Glyphs[id][first.x, first.y];
        _session.BeginStroke();
        try
        {
            do
            {
                if (PixelAt(@event.mouse.where) is not { } at) continue;
                MoveCursor(at.x, at.y);
                Set(ink);
            }
            while (MouseEvent(ref @event, (ushort)(Events.evMouseMove | Events.evMouseAuto)));
        }
        finally { _session.EndStroke(); }
    }

    private TPoint? PixelAt(TPoint screen)
    {
        TPoint local = MakeLocal(screen);
        if (local.x < 0 || local.y < 0 || local.x >= size.x || local.y >= size.y) return null;
        int x = _left + local.x / 2, y = _top + local.y;
        bool inside = x < _session.Current.Width && y < _session.Current.Height && local.x / 2 < PixelsAcross;
        return inside ? new TPoint(x, y) : null;
    }
}
