// A draw buffer is a one-row scratch area sized to the maximum view width.
// Views fill it with moveChar/moveStr/moveCStr/moveBuf and then hand it to
// TView::writeLine / writeBuf. The semantics here track upstream so existing
// view drawing code (TStatusLine, TFrame, ...) works unchanged.
using System;

namespace TSharpVision;

/// <summary>A mutable span of drawing cells used to compose rows before writing them to a view.</summary>
public ref struct TDrawBuffer
{
    /// <summary>
    /// Maximum supported view width, mirroring upstream's <c>maxViewWidth</c>
    /// constant. Default-constructed buffers size to this value when no
    /// explicit screen width has been negotiated yet.
    /// </summary>
    public const int MaxViewWidth = 256;

    private readonly Span<TScreenChar> _data;

    /// <summary>Mutable view of the backing cells, without copying.</summary>
    public Span<TScreenChar> Data => _data;
    /// <summary>Number of cells available in the backing span.</summary>
    public int Length => _data.Length;

    /// <summary>Allocates a row using the current screen width, or MaxViewWidth when no width is available.</summary>
    public TDrawBuffer()
    {
        int w = TScreen.ScreenWidth;
        if (w <= 0) w = MaxViewWidth;
        _data = new TScreenChar[w];
    }

    /// <summary>Wraps caller-owned cells without allocating or copying; edits affect the supplied span.</summary>
    public TDrawBuffer(Span<TScreenChar> backing)
    {
        _data = backing;
    }

    /// <summary>
    /// Fills <paramref name="count"/> cells starting at <paramref name="indent"/>
    /// with character <paramref name="c"/> using <paramref name="attr"/>. When
    /// <paramref name="attr"/> is zero the existing cell attribute is left
    /// untouched; when <paramref name="c"/> is '\0' only the attribute is
    /// updated. Mirrors <c>TDrawBuffer::moveChar</c> with a bounds check.
    /// </summary>
    public void moveChar(int indent, char c, ushort attr, int count)
    {
        if (count <= 0 || indent < 0 || indent >= _data.Length) return;
        if (indent + count > _data.Length)
            count = _data.Length - indent;

        TColorAttr ca = (TColorAttr)attr;
        if (attr != 0)
        {
            if (c != '\0')
                for (int i = 0; i < count; i++)
                    _data[indent + i] = new TScreenChar(c, ca);
            else
                for (int i = 0; i < count; i++)
                {
                    // A new palette attribute: the cell's explicit RGB channels end here too.
                    _data[indent + i].Attr = ca;
                    _data[indent + i].ResetRgbColors();
                }
        }
        else
        {
            for (int i = 0; i < count; i++)
                _data[indent + i].Character = c;
        }
        // A raw cell fill: one cell per call unit, as before. It only keeps clusters around it whole.
        if (!CellText.Legacy)
        {
            CellText.RepairBoundary(_data, indent);
            CellText.RepairBoundary(_data, indent + count);
        }
    }

    /// <summary>
    /// Writes <paramref name="str"/> at <paramref name="indent"/> using
    /// <paramref name="attr"/>. If <paramref name="attr"/> is zero the
    /// attribute already in the buffer is preserved. Truncates at end of
    /// buffer. Mirrors <c>TDrawBuffer::moveStr</c>.
    /// </summary>
    public void moveStr(int indent, string str, ushort attr) => MoveStr(indent, str, attr);

    // moveStr proper; returns the cells written.
    private int MoveStr(int indent, string str, ushort attr)
    {
        if (str is null || indent < 0 || indent >= _data.Length) return 0;
        TColorAttr ca = (TColorAttr)attr;
        if (!CellText.Legacy)
            return CellText.Write(_data, indent, str, attr != 0 ? ca : null, _data.Length - indent);
        int max = _data.Length - indent;
        int n = System.Math.Min(str.Length, max);
        if (attr != 0)
            for (int i = 0; i < n; i++)
                _data[indent + i] = new TScreenChar(str[i], ca);
        else
            for (int i = 0; i < n; i++)
                _data[indent + i].Character = str[i];
        return n;
    }

    // ---- explicit RGB ------------------------------------------------------------------------------------------------
    // Each overload performs the palette operation of the same name exactly, then sets the explicit channels of the cells
    // it wrote: a null channel uses the palette colour of the cell's attribute (Classic drivers draw that attribute).

    /// <summary>
    /// <see cref="moveChar(int, char, ushort, int)"/>, then gives the <paramref name="count"/> cells the exact
    /// <paramref name="foreground"/> / <paramref name="background"/> colours (<c>null</c>: the palette colour of the
    /// cell's attribute). <paramref name="attr"/> stays the palette fallback of drivers without RGB output.
    /// </summary>
    public void moveChar(int indent, char c, ushort attr, int count, TColorRGB? foreground, TColorRGB? background)
    {
        if (count <= 0 || indent < 0 || indent >= _data.Length) return;
        moveChar(indent, c, attr, count);
        putRgbColors(indent, foreground, background, Math.Min(count, _data.Length - indent));
    }

    /// <summary>
    /// <see cref="moveStr(int, string, ushort)"/>, then gives every cell the string wrote (a wide cluster: all of its
    /// cells) the exact <paramref name="foreground"/> / <paramref name="background"/> colours (<c>null</c>: palette).
    /// </summary>
    public void moveStr(int indent, string str, ushort attr, TColorRGB? foreground, TColorRGB? background)
    {
        int written = MoveStr(indent, str, attr);
        if (written > 0) putRgbColors(indent, foreground, background, written);
    }

    /// <summary>
    /// Sets only the explicit RGB channels of <paramref name="count"/> cells from <paramref name="indent"/>, keeping their
    /// characters and attributes; <c>null</c> returns a channel to the palette colour of the cell's attribute, so
    /// <c>putRgbColors(i, null, null, n)</c> resets the cells to palette colours.
    /// </summary>
    public void putRgbColors(int indent, TColorRGB? foreground, TColorRGB? background, int count = 1)
    {
        if (count <= 0 || indent < 0 || indent >= _data.Length) return;
        if (indent + count > _data.Length) count = _data.Length - indent;
        uint fg = TScreenChar.Pack(foreground), bg = TScreenChar.Pack(background);
        foreach (ref TScreenChar cell in _data.Slice(indent, count)) cell.SetPackedRgb(fg, bg);
    }

    /// <summary>
    /// Writes a substring of <paramref name="str"/> starting at
    /// <paramref name="strOffset"/>, padding/truncating to
    /// <paramref name="maxWidth"/>. Mirrors the SET extension overload.
    /// </summary>
    public void moveStr(int indent, string str, ushort attr, int maxWidth, int strOffset)
    {
        if (str is null || indent < 0 || indent >= _data.Length || maxWidth <= 0) return;
        TColorAttr ca = (TColorAttr)attr;
        int max = System.Math.Min(maxWidth, _data.Length - indent);
        if (!CellText.Legacy)
        {
            ReadOnlySpan<char> rest = (uint)strOffset < (uint)str.Length ? str.AsSpan(strOffset) : ReadOnlySpan<char>.Empty;
            int written = CellText.Write(_data, indent, rest, ca, max);
            if (written < max) CellText.Fill(_data, indent + written, ' ', ca, max - written);
            return;
        }
        int avail = System.Math.Max(0, str.Length - strOffset);
        int n = System.Math.Min(avail, max);
        for (int i = 0; i < n; i++)
            _data[indent + i] = new TScreenChar(str[strOffset + i], ca);
        // Pad remainder with spaces using the same attribute (upstream behavior).
        for (int i = n; i < max; i++)
            _data[indent + i] = new TScreenChar(' ', ca);
    }

    /// <summary>
    /// Writes <paramref name="str"/> with two attributes: the low byte of
    /// <paramref name="attrs"/> is the normal attribute, the high byte is
    /// applied between '~' toggle markers (used for hotkey highlighting).
    /// Mirrors <c>TDrawBuffer::moveCStr</c>.
    /// </summary>
    public ushort moveCStr(int indent, string str, ushort attrs)
    {
        if (str is null || indent < 0 || indent >= _data.Length) return 0;
        byte normal = (byte)(attrs & 0xff);
        byte hot    = (byte)((attrs >> 8) & 0xff);
        if (hot == 0) hot = normal;
        if (!CellText.Legacy)
        {
            int x = indent;
            bool hotSegment = false;
            ReadOnlySpan<char> rest = str;
            while (x < _data.Length)
            {
                int tilde = rest.IndexOf('~');
                ReadOnlySpan<char> segment = tilde < 0 ? rest : rest.Slice(0, tilde);
                x += CellText.Write(_data, x, segment, new TColorAttr(hotSegment ? hot : normal), _data.Length - x, x - indent);
                if (tilde < 0) break;
                hotSegment = !hotSegment;
                rest = rest.Slice(tilde + 1);
            }
            return (ushort)(x - indent);
        }
        bool inHot = false;
        int dst = indent;
        int end = _data.Length;
        int i = 0;
        while (i < str.Length && dst < end)
        {
            char ch = str[i++];
            if (ch == '~') { inHot = !inHot; continue; }
            _data[dst++] = new TScreenChar(ch, new TColorAttr(inHot ? hot : normal));
        }
        return (ushort)(dst - indent);
    }

    /// <summary>Copies <paramref name="count"/> chars from <paramref name="source"/> into the buffer.</summary>
    public void moveBuf(int indent, System.ReadOnlySpan<char> source, ushort attr, int count)
    {
        if (count <= 0 || indent < 0 || indent >= _data.Length) return;
        if (indent + count > _data.Length) count = _data.Length - indent;
        if (!CellText.Legacy)
        {
            // count limits the cells; the source is consumed cluster by cluster until they are used up.
            CellText.Write(_data, indent, source, attr != 0 ? (TColorAttr)attr : null, count);
            return;
        }
        if (count > source.Length) count = source.Length;
        TColorAttr ca = (TColorAttr)attr;
        if (attr != 0)
            for (int i = 0; i < count; i++)
                _data[indent + i] = new TScreenChar(source[i], ca);
        else
            for (int i = 0; i < count; i++)
                _data[indent + i].Character = source[i];
    }

    /// <summary>
    /// Sets only the attribute byte at <paramref name="indent"/>. A new palette attribute also returns both channels to
    /// the palette (clears explicit RGB, see <see cref="putRgbColors"/>).
    /// </summary>
    public void putAttribute(int indent, ushort attr)
    {
        if ((uint)indent >= (uint)_data.Length) return;
        _data[indent].Attr = (TColorAttr)attr;
        _data[indent].ResetRgbColors();
    }

    /// <summary>Sets only the character at <paramref name="indent"/>; the cell keeps its attribute and RGB channels.</summary>
    public void putChar(int indent, char c)
    {
        if ((uint)indent >= (uint)_data.Length) return;
        if (!CellText.Legacy)
        {
            _data[indent] = TScreenChar.WithCharacter(_data[indent], c);
            CellText.RepairBoundary(_data, indent);
            CellText.RepairBoundary(_data, indent + 1);
            return;
        }
        _data[indent].Character = c;
    }
}
